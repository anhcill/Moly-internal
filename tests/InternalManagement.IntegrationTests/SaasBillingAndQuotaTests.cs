using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Auth.DTOs;
using InternalManagement.Application.Features.HrPayroll.DTOs;
using InternalManagement.Application.Features.Saas.DTOs;
using InternalManagement.Application.Features.Tenants.DTOs;

namespace InternalManagement.IntegrationTests;

public class SaasBillingAndQuotaTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public SaasBillingAndQuotaTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private async Task<HttpClient> LoginAsync(string username, string password)
    {
        var client = _factory.CreateClient();
        var res = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(username, password));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var payload = await res.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", payload!.Data!.AccessToken);
        return client;
    }

    private async Task<TenantRegisterResponse> RegisterTenantAsync(string prefix)
    {
        var anon = _factory.CreateClient();
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var code = $"{prefix}_{suffix}";
        var username = $"{prefix.ToLowerInvariant()}_adm_{suffix.ToLowerInvariant()}";
        var res = await anon.PostAsJsonAsync("/api/v1/tenants/register", new TenantRegisterRequest(
            CompanyCode: code,
            CompanyName: $"Doanh nghiệp {code}",
            TaxNumber: null,
            Address: "Hà Nội",
            OwnerUsername: username,
            OwnerEmail: $"{username}@saas.test",
            OwnerFullName: $"Owner {code}",
            OwnerPhone: "0909000111",
            OwnerPassword: "SaasOwner#2026!"));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await res.Content.ReadFromJsonAsync<ApiResponse<TenantRegisterResponse>>())!.Data!;
    }

    [Fact]
    public async Task QuotaLimit_BlocksSixthEmployeeOnFreePlan_ThenSePayWebhookUpgradeToProUnlocksImmediately()
    {
        var tenant = await RegisterTenantAsync("QUOTA");
        var platformAdmin = await LoginAsync("admin", "Admin@123456");
        var tenantClient = await LoginAsync(tenant.OwnerUsername, "SaasOwner#2026!");

        // Put tenant onto FREE plan (MaxEmployees = 5)
        var setFreeRes = await platformAdmin.PostAsJsonAsync(
            $"/api/v1/admin/tenants/{tenant.CompanyId}/change-plan",
            new AdminChangePlanRequest("FREE", "Monthly", "Active", 30, "Test quota limit"));
        setFreeRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Create 5 employees -> all succeed
        for (var i = 1; i <= 5; i++)
        {
            var empRes = await tenantClient.PostAsJsonAsync("/api/v1/employees", new CreateEmployeeRequest(
                EmployeeCode: $"Q{i:D3}",
                FullName: $"Nhân sự Quota {i}",
                Email: $"quota{i}_{tenant.CompanyCode.ToLowerInvariant()}@saas.test",
                Phone: null,
                Position: "Nhân viên",
                BaseSalary: 10_000_000m));
            empRes.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Created);
        }

        // 6th employee MUST be blocked with 402 Payment Required
        var sixthRes = await tenantClient.PostAsJsonAsync("/api/v1/employees", new CreateEmployeeRequest(
            EmployeeCode: "Q006",
            FullName: "Nhân sự Quota 6",
            Email: $"quota6_{tenant.CompanyCode.ToLowerInvariant()}@saas.test",
            Phone: null,
            Position: "Nhân viên",
            BaseSalary: 10_000_000m));
        sixthRes.StatusCode.Should().Be(HttpStatusCode.PaymentRequired);

        // Tenant creates an upgrade invoice to PRO
        var invRes = await tenantClient.PostAsJsonAsync("/api/v1/billing/invoices", new CreateInvoiceRequest("PRO", "Monthly"));
        invRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var invoice = (await invRes.Content.ReadFromJsonAsync<ApiResponse<TenantInvoiceDto>>())!.Data!;
        invoice.PaymentReference.Should().StartWith("MOLYSAAS ");
        invoice.VietQrUrl.Should().Contain("qr.sepay.vn");

        // Simulate incoming SePay webhook paying this invoice
        var webhookClient = _factory.CreateClient();
        webhookClient.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Apikey TestSePayWebhookKey2026");
        var webhookRes = await webhookClient.PostAsJsonAsync("/api/v1/integrations/sepay/webhook", new
        {
            id = 99887766L,
            gateway = "MBBank",
            transactionDate = "2026-12-17 19:15:00",
            accountNumber = "0000123456789",
            content = $"KH CHUYEN KHOAN {invoice.PaymentReference}",
            transferType = "in",
            transferAmount = invoice.Amount,
            referenceCode = "FT261217998877"
        });
        webhookRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Verify billing overview now shows PRO active
        var overview = (await tenantClient.GetFromJsonAsync<ApiResponse<BillingOverviewDto>>("/api/v1/billing/overview"))!.Data!;
        overview.Subscription.PlanCode.Should().Be("PRO");
        overview.Subscription.Status.Should().Be("Active");

        // 6th employee now SUCCEEDS immediately!
        var sixthRetryRes = await tenantClient.PostAsJsonAsync("/api/v1/employees", new CreateEmployeeRequest(
            EmployeeCode: "Q006",
            FullName: "Nhân sự Quota 6",
            Email: $"quota6_{tenant.CompanyCode.ToLowerInvariant()}@saas.test",
            Phone: null,
            Position: "Nhân viên",
            BaseSalary: 10_000_000m));
        sixthRetryRes.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Created);
    }

    [Fact]
    public async Task SePayFreeManualFlow_PlatformControlPlaneProtection_AndSuspendedReadOnlyMode_ShouldWork()
    {
        var tenant = await RegisterTenantAsync("SEFREE");
        var platformAdmin = await LoginAsync("admin", "Admin@123456");
        var tenantClient = await LoginAsync(tenant.OwnerUsername, "SaasOwner#2026!");

        // Non-platform tenant's SuperAdmin MUST get 403 Forbidden on Control Plane
        var unauthorizedCp = await tenantClient.GetAsync("/api/v1/admin/tenants");
        unauthorizedCp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Tenant creates invoice & submits manual transfer proof (SePay Free fallback)
        var invRes = await tenantClient.PostAsJsonAsync("/api/v1/billing/invoices", new CreateInvoiceRequest("STARTER", "Yearly"));
        invRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var invoice = (await invRes.Content.ReadFromJsonAsync<ApiResponse<TenantInvoiceDto>>())!.Data!;

        var proofRes = await tenantClient.PostAsJsonAsync(
            $"/api/v1/billing/invoices/{invoice.Id}/submit-transfer-proof",
            new SubmitTransferProofRequest("Đã CK MB Bank lúc 19:10"));
        proofRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var pendingInv = (await proofRes.Content.ReadFromJsonAsync<ApiResponse<TenantInvoiceDto>>())!.Data!;
        pendingInv.Status.Should().Be("PendingVerification");

        // Platform admin sees the pending invoice and approves in 1 click
        var cpSummary = (await platformAdmin.GetFromJsonAsync<ApiResponse<AdminControlPlaneSummaryDto>>("/api/v1/admin/tenants"))!.Data!;
        cpSummary.PendingInvoices.Should().Contain(i => i.InvoiceId == invoice.Id);

        var markPaidRes = await platformAdmin.PostAsJsonAsync(
            $"/api/v1/admin/tenants/invoices/{invoice.Id}/mark-paid",
            new AdminMarkInvoicePaidRequest("Đã đối chiếu sao kê MB Bank", "MANUAL-001"));
        markPaidRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Suspend tenant -> Read-Only enforcement kicks in
        var suspendRes = await platformAdmin.PostAsJsonAsync(
            $"/api/v1/admin/tenants/{tenant.CompanyId}/suspend",
            new AdminSuspendTenantRequest(true, "Quá hạn thanh toán"));
        suspendRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // GET still works (Read-Only preserves read access!)
        var readBranches = await tenantClient.GetAsync("/api/v1/branches");
        readBranches.StatusCode.Should().Be(HttpStatusCode.OK);

        // POST branch MUST be blocked with 402 Payment Required
        var writeBranch = await tenantClient.PostAsJsonAsync("/api/v1/branches", new CreateBranchRequest("RO1", "Blocked Branch", null, null, null, null));
        writeBranch.StatusCode.Should().Be(HttpStatusCode.PaymentRequired);

        // Billing renewal route remains accessible even while suspended
        var renewWhileSuspended = await tenantClient.PostAsJsonAsync("/api/v1/billing/invoices", new CreateInvoiceRequest("PRO", "Monthly"));
        renewWhileSuspended.StatusCode.Should().Be(HttpStatusCode.OK);

        // Reactivate tenant -> writes work again
        var reactivateRes = await platformAdmin.PostAsJsonAsync(
            $"/api/v1/admin/tenants/{tenant.CompanyId}/suspend",
            new AdminSuspendTenantRequest(false, "Đã thanh toán lại"));
        reactivateRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var writeBranchAfter = await tenantClient.PostAsJsonAsync("/api/v1/branches", new CreateBranchRequest("RO2", "Allowed Branch", null, null, null, null));
        writeBranchAfter.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
