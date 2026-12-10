using DocumentFormat.OpenXml.Spreadsheet;

namespace InternalManagement.Desktop.Services;

public static partial class FinanceExcelExporter
{
    public static byte[] BuildTeacherDetailedPayrollWorkbook(
        IReadOnlyList<ApiClient.FinanceTeacherCostItem> teachers,
        IReadOnlyList<ApiClient.FinanceMolyTeacherSessionItem> sessions,
        DateTime? periodStart = null,
        DateTime? periodEnd = null,
        string companyTitle = DefaultCompany)
    {
        ArgumentNullException.ThrowIfNull(teachers);
        ArgumentNullException.ThrowIfNull(sessions);

        var vnNow = DateTime.UtcNow.AddHours(7);
        var period = periodStart.HasValue && periodEnd.HasValue
            ? $"Kỳ đối soát: {ToVnTime(periodStart.Value):dd/MM/yyyy} – {ToVnTime(periodEnd.Value.AddTicks(-1)):dd/MM/yyyy}"
            : "Tất cả thời gian";
        var meta = $"{period} · Nguồn chi tiết: Moly Course LMS · Xuất lúc: {vnNow:dd/MM/yyyy HH:mm} (GMT+7)";

        var sheets = new List<(string Name, Worksheet Sheet)>
        {
            ("Tổng hợp lương GV", BuildTeacherSummaryListSheet(teachers, companyTitle, meta, vnNow)),
            ("Chi tiết buổi dạy (Moly)", BuildMolyTeacherSessionsSheet(sessions, companyTitle, meta, vnNow))
        };

        return CreateWorkbook(sheets);
    }

    private static Worksheet BuildTeacherSummaryListSheet(
        IReadOnlyList<ApiClient.FinanceTeacherCostItem> teachers,
        string companyTitle,
        string meta,
        DateTime vnNow)
    {
        var b = new SheetBuilder([6, 26, 15, 16, 17, 15, 15, 17, 17, 16, 16, 18, 17]);
        b.AddTitleBlock("BẢNG TỔNG HỢP LƯƠNG, TẠM ỨNG & QUYẾT TOÁN GIÁO VIÊN", companyTitle, meta);
        b.SkipRow();

        var firstDataRow = b.AddHeaderRow([
            "STT", "Giáo viên", "Số buổi / giờ", "Lương kỳ xem", "Công buổi đã dạy", "Thưởng", "Khấu trừ",
            "Tổng đã dạy ròng", "Đã trả / Cấn ứng", "Đã ứng", "Ứng còn dư", "Còn chuyển thêm", "Trạng thái"
        ]);
        var rows = teachers.OrderByDescending(x => x.UnpaidEarned).ThenBy(x => x.TeacherName).ToList();
        for (var i = 0; i < rows.Count; i++)
        {
            var t = rows[i];
            b.AddRow([
                NumCell(i + 1, StyleIntCenter),
                TextCell(t.TeacherName, StyleText),
                TextCell(t.SessionsSummaryDisplay, StyleTextCenter),
                NumCell(t.PeriodEarnedAmount, StyleCurrency),
                NumCell(t.GrossEarnedAmount, StyleCurrency),
                NumCell(t.BonusAmount, StyleCurrency),
                NumCell(t.DeductionAmount, StyleCurrency),
                NumCell(t.EarnedAmount, StyleCurrency),
                NumCell(t.SettledAmount, StyleCurrency),
                NumCell(t.AdvancesIssued, StyleCurrency),
                NumCell(t.RemainingAdvance, StyleCurrency),
                NumCell(t.UnpaidEarned, StyleCurrency),
                TextCell(t.DisplayStatusLabel, StyleTextCenter)
            ]);
        }

        b.AddTotalRow(firstDataRow, rows.Count, new Dictionary<int, (decimal Sum, uint Style)>
        {
            [4] = (rows.Sum(x => x.PeriodEarnedAmount), StyleTotalCurrency),
            [5] = (rows.Sum(x => x.GrossEarnedAmount), StyleTotalCurrency),
            [6] = (rows.Sum(x => x.BonusAmount), StyleTotalCurrency),
            [7] = (rows.Sum(x => x.DeductionAmount), StyleTotalCurrency),
            [8] = (rows.Sum(x => x.EarnedAmount), StyleTotalCurrency),
            [9] = (rows.Sum(x => x.SettledAmount), StyleTotalCurrency),
            [10] = (rows.Sum(x => x.AdvancesIssued), StyleTotalCurrency),
            [11] = (rows.Sum(x => x.RemainingAdvance), StyleTotalCurrency),
            [12] = (rows.Sum(x => x.UnpaidEarned), StyleTotalCurrency)
        });

        b.AddSignatureBlock("NGƯỜI LẬP BIỂU", "KẾ TOÁN", "GIÁM ĐỐC DUYỆT", vnNow);
        return b.Build();
    }

