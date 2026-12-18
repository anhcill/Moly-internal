namespace InternalManagement.Application.Features.HrPayroll.DTOs;

public record AttendanceRecordDto(
    Guid Id,
    Guid EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    string? DepartmentName,
    DateOnly Date,
    TimeOnly? CheckInTime,
    TimeOnly? CheckOutTime,
    decimal WorkHours,
    string Status,
    string? ImportBatchId,
    string Source = "Manual",
    int LateMinutes = 0,
    int EarlyLeaveMinutes = 0,
    int? ActualDurationMinutes = null,
    decimal? FaceConfidenceScore = null,
    string? VerificationProvider = null,
    int SessionCount = 0,
    string? Notes = null);

public record SyncCscaFaceAttendanceResultDto(
    int SnapshotsSynced,
    int AttendanceDaysUpserted,
    int AttendanceDaysSkippedManual,
    int UnmappedTeacherCount,
    IReadOnlyList<string> UnmappedTeachers,
    DateTime SyncedAtUtc);

public record CreateAttendanceRecordRequest(
    Guid EmployeeId,
    DateOnly Date,
    TimeOnly? CheckInTime,
    TimeOnly? CheckOutTime,
    decimal WorkHours = 8,
    string Status = "Present");

public record AttendanceSummaryDto(
    int TotalRecords,
    int PresentCount,
    int LateCount,
    int AbsentCount,
    int LeaveCount,
    decimal TotalWorkHours);

public record AttendanceImportRowErrorDto(
    int RowNumber,
    string? EmployeeCode,
    string? DateString,
    string ErrorMessage,
    string RawLine);

public record AttendanceImportResultDto(
    string ImportBatchId,
    int TotalRowsProcessed,
    int SuccessCount,
    int ErrorCount,
    IReadOnlyList<AttendanceImportRowErrorDto> Errors);

public record AttendanceImportTemplateFile(
    byte[] Content,
    string ContentType,
    string FileName);
