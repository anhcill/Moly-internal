using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Auth.DTOs;
using InternalManagement.Application.Features.CscaInterview.DTOs;
using InternalManagement.Application.Features.Dashboard.DTOs;
using InternalManagement.Application.Features.Fashion.DTOs;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Application.Features.Integration.DTOs;
using InternalManagement.Domain.Entities.Fashion;
using InternalManagement.Domain.Entities.Finance;
using InternalManagement.Infrastructure.Persistence;

namespace InternalManagement.IntegrationTests;

public class Day8To10EnterpriseTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public Day8To10EnterpriseTests(CustomWebApplicationFactory factory)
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

    [Fact]
    public async Task MonthEnd_ShouldRequireCompanyPermissionsAndRejectStaleClosure()
    {
        const string url = "/api/v1/finance/month-end/2021/2";
        using var anonymous = _factory.CreateClient();
        (await anonymous.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var coordinator = await LoginAsync("coordinator", "Coordinator@123456");
        (await coordinator.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await coordinator.PostAsJsonAsync(url + "/close", new CloseMonthRequest("old")))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var admin = await LoginAsync("admin", "Admin@123456");
        const string operations = "/api/v1/system/sync/operations";
        (await coordinator.GetAsync(operations)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var report = await admin.GetAsync(operations);
        report.EnsureSuccessStatusCode();
        report.Headers.CacheControl!.NoStore.Should().BeTrue();
        using var preview = await admin.GetAsync(url);
        preview.EnsureSuccessStatusCode();
        preview.Headers.CacheControl!.NoStore.Should().BeTrue();
        var view = (await preview.Content.ReadFromJsonAsync<ApiResponse<MonthEndDto>>())!.Data!;
        view.CanClose.Should().BeTrue();
        (await admin.PostAsJsonAsync(url + "/close", new CloseMonthRequest("old")))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        using var close = await admin.PostAsJsonAsync(url + "/close", new CloseMonthRequest(view.Revision));
        close.EnsureSuccessStatusCode();
        var result = (await close.Content.ReadFromJsonAsync<ApiResponse<MonthEndDto>>())!.Data!;
        result.Locked.Should().BeTrue();
        result.CanAdjust.Should().BeTrue();
        var adjustment = new MonthAdjustmentRequest(Guid.NewGuid(), new(2021, 3, 1), "642", "112", 300, "Test");
        (await admin.PostAsJsonAsync(url + "/adjustments", adjustment)).EnsureSuccessStatusCode();
        var after = (await admin.GetFromJsonAsync<ApiResponse<MonthEndDto>>(url))!.Data!;
        after.Adjustments.Should().HaveCount(1);
        after.Pnl.Should().Be(view.Pnl);
    }

    [Fact]
    public async Task DashboardToday_EnforcesPermissions_AndUsesOnlyAuthorizedRows()
    {
        using var admin = await LoginAsync("admin", "Admin@123456");
        using var response = await admin.GetAsync("/api/v1/dashboard/today?scope=company");
        response.EnsureSuccessStatusCode();
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        var result = (await response.Content.ReadFromJsonAsync<ApiResponse<DashboardTodayDto>>())!.Data!;
        result.Scope.Should().Be("company");
        result.Groups.Should().Contain(g => g.Key == "balance");
        result.Groups.Should().Contain(g => g.Key == "bank");
        result.Groups.Should().Contain(g => g.Key == "review");
        foreach (var group in result.Groups)
        {
            group.Count.Should().Be(group.Rows.Count);
            group.Total.Should().Be(group.Rows.Sum(row => row.Amount ?? 0));
        }
        using var forecast = await admin.PostAsJsonAsync("/api/v1/dashboard/forecast", new CashForecastRequest());
        forecast.EnsureSuccessStatusCode();
        forecast.Headers.CacheControl!.NoStore.Should().BeTrue();
        var projection = (await forecast.Content.ReadFromJsonAsync<ApiResponse<CashForecastDto>>())!.Data!;
        projection.Days.Should().HaveCount(30);
        projection.Scope.Should().Be("company");

        var fashion = await admin.GetFromJsonAsync<ApiResponse<DashboardTodayDto>>("/api/v1/dashboard/today?scope=fashion");
        fashion!.Data!.Groups.Should().NotContain(g => g.Key == "balance" || g.Key == "overdue" || g.Key == "lessons");
        using var coordinator = await LoginAsync("coordinator", "Coordinator@123456");
        var restricted = await coordinator.GetFromJsonAsync<ApiResponse<DashboardTodayDto>>("/api/v1/dashboard/today");
        restricted!.Data!.Groups.Should().NotContain(g => g.Key == "balance" || g.Key == "salary" || g.Key == "bank");
        using var anonymous = _factory.CreateClient();
        (await anonymous.GetAsync("/api/v1/dashboard/today")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ImportStudents_ValidatesBeforeWriting_UsesEnrollment_AndSkipsDuplicates()
    {
        using var admin = await LoginAsync("admin", "Admin@123456");
        var code = $"IMP-{Guid.NewGuid():N}"[..12];
        var create = await admin.PostAsJsonAsync("/api/v1/csca/classes", new CreateCscaClassRequest(
            code, "Lớp kiểm thử", "Đợt thử", "T3-T5", 500_000m, DateTime.UtcNow, DateTime.UtcNow.AddMonths(2)));
        create.EnsureSuccessStatusCode();
        var cls = (await create.Content.ReadFromJsonAsync<ApiResponse<CscaClassDto>>())!.Data!;
        var csv = $"""
            ClassCode,StudentName,Email,Phone,PaidAmount,DiscountAmount,Notes
            {cls.Code},Student A,{code}@example.org,0912 345 678,300000,100000,ok
            {cls.Code},Student B,b@example.org,0912345678,300000,100000,duplicate
            {cls.Code},Student C,c@example.org,,400001,100000,overpaid
            {cls.Code},Student D,d@example.org,,0,500001,discount
            """;
        async Task<BulkImportPreviewResultDto> Upload(bool preview)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(csv)), "file", "students.csv");
            using var response = await admin.PostAsync($"/api/v1/bulk-import/csca-students?dryRun={preview}", form);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<ApiResponse<BulkImportPreviewResultDto>>())!.Data!;
        }
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.BypassTenantFilter = true;
        var students = db.CscaClassStudents.AsNoTracking().Where(s => s.ClassId == cls.Id);
        var preview = await Upload(true);
        preview.ErrorRows.Should().Be(2);
        preview.SkippedDuplicateCount.Should().Be(1);
        (await students.CountAsync()).Should().Be(0);
        (await Upload(false)).ImportedCount.Should().Be(1);
        (await Upload(false)).ImportedCount.Should().Be(0);
        var student = await students.SingleAsync();
        student.PaidAmount.Should().Be(300_000m);
        student.PartyId.Should().NotBeNull();
        student.BusinessDocumentId.Should().NotBeNull();
        // Education creates classes in CSCA. The finance workspace follows the selected business unit.
        var educationUnit = await db.CscaClasses.Where(c => c.Id == cls.Id).Select(c => c.BusinessUnitId).SingleAsync();
        admin.DefaultRequestHeaders.Add("X-Business-Unit-ID", educationUnit.ToString());
        using var reviewResponse = await admin.GetAsync("/api/v1/finance/workspace/tuition-review");
        reviewResponse.EnsureSuccessStatusCode();
        var review = (await reviewResponse.Content.ReadFromJsonAsync<ApiResponse<TuitionReviewDto>>())!.Data!;
        var entry = review.Enrollments.Single(e => e.Balance.StudentId == student.Id);
        entry.ProfileId.Should().Be(student.PartyId.GetValueOrDefault());
        entry.ListedFee.Should().Be(500_000m);
        entry.Discount.Should().Be(100_000m);
        entry.Balance.PaidAmount.Should().Be(300_000m);
        entry.Balance.OutstandingAmount.Should().Be(100_000m);
        entry.Entries.Single().Amount.Should().Be(300_000m);
        using var coordinator = await LoginAsync("coordinator", "Coordinator@123456");
        (await coordinator.GetAsync("/api/v1/bulk-import/templates/bank-statement"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Day8_DoubleEntryAccounting_PeriodLockGuard_EInvoice_And_WarehousePoTransferStocktake()
    {
        var admin = await LoginAsync("admin", "Admin@123456");
        var suffix = Guid.NewGuid().ToString("N")[..6];

        // 1. Chart of Accounts (TT133 auto-seeded)
        var coaRes = await admin.GetFromJsonAsync<ApiResponse<IReadOnlyList<ChartOfAccountDto>>>("/api/v1/finance/chart-of-accounts");
        coaRes!.Data!.Should().Contain(a => a.AccountCode == "112");
        coaRes.Data.Should().Contain(a => a.AccountCode == "331");
        coaRes.Data.Should().Contain(a => a.AccountCode == "511");

        // 2. Unbalanced journal MUST be rejected
        var badJournalRes = await admin.PostAsJsonAsync("/api/v1/finance/journals", new CreateJournalEntryRequest(
            EntryDate: new DateTime(2026, 10, 15, 10, 0, 0, DateTimeKind.Utc),
            Description: "Bút toán lệch",
            Lines: [new("112", 1_000_000m, 0m), new("511", 0m, 900_000m)]));
        badJournalRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 3. Balanced journal succeeds & reflects in Trial Balance + P&L
        var goodJournalRes = await admin.PostAsJsonAsync("/api/v1/finance/journals", new CreateJournalEntryRequest(
            EntryDate: new DateTime(2026, 10, 15, 10, 0, 0, DateTimeKind.Utc),
            Description: $"Ghi nhận doanh thu test {suffix}",
            Lines: [new("112", 10_000_000m, 0m), new("511", 0m, 10_000_000m)]));
        goodJournalRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var postedEntry = (await goodJournalRes.Content.ReadFromJsonAsync<ApiResponse<JournalEntryDto>>())!.Data!;
        postedEntry.TotalDebit.Should().Be(postedEntry.TotalCredit);

        var tbRes = await admin.GetFromJsonAsync<ApiResponse<TrialBalanceDto>>("/api/v1/finance/trial-balance");
        tbRes!.Data!.IsBalanced.Should().BeTrue();
        tbRes.Data.GrandTotalDebit.Should().Be(tbRes.Data.GrandTotalCredit);

        var pnlRes = await admin.GetFromJsonAsync<ApiResponse<PnlStatementDto>>("/api/v1/finance/pnl-statement?year=2026&month=10");
        pnlRes!.Data!.Revenue.Should().BeGreaterThanOrEqualTo(10_000_000m);

        // 4. Locked MonthlyClosing prevents posting in that month
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.BypassTenantFilter = true;
            var company = await db.Companies.FirstAsync();
            db.MonthlyClosings.Add(new MonthlyClosing
            {
                CompanyId = company.Id,
                Year = 2025,
                Month = 1,
                IsLocked = true,
                ClosedBy = "admin",
                ClosedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            db.BypassTenantFilter = false;
        }

        var lockedRes = await admin.PostAsJsonAsync("/api/v1/finance/journals", new CreateJournalEntryRequest(
            EntryDate: new DateTime(2025, 1, 15, 10, 0, 0, DateTimeKind.Utc),
            Description: "Bút toán vào kỳ đã khóa",
            Lines: [new("112", 500_000m, 0m), new("511", 0m, 500_000m)]));
        lockedRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await lockedRes.Content.ReadAsStringAsync()).Should().Contain("khóa sổ");

        // 5. E-Invoice Draft -> Issue -> Cancel
        var draftInvRes = await admin.PostAsJsonAsync("/api/v1/finance/e-invoices", new CreateEInvoiceDraftRequest(
            SourceEntityType: "Manual",
            SourceEntityId: null,
            BuyerName: "Công ty TNHH Kiểm Thử MOLY",
            BuyerTaxCode: "0109998888",
            BuyerEmail: "ketoan@test.vn",
            SubTotal: 5_000_000m,
            VatRate: 8m));
        draftInvRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var inv = (await draftInvRes.Content.ReadFromJsonAsync<ApiResponse<EInvoiceDocumentDto>>())!.Data!;
        inv.VatAmount.Should().Be(400_000m);
        inv.TotalAmount.Should().Be(5_400_000m);

        var issuedRes = await admin.PostAsync($"/api/v1/finance/e-invoices/{inv.Id}/issue", null);
        issuedRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var issuedInv = (await issuedRes.Content.ReadFromJsonAsync<ApiResponse<EInvoiceDocumentDto>>())!.Data!;
        issuedInv.Status.Should().Be("Issued");
        issuedInv.LookupCode.Should().NotBeNullOrWhiteSpace();

        // 6. Warehouse Ops: PO -> Approve -> Receive (auto creates SupplierPayable) -> Pay AP -> StockTransfer -> Stocktake
        Guid supplierId, wh1Id, wh2Id, variantId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.BypassTenantFilter = true;
            var company = await db.Companies.FirstAsync();

            var supplier = new Supplier { CompanyId = company.Id, Code = $"NCC-{suffix}", Name = $"Xưởng Vải {suffix}" };
            var wh1 = new Warehouse { CompanyId = company.Id, Code = $"WH1-{suffix}", Name = $"Kho Tổng {suffix}", IsActive = true };
            var wh2 = new Warehouse { CompanyId = company.Id, Code = $"WH2-{suffix}", Name = $"Kho Cửa Hàng {suffix}", IsActive = true };
            var prod = new Product { CompanyId = company.Id, Code = $"PR-{suffix}", Name = $"Áo Test {suffix}" };
            var variant = new ProductVariant { Product = prod, Sku = $"SKU-{suffix}-M", CostPrice = 200_000m, SellingPrice = 450_000m };

            db.Suppliers.Add(supplier);
            db.Warehouses.AddRange(wh1, wh2);
            db.Products.Add(prod);
            db.ProductVariants.Add(variant);
            await db.SaveChangesAsync();

            supplierId = supplier.Id;
            wh1Id = wh1.Id;
            wh2Id = wh2.Id;
            variantId = variant.Id;
            db.BypassTenantFilter = false;
        }

        var poRes = await admin.PostAsJsonAsync("/api/v1/warehouse-ops/purchase-orders", new CreatePurchaseOrderRequest(
            SupplierId: supplierId,
            WarehouseId: wh1Id,
            ExpectedDate: DateTime.UtcNow.AddDays(5),
            Notes: "Nhập lô test",
            Items: [new(variantId, 20, 200_000m)]));
        poRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var po = (await poRes.Content.ReadFromJsonAsync<ApiResponse<PurchaseOrderDto>>())!.Data!;

        var approvePoRes = await admin.PostAsync($"/api/v1/warehouse-ops/purchase-orders/{po.Id}/approve", null);
        approvePoRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var receivePoRes = await admin.PostAsJsonAsync($"/api/v1/warehouse-ops/purchase-orders/{po.Id}/receive", new ReceivePurchaseOrderRequest(
            Items: [new(variantId, 15)],
            Notes: "Nhận đợt 1 (15/20)"));
        receivePoRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var recvResult = (await receivePoRes.Content.ReadFromJsonAsync<ApiResponse<ReceivePurchaseOrderResultDto>>())!.Data!;
        recvResult.PurchaseOrder.Status.Should().Be("PartiallyReceived");
        recvResult.SupplierPayableId.Should().NotBeEmpty();

        // Pay partial AP for the auto-created SupplierPayable
        var payApRes = await admin.PostAsJsonAsync($"/api/v1/finance/supplier-payables/{recvResult.SupplierPayableId}/pay",
            new RecordSupplierPaymentRequest(1_000_000m, $"UNC-{suffix}"));
        payApRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var paidAp = (await payApRes.Content.ReadFromJsonAsync<ApiResponse<SupplierPayableDto>>())!.Data!;
        paidAp.Status.Should().Be("Partial");
        paidAp.RemainingAmount.Should().Be(2_000_000m);

        // Transfer 5 units from WH1 -> WH2
        var trRes = await admin.PostAsJsonAsync("/api/v1/warehouse-ops/stock-transfers", new CreateStockTransferRequest(
            FromWarehouseId: wh1Id,
            ToWarehouseId: wh2Id,
            Notes: "Chuyển sang cửa hàng",
            Items: [new(variantId, 5)]));
        trRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Stocktake WH1 (system has 10 left; counted = 9 -> variance = -1)
        var stRes = await admin.PostAsJsonAsync("/api/v1/warehouse-ops/stocktakes", new CreateStocktakeRequest(
            WarehouseId: wh1Id,
            Notes: "Kiểm kê cuối kỳ",
            ProductVariantIds: [variantId]));
        stRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var st = (await stRes.Content.ReadFromJsonAsync<ApiResponse<StocktakeDto>>())!.Data!;

        var completeStRes = await admin.PostAsJsonAsync($"/api/v1/warehouse-ops/stocktakes/{st.Id}/complete", new CompleteStocktakeRequest(
            Items: [new(variantId, 9, "Hụt 1 chiếc mẫu trưng bày")]));
        completeStRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var doneSt = (await completeStRes.Content.ReadFromJsonAsync<ApiResponse<StocktakeDto>>())!.Data!;
        doneSt.Status.Should().Be("Completed");
        doneSt.TotalVarianceQuantity.Should().Be(-1);
    }

    [Fact]
    public async Task Day9And10_BulkImport500RowsWith5Errors_Idempotency_BankRecon_And_HealthReadiness()
    {
        var admin = await LoginAsync("admin", "Admin@123456");
        var suffix = Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();

        // 1. Download XLSX template
        var tplRes = await admin.GetAsync("/api/v1/bulk-import/templates/employees");
        tplRes.StatusCode.Should().Be(HttpStatusCode.OK);
        (await tplRes.Content.ReadAsByteArrayAsync()).Length.Should().BeGreaterThan(500);

        // 2. Build 500-row CSV with 5 intentionally invalid rows (invalid email / negative salary)
        var sb = new StringBuilder();
        sb.AppendLine("EmployeeCode,FullName,Email,Phone,Position,BaseSalary,BankName,BankAccountNumber,BankAccountHolder");
        for (var i = 1; i <= 495; i++)
        {
            sb.AppendLine($"IMP{suffix}{i:000},Nhân viên Import {i},imp_{suffix.ToLowerInvariant()}_{i}@moly.internal,0901000{i:000},Giảng viên,12000000,MBBank,0901000{i:000},NHAN VIEN {i}");
        }
        for (var j = 1; j <= 5; j++)
        {
            sb.AppendLine($"BAD{suffix}{j},Lỗi dòng {j},invalid-email-no-at,090,NV,-500,MB,123,BAD");
        }
        var csvBytes = Encoding.UTF8.GetBytes(sb.ToString());

        HttpContent BuildUploadContent()
        {
            var form = new MultipartFormDataContent();
            var content = new ByteArrayContent(csvBytes);
            content.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
            form.Add(content, "file", "employees-500.csv");
            return form;
        }

        // 3. Dry-run preview detects exact 495 valid & 5 error rows without writing DB
        var dryRes = await admin.PostAsync("/api/v1/bulk-import/employees?dryRun=true", BuildUploadContent());
        dryRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var dryData = (await dryRes.Content.ReadFromJsonAsync<ApiResponse<BulkImportPreviewResultDto>>())!.Data!;
        dryData.TotalRows.Should().Be(500);
        dryData.ValidRows.Should().Be(495);
        dryData.ErrorRows.Should().Be(5);
        dryData.ImportedCount.Should().Be(0);

        // 4. Actual commit imports 495 rows cleanly
        var commit1Res = await admin.PostAsync("/api/v1/bulk-import/employees?dryRun=false", BuildUploadContent());
        commit1Res.StatusCode.Should().Be(HttpStatusCode.OK);
        var commit1 = (await commit1Res.Content.ReadFromJsonAsync<ApiResponse<BulkImportPreviewResultDto>>())!.Data!;
        commit1.ImportedCount.Should().Be(495);
        commit1.ErrorRows.Should().Be(5);

        // 5. Re-running same file is 100% idempotent (0 duplicates inserted)
        var commit2Res = await admin.PostAsync("/api/v1/bulk-import/employees?dryRun=false", BuildUploadContent());
        commit2Res.StatusCode.Should().Be(HttpStatusCode.OK);
        var commit2 = (await commit2Res.Content.ReadFromJsonAsync<ApiResponse<BulkImportPreviewResultDto>>())!.Data!;
        commit2.ImportedCount.Should().Be(0);
        commit2.SkippedDuplicateCount.Should().Be(495);

        // 6. Bank reconciliation endpoint & Day 10 /health/live + /health/ready + X-Correlation-ID header
        var reconRes = await admin.GetAsync("/api/v1/bank-reconciliation");
        reconRes.StatusCode.Should().Be(HttpStatusCode.OK);
        reconRes.Headers.Contains("X-Correlation-ID").Should().BeTrue();

        var anonClient = _factory.CreateClient();
        var liveRes = await anonClient.GetAsync("/health/live");
        liveRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var readyRes = await anonClient.GetAsync("/health/ready");
        readyRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var readyBody = await readyRes.Content.ReadAsStringAsync();
        readyBody.Should().Contain("IntegrationOutboxLag");
    }
}
