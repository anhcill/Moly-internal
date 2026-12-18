using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.EntityFrameworkCore;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.HrPayroll.Services;
using InternalManagement.Domain.Entities.HrPayroll;
using InternalManagement.Domain.Entities.Identity;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Services;

/// <summary>
/// Generates a comprehensive 4-sheet enterprise payroll Excel workbook in-process:
/// 1. Bảng lương (full Gross/BHXH/PIT/Deductions/Net with live Excel formulas + bank transfer columns)
/// 2. Chấm công khuôn mặt (daily HR + CSCA FaceID check-in/check-out records)
/// 3. Chi tiết buổi dạy LMS (every CSCA Course session with FaceID timestamps & payroll eligibility)
/// 4. Điều chỉnh & Đầu việc (all PayrollAdjustments & PayrollWorkEntries for the period)
/// </summary>
public sealed partial class PayrollExcelExportService : IPayrollExportService
{
    private const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const uint TitleStyle = 1;
    private const uint MetadataStyle = 2;
    private const uint SummaryLabelStyle = 3;
    private const uint SummaryCurrencyStyle = 4;
    private const uint HeaderStyle = 5;
    private const uint CurrencyStyle = 6;
    private const uint DecimalStyle = 7;
    private const uint TotalLabelStyle = 8;
    private const uint TotalCurrencyStyle = 9;
    private const uint DateStyle = 10;
    private const uint TextStyle = 11;
    private const uint IntCenterStyle = 12;
    private const uint SignatureTitleStyle = 13;
    private const uint SignatureNoteStyle = 14;

    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public PayrollExcelExportService(IApplicationDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<Result<PayrollExportFile>> ExportPeriodXlsxAsync(Guid payrollPeriodId, CancellationToken ct)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        var period = await _db.PayrollPeriods
            .AsNoTracking()
            .AsSplitQuery()
            .Include(item => item.Payslips)
                .ThenInclude(item => item.Employee)
                    .ThenInclude(item => item.Department)
            .Include(item => item.Adjustments)
                .ThenInclude(item => item.Employee)
            .Include(item => item.WorkEntries)
                .ThenInclude(item => item.Employee)
            .FirstOrDefaultAsync(item => item.Id == payrollPeriodId && item.CompanyId == companyId, ct);

        if (period is null)
            return Result<PayrollExportFile>.Failure("Không tìm thấy kỳ lương cần xuất.");

        if (period.Status is PayrollStatus.Draft or PayrollStatus.Cancelled)
            return Result<PayrollExportFile>.Failure("Chỉ có thể xuất Excel cho kỳ lương đã tính và chưa bị hủy.");

        // Company admins (UsersManage) can export any BU's payroll; unit-scoped users are restricted to their BU.
        if (!_currentUser.HasPermission(Permissions.UsersManage) &&
            _currentUser.BusinessUnitId.HasValue &&
            period.BusinessUnitId != _currentUser.BusinessUnitId.Value)
        {
            return Result<PayrollExportFile>.Failure("Bạn không có quyền xuất kỳ lương của mảng này.");
        }

        var company = await _db.Companies.AsNoTracking()
            .Include(c => c.TenantSetting)
            .FirstOrDefaultAsync(c => c.Id == companyId, ct);
        var companyName = company?.TenantSetting?.BrandName ?? company?.Name ?? "MOLY Group";
        var companyMetaLine = BuildCompanyHeaderMeta(company);

        var businessUnitName = period.BusinessUnitId.HasValue
            ? await _db.BusinessUnits.AsNoTracking()
                .Where(unit => unit.Id == period.BusinessUnitId.Value && unit.CompanyId == companyId)
                .Select(unit => unit.Name)
                .FirstOrDefaultAsync(ct)
            : "Toàn công ty";

        var payslipEmployeeIds = period.Payslips.Select(p => p.EmployeeId).Distinct().ToList();

        // Load daily attendance records (including CSCA FaceID synced records) for employees in this period
        var attendanceRows = payslipEmployeeIds.Count == 0
            ? new List<AttendanceExportRow>()
            : await _db.AttendanceRecords.AsNoTracking()
                .Where(a => a.CompanyId == companyId
                    && payslipEmployeeIds.Contains(a.EmployeeId)
                    && a.Date >= period.StartDate
                    && a.Date <= period.EndDate)
                .Include(a => a.Employee).ThenInclude(e => e.Department)
                .OrderBy(a => a.Employee.EmployeeCode)
                .ThenBy(a => a.Date)
                .Select(a => new AttendanceExportRow(
                    a.Employee.EmployeeCode,
                    a.Employee.FullName,
                    a.Employee.Department != null ? a.Employee.Department.Name : "Chưa phân phòng ban",
                    a.Date,
                    a.CheckInTime,
                    a.CheckOutTime,
                    a.WorkHours,
                    a.LateMinutes,
                    a.EarlyLeaveMinutes,
                    a.SessionCount,
                    a.Status,
                    a.Source,
                    a.FaceConfidenceScore,
                    a.Notes))
                .ToListAsync(ct);

        // Load CSCA Course LMS teaching session snapshots in period (Vietnam GMT+7 bounds converted to UTC)
        var periodStartUtc = DateTime.SpecifyKind(period.StartDate.ToDateTime(TimeOnly.MinValue).AddHours(-7), DateTimeKind.Utc);
        var periodEndUtc = DateTime.SpecifyKind(period.EndDate.AddDays(1).ToDateTime(TimeOnly.MinValue).AddHours(-7), DateTimeKind.Utc);

        var sessionRows = payslipEmployeeIds.Count == 0
            ? new List<LmsSessionExportRow>()
            : await _db.CscaTeacherCostSnapshots.AsNoTracking()
                .Where(s => s.CompanyId == companyId
                    && s.SourceSystem == "CSCA_COURSE"
                    && s.IsCurrent
                    && s.EmployeeId.HasValue
                    && payslipEmployeeIds.Contains(s.EmployeeId.Value)
                    && s.StartTime >= periodStartUtc
                    && s.StartTime < periodEndUtc
                    && s.Status != "cancelled"
                    && s.Status != "canceled")
                .Include(s => s.Employee)
                .OrderBy(s => s.Employee != null ? s.Employee.EmployeeCode : s.TeacherName)
                .ThenBy(s => s.StartTime)
                .Select(s => new LmsSessionExportRow(
                    s.Employee != null ? s.Employee.EmployeeCode : (s.TeacherSourceId ?? $"LMS#{s.TeacherLmsId}"),
                    s.Employee != null ? s.Employee.FullName : s.TeacherName,
                    s.ClassTitle,
                    s.SessionTitle ?? s.SessionSourceId,
                    s.StartTime,
                    s.EndTime,
                    s.CheckInAt,
                    s.CheckOutAt,
                    s.ActualDurationMinutes,
                    s.DurationHours,
                    s.EffectiveHourlyRate,
                    s.AccruedAmount,
                    s.AttendanceRequired,
                    s.CheckInStatus,
                    s.CheckOutStatus,
                    s.LateMinutes ?? 0,
                    s.EarlyLeaveMinutes ?? 0,
                    s.PayrollEligible,
                    s.AdminOverrideStatus,
                    s.AdminOverrideNote,
                    s.CheckInFaceSimilarity,
                    s.CheckOutFaceSimilarity))
                .ToListAsync(ct);

        var sessionCountByEmployee = sessionRows
            .GroupBy(s => s.EmployeeCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(x => x.AccruedAmount > 0m || x.PayrollEligible == true), StringComparer.OrdinalIgnoreCase);

        var payrollRows = period.Payslips
            .OrderBy(item => item.Employee.EmployeeCode)
            .Select(item =>
            {
                var gross = item.TotalIncome != 0m ? item.TotalIncome : item.GrossSalary;
                var totalDeductions = item.TotalDeductions != 0m ? item.TotalDeductions : item.Deductions;
                var knownAddons = item.WorkEarnings + item.Allowances + item.KpiBonus + item.OvertimePay;
                var earnedFromTime = Math.Max(0m, gross - knownAddons);
                var otherDeductions = Math.Max(0m, totalDeductions - item.SocialInsuranceEmployee - item.HealthInsurance - item.PersonalIncomeTax);

                return new PayrollRow(
                    item.Employee.EmployeeCode,
                    item.Employee.FullName,
                    item.Employee.Department?.Name ?? "Chưa phân phòng ban",
                    item.Employee.Position ?? string.Empty,
                    item.EmploymentType == EmploymentType.PART_TIME ? "Bán thời gian" : "Toàn thời gian",
                    item.EmploymentType == EmploymentType.PART_TIME && (item.PartTimeUnitRate ?? 0m) > 0m
                        ? item.PartTimeUnitRate!.Value
                        : item.BaseSalary,
                    item.StandardWorkDays,
                    item.ActualWorkDays,
                    item.ActualWorkHours,
                    sessionCountByEmployee.GetValueOrDefault(item.Employee.EmployeeCode, 0),
                    earnedFromTime,
                    item.WorkEarnings,
                    item.Allowances,
                    item.KpiBonus,
                    item.OvertimePay,
                    gross,
                    item.SocialInsuranceEmployee,
                    item.HealthInsurance,
                    item.PersonalIncomeTax,
                    otherDeductions,
                    totalDeductions,
                    item.NetSalary,
                    item.Employee.BankName ?? string.Empty,
                    item.Employee.BankAccountNumber ?? string.Empty,
                    item.Employee.BankAccountHolder ?? string.Empty,
                    GetStatusLabel(item.Status),
                    item.PublishedAt);
            })
            .ToList();

        var adjustmentRows = period.Adjustments
            .OrderBy(a => a.Employee.EmployeeCode)
            .ThenBy(a => a.Type)
            .Select(a => new AdjustmentExportRow(
                "Điều chỉnh",
                a.Employee.EmployeeCode,
                a.Employee.FullName,
                a.Type,
                a.Reason,
                1m,
                a.Amount,
                a.Amount))
            .Concat(period.WorkEntries
                .Where(w => !w.IsVoided)
                .OrderBy(w => w.Employee.EmployeeCode)
                .ThenBy(w => w.WorkDate)
                .Select(w => new AdjustmentExportRow(
                    "Đầu việc / KPI",
                    w.Employee.EmployeeCode,
                    w.Employee.FullName,
                    w.WorkType,
                    $"{w.Title} ({w.WorkDate:dd/MM/yyyy})",
                    w.Quantity,
                    w.UnitRate,
                    w.Amount)))
            .ToList();

        var workbook = CreateWorkbook(
            period,
            companyName,
            companyMetaLine,
            businessUnitName ?? "Toàn công ty",
            payrollRows,
            attendanceRows,
            sessionRows,
            adjustmentRows);

        var now = DateTime.UtcNow;
        _db.AuditLogs.Add(new AuditLog
        {
            UserId = _currentUser.UserId,
            CompanyId = companyId,
            BusinessUnitId = period.BusinessUnitId,
            Action = "Export",
            EntityName = nameof(PayrollPeriod),
            EntityId = period.Id.ToString(),
            NewValues = $"{{\"Format\":\"xlsx\",\"Sheets\":4,\"RecordCount\":{payrollRows.Count},\"AttendanceRows\":{attendanceRows.Count},\"SessionRows\":{sessionRows.Count},\"ExportedAt\":\"{now:O}\"}}",
            CreatedAt = now
        });
        await _db.SaveChangesAsync(ct);

        return Result<PayrollExportFile>.Success(new PayrollExportFile(
            workbook,
            XlsxContentType,
            $"bang-luong-{SanitizeFileName(period.Name)}-{period.StartDate:yyyyMMdd}-{period.EndDate:yyyyMMdd}.xlsx"));
    }

