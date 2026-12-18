using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.HrPayroll.DTOs;
using Microsoft.EntityFrameworkCore;

namespace InternalManagement.Infrastructure.Services;

public sealed partial class AttendanceService
{
    public async Task<Result<SyncCscaFaceAttendanceResultDto>> SyncFromCscaFaceAsync(
        DateOnly? fromDate,
        DateOnly? toDate,
        CancellationToken ct)
    {
        var companyId = await GetCompanyIdAsync(ct);
        if (companyId == Guid.Empty)
            return Result<SyncCscaFaceAttendanceResultDto>.Failure("Không xác định được công ty hiện tại.");

        var effectiveFromDate = fromDate ?? DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7).AddDays(-45));
        var effectiveToDate = toDate ?? DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7).AddDays(7));
        if (effectiveToDate < effectiveFromDate)
            return Result<SyncCscaFaceAttendanceResultDto>.Failure("Ngày kết thúc phải lớn hơn hoặc bằng ngày bắt đầu.");

        // Convert Vietnam date bounds (GMT+7) to UTC range
        var fromUtc = DateTime.SpecifyKind(effectiveFromDate.ToDateTime(TimeOnly.MinValue).AddHours(-7), DateTimeKind.Utc);
        var toUtc = DateTime.SpecifyKind(effectiveToDate.AddDays(1).ToDateTime(TimeOnly.MinValue).AddHours(-7), DateTimeKind.Utc);

        var snapshotsSynced = 0;
        var unmappedCount = 0;
        IReadOnlyList<string> unmappedTeachers = [];

        if (_teacherCostSyncService is not null)
        {
            var remoteSync = await _teacherCostSyncService.SyncAsync(
                new SyncCscaTeacherCostsRequest(From: fromUtc, To: toUtc, IncludeProjected: true),
                ct);
            if (remoteSync.Succeeded && remoteSync.Value is { } synced)
            {
                snapshotsSynced = synced.Received;
                unmappedCount = synced.UnmappedTeacherCount;
                unmappedTeachers = synced.UnmappedTeachers ?? [];
            }
        }

        var projection = await CscaFaceAttendanceSyncHelper.ProjectDailyAttendanceAsync(
            _db,
            companyId,
            employeeIds: null,
            fromUtc: fromUtc,
            toUtc: toUtc,
            ct);

        return Result<SyncCscaFaceAttendanceResultDto>.Success(new SyncCscaFaceAttendanceResultDto(
            snapshotsSynced,
            projection.UpsertedDays,
            projection.SkippedManualDays,
            unmappedCount,
            unmappedTeachers,
            DateTime.UtcNow));
    }

    public async Task<Result<AttendanceImportTemplateFile>> ExportAttendanceXlsxAsync(
        DateOnly? fromDate,
        DateOnly? toDate,
        Guid? employeeId,
        Guid? departmentId,
        string? status,
        CancellationToken ct,
        Guid? businessUnitId = null,
        string? businessSegment = null)
    {
        var companyId = await GetCompanyIdAsync(ct);
        var scopedUnitIds = await ResolveBusinessUnitIdsAsync(companyId, businessUnitId, businessSegment, ct);

        var query = _db.AttendanceRecords.AsNoTracking()
            .Where(a => a.CompanyId == companyId)
            .Include(a => a.Employee).ThenInclude(e => e.Department)
            .AsQueryable();

        if (scopedUnitIds != null)
            query = query.Where(a => a.Employee.BusinessUnitId.HasValue && scopedUnitIds.Contains(a.Employee.BusinessUnitId.Value));
        if (fromDate.HasValue) query = query.Where(a => a.Date >= fromDate.Value);
        if (toDate.HasValue) query = query.Where(a => a.Date <= toDate.Value);
        if (employeeId is { } empId && empId != Guid.Empty) query = query.Where(a => a.EmployeeId == empId);
        if (departmentId is { } deptId && deptId != Guid.Empty) query = query.Where(a => a.Employee.DepartmentId == deptId);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(a => a.Status == status);

        var rows = await query
            .OrderBy(a => a.Employee.EmployeeCode)
            .ThenBy(a => a.Date)
            .Take(5000)
            .Select(a => new AttendanceRecordDto(
                a.Id, a.EmployeeId, a.Employee.EmployeeCode, a.Employee.FullName,
                a.Employee.Department != null ? a.Employee.Department.Name : null,
                a.Date, a.CheckInTime, a.CheckOutTime,
                a.WorkHours, a.Status, a.ImportBatchId,
                a.Source, a.LateMinutes, a.EarlyLeaveMinutes, a.ActualDurationMinutes,
                a.FaceConfidenceScore, a.VerificationProvider, a.SessionCount, a.Notes))
            .ToListAsync(ct);

        var companyName = await _db.Companies.AsNoTracking()
            .Where(c => c.Id == companyId)
            .Select(c => c.Name)
            .FirstOrDefaultAsync(ct) ?? "MOLY Group";

        var bytes = BuildAttendanceExportWorkbook(companyName, fromDate, toDate, rows);
        var vnToday = DateTime.UtcNow.AddHours(7).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        return Result<AttendanceImportTemplateFile>.Success(new AttendanceImportTemplateFile(
            bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"bang-cham-cong-chi-tiet-{vnToday}.xlsx"));
    }

    private static byte[] BuildAttendanceExportWorkbook(
        string companyName,
        DateOnly? fromDate,
        DateOnly? toDate,
        IReadOnlyList<AttendanceRecordDto> rows)
    {
        using var stream = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook, true))
        {
            var wbPart = doc.AddWorkbookPart();
            wbPart.Workbook = new Workbook();
            wbPart.AddNewPart<WorkbookStylesPart>().Stylesheet = CreateAttendanceExportStylesheet();

            var wsPart = wbPart.AddNewPart<WorksheetPart>();
            var sheetData = new SheetData();
            var vnNow = DateTime.UtcNow.AddHours(7);
            var rangeLabel = fromDate.HasValue || toDate.HasValue
                ? $"{fromDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "..."} → {toDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "..."}"
                : "Tất cả thời gian";

            sheetData.Append(
                MakeRow(1, MakeText("BẢNG CHẤM CÔNG CHI TIẾT (BAO GỒM FACE ID COURSE)", 1)),
                MakeRow(2, MakeText($"{companyName} · Kỳ: {rangeLabel} · Xuất lúc: {vnNow:dd/MM/yyyy HH:mm} (GMT+7)", 2)));

            string[] headers =
            [
                "STT", "Mã NV", "Họ và tên", "Phòng ban", "Ngày", "Giờ vào (GMT+7)", "Giờ ra (GMT+7)",
                "Giờ công", "Đi muộn (phút)", "Về sớm (phút)", "Số buổi dạy", "Trạng thái",
                "Nguồn chấm công", "Độ khớp FaceID (%)", "Ghi chú chi tiết"
            ];
            sheetData.Append(MakeRow(4, headers.Select(h => MakeText(h, 3)).ToArray()));

            const int firstDataRow = 5;
            for (var i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                var rowIdx = (uint)(firstDataRow + i);
                var sourceLabel = r.Source switch
                {
                    CscaFaceAttendanceSyncHelper.FaceAttendanceSource => "FaceID Course",
                    "Import" => "Import Excel",
                    _ => "Nhập tay"
                };
                var statusLabel = r.Status switch
                {
                    "Present" => "Có mặt",
                    "Late" => "Đi muộn",
                    "Absent" => "Vắng mặt",
                    "Leave" => "Nghỉ phép",
                    _ => r.Status
                };

                sheetData.Append(MakeRow(rowIdx,
                    MakeNumber(i + 1, 6),
                    MakeText(r.EmployeeCode, 4),
                    MakeText(r.EmployeeName, 4),
                    MakeText(r.DepartmentName ?? "—", 4),
                    MakeText(r.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), 6),
                    MakeText(r.CheckInTime?.ToString("HH:mm:ss", CultureInfo.InvariantCulture) ?? "—", 6),
                    MakeText(r.CheckOutTime?.ToString("HH:mm:ss", CultureInfo.InvariantCulture) ?? "—", 6),
                    MakeNumber(r.WorkHours, 5),
                    MakeNumber(r.LateMinutes, 6),
                    MakeNumber(r.EarlyLeaveMinutes, 6),
                    MakeNumber(r.SessionCount, 6),
                    MakeText(statusLabel, 4),
                    MakeText(sourceLabel, 4),
                    r.FaceConfidenceScore.HasValue ? MakeNumber(r.FaceConfidenceScore.Value, 5) : MakeText("—", 6),
                    MakeText(r.Notes ?? string.Empty, 4)));
            }

            var lastDataRow = rows.Count > 0 ? firstDataRow + rows.Count - 1 : firstDataRow;
            var totalRowIdx = (uint)(rows.Count > 0 ? lastDataRow + 1 : firstDataRow);
            var totalHours = rows.Sum(r => r.WorkHours);
            var totalLate = rows.Sum(r => r.LateMinutes);
            var totalEarly = rows.Sum(r => r.EarlyLeaveMinutes);
            var totalSessions = rows.Sum(r => r.SessionCount);

            sheetData.Append(MakeRow(totalRowIdx,
                MakeText("TỔNG", 7),
                MakeText($"{rows.Count} dòng", 7),
                MakeText(string.Empty, 7),
                MakeText(string.Empty, 7),
                MakeText(string.Empty, 7),
                MakeText(string.Empty, 7),
                MakeText(string.Empty, 7),
                rows.Count > 0 ? MakeFormula($"SUM(H{firstDataRow}:H{lastDataRow})", totalHours, 8) : MakeNumber(0, 8),
                rows.Count > 0 ? MakeFormula($"SUM(I{firstDataRow}:I{lastDataRow})", totalLate, 8) : MakeNumber(0, 8),
                rows.Count > 0 ? MakeFormula($"SUM(J{firstDataRow}:J{lastDataRow})", totalEarly, 8) : MakeNumber(0, 8),
                rows.Count > 0 ? MakeFormula($"SUM(K{firstDataRow}:K{lastDataRow})", totalSessions, 8) : MakeNumber(0, 8),
                MakeText(string.Empty, 7),
                MakeText(string.Empty, 7),
                MakeText(string.Empty, 7),
                MakeText(string.Empty, 7)));

            var cols = new Columns(
                new Column { Min = 1, Max = 1, Width = 6, CustomWidth = true },
                new Column { Min = 2, Max = 2, Width = 14, CustomWidth = true },
                new Column { Min = 3, Max = 3, Width = 26, CustomWidth = true },
                new Column { Min = 4, Max = 4, Width = 20, CustomWidth = true },
                new Column { Min = 5, Max = 5, Width = 13, CustomWidth = true },
                new Column { Min = 6, Max = 7, Width = 15, CustomWidth = true },
                new Column { Min = 8, Max = 11, Width = 13, CustomWidth = true },
                new Column { Min = 12, Max = 13, Width = 16, CustomWidth = true },
                new Column { Min = 14, Max = 14, Width = 16, CustomWidth = true },
                new Column { Min = 15, Max = 15, Width = 42, CustomWidth = true });

            var worksheet = new Worksheet(cols, sheetData);
            worksheet.Append(new AutoFilter { Reference = $"A4:O{lastDataRow}" });
            wsPart.Worksheet = worksheet;

            var sheets = wbPart.Workbook.AppendChild(new Sheets());
            sheets.Append(new Sheet { Id = wbPart.GetIdOfPart(wsPart), SheetId = 1U, Name = "Chấm công chi tiết" });
            wbPart.Workbook.CalculationProperties = new CalculationProperties { FullCalculationOnLoad = true, ForceFullCalculation = true };
            wbPart.Workbook.Save();
        }
        return stream.ToArray();
    }

    private static Stylesheet CreateAttendanceExportStylesheet() => new(
        new NumberingFormats(
            new NumberingFormat { NumberFormatId = 164U, FormatCode = "#,##0.00" },
            new NumberingFormat { NumberFormatId = 165U, FormatCode = "#,##0" }),
        new Fonts(
            new Font(new FontName { Val = "Calibri" }, new FontSize { Val = 11 }),
            new Font(new Bold(), new FontName { Val = "Calibri" }, new FontSize { Val = 15 }, new Color { Rgb = "FF1E3A8A" }),
            new Font(new Italic(), new FontName { Val = "Calibri" }, new FontSize { Val = 10 }, new Color { Rgb = "FF475569" }),
            new Font(new Bold(), new FontName { Val = "Calibri" }, new FontSize { Val = 11 }, new Color { Rgb = "FFFFFFFF" }),
            new Font(new Bold(), new FontName { Val = "Calibri" }, new FontSize { Val = 11 }, new Color { Rgb = "FF0F172A" })),
        new Fills(
            new Fill(new PatternFill { PatternType = PatternValues.None }),
            new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
            new Fill(new PatternFill(new ForegroundColor { Rgb = "FF1E293B" }) { PatternType = PatternValues.Solid }),
            new Fill(new PatternFill(new ForegroundColor { Rgb = "FFE2E8F0" }) { PatternType = PatternValues.Solid })),
        new Borders(
            new Border(),
            new Border(
                new LeftBorder(new Color { Rgb = "FFCBD5E1" }) { Style = BorderStyleValues.Thin },
                new RightBorder(new Color { Rgb = "FFCBD5E1" }) { Style = BorderStyleValues.Thin },
                new TopBorder(new Color { Rgb = "FFCBD5E1" }) { Style = BorderStyleValues.Thin },
                new BottomBorder(new Color { Rgb = "FFCBD5E1" }) { Style = BorderStyleValues.Thin })),
        new CellFormats(
            new CellFormat(),
            new CellFormat { FontId = 1, ApplyFont = true }, // 1: Title
            new CellFormat { FontId = 2, ApplyFont = true }, // 2: Subtitle
            new CellFormat { FontId = 3, FillId = 2, BorderId = 1, ApplyFont = true, ApplyFill = true, ApplyBorder = true, Alignment = new Alignment { Horizontal = HorizontalAlignmentValues.Center, Vertical = VerticalAlignmentValues.Center, WrapText = true } }, // 3: Header
            new CellFormat { FontId = 0, BorderId = 1, ApplyBorder = true, Alignment = new Alignment { Vertical = VerticalAlignmentValues.Center } }, // 4: Text
            new CellFormat { FontId = 0, BorderId = 1, NumberFormatId = 164U, ApplyNumberFormat = true, ApplyBorder = true, Alignment = new Alignment { Horizontal = HorizontalAlignmentValues.Right, Vertical = VerticalAlignmentValues.Center } }, // 5: Decimal
            new CellFormat { FontId = 0, BorderId = 1, ApplyBorder = true, Alignment = new Alignment { Horizontal = HorizontalAlignmentValues.Center, Vertical = VerticalAlignmentValues.Center } }, // 6: Center
            new CellFormat { FontId = 4, FillId = 3, BorderId = 1, ApplyFont = true, ApplyFill = true, ApplyBorder = true, Alignment = new Alignment { Vertical = VerticalAlignmentValues.Center } }, // 7: Total text
            new CellFormat { FontId = 4, FillId = 3, BorderId = 1, NumberFormatId = 164U, ApplyFont = true, ApplyFill = true, ApplyBorder = true, ApplyNumberFormat = true, Alignment = new Alignment { Horizontal = HorizontalAlignmentValues.Right, Vertical = VerticalAlignmentValues.Center } })); // 8: Total number

    private static Row MakeRow(uint rowIndex, params Cell[] cells)
    {
        var row = new Row { RowIndex = rowIndex };
        row.Append(cells);
        return row;
    }

    private static Cell MakeText(string value, uint styleIndex) => new()
    {
        DataType = CellValues.InlineString,
        StyleIndex = styleIndex,
        InlineString = new InlineString(new Text(value))
    };

    private static Cell MakeNumber(decimal value, uint styleIndex) => new()
    {
        DataType = CellValues.Number,
        StyleIndex = styleIndex,
        CellValue = new CellValue(value.ToString(CultureInfo.InvariantCulture))
    };

    private static Cell MakeFormula(string formula, decimal cachedValue, uint styleIndex) => new()
    {
        DataType = CellValues.Number,
        StyleIndex = styleIndex,
        CellFormula = new CellFormula(formula),
        CellValue = new CellValue(cachedValue.ToString(CultureInfo.InvariantCulture))
    };
}
