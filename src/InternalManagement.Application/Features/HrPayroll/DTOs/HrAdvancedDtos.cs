namespace InternalManagement.Application.Features.HrPayroll.DTOs;

public sealed record LeaveRequestDto(
    Guid Id,
    Guid EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    string LeaveType,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal TotalDays,
    string Reason,
    string Status,
    Guid? ApprovedByUserId,
    DateTime? ApprovedAt,
    string? RejectionReason,
    DateTime CreatedAt);

public sealed record CreateLeaveRequestDto(
    Guid EmployeeId,
    string LeaveType,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal TotalDays,
    string Reason);

public sealed record SelfCreateLeaveRequestDto(
    string LeaveType,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal TotalDays,
    string Reason);

public sealed record OvertimeRequestDto(
    Guid Id,
    Guid EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    DateOnly WorkDate,
    decimal Hours,
    decimal Multiplier,
    string Reason,
    string Status,
    Guid? ApprovedByUserId,
    DateTime? ApprovedAt,
    string? RejectionReason,
    DateTime CreatedAt);

public sealed record CreateOvertimeRequestDto(
    Guid EmployeeId,
    DateOnly WorkDate,
    decimal Hours,
    decimal Multiplier,
    string Reason);

public sealed record SelfCreateOvertimeRequestDto(
    DateOnly WorkDate,
    decimal Hours,
    decimal Multiplier,
    string Reason);

public sealed record ApprovalDecisionRequest(string? Reason = null);

public sealed record EmployeeContractDto(
    Guid Id,
    Guid EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    string ContractNumber,
    string ContractType,
    DateOnly StartDate,
    DateOnly? EndDate,
    decimal SignedSalary,
    Guid? AttachmentDocumentId,
    string Status,
    bool IsExpiringSoon,
    int? DaysRemaining,
    string? Notes,
    DateTime CreatedAt);

public sealed record CreateEmployeeContractRequest(
    Guid EmployeeId,
    string? ContractNumber,
    string ContractType,
    DateOnly StartDate,
    DateOnly? EndDate,
    decimal SignedSalary,
    Guid? AttachmentDocumentId = null,
    string Status = "Active",
    string? Notes = null);

public sealed record UpdateEmployeeContractRequest(
    string ContractType,
    DateOnly StartDate,
    DateOnly? EndDate,
    decimal SignedSalary,
    Guid? AttachmentDocumentId = null,
    string Status = "Active",
    string? Notes = null);

public sealed record SelfUpdateBankDetailsRequest(
    string? BankName,
    string? BankAccountNumber,
    string? BankAccountHolder);

public sealed record SelfProfileDto(
    Guid EmployeeId,
    string EmployeeCode,
    string FullName,
    string Email,
    string? Phone,
    string? Position,
    string? DepartmentName,
    decimal BaseSalary,
    string? BankName,
    string? BankAccountNumber,
    string? BankAccountHolder,
    bool HasSocialInsurance,
    decimal? InsuranceSalaryBase,
    int DependentsCount);
