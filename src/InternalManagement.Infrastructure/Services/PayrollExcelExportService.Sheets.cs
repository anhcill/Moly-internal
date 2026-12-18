using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Spreadsheet;
using InternalManagement.Domain.Entities.HrPayroll;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Services;

public sealed partial class PayrollExcelExportService
{
    private static Worksheet CreateSummaryPayrollWorksheet(
        PayrollPeriod period,
        string companyName,
        string companyMetaLine,
        string businessUnitName,
        IReadOnlyList<PayrollRow> rows)
    {
        var vnNow = DateTime.UtcNow.AddHours(7);
        var mainSheetView = CreateFrozenView(6D, "A7");
        var columns = new Columns(
            Column(1, 1, 6), Column(2, 2, 13), Column(3, 3, 25), Column(4, 4, 18), Column(5, 5, 16),
            Column(6, 6, 14), Column(7, 7, 16), Column(8, 10, 11), Column(11, 11, 11),
            Column(12, 22, 16), Column(23, 25, 18), Column(26, 26, 14), Column(27, 27, 17));
        var sheetData = new SheetData();

        var subtitle = string.IsNullOrWhiteSpace(companyMetaLine)
            ? $"{companyName} · {businessUnitName}"
            : $"{companyName} · {businessUnitName} · {companyMetaLine}";

        sheetData.Append(
            Row(1, CellText("BẢNG LƯƠNG THANH TOÁN TỔNG HỢP", TitleStyle)),
            Row(2, CellText(subtitle, MetadataStyle)),
            Row(3, CellText($"Kỳ lương: {period.Name} · {period.StartDate:dd/MM/yyyy} – {period.EndDate:dd/MM/yyyy} · Xuất lúc: {vnNow:dd/MM/yyyy HH:mm} (GMT+7)", MetadataStyle)));

        const int firstDataRow = 7;
        var hasRows = rows.Count > 0;
        var lastDataRow = hasRows ? firstDataRow + rows.Count - 1 : firstDataRow;
        var totalGross = rows.Sum(r => r.Gross);
        var totalDed = rows.Sum(r => r.TotalDeductions);
        var totalNet = rows.Sum(r => r.Net);

        sheetData.Append(Row(4,
            CellText("SỐ PHIẾU", SummaryLabelStyle), CellNumber(rows.Count, IntCenterStyle), CellEmpty(),
            CellText("TỔNG GROSS", SummaryLabelStyle), hasRows ? FormulaCurrency($"SUM(Q{firstDataRow}:Q{lastDataRow})", totalGross, SummaryCurrencyStyle) : CellNumber(0, SummaryCurrencyStyle), CellEmpty(),
            CellText("TỔNG KHẤU TRỪ", SummaryLabelStyle), hasRows ? FormulaCurrency($"SUM(V{firstDataRow}:V{lastDataRow})", totalDed, SummaryCurrencyStyle) : CellNumber(0, SummaryCurrencyStyle), CellEmpty(),
            CellText("TỔNG THỰC LĨNH", SummaryLabelStyle), hasRows ? FormulaCurrency($"SUM(W{firstDataRow}:W{lastDataRow})", totalNet, SummaryCurrencyStyle) : CellNumber(0, SummaryCurrencyStyle)));

        string[] headers =
        [
            "STT", "Mã NV", "Họ và tên", "Phòng ban", "Chức vụ", "Loại HĐ",
            "Lương CB / Đơn giá", "Công chuẩn", "Công TT", "Giờ TT", "Buổi dạy",
            "Lương công/giờ", "Buổi dạy & Đầu việc", "Phụ cấp", "Thưởng/KPI", "Tăng ca (OT)",
            "Tổng thu nhập (Gross)", "BHXH NV", "BHYT/YT", "Thuế TNCN", "Khấu trừ khác",
            "Tổng khấu trừ", "Thực lĩnh (Net)", "Ngân hàng", "Số tài khoản", "Chủ tài khoản", "Trạng thái"
        ];
        sheetData.Append(Row(6, headers.Select(h => CellText(h, HeaderStyle)).ToArray()));

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var rowNum = firstDataRow + i;
            sheetData.Append(Row((uint)rowNum,
                CellNumber(i + 1, IntCenterStyle),
                CellText(r.EmployeeCode, TextStyle),
                CellText(r.EmployeeName, TextStyle),
                CellText(r.DepartmentName, TextStyle),
                CellText(r.Position, TextStyle),
                CellText(r.EmploymentType, TextStyle),
                CellNumber(r.BaseSalaryOrRate, CurrencyStyle),
                CellNumber(r.StandardWorkDays, DecimalStyle),
                CellNumber(r.ActualWorkDays, DecimalStyle),
                CellNumber(r.ActualWorkHours, DecimalStyle),
                CellNumber(r.TeachingSessions, IntCenterStyle),
                CellNumber(r.EarnedBaseSalary, CurrencyStyle),
                CellNumber(r.WorkEarnings, CurrencyStyle),
                CellNumber(r.Allowances, CurrencyStyle),
                CellNumber(r.KpiBonus, CurrencyStyle),
                CellNumber(r.OvertimePay, CurrencyStyle),
                FormulaCurrency($"SUM(L{rowNum}:P{rowNum})", r.Gross, CurrencyStyle),
                CellNumber(r.SocialInsuranceEmployee, CurrencyStyle),
                CellNumber(r.HealthInsurance, CurrencyStyle),
                CellNumber(r.PersonalIncomeTax, CurrencyStyle),
                CellNumber(r.OtherDeductions, CurrencyStyle),
                FormulaCurrency($"SUM(R{rowNum}:U{rowNum})", r.TotalDeductions, CurrencyStyle),
                FormulaCurrency($"Q{rowNum}-V{rowNum}", r.Net, CurrencyStyle),
                CellText(r.BankName, TextStyle),
                CellText(r.BankAccountNumber, TextStyle),
                CellText(r.BankAccountHolder, TextStyle),
                CellText(r.Status, TextStyle)));
        }