    private static string BuildCompanyHeaderMeta(Company? company)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(company?.TaxNumber)) parts.Add($"MST: {company.TaxNumber}");
        if (!string.IsNullOrWhiteSpace(company?.Address)) parts.Add(company.Address);
        return string.Join(" · ", parts);
    }

    private async Task<Guid> ResolveCompanyIdAsync(CancellationToken ct)
    {
        if (_currentUser.CompanyId.HasValue && _currentUser.CompanyId.Value != Guid.Empty)
            return _currentUser.CompanyId.Value;

        return await _db.Companies.AsNoTracking()
            .Where(company => company.Code == "MOLI")
            .Select(company => company.Id)
            .FirstOrDefaultAsync(ct);
    }

    private static byte[] CreateWorkbook(
        PayrollPeriod period,
        string companyName,
        string companyMetaLine,
        string businessUnitName,
        IReadOnlyList<PayrollRow> rows,
        IReadOnlyList<AttendanceExportRow> attendanceRows,
        IReadOnlyList<LmsSessionExportRow> sessionRows,
        IReadOnlyList<AdjustmentExportRow> adjustmentRows)
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook, true))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();
            workbookPart.AddNewPart<WorkbookStylesPart>().Stylesheet = CreateStylesheet();

            var sheets = workbookPart.Workbook.AppendChild(new Sheets());

            void AddSheet(uint sheetId, string name, Worksheet ws)
            {
                var part = workbookPart.AddNewPart<WorksheetPart>();
                part.Worksheet = ws;
                sheets.Append(new Sheet
                {
                    Id = workbookPart.GetIdOfPart(part),
                    SheetId = sheetId,
                    Name = name
                });
            }

            AddSheet(1U, "Bảng lương", CreateSummaryPayrollWorksheet(period, companyName, companyMetaLine, businessUnitName, rows));
            AddSheet(2U, "Chấm công khuôn mặt", CreateFaceAttendanceWorksheet(period, companyName, attendanceRows));
            AddSheet(3U, "Chi tiết buổi dạy LMS", CreateLmsSessionsWorksheet(period, companyName, sessionRows));
            AddSheet(4U, "Điều chỉnh & Đầu việc", CreateAdjustmentsWorksheet(period, companyName, adjustmentRows));

            workbookPart.Workbook.CalculationProperties = new CalculationProperties
            {
                CalculationId = 191029U,
                FullCalculationOnLoad = true,
                ForceFullCalculation = true
            };
            workbookPart.Workbook.Save();
        }

        return stream.ToArray();
    }

    private sealed record PayrollRow(
        string EmployeeCode,
        string EmployeeName,
        string DepartmentName,
        string Position,
        string EmploymentType,
        decimal BaseSalaryOrRate,
        decimal StandardWorkDays,
        decimal ActualWorkDays,
        decimal ActualWorkHours,
        int TeachingSessions,
        decimal EarnedBaseSalary,
        decimal WorkEarnings,
        decimal Allowances,
        decimal KpiBonus,
        decimal OvertimePay,
        decimal Gross,
        decimal SocialInsuranceEmployee,
        decimal HealthInsurance,
        decimal PersonalIncomeTax,
        decimal OtherDeductions,
        decimal TotalDeductions,
        decimal Net,
        string BankName,
        string BankAccountNumber,
        string BankAccountHolder,
        string Status,
        DateTime? PublishedAt);

    private sealed record AttendanceExportRow(
        string EmployeeCode,
        string EmployeeName,
        string DepartmentName,
        DateOnly Date,
        TimeOnly? CheckInTime,
        TimeOnly? CheckOutTime,
        decimal WorkHours,
        int LateMinutes,
        int EarlyLeaveMinutes,
        int SessionCount,
        string Status,
        string Source,
        decimal? FaceConfidenceScore,
        string? Notes);

    private sealed record LmsSessionExportRow(
        string EmployeeCode,
        string TeacherName,
        string ClassTitle,
        string SessionTitle,
        DateTime StartTime,
        DateTime EndTime,
        DateTime? CheckInAt,
        DateTime? CheckOutAt,
        int? ActualDurationMinutes,
        decimal DurationHours,
        decimal EffectiveHourlyRate,
        decimal AccruedAmount,
        bool? AttendanceRequired,
        string? CheckInStatus,
        string? CheckOutStatus,
        int LateMinutes,
        int EarlyLeaveMinutes,
        bool? PayrollEligible,
        string? AdminOverrideStatus,
        string? AdminOverrideNote,
        decimal? CheckInFaceSimilarity,
        decimal? CheckOutFaceSimilarity);

    private sealed record AdjustmentExportRow(
        string Category,
        string EmployeeCode,
        string EmployeeName,
        string TypeCode,
        string Description,
        decimal Quantity,
        decimal UnitRate,
        decimal Amount);
}
