using System.IO;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;
using InternalManagement.Desktop.Services;

namespace InternalManagement.DesktopTests;

public sealed class FinancePreferencesAndPayslipTests
{
    [Fact]
    public void PreferencesStore_PersistsNormalizedMonthHorizonAndScopeAcrossInstances()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"moly-prefs-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var prefsFile = Path.Combine(tempDir, "finance-workspace-prefs.json");
            var store1 = new FinanceWorkspacePreferencesStore(prefsFile);
            Assert.Null(store1.TryGetSavedFromMonth());

            store1.Save(new DateTime(2026, 10, 18), horizonMonths: 1, detailScope: "SelectedMonth");

            var store2 = new FinanceWorkspacePreferencesStore(prefsFile);
            var loaded = store2.Load();
            Assert.Equal(new DateTime(2026, 10, 1), store2.TryGetSavedFromMonth());
            Assert.Equal(1, loaded.HorizonMonths);
            Assert.Equal("SelectedMonth", loaded.DetailScope);

            store2.SaveDetailScope("All");
            var store3 = new FinanceWorkspacePreferencesStore(prefsFile);
            Assert.Equal("All", store3.Load().DetailScope);
            Assert.Equal(new DateTime(2026, 10, 1), store3.TryGetSavedFromMonth());

            File.WriteAllText(prefsFile, "{ invalid json !!!");
            var corruptedStore = new FinanceWorkspacePreferencesStore(prefsFile);
            Assert.Null(corruptedStore.TryGetSavedFromMonth());
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void BuildTeacherStatementHtml_EnterpriseVoucherIncludesProfileBankClassesSessionsAttendanceAndPayments()
    {
        var employeeId = Guid.NewGuid();
        var advances = new[]
        {
            new ApiClient.FinanceTeacherAdvanceItem(
                Guid.NewGuid(), 2_000_000m, 0m, 1_000_000m, 1_000_000m,
                new DateTime(2026, 10, 5, 2, 0, 0, DateTimeKind.Utc), "Tạm ứng đầu tháng 10")
        };
        var payments = new[]
        {
            new ApiClient.FinanceTeacherPaymentHistoryItem(
                Guid.NewGuid(), 1_400_000m, 1_000_000m,
                new DateTime(2026, 10, 28, 3, 0, 0, DateTimeKind.Utc), "Chuyển lương đợt 1 T10")
        };
        var teacher = new ApiClient.FinanceTeacherCostItem(
            employeeId, "Lê Bá Quang Sang",
            4_400_000m, 800_000m, 2_400_000m, 2_000_000m, 0m, 1_000_000m, 2_000_000m, advances, 1_000_000m)
        {
            GrossEarnedAmount = 4_200_000m,
            BonusAmount = 200_000m,
            DeductionAmount = 0m,
            PaymentStatus = "pending",
            TeacherLmsId = 13,
            EmployeeCode = "GV-013",
            Position = "Giảng viên chính",
            Phone = "0901234567",
            Email = "sang@moly.edu.vn",
            BankName = "Vietcombank",
            BankAccountNumber = "0011223344",
            BankAccountHolder = "LE BA QUANG SANG",
            CompletedSessionCount = 2,
            TotalSessionCount = 3,
            CompletedHours = 4m,
            PeriodEarnedAmount = 4_200_000m,
            PeriodCompletedSessionCount = 2,
            PeriodCompletedHours = 4m,
            Payments = payments
        };

        var sessions = new[]
        {
            new ApiClient.FinanceMolyTeacherSessionItem(
                Guid.NewGuid(), employeeId, 13, "Lê Bá Quang Sang", "sanglb", "CSCA Foundation",
                "cls-1", 101, "CSCA K10", "lead", "ses-1", 1001, "Buổi 1: Số học <script>xss</script>",
                new DateTime(2026, 10, 10, 11, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 10, 10, 13, 0, 0, DateTimeKind.Utc),
                "ended", true, 2m, 1_100_000m, 2_200_000m, 2_200_000m, 200_000m, 0m, "pending", null, DateTime.UtcNow,
                ActualDurationMinutes: 120,
                AttendanceRequired: true,
                CheckInAt: new DateTime(2026, 10, 10, 11, 10, 0, DateTimeKind.Utc),
                CheckInStatus: "late",
                LateMinutes: 10,
                CheckOutAt: new DateTime(2026, 10, 10, 13, 0, 0, DateTimeKind.Utc),
                CheckOutStatus: "completed",
                EarlyLeaveMinutes: 0,
                PayrollEligible: true),
            new ApiClient.FinanceMolyTeacherSessionItem(
                Guid.NewGuid(), employeeId, 13, "Lê Bá Quang Sang", "sanglb", "CSCA Foundation",
                "cls-2", 102, "CSCA K11", "lead", "ses-2", 1002, "Buổi 2: Tổ hợp",
                new DateTime(2026, 10, 15, 11, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 10, 15, 13, 0, 0, DateTimeKind.Utc),
                "ended", true, 2m, 1_000_000m, 2_000_000m, 2_000_000m, 200_000m, 0m, "pending", null, DateTime.UtcNow)
        };

        var periodStart = new DateTime(2026, 9, 30, 17, 0, 0, DateTimeKind.Utc);
        var periodEnd = periodStart.AddMonths(1);

        var html = FinanceReportExporter.BuildTeacherStatementHtml(
            teacher,
            new DateTime(2026, 10, 31, 10, 0, 0, DateTimeKind.Utc),
            sessions,
            periodStart,
            periodEnd);

        Assert.Contains("PHIẾU THANH TOÁN LƯƠNG", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PL-GV/MOLY", html);
        Assert.Contains("GV-013", html);
        Assert.Contains("Vietcombank", html);
        Assert.Contains("0011223344", html);
        Assert.Contains("CSCA K10", html);
        Assert.Contains("CSCA K11", html);
        Assert.Contains("18:10–20:00", html);
        Assert.Contains("Đi trễ 10p", html);
        Assert.Contains("Chuyển lương đợt 1 T10", html);
        Assert.Contains("Hai triệu đồng chẵn", html);
        Assert.DoesNotContain("<script>", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;xss&lt;/script&gt;", html);
    }

    [Fact]
    public void BuildTeacherDetailedPayrollWorkbook_CreatesValidMultiSheetExcel()
    {
        var employeeId = Guid.NewGuid();
        var teacher = new ApiClient.FinanceTeacherCostItem(
            employeeId, "Hoàng Hà Chi",
            7_800_000m, 0m, 4_000_000m, 4_000_000m, 0m, 0m, 3_800_000m)
        {
            GrossEarnedAmount = 7_800_000m,
            PeriodEarnedAmount = 3_900_000m,
            CompletedSessionCount = 2,
            TotalSessionCount = 2,
            CompletedHours = 4m
        };
        var sessions = new[]
        {
            new ApiClient.FinanceMolyTeacherSessionItem(
                Guid.NewGuid(), employeeId, 15, "Hoàng Hà Chi", "chihh", "CSCA Math",
                "cls-9", 201, "CSCA K15", "lead", "ses-9", 2001, "Buổi 1",
                new DateTime(2026, 10, 12, 12, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 10, 12, 14, 0, 0, DateTimeKind.Utc),
                "ended", true, 2m, 1_950_000m, 3_900_000m, 3_900_000m, 0m, 0m, "pending", null, DateTime.UtcNow)
        };

        var bytes = FinanceExcelExporter.BuildTeacherDetailedPayrollWorkbook(
            [teacher],
            sessions,
            new DateTime(2026, 9, 30, 17, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 10, 31, 17, 0, 0, DateTimeKind.Utc));

        Assert.NotEmpty(bytes);
        using var ms = new MemoryStream(bytes);
        using var doc = SpreadsheetDocument.Open(ms, isEditable: false);
        var errors = new OpenXmlValidator().Validate(doc).ToList();
        Assert.Empty(errors);

        var sheetNames = doc.WorkbookPart!.Workbook!.Sheets!.Elements<Sheet>().Select(s => s.Name?.Value ?? string.Empty).ToArray();
        Assert.Equal(["Tổng hợp lương GV", "Chi tiết buổi dạy (Moly)"], sheetNames);

        var cells = doc.WorkbookPart.WorksheetParts.SelectMany(p => p.Worksheet!.Descendants<Cell>()).ToList();
        Assert.Contains(cells, c => c.CellFormula?.Text?.StartsWith("SUM(", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void BuildTeacherPayoutVoucherHtml_AndHistoryWorkbook_IncludeProofAndThreeSheets()
    {
        var employeeId = Guid.NewGuid();
        var payout = new ApiClient.FinanceTeacherPayoutHistoryItem(
            Id: Guid.NewGuid(),
            ReceiptCode: "CL-20261130-AB12CD",
            EmployeeId: employeeId,
            TeacherName: "Lê Bá Quang Sang",
            EmployeeCode: "GV-013",
            Email: "sang@moly.edu.vn",
            Phone: "0901234567",
            BankName: "Vietcombank",
            BankAccountNumber: "0011223344",
            BankAccountHolder: "LE BA QUANG SANG",
            TeacherLmsId: 13,
            PeriodLabel: "T11/2026",
            GrossEarnedAmount: 8_800_000m,
            BonusAmount: 200_000m,
            DeductionAmount: 100_000m,
            NetPayableAmount: 8_900_000m,
            SettledBeforeThis: 0m,
            CashAmount: 5_000_000m,
            AdvanceAppliedAmount: 0m,
            RemainingAfterThis: 3_900_000m,
            SettlementStatusAfter: "partial",
            PaymentMethod: "BankTransfer",
            TransferReference: "FT26334001",
            PaidAt: new DateTime(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc),
            Description: "Chuyển lương đợt 1 tháng 11",
            ProofDocumentId: Guid.NewGuid(),
            ProofUrl: "https://res.cloudinary.com/moly/image/upload/v1/bill-ck.png",
            ProofFileName: "bill-ck.png",
            LmsSyncStatus: "Synced",
            LmsSyncError: null,
            LmsSyncedAt: new DateTime(2026, 11, 30, 9, 1, 0, DateTimeKind.Utc),
            CreatedBy: "admin");

        var html = FinanceReportExporter.BuildTeacherPayoutVoucherHtml(payout, []);
        Assert.Contains("CL-20261130-AB12CD", html);
        Assert.Contains("FT26334001", html);
        Assert.Contains("Năm triệu đồng chẵn", html);
        Assert.Contains("https://res.cloudinary.com/moly/image/upload/v1/bill-ck.png", html);
        Assert.Contains("Trả 1 phần (còn nợ)", html);

        var bytes = FinanceExcelExporter.BuildTeacherPayoutHistoryWorkbook([payout], [], []);
        using var ms = new MemoryStream(bytes);
        using var doc = SpreadsheetDocument.Open(ms, isEditable: false);
        Assert.Empty(new OpenXmlValidator().Validate(doc).ToList());
        var sheetNames = doc.WorkbookPart!.Workbook!.Sheets!.Elements<Sheet>().Select(s => s.Name?.Value ?? string.Empty).ToArray();
        Assert.Equal(["Lịch sử chuyển lương", "Tổng hợp lương GV", "Chi tiết buổi dạy (Moly)"], sheetNames);
    }

    [Fact]
    public void EditableTeacherSessionRow_CalculatesLiveOverridesDeltaAndReset()
    {
        var source = new ApiClient.FinanceMolyTeacherSessionItem(
            Guid.NewGuid(), Guid.NewGuid(), 13, "Lê Bá Quang Sang", "sanglb", "CSCA",
            "cls-1", 101, "CSCA K10", "lead", "ses-1", 1001, "Buổi 1",
            new DateTime(2026, 11, 10, 11, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 11, 10, 13, 0, 0, DateTimeKind.Utc),
            "ended", true, 2m, 250_000m, 500_000m, 500_000m, 0m, 0m, "pending", null, DateTime.UtcNow);

        var row = new InternalManagement.Desktop.Views.EditableTeacherSessionRow(source);
        Assert.Equal(500_000m, row.EffectiveEarnedAmount);
        Assert.False(row.IsDirty);

        row.DurationText = "2.5";
        row.HourlyRateText = "300.000";
        Assert.True(row.IsDirty);
        Assert.Equal(750_000m, row.EffectiveEarnedAmount);

        row.ApplyDeltaAmount(-50_000m, "Đi trễ 15 phút");
        Assert.Equal(700_000m, row.EffectiveEarnedAmount);
        Assert.Equal(700_000m, row.ParsedCustomAmount);
        Assert.Contains("Đi trễ 15 phút", row.Note);

        var payload = row.ToPayload();
        Assert.Equal(1001, payload.SessionLmsId);
        Assert.Equal(700_000m, payload.CustomAmount);
        Assert.True(payload.IsPayable);

        row.CountForPay = false;
        Assert.Equal(0m, row.EffectiveEarnedAmount);

        row.MarkReset(250_000m);
        Assert.True(row.IsResetRequested);
        Assert.Equal(500_000m, row.EffectiveEarnedAmount);
        Assert.True(row.ToPayload().Reset);
    }
}
