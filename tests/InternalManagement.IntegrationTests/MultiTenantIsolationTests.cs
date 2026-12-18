using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Auth.DTOs;
using InternalManagement.Application.Features.Identity.DTOs;
using InternalManagement.Application.Features.Tenants.DTOs;
using InternalManagement.Domain.Common;

namespace InternalManagement.IntegrationTests;

public class MultiTenantIsolationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public MultiTenantIsolationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private async Task<(HttpClient Client, LoginResponse Session)> LoginAsync(string username, string password)
    {
        var client = _factory.CreateClient();
        var res = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(username, password));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var payload = await res.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>();
        payload!.Data.Should().NotBeNull();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", payload.Data!.AccessToken);
        return (client, payload.Data!);
    }

    private async Task<TenantRegisterResponse> RegisterTenantAsync(string prefix, IReadOnlyList<string>? modules = null)
    {
        var anon = _factory.CreateClient();
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var code = $"{prefix}_{suffix}";
        var username = $"{prefix.ToLowerInvariant()}_owner_{suffix.ToLowerInvariant()}";
        var res = await anon.PostAsJsonAsync("/api/v1/tenants/register", new TenantRegisterRequest(
            CompanyCode: code,
            CompanyName: $"Công ty {code}",
            TaxNumber: $"010{suffix}",
            Address: $"123 Đường {code}, Hà Nội",
            OwnerUsername: username,
            OwnerEmail: $"{username}@tenant.test",
            OwnerFullName: $"Chủ sở hữu {code}",
            OwnerPhone: "0909888777",
            OwnerPassword: "TenantOwner#2026!",
            EnabledModules: modules));

        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var payload = await res.Content.ReadFromJsonAsync<ApiResponse<TenantRegisterResponse>>();
        payload!.Success.Should().BeTrue();
        return payload.Data!;
    }

    [Fact]
    public async Task TenantOnboarding_CompanySettings_FeatureFlags_AndBranchesCrud_ShouldWork()
    {
        var tenant = await RegisterTenantAsync("ALPHA", [TenantModules.EdTechCsca, TenantModules.FinancePro]);
        var (client, session) = await LoginAsync(tenant.OwnerUsername, "TenantOwner#2026!");

        session.User.CompanyId.Should().Be(tenant.CompanyId);
        session.User.EnabledModules.Should().BeEquivalentTo([TenantModules.EdTechCsca, TenantModules.FinancePro]);

        // GET /api/v1/company/settings
        var settingsRes = await client.GetFromJsonAsync<ApiResponse<CompanySettingsDto>>("/api/v1/company/settings");
        settingsRes!.Success.Should().BeTrue();
        settingsRes.Data!.Code.Should().Be(tenant.CompanyCode);
        settingsRes.Data.Modules.Single(m => m.ModuleCode == TenantModules.EdTechCsca).IsEnabled.Should().BeTrue();
        settingsRes.Data.Modules.Single(m => m.ModuleCode == TenantModules.FashionRetail).IsEnabled.Should().BeFalse();

        // PUT /api/v1/company/settings -> update brand & enable HR_PAYROLL
        var updateRes = await client.PutAsJsonAsync("/api/v1/company/settings", new UpdateCompanySettingsRequest(
            Name: "Công ty Cổ phần Alpha EdTech",
            BrandName: "ALPHA ACADEMY",
            TaxNumber: "0109991111",
            Address: "Tầng 12, Cầu Giấy, Hà Nội",
            PhoneNumber: "0911222333",
            Email: "hello@alpha.edu.vn",
            Website: "https://alpha.edu.vn",
            LogoUrl: null,
            PrimaryColor: "#0EA5E9",
            Timezone: "Asia/Ho_Chi_Minh",
            CurrencyCode: "VND",
            InvoiceFooterNote: "Cảm ơn quý phụ huynh!",
            Modules:
            [
                new UpdateCompanyModuleItem(TenantModules.EdTechCsca, true),
                new UpdateCompanyModuleItem(TenantModules.FinancePro, true),
                new UpdateCompanyModuleItem(TenantModules.HrPayroll, true),
                new UpdateCompanyModuleItem(TenantModules.FashionRetail, false),
                new UpdateCompanyModuleItem(TenantModules.Crm, false)
            ]));
        updateRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = (await updateRes.Content.ReadFromJsonAsync<ApiResponse<CompanySettingsDto>>())!.Data!;
        updated.BrandName.Should().Be("ALPHA ACADEMY");
        updated.PrimaryColor.Should().Be("#0EA5E9");

        // /api/v1/auth/me reflects newly enabled HR_PAYROLL immediately
        var meRes = await client.GetFromJsonAsync<ApiResponse<UserDto>>("/api/v1/auth/me");
        meRes!.Data!.EnabledModules.Should().Contain([TenantModules.EdTechCsca, TenantModules.FinancePro, TenantModules.HrPayroll]);
        meRes.Data.EnabledModules.Should().NotContain(TenantModules.FashionRetail);

        // Branches CRUD
        var branchesBefore = await client.GetFromJsonAsync<ApiResponse<IReadOnlyList<BranchItemDto>>>("/api/v1/branches");
        branchesBefore!.Data.Should().HaveCount(1);
        var hq = branchesBefore.Data![0];
        hq.IsHeadquarters.Should().BeTrue();

        // Deleting HQ branch must be rejected
        var deleteHqRes = await client.DeleteAsync($"/api/v1/branches/{hq.Id}");
        deleteHqRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Create, update, delete branch 2
        var createBranchRes = await client.PostAsJsonAsync("/api/v1/branches", new CreateBranchRequest(
            Code: "HCM01",
            Name: "Cơ sở TP.HCM",
            Address: "Quận 1, TP.HCM",
            PhoneNumber: "02899998888",
            Email: "hcm@alpha.edu.vn",
            ManagerName: "Nguyễn Quản Lý",
            IsHeadquarters: false,
            IsActive: true));
        createBranchRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var branch2 = (await createBranchRes.Content.ReadFromJsonAsync<ApiResponse<BranchItemDto>>())!.Data!;

        var updateBranchRes = await client.PutAsJsonAsync($"/api/v1/branches/{branch2.Id}", new UpdateBranchRequest(
            Name: "Cơ sở TP.HCM - Quận 3",
            Address: "Quận 3, TP.HCM",
            PhoneNumber: "02899998889",
            Email: "hcm@alpha.edu.vn",
            ManagerName: "Trần Quản Lý",
            IsHeadquarters: false,
            IsActive: true));
        updateBranchRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var deleteBranchRes = await client.DeleteAsync($"/api/v1/branches/{branch2.Id}");
        deleteBranchRes.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task MultiTenantIsolation_TenantACannotReadModifyOrDelete_TenantBOrSeededMoliData()
    {
        var tenantA = await RegisterTenantAsync("TENA");
        var tenantB = await RegisterTenantAsync("TENB");

        var (moliClient, _) = await LoginAsync("admin", "Admin@123456");
        var (clientA, _) = await LoginAsync(tenantA.OwnerUsername, "TenantOwner#2026!");
        var (clientB, _) = await LoginAsync(tenantB.OwnerUsername, "TenantOwner#2026!");

        // Tenant B creates its own branch, custom role, and user
        var branchBRes = await clientB.PostAsJsonAsync("/api/v1/branches", new CreateBranchRequest(
            Code: "B_DN",
            Name: "Chi nhánh Đà Nẵng Tenant B",
            Address: "Hải Châu, Đà Nẵng",
            PhoneNumber: null,
            Email: null,
            ManagerName: null));
        branchBRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var branchB = (await branchBRes.Content.ReadFromJsonAsync<ApiResponse<BranchItemDto>>())!.Data!;

        var roleBRes = await clientB.PostAsJsonAsync("/api/v1/roles", new CreateRoleRequest("B_CUSTOM", "Role riêng B", "Only for B"));
        roleBRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var roleB = (await roleBRes.Content.ReadFromJsonAsync<ApiResponse<RoleItemDto>>())!.Data!;

        // Fetch one seeded MOLI employee ID and CSCA class ID to verify Tenant A cannot see them
        var moliEmployeesJson = await moliClient.GetStringAsync("/api/v1/employees?pageIndex=1&pageSize=10");
        using var moliEmpDoc = JsonDocument.Parse(moliEmployeesJson);
        var moliEmployeeIds = moliEmpDoc.RootElement.GetProperty("data").GetProperty("items")
            .EnumerateArray()
            .Select(e => e.GetProperty("id").GetGuid())
            .ToList();
        moliEmployeeIds.Should().NotBeEmpty("MOLI seed data should have employees");

        // 1. Tenant A listing endpoints MUST NOT see any records from Tenant B or MOLI
        var branchesA = (await clientA.GetFromJsonAsync<ApiResponse<IReadOnlyList<BranchItemDto>>>("/api/v1/branches"))!.Data!;
        branchesA.Should().NotContain(b => b.Id == branchB.Id);

        var rolesA = (await clientA.GetFromJsonAsync<ApiResponse<IReadOnlyList<RoleItemDto>>>("/api/v1/roles"))!.Data!;
        rolesA.Should().NotContain(r => r.Id == roleB.Id);

        var usersA = (await clientA.GetFromJsonAsync<ApiResponse<PaginatedResult<UserManagementItemDto>>>("/api/v1/users"))!.Data!;
        usersA.Items.Should().ContainSingle(u => u.Username == tenantA.OwnerUsername);
        usersA.Items.Should().NotContain(u => u.Username == tenantB.OwnerUsername || u.Username == "admin");

        var employeesAJson = await clientA.GetStringAsync("/api/v1/employees?pageIndex=1&pageSize=50");
        using var empADoc = JsonDocument.Parse(employeesAJson);
        empADoc.RootElement.GetProperty("data").GetProperty("items").GetArrayLength().Should().Be(0);

        var coursesAJson = await clientA.GetStringAsync("/api/v1/edtech/courses?pageIndex=1&pageSize=50");
        using var coursesADoc = JsonDocument.Parse(coursesAJson);
        coursesADoc.RootElement.GetProperty("data").GetProperty("items").GetArrayLength().Should().Be(0);

        var classesAJson = await clientA.GetStringAsync("/api/v1/csca/classes?pageIndex=1&pageSize=50");
        using var classesADoc = JsonDocument.Parse(classesAJson);
        classesADoc.RootElement.GetProperty("data").GetProperty("items").GetArrayLength().Should().Be(0);

        var productsAJson = await clientA.GetStringAsync("/api/v1/fashion/products?pageIndex=1&pageSize=50");
        using var productsADoc = JsonDocument.Parse(productsAJson);
        productsADoc.RootElement.GetProperty("data").GetProperty("items").GetArrayLength().Should().Be(0);

        // 2. Tenant A targeting Tenant B / MOLI IDs directly MUST be rejected (404/400/403)
        var updateBranchBByA = await clientA.PutAsJsonAsync($"/api/v1/branches/{branchB.Id}", new UpdateBranchRequest("Hack", null, null, null, null, false, true));
        updateBranchBByA.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var deleteBranchBByA = await clientA.DeleteAsync($"/api/v1/branches/{branchB.Id}");
        deleteBranchBByA.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var deleteRoleBByA = await clientA.DeleteAsync($"/api/v1/roles/{roleB.Id}");
        deleteRoleBByA.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.BadRequest);

        var resetUserBByA = await clientA.PostAsJsonAsync($"/api/v1/users/{tenantB.OwnerUserId}/reset-password", new AdminResetPasswordRequest());
        resetUserBByA.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.BadRequest);

        var getMoliEmpByA = await clientA.GetAsync($"/api/v1/employees/{moliEmployeeIds[0]}");
        getMoliEmpByA.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.BadRequest);

        // 3. Tenant header spoofing MUST be rejected with 403 Forbidden
        var spoofRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/branches");
        spoofRequest.Headers.Add("X-Company-ID", tenantB.CompanyId.ToString("D"));
        var spoofRes = await clientA.SendAsync(spoofRequest);
        spoofRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