        var totalRow = hasRows ? lastDataRow + 1 : firstDataRow;
        Cell SumCol(string col, decimal cached) =>
            hasRows ? FormulaCurrency($"SUM({col}{firstDataRow}:{col}{lastDataRow})", cached, TotalCurrencyStyle) : CellNumber(0, TotalCurrencyStyle);

        sheetData.Append(Row((uint)totalRow,
            CellText("TỔNG CỘNG", TotalLabelStyle), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(),
            SumCol("G", rows.Sum(r => r.BaseSalaryOrRate)),
            CellEmpty(),
            hasRows ? FormulaDecimal($"SUM(I{firstDataRow}:I{lastDataRow})", rows.Sum(r => r.ActualWorkDays), DecimalStyle) : CellNumber(0, DecimalStyle),
            hasRows ? FormulaDecimal($"SUM(J{firstDataRow}:J{lastDataRow})", rows.Sum(r => r.ActualWorkHours), DecimalStyle) : CellNumber(0, DecimalStyle),
            hasRows ? FormulaInt($"SUM(K{firstDataRow}:K{lastDataRow})", rows.Sum(r => r.TeachingSessions), IntCenterStyle) : CellNumber(0, IntCenterStyle),
            SumCol("L", rows.Sum(r => r.EarnedBaseSalary)),
            SumCol("M", rows.Sum(r => r.WorkEarnings)),
            SumCol("N", rows.Sum(r => r.Allowances)),
            SumCol("O", rows.Sum(r => r.KpiBonus)),
            SumCol("P", rows.Sum(r => r.OvertimePay)),
            SumCol("Q", totalGross),
            SumCol("R", rows.Sum(r => r.SocialInsuranceEmployee)),
            SumCol("S", rows.Sum(r => r.HealthInsurance)),
            SumCol("T", rows.Sum(r => r.PersonalIncomeTax)),
            SumCol("U", rows.Sum(r => r.OtherDeductions)),
            SumCol("V", totalDed),
            SumCol("W", totalNet),
            CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty()));

