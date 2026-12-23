using InternalManagement.Domain.Enums;

namespace InternalManagement.Application.Features.Finance.DTOs;

public sealed record PlannedCashMovementDto(Guid Id, DateTime PlannedDate, string Type, decimal Amount, string Title, string? Notes, string Recurrence, string Status, Guid? SettledTransactionId);
public sealed record CreatePlannedCashMovementRequest(DateTime PlannedDate, string TransactionType, decimal Amount, string Title, string? Notes = null, string Recurrence = "None", string? IdempotencyKey = null, Guid? BusinessUnitId = null, int RecurrenceCount = 1);

public sealed record StudentReceivableDto(Guid Id, Guid StudentId, Guid ClassId, string StudentName, string ClassName, decimal PayableAmount, decimal PaidAmount, decimal RefundedAmount, decimal OutstandingAmount, DateTime? DueDate, string Status, string StatusLabel);
public sealed record RecordStudentReceiptRequest(decimal Amount, DateTime? ReceivedAt = null, string? Description = null, string? IdempotencyKey = null);
public sealed record RecordStudentRefundRequest(decimal Amount, DateTime? RefundedAt = null, string? Description = null, string? IdempotencyKey = null);
public sealed record UpdateStudentReceivableRequest(DateTime? DueDate, bool Cancelled = false);

public sealed record TeacherAdvanceDto(Guid Id, decimal Amount, decimal ReturnedAmount, decimal AppliedAmount, decimal RemainingAmount, DateTime IssuedAt, string Description);
public sealed record TeacherPaymentHistoryDto(
    Guid Id,
    decimal Amount,
    decimal AdvanceAppliedAmount,
    DateTime PaidAt,
    string Description)
{
    public string? ReceiptCode { get; init; }
    public string? PeriodLabel { get; init; }
    public string PaymentMethod { get; init; } = "BankTransfer";
    public string? TransferReference { get; init; }
    public decimal RemainingAfterThis { get; init; }
    public string SettlementStatusAfter { get; init; } = "paid";
    public Guid? ProofDocumentId { get; init; }
    public string? ProofUrl { get; init; }
    public string? ProofFileName { get; init; }
    public string LmsSyncStatus { get; init; } = "NotLinked";
    public string? LmsSyncError { get; init; }
    public DateTime? LmsSyncedAt { get; init; }
}

public sealed record TeacherPayoutHistoryDto(
    Guid Id,
    string ReceiptCode,
    Guid EmployeeId,
    string TeacherName,
    string? EmployeeCode,
    string? Email,
    string? Phone,
    string? BankName,
    string? BankAccountNumber,
    string? BankAccountHolder,
    long? TeacherLmsId,
    string PeriodLabel,
    decimal GrossEarnedAmount,
    decimal BonusAmount,
    decimal DeductionAmount,
    decimal NetPayableAmount,
    decimal SettledBeforeThis,
    decimal CashAmount,
    decimal AdvanceAppliedAmount,
    decimal RemainingAfterThis,
    string SettlementStatusAfter,
    string PaymentMethod,
    string? TransferReference,
    DateTime PaidAt,
    string Description,
    Guid? ProofDocumentId,
    string? ProofUrl,
    string? ProofFileName,
    string LmsSyncStatus,
    string? LmsSyncError,
    DateTime? LmsSyncedAt,
    string? CreatedBy);

public sealed record TeacherPaymentProofDto(
    Guid PaymentId,
    Guid DocumentId,
    string FileName,
    string ContentType,
    long FileSizeBytes,
    string ProofUrl,
    string LmsSyncStatus,
    string? LmsSyncError);