    private static Worksheet BuildMolyTeacherSessionsSheet(
        IReadOnlyList<ApiClient.FinanceMolyTeacherSessionItem> sessions,
        string companyTitle,
        string meta,
        DateTime vnNow)
    {
        var b = new SheetBuilder([6, 13, 14, 15, 19, 22, 22, 24, 12, 13, 15, 16, 15, 24]);
        b.AddTitleBlock("BẢNG KÊ CHI TIẾT BUỔI DẠY & CHẤM CÔNG GIÁO VIÊN (NGUỒN MOLY LMS)", companyTitle, meta);
        b.SkipRow();

        var firstDataRow = b.AddHeaderRow([
            "STT", "Ngày dạy", "Giờ kế hoạch", "Chấm vào / ra", "Đối soát chấm công",
            "Giáo viên", "Lớp học", "Tên buổi học", "Vai trò", "Thời lượng (giờ)",
            "Đơn giá / giờ", "Thành tiền", "Trạng thái", "Ghi chú buổi"
        ]);
        var ordered = sessions.OrderByDescending(x => x.StartTime).ThenBy(x => x.TeacherName).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            var s = ordered[i];
            b.AddRow([
                NumCell(i + 1, StyleIntCenter),
                TextCell(s.TeachingDateDisplay, StyleTextCenter),
                TextCell(s.ScheduleTimeDisplay, StyleTextCenter),
                TextCell(s.AttendanceTimeDisplay, StyleTextCenter),
                TextCell(s.AttendanceStatusDisplay, StyleTextCenter),
                TextCell(s.TeacherDisplay, StyleText),
                TextCell(s.ClassTitle, StyleText),
                TextCell(string.IsNullOrWhiteSpace(s.SessionTitle) ? "—" : s.SessionTitle, StyleText),
                TextCell(s.RoleLabel, StyleTextCenter),
                NumCell(s.DurationHours, StyleDecimalCenter),
                NumCell(s.EffectiveHourlyRate, StyleCurrency),
                NumCell(s.EffectiveAmount, StyleCurrency),
                TextCell(s.SessionStatusDisplay, StyleTextCenter),
                TextCell(s.SessionOverrideNote ?? string.Empty, StyleText)
            ]);
        }

        b.AddTotalRow(firstDataRow, ordered.Count, new Dictionary<int, (decimal Sum, uint Style)>
        {
            [10] = (ordered.Sum(x => x.DurationHours), StyleDecimalCenter),
            [12] = (ordered.Sum(x => x.EffectiveAmount), StyleTotalCurrency)
        });