        var sigDateRow = (uint)(totalRow + 2);
        var sigTitleRow = sigDateRow + 1;
        var sigNoteRow = sigTitleRow + 1;
        var emptyCells = Enumerable.Range(0, 21).Select(_ => CellEmpty()).ToArray();
        sheetData.Append(
            Row(sigDateRow, emptyCells.Append(CellText($"Ngày {vnNow:dd} tháng {vnNow:MM} năm {vnNow:yyyy}", SignatureNoteStyle)).ToArray()),
            Row(sigTitleRow,
                CellEmpty(), CellEmpty(), CellText("NGƯỜI LẬP BIỂU", SignatureTitleStyle), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(),
                CellText("KẾ TOÁN TRƯỞNG", SignatureTitleStyle), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(),
                CellEmpty(), CellText("GIÁM ĐỐC DUYỆT", SignatureTitleStyle)),
            Row(sigNoteRow,
                CellEmpty(), CellEmpty(), CellText("(Ký, ghi rõ họ tên)", SignatureNoteStyle), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(),
                CellText("(Ký, ghi rõ họ tên)", SignatureNoteStyle), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(),
                CellEmpty(), CellText("(Ký, đóng dấu)", SignatureNoteStyle)));

        var worksheet = new Worksheet(new SheetProperties(new PageSetupProperties { FitToPage = true }), new SheetViews(mainSheetView), columns, sheetData);
        worksheet.Append(new AutoFilter { Reference = $"A6:AA{Math.Max(6, hasRows ? lastDataRow : 6)}" });
        worksheet.Append(new MergeCells(
            new MergeCell { Reference = "A1:AA1" },
            new MergeCell { Reference = "A2:AA2" },
            new MergeCell { Reference = "A3:AA3" },
            new MergeCell { Reference = $"A{totalRow}:F{totalRow}" },
            new MergeCell { Reference = $"V{sigDateRow}:AA{sigDateRow}" },
            new MergeCell { Reference = $"C{sigTitleRow}:F{sigTitleRow}" },
            new MergeCell { Reference = $"K{sigTitleRow}:O{sigTitleRow}" },
            new MergeCell { Reference = $"V{sigTitleRow}:AA{sigTitleRow}" },
            new MergeCell { Reference = $"C{sigNoteRow}:F{sigNoteRow}" },
            new MergeCell { Reference = $"K{sigNoteRow}:O{sigNoteRow}" },
            new MergeCell { Reference = $"V{sigNoteRow}:AA{sigNoteRow}" }));
        worksheet.Append(new PageMargins { Left = 0.25D, Right = 0.25D, Top = 0.4D, Bottom = 0.4D, Header = 0.2D, Footer = 0.2D });
        worksheet.Append(new PageSetup { Orientation = OrientationValues.Landscape, PaperSize = 9U, FitToWidth = 1U, FitToHeight = 0U });
        return worksheet;
    }

    private static Worksheet CreateFaceAttendanceWorksheet(
        PayrollPeriod period,
        string companyName,
        IReadOnlyList<AttendanceExportRow> rows)
    {
        var columns = new Columns(
            Column(1, 1, 6), Column(2, 2, 13), Column(3, 3, 24), Column(4, 4, 18), Column(5, 5, 13),
            Column(6, 7, 14), Column(8, 11, 13), Column(12, 13, 16), Column(14, 14, 15), Column(15, 15, 40));
        var sheetData = new SheetData();
        sheetData.Append(
            Row(1, CellText("BẢNG CHẤM CÔNG CHI TIẾT & FACE ID KHUÔN MẶT", TitleStyle)),
            Row(2, CellText($"{companyName} · Kỳ lương: {period.Name} ({period.StartDate:dd/MM/yyyy} – {period.EndDate:dd/MM/yyyy})", MetadataStyle)));

        string[] headers =
        [
            "STT", "Mã NV", "Họ và tên", "Phòng ban", "Ngày", "Giờ vào (GMT+7)", "Giờ ra (GMT+7)",
            "Giờ công", "Đi muộn (p)", "Về sớm (p)", "Số buổi", "Trạng thái",
            "Nguồn chấm công", "Độ khớp FaceID (%)", "Ghi chú đối soát"
        ];
        sheetData.Append(Row(4, headers.Select(h => CellText(h, HeaderStyle)).ToArray()));

        const int firstRow = 5;
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var sourceVi = r.Source switch
            {
                CscaFaceAttendanceSyncHelper.FaceAttendanceSource => "FaceID Course",
                "Import" => "Import Excel",
                _ => "Nhập tay"
            };
            var statusVi = r.Status switch
            {
                "Present" => "Đúng giờ",
                "Late" => "Đi muộn",
                "Absent" => "Vắng mặt",
                "Leave" => "Nghỉ phép",
                _ => r.Status
            };

            sheetData.Append(Row((uint)(firstRow + i),
                CellNumber(i + 1, IntCenterStyle),
                CellText(r.EmployeeCode, TextStyle),
                CellText(r.EmployeeName, TextStyle),
                CellText(r.DepartmentName, TextStyle),
                CellText(r.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), IntCenterStyle),
                CellText(r.CheckInTime?.ToString("HH:mm:ss", CultureInfo.InvariantCulture) ?? "—", IntCenterStyle),
                CellText(r.CheckOutTime?.ToString("HH:mm:ss", CultureInfo.InvariantCulture) ?? "—", IntCenterStyle),
                CellNumber(r.WorkHours, DecimalStyle),
                CellNumber(r.LateMinutes, IntCenterStyle),
                CellNumber(r.EarlyLeaveMinutes, IntCenterStyle),
                CellNumber(r.SessionCount, IntCenterStyle),
                CellText(statusVi, TextStyle),
                CellText(sourceVi, TextStyle),
                r.FaceConfidenceScore.HasValue ? CellNumber(r.FaceConfidenceScore.Value, DecimalStyle) : CellText("—", IntCenterStyle),
                CellText(r.Notes ?? string.Empty, TextStyle)));
        }

        var hasRows = rows.Count > 0;
        var lastRow = hasRows ? firstRow + rows.Count - 1 : firstRow;
        var totalRow = hasRows ? lastRow + 1 : firstRow;
        sheetData.Append(Row((uint)totalRow,
            CellText("TỔNG CỘNG", TotalLabelStyle), CellText($"{rows.Count} lượt", TotalLabelStyle), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(),
            hasRows ? FormulaDecimal($"SUM(H{firstRow}:H{lastRow})", rows.Sum(r => r.WorkHours), DecimalStyle) : CellNumber(0, DecimalStyle),
            hasRows ? FormulaInt($"SUM(I{firstRow}:I{lastRow})", rows.Sum(r => r.LateMinutes), IntCenterStyle) : CellNumber(0, IntCenterStyle),
            hasRows ? FormulaInt($"SUM(J{firstRow}:J{lastRow})", rows.Sum(r => r.EarlyLeaveMinutes), IntCenterStyle) : CellNumber(0, IntCenterStyle),
            hasRows ? FormulaInt($"SUM(K{firstRow}:K{lastRow})", rows.Sum(r => r.SessionCount), IntCenterStyle) : CellNumber(0, IntCenterStyle),
            CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty()));

        var ws = new Worksheet(new SheetProperties(new PageSetupProperties { FitToPage = true }), new SheetViews(CreateFrozenView(4D, "A5")), columns, sheetData);
        ws.Append(new AutoFilter { Reference = $"A4:O{Math.Max(4, lastRow)}" });
        ws.Append(new MergeCells(new MergeCell { Reference = "A1:O1" }, new MergeCell { Reference = "A2:O2" }));
        ws.Append(new PageSetup { Orientation = OrientationValues.Landscape, PaperSize = 9U, FitToWidth = 1U, FitToHeight = 0U });
        return ws;
    }

    private static Worksheet CreateLmsSessionsWorksheet(
        PayrollPeriod period,
        string companyName,
        IReadOnlyList<LmsSessionExportRow> rows)
    {
        var columns = new Columns(
            Column(1, 1, 6), Column(2, 2, 13), Column(3, 3, 22), Column(4, 4, 24), Column(5, 5, 22),
            Column(6, 6, 13), Column(7, 7, 15), Column(8, 9, 13), Column(10, 11, 12), Column(12, 12, 15),
            Column(13, 14, 16), Column(15, 15, 16), Column(16, 16, 30));
        var sheetData = new SheetData();
        sheetData.Append(
            Row(1, CellText("CHI TIẾT BUỔI DẠY & CHẤM CÔNG FACE ID (CSCA COURSE LMS)", TitleStyle)),
            Row(2, CellText($"{companyName} · Kỳ lương: {period.Name} ({period.StartDate:dd/MM/yyyy} – {period.EndDate:dd/MM/yyyy})", MetadataStyle)));

        string[] headers =
        [
            "STT", "Mã GV", "Giáo viên", "Lớp học", "Buổi học", "Ngày dạy", "Khung giờ lịch",
            "Check-in FaceID", "Check-out FaceID", "Phút thực tế", "Giờ tính lương", "Đơn giá / giờ",
            "Thành tiền", "Trạng thái FaceID", "Đủ ĐK lương", "Ghi chú / Duyệt tay"
        ];
        sheetData.Append(Row(4, headers.Select(h => CellText(h, HeaderStyle)).ToArray()));

        const int firstRow = 5;
        for (var i = 0; i < rows.Count; i++)
        {
            var s = rows[i];
            var startVn = DateTime.SpecifyKind(s.StartTime, DateTimeKind.Utc).AddHours(7);
            var endVn = DateTime.SpecifyKind(s.EndTime, DateTimeKind.Utc).AddHours(7);
            var checkInStr = s.CheckInAt.HasValue ? DateTime.SpecifyKind(s.CheckInAt.Value, DateTimeKind.Utc).AddHours(7).ToString("HH:mm:ss", CultureInfo.InvariantCulture) : "—";
            var checkOutStr = s.CheckOutAt.HasValue ? DateTime.SpecifyKind(s.CheckOutAt.Value, DateTimeKind.Utc).AddHours(7).ToString("HH:mm:ss", CultureInfo.InvariantCulture) : "—";
            var faceStatus = s.AdminOverrideStatus switch
            {
                "approved" => "Admin đã duyệt",
                "rejected" => "Admin từ chối",
                _ when s.CheckInAt.HasValue && s.CheckOutAt.HasValue => s.LateMinutes > 0 || s.EarlyLeaveMinutes > 0
                    ? $"Đã quét (Trễ {s.LateMinutes}p / Sớm {s.EarlyLeaveMinutes}p)"
                    : "Đúng giờ (Vào + Ra)",
                _ when s.CheckInAt.HasValue => "Thiếu Check-out",
                _ when s.AttendanceRequired == true => "Chưa chấm công",
                _ => "Không bắt buộc FaceID"
            };
            var eligibleText = string.Equals(s.AdminOverrideStatus, "rejected", StringComparison.OrdinalIgnoreCase)
                ? "Đã từ chối"
                : string.Equals(s.AdminOverrideStatus, "approved", StringComparison.OrdinalIgnoreCase) || s.PayrollEligible == true || s.AttendanceRequired != true
                    ? "Đủ điều kiện"
                    : "Đang giữ chờ duyệt";

            sheetData.Append(Row((uint)(firstRow + i),
                CellNumber(i + 1, IntCenterStyle),
                CellText(s.EmployeeCode, TextStyle),
                CellText(s.TeacherName, TextStyle),
                CellText(s.ClassTitle, TextStyle),
                CellText(s.SessionTitle, TextStyle),
                CellText(startVn.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), IntCenterStyle),
                CellText($"{startVn:HH:mm}–{endVn:HH:mm}", IntCenterStyle),
                CellText(checkInStr, IntCenterStyle),
                CellText(checkOutStr, IntCenterStyle),
                s.ActualDurationMinutes.HasValue ? CellNumber(s.ActualDurationMinutes.Value, IntCenterStyle) : CellText("—", IntCenterStyle),
                CellNumber(s.DurationHours, DecimalStyle),
                CellNumber(s.EffectiveHourlyRate, CurrencyStyle),
                CellNumber(s.AccruedAmount, CurrencyStyle),
                CellText(faceStatus, TextStyle),
                CellText(eligibleText, TextStyle),
                CellText(s.AdminOverrideNote ?? string.Empty, TextStyle)));
        }

        var hasRows = rows.Count > 0;
        var lastRow = hasRows ? firstRow + rows.Count - 1 : firstRow;
        var totalRow = hasRows ? lastRow + 1 : firstRow;
        sheetData.Append(Row((uint)totalRow,
            CellText("TỔNG CỘNG", TotalLabelStyle), CellText($"{rows.Count} buổi", TotalLabelStyle), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(),
            hasRows ? FormulaInt($"SUM(J{firstRow}:J{lastRow})", rows.Sum(r => r.ActualDurationMinutes ?? 0), IntCenterStyle) : CellNumber(0, IntCenterStyle),
            hasRows ? FormulaDecimal($"SUM(K{firstRow}:K{lastRow})", rows.Sum(r => r.DurationHours), DecimalStyle) : CellNumber(0, DecimalStyle),
            CellEmpty(),
            hasRows ? FormulaCurrency($"SUM(M{firstRow}:M{lastRow})", rows.Sum(r => r.AccruedAmount), TotalCurrencyStyle) : CellNumber(0, TotalCurrencyStyle),
            CellEmpty(), CellEmpty(), CellEmpty()));

        var ws = new Worksheet(new SheetProperties(new PageSetupProperties { FitToPage = true }), new SheetViews(CreateFrozenView(4D, "A5")), columns, sheetData);
        ws.Append(new AutoFilter { Reference = $"A4:P{Math.Max(4, lastRow)}" });
        ws.Append(new MergeCells(new MergeCell { Reference = "A1:P1" }, new MergeCell { Reference = "A2:P2" }));
        ws.Append(new PageSetup { Orientation = OrientationValues.Landscape, PaperSize = 9U, FitToWidth = 1U, FitToHeight = 0U });
        return ws;
    }

    private static Worksheet CreateAdjustmentsWorksheet(
        PayrollPeriod period,
        string companyName,
        IReadOnlyList<AdjustmentExportRow> rows)
    {
        var columns = new Columns(
            Column(1, 1, 6), Column(2, 2, 16), Column(3, 3, 13), Column(4, 4, 24),
            Column(5, 5, 20), Column(6, 6, 38), Column(7, 7, 12), Column(8, 9, 17));
        var sheetData = new SheetData();
        sheetData.Append(
            Row(1, CellText("CHI TIẾT PHỤ CẤP, THƯỞNG, KHẤU TRỪ & ĐẦU VIỆC", TitleStyle)),
            Row(2, CellText($"{companyName} · Kỳ lương: {period.Name} ({period.StartDate:dd/MM/yyyy} – {period.EndDate:dd/MM/yyyy})", MetadataStyle)));

        string[] headers = ["STT", "Nhóm", "Mã NV", "Họ và tên", "Loại khoản", "Nội dung / Lý do", "Số lượng", "Đơn giá", "Thành tiền"];
        sheetData.Append(Row(4, headers.Select(h => CellText(h, HeaderStyle)).ToArray()));

        const int firstRow = 5;
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            sheetData.Append(Row((uint)(firstRow + i),
                CellNumber(i + 1, IntCenterStyle),
                CellText(r.Category, TextStyle),
                CellText(r.EmployeeCode, TextStyle),
                CellText(r.EmployeeName, TextStyle),
                CellText(r.TypeCode, TextStyle),
                CellText(r.Description, TextStyle),
                CellNumber(r.Quantity, DecimalStyle),
                CellNumber(r.UnitRate, CurrencyStyle),
                CellNumber(r.Amount, CurrencyStyle)));
        }

        var hasRows = rows.Count > 0;
        var lastRow = hasRows ? firstRow + rows.Count - 1 : firstRow;
        var totalRow = hasRows ? lastRow + 1 : firstRow;
        sheetData.Append(Row((uint)totalRow,
            CellText("TỔNG CỘNG", TotalLabelStyle), CellText($"{rows.Count} khoản", TotalLabelStyle), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(), CellEmpty(),
            hasRows ? FormulaCurrency($"SUM(I{firstRow}:I{lastRow})", rows.Sum(r => r.Amount), TotalCurrencyStyle) : CellNumber(0, TotalCurrencyStyle)));

        var ws = new Worksheet(new SheetProperties(new PageSetupProperties { FitToPage = true }), new SheetViews(CreateFrozenView(4D, "A5")), columns, sheetData);
        ws.Append(new AutoFilter { Reference = $"A4:I{Math.Max(4, lastRow)}" });
        ws.Append(new MergeCells(new MergeCell { Reference = "A1:I1" }, new MergeCell { Reference = "A2:I2" }));
        ws.Append(new PageSetup { Orientation = OrientationValues.Landscape, PaperSize = 9U, FitToWidth = 1U, FitToHeight = 0U });
        return ws;
    }

    private static SheetView CreateFrozenView(double verticalSplit, string topLeftCell)
    {
        var view = new SheetView
        {
            WorkbookViewId = 0U,
            Pane = new Pane
            {
                VerticalSplit = verticalSplit,
                TopLeftCell = topLeftCell,
                ActivePane = PaneValues.BottomLeft,
                State = PaneStateValues.Frozen
            }
        };
        view.Append(new Selection
        {
            Pane = PaneValues.BottomLeft,
            ActiveCell = topLeftCell,
            SequenceOfReferences = new ListValue<StringValue> { InnerText = topLeftCell }
        });
        return view;
    }

    private static Stylesheet CreateStylesheet()
    {
        var fonts = new Fonts(
            new Font(new FontSize { Val = 11D }, new FontName { Val = "Aptos" }),
            new Font(new Bold(), new FontSize { Val = 15D }, new Color { Rgb = "FFFFFFFF" }, new FontName { Val = "Aptos Display" }),
            new Font(new FontSize { Val = 10D }, new Color { Rgb = "FF475569" }, new FontName { Val = "Aptos" }),
            new Font(new Bold(), new FontSize { Val = 10D }, new Color { Rgb = "FF1E3A8A" }, new FontName { Val = "Aptos" }),
            new Font(new Bold(), new FontSize { Val = 11D }, new Color { Rgb = "FF065F46" }, new FontName { Val = "Aptos" }),
            new Font(new Bold(), new FontSize { Val = 10D }, new Color { Rgb = "FFFFFFFF" }, new FontName { Val = "Aptos" }),
            new Font(new Bold(), new FontSize { Val = 10D }, new Color { Rgb = "FF0F172A" }, new FontName { Val = "Aptos" }));
        var fills = new Fills(
            new Fill(new PatternFill { PatternType = PatternValues.None }),
            new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
            SolidFill("FF1E3A8A"), SolidFill("FFF1F5F9"), SolidFill("FFEFF6FF"), SolidFill("FFECFDF5"), SolidFill("FFDBEAFE"));
        var borders = new Borders(
            new Border(),
            new Border(
                new LeftBorder { Style = BorderStyleValues.Thin, Color = new Color { Rgb = "FFE2E8F0" } },
                new RightBorder { Style = BorderStyleValues.Thin, Color = new Color { Rgb = "FFE2E8F0" } },
                new TopBorder { Style = BorderStyleValues.Thin, Color = new Color { Rgb = "FFE2E8F0" } },
                new BottomBorder { Style = BorderStyleValues.Thin, Color = new Color { Rgb = "FFE2E8F0" } },
                new DiagonalBorder()),
            new Border(
                new LeftBorder { Style = BorderStyleValues.Thin, Color = new Color { Rgb = "FF93C5FD" } },
                new RightBorder { Style = BorderStyleValues.Thin, Color = new Color { Rgb = "FF93C5FD" } },
                new TopBorder { Style = BorderStyleValues.Thin, Color = new Color { Rgb = "FF93C5FD" } },
                new BottomBorder { Style = BorderStyleValues.Medium, Color = new Color { Rgb = "FF1D4ED8" } },
                new DiagonalBorder()));
        var numberFormats = new NumberingFormats(
            new NumberingFormat { NumberFormatId = 164U, FormatCode = "#,##0 \"đ\"" },
            new NumberingFormat { NumberFormatId = 165U, FormatCode = "0.00" },
            new NumberingFormat { NumberFormatId = 166U, FormatCode = "dd/mm/yyyy hh:mm" },
            new NumberingFormat { NumberFormatId = 167U, FormatCode = "#,##0" });
        var cellFormats = new CellFormats(
            CellFormat(0, 0, 0, HorizontalAlignmentValues.Left),
            CellFormat(1, 2, 0, HorizontalAlignmentValues.Center),
            CellFormat(2, 0, 0, HorizontalAlignmentValues.Left),
            CellFormat(3, 3, 1, HorizontalAlignmentValues.Left),
            CellFormat(4, 5, 1, HorizontalAlignmentValues.Right, 164U),
            CellFormat(5, 2, 2, HorizontalAlignmentValues.Center),
            CellFormat(0, 0, 1, HorizontalAlignmentValues.Right, 164U),
            CellFormat(0, 0, 1, HorizontalAlignmentValues.Right, 165U),
            CellFormat(6, 4, 1, HorizontalAlignmentValues.Left),
            CellFormat(4, 6, 1, HorizontalAlignmentValues.Right, 164U),
            CellFormat(0, 0, 1, HorizontalAlignmentValues.Center, 166U),
            CellFormat(0, 0, 1, HorizontalAlignmentValues.Left),
            CellFormat(0, 0, 1, HorizontalAlignmentValues.Center, 167U),
            CellFormat(6, 0, 0, HorizontalAlignmentValues.Center),
            CellFormat(2, 0, 0, HorizontalAlignmentValues.Center));
        return new Stylesheet(numberFormats, fonts, fills, borders, cellFormats);
    }

    private static Fill SolidFill(string rgb) => new(new PatternFill(new ForegroundColor { Rgb = rgb }) { PatternType = PatternValues.Solid });

    private static CellFormat CellFormat(uint fontId, uint fillId, uint borderId, HorizontalAlignmentValues alignment, uint? numberFormatId = null) =>
        new()
        {
            FontId = fontId,
            FillId = fillId,
            BorderId = borderId,
            NumberFormatId = numberFormatId ?? 0U,
            ApplyNumberFormat = numberFormatId.HasValue,
            ApplyAlignment = true,
            Alignment = new Alignment { Horizontal = alignment, Vertical = VerticalAlignmentValues.Center, WrapText = true }
        };

    private static Column Column(uint min, uint max, double width) => new() { Min = min, Max = max, Width = width, CustomWidth = true };

    private static Row Row(uint rowIndex, params Cell[] cells) => new(cells) { RowIndex = rowIndex, CustomHeight = true, Height = rowIndex is 4 or 6 ? 28D : 21D };

    private static Cell CellText(string? value, uint styleIndex) => new()
    {
        StyleIndex = styleIndex,
        DataType = CellValues.InlineString,
        InlineString = new InlineString(new Text(value ?? string.Empty) { Space = SpaceProcessingModeValues.Preserve })
    };

    private static Cell CellNumber(decimal value, uint styleIndex) => new()
    {
        StyleIndex = styleIndex,
        DataType = CellValues.Number,
        CellValue = new CellValue(value.ToString(CultureInfo.InvariantCulture))
    };

    private static Cell FormulaCurrency(string formula, decimal value, uint styleIndex) => new()
    {
        StyleIndex = styleIndex,
        CellFormula = new CellFormula(formula),
        CellValue = new CellValue(value.ToString(CultureInfo.InvariantCulture))
    };

    private static Cell FormulaDecimal(string formula, decimal value, uint styleIndex) => new()
    {
        StyleIndex = styleIndex,
        CellFormula = new CellFormula(formula),
        CellValue = new CellValue(value.ToString(CultureInfo.InvariantCulture))
    };

    private static Cell FormulaInt(string formula, int value, uint styleIndex) => new()
    {
        StyleIndex = styleIndex,
        CellFormula = new CellFormula(formula),
        CellValue = new CellValue(value.ToString(CultureInfo.InvariantCulture))
    };

    private static Cell CellEmpty() => new();

    private static string GetStatusLabel(PayrollStatus status) => status switch
    {
        PayrollStatus.Calculated => "Đã tính",
        PayrollStatus.Reviewing => "Chờ duyệt",
        PayrollStatus.Approved => "Đã duyệt",
        PayrollStatus.Paid => "Đã chi",
        PayrollStatus.Published => "Đã phát hành",
        PayrollStatus.Cancelled => "Đã hủy",
        _ => "Bản nháp"
    };

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var value = new string(name.Select(character => invalid.Contains(character) ? '-' : character).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(value) ? "ky-luong" : value;
    }
}