public sealed record TeacherCostWorkspaceDto(Guid EmployeeId, string TeacherName, decimal EarnedAmount, decimal ProjectedAmount, decimal SettledAmount, decimal AdvancesIssued, decimal AdvancesReturned, decimal RemainingAdvance, decimal UnpaidEarned, IReadOnlyList<TeacherAdvanceDto>? Advances = null, decimal AdvancesApplied = 0)
{
    public decimal GrossEarnedAmount { get; init; } = EarnedAmount;
    public decimal FutureProjectedAmount { get; init; }
    public decimal BonusAmount { get; init; }
    public decimal DeductionAmount { get; init; }
    public string PaymentStatus { get; init; } = "pending";
    public string? PaymentNotes { get; init; }
    public DateTime? PaidAt { get; init; }
    public string? ProofUrl { get; init; }
    public string? ProofFileName { get; init; }
    public long? TeacherLmsId { get; init; }
    public decimal? HourlyRate { get; init; }
    public bool? SalaryVisibleToTeacher { get; init; }
    public string? SettlementNotes { get; init; }
    public string? EmployeeCode { get; init; }
    public string? TeacherUsername { get; init; }
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? Position { get; init; }
    public string? BankName { get; init; }
    public string? BankAccountNumber { get; init; }
    public string? BankAccountHolder { get; init; }
    public int CompletedSessionCount { get; init; }
    public int TotalSessionCount { get; init; }
    public decimal CompletedHours { get; init; }
    public decimal ProjectedTotalHours { get; init; }
    public int PeriodSessionCount { get; init; }
    public int PeriodCompletedSessionCount { get; init; }
    public decimal PeriodCompletedHours { get; init; }
    public decimal PeriodEarnedAmount { get; init; }
    public decimal PeriodProjectedAmount { get; init; }
    public bool HasManualSessions { get; init; }
    public bool HasLmsSessions { get; init; }
    public Guid? LatestPaymentId { get; init; }
    public IReadOnlyList<TeacherPaymentHistoryDto>? Payments { get; init; }
}
public sealed record FinanceMolyTeacherSessionDto(
    Guid SnapshotId,
    Guid? EmployeeId,
    long TeacherLmsId,
    string TeacherName,
    string? TeacherUsername,
    string? CourseTitle,
    string ClassSourceId,
    long ClassLmsId,
    string ClassTitle,
    string TeachingRole,
    string SessionSourceId,
    long SessionLmsId,
    string? SessionTitle,
    DateTime StartTime,
    DateTime EndTime,
    string Status,
    bool IsCompleted,
    decimal DurationHours,
    decimal EffectiveHourlyRate,
    decimal AccruedAmount,
    decimal? ProjectedAmount,
    decimal BonusAmount,
    decimal DeductionAmount,
    string PaymentStatus,
    DateTime? PaidAt,
    DateTime SyncedAt,
    int? ActualDurationMinutes = null,
    bool? AttendanceRequired = null,
    DateTime? CheckInAt = null,
    string? CheckInStatus = null,
    int? LateMinutes = null,
    DateTime? CheckOutAt = null,
    string? CheckOutStatus = null,
    int? EarlyLeaveMinutes = null,
    bool? PayrollEligible = null,
    string? AdminOverrideStatus = null,
    string? AdminOverrideNote = null,
    bool IsPayable = true,
    decimal? CustomAmount = null,
    string? SessionOverrideNote = null,
    decimal AllocatedAmount = 0);

public sealed record UpdateTeacherClassRateRequest(long ClassLmsId, decimal? HourlyRateOverride);

public sealed record UpdateTeacherSessionSalaryRequest(
    Guid? SnapshotId,
    long SessionLmsId,
    decimal? DurationHours = null,
    decimal? HourlyRateOverride = null,
    decimal? CustomAmount = null,
    bool? IsPayable = null,
    bool? IsCompletedOverride = null,
    string? Note = null,
    bool Reset = false,
    DateTime? StartTimeUtc = null,
    DateTime? EndTimeUtc = null,
    bool Delete = false,
    string? ClassTitle = null,
    string? SessionTitle = null,
    string? TeachingRole = null);

public sealed record AddTeacherManualSessionRequest(
    long ClassLmsId,
    string ClassTitle,
    string? CourseTitle,
    string SessionTitle,
    string TeachingRole,
    DateTime StartTimeUtc,
    DateTime EndTimeUtc,
    decimal DurationHours,
    decimal HourlyRate,
    decimal? CustomAmount = null,
    bool IsPayable = true,
    string? Note = null);