        b.AddSignatureBlock("NGƯỜI LẬP BIỂU", "KẾ TOÁN ĐỐI SOÁT", "GIÁM ĐỐC DUYỆT", vnNow);
        return b.Build();
    }

    public static byte[] BuildTeacherPayoutHistoryWorkbook(
        IReadOnlyList<ApiClient.FinanceTeacherPayoutHistoryItem> histories,
        IReadOnlyList<ApiClient.FinanceTeacherCostItem> teachers,
        IReadOnlyList<ApiClient.FinanceMolyTeacherSessionItem> sessions,
        string companyTitle = DefaultCompany)
    {
        ArgumentNullException.ThrowIfNull(histories);
        ArgumentNullException.ThrowIfNull(teachers);
        ArgumentNullException.ThrowIfNull(sessions);

        var vnNow = DateTime.UtcNow.AddHours(7);
        var meta = $"Sổ lịch sử chi trả lương giáo viên · Tổng {histories.Count} đợt · Xuất lúc: {vnNow:dd/MM/yyyy HH:mm} (GMT+7)";

        var sheets = new List<(string Name, Worksheet Sheet)>
        {
            ("Lịch sử chuyển lương", BuildTeacherPayoutHistorySheet(histories, companyTitle, meta, vnNow)),
            ("Tổng hợp lương GV", BuildTeacherSummaryListSheet(teachers, companyTitle, meta, vnNow)),
            ("Chi tiết buổi dạy (Moly)", BuildMolyTeacherSessionsSheet(sessions, companyTitle, meta, vnNow))
        };

        return CreateWorkbook(sheets);
    }

    private static Worksheet BuildTeacherPayoutHistorySheet(
        IReadOnlyList<ApiClient.FinanceTeacherPayoutHistoryItem> histories,
        string companyTitle,
        string meta,
        DateTime vnNow)
    {
        var b = new SheetBuilder([6, 17, 17, 24, 13, 16, 14, 14, 16, 16, 16, 16, 18, 20, 18, 15, 28, 30]);
        b.AddTitleBlock("SỔ LỊCH SỬ CHUYỂN LƯƠNG & QUYẾT TOÁN GIÁO VIÊN", companyTitle, meta);
        b.SkipRow();

        var firstDataRow = b.AddHeaderRow([
            "STT", "Mã phiếu", "Ngày giờ chi", "Giáo viên", "Kỳ", "Công buổi dạy",
            "Thưởng", "Khấu trừ", "Lương ròng", "Cấn ứng đợt này", "Thực chuyển (TM/CK)",
            "Còn nợ sau đợt", "Trạng thái đợt", "Phương thức / Mã GD", "Ngân hàng / STK",
            "Đồng bộ Course", "Ghi chú / Nội dung CK", "Link ảnh bill (Cloudinary)"
        ]);
        var ordered = histories.OrderByDescending(x => x.PaidAt).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            var h = ordered[i];
            b.AddRow([
                NumCell(i + 1, StyleIntCenter),
                TextCell(h.ReceiptCode, StyleTextCenter),
                TextCell(h.PaidAtDisplay, StyleTextCenter),
                TextCell(h.TeacherName, StyleText),
                TextCell(h.PeriodLabel, StyleTextCenter),
                NumCell(h.GrossEarnedAmount, StyleCurrency),
                NumCell(h.BonusAmount, StyleCurrency),
                NumCell(h.DeductionAmount, StyleCurrency),
                NumCell(h.NetPayableAmount, StyleCurrency),
                NumCell(h.AdvanceAppliedAmount, StyleCurrency),
                NumCell(h.CashAmount, StyleCurrency),
                NumCell(h.RemainingAfterThis, StyleCurrency),
                TextCell(h.StatusLabel, StyleTextCenter),
                TextCell(h.MethodAndRefDisplay, StyleText),
                TextCell(h.BankSummaryDisplay, StyleText),
                TextCell(h.LmsSyncStatusDisplay, StyleTextCenter),
                TextCell(h.Description, StyleText),
                TextCell(h.ProofUrl ?? "", StyleText)
            ]);
        }

        b.AddTotalRow(firstDataRow, ordered.Count, new Dictionary<int, (decimal Sum, uint Style)>
        {
            [10] = (ordered.Sum(x => x.AdvanceAppliedAmount), StyleTotalCurrency),
            [11] = (ordered.Sum(x => x.CashAmount), StyleTotalCurrency),
            [12] = (ordered.Sum(x => x.RemainingAfterThis), StyleTotalCurrency)
        });

        b.AddSignatureBlock("KẾ TOÁN THANH TOÁN", "KẾ TOÁN TRƯỞNG", "GIÁM ĐỐC DUYỆT", vnNow);
        return b.Build();
    }
}