public sealed record CreateTeacherPayrollRequest(
    Guid EmployeeId,
    decimal? TeacherHourlyRate = null,
    bool? SalaryVisibleToTeacher = null,
    decimal BonusAmount = 0m,
    decimal DeductionAmount = 0m,
    string? SettlementNotes = null,
    IReadOnlyList<AddTeacherManualSessionRequest>? InitialSessions = null);

public sealed record DeleteTeacherPayrollResultDto(
    Guid EmployeeId,
    string TeacherName,
    int RemovedManualSessions,
    bool RemovedPayrollSheet,
    string Message);

public sealed record UpdateTeacherPayrollFullRequest(
    decimal? TeacherHourlyRate = null,
    bool? SalaryVisibleToTeacher = null,
    decimal? BonusAmount = null,
    decimal? DeductionAmount = null,
    string? PaymentStatus = null,
    string? SettlementNotes = null,
    IReadOnlyList<UpdateTeacherClassRateRequest>? ClassOverrides = null,
    IReadOnlyList<UpdateTeacherSessionSalaryRequest>? SessionOverrides = null,
    IReadOnlyList<AddTeacherManualSessionRequest>? AddedSessions = null);

public sealed record TeacherPayrollFullEditResultDto(
    TeacherCostWorkspaceDto Teacher,
    bool SyncedToLms,
    string? LmsSyncWarning = null);
public sealed record IssueTeacherAdvanceRequest(Guid EmployeeId, decimal Amount, DateTime? IssuedAt = null, string? Description = null, string? IdempotencyKey = null, Guid? BusinessUnitId = null);
public sealed record ReturnTeacherAdvanceRequest(decimal Amount, DateTime? ReturnedAt = null, string? Description = null, string? IdempotencyKey = null);
public sealed record PayTeacherRequest(
    Guid EmployeeId,
    decimal Amount,
    DateTime? PaidAt = null,
    string? Description = null,
    string? IdempotencyKey = null,
    Guid? BusinessUnitId = null,
    decimal ApplyAdvanceAmount = 0,
    string? PaymentMethod = null,
    string? TransferReference = null,
    string? PeriodLabel = null,
    decimal? BonusAmount = null,
    decimal? DeductionAmount = null,
    IReadOnlyList<long>? TargetClassLmsIds = null);

public sealed record FinanceWorkspaceMonthDto(DateTime Month, string Kind, decimal OpeningCash, decimal TotalInflow, decimal TotalOutflow, decimal StudentCollections, decimal TeacherPayments, decimal PlannedIncome, decimal PlannedExpense, decimal ClosingCash)
{
    public decimal ActualInflow { get; init; }
    public decimal ActualOutflow { get; init; }
    public decimal ForecastInflow { get; init; }
    public decimal ForecastOutflow { get; init; }
}
public sealed record FinanceWorkspaceCashMovementDto(Guid Id, DateTime OccurredAt, string Type, decimal Inflow, decimal Outflow, string Description, string? ReferenceType, Guid? ReferenceId);
public sealed record FinanceWorkspaceReportDto(DateTime From, DateTime To, decimal CurrentCash, decimal StudentDebt, decimal TeacherPayable, decimal ForecastClosingCash, IReadOnlyList<FinanceWorkspaceMonthDto> Months, IReadOnlyList<StudentReceivableDto> Receivables, IReadOnlyList<TeacherCostWorkspaceDto> TeacherCosts, IReadOnlyList<PlannedCashMovementDto> PlannedMovements, IReadOnlyList<FinanceWorkspaceCashMovementDto>? CashMovements = null)
{
    public DateTime AsOf { get; init; }
    public bool CurrentCashIsReconciled { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public IReadOnlyList<FinanceMolyTeacherSessionDto> TeacherSessionDetails { get; init; } = [];
    public IReadOnlyList<FinanceMolyTeacherSessionDto> CancelledTeacherSessions { get; init; } = [];
    public IReadOnlyList<TeacherSettlementLinkDto> TeacherSettlementLinks { get; init; } = [];
    public IReadOnlyList<TeacherPayoutHistoryDto> TeacherPaymentHistories { get; init; } = [];
}
