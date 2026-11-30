namespace InternalManagement.Application.Features.Integration.Models;

public sealed record LmsTeacherCostQuery(
    DateTime? From = null,
    DateTime? To = null,
    string? CourseSourceId = null,
    string? ClassSourceId = null,
    string? TeacherSourceId = null,
    bool IncludeProjected = true);

public sealed record LmsTeacherCostItem(
    string? TeacherSourceId,
    long TeacherLmsId,
    string TeacherName,
    string? TeacherUsername,
    string? CourseSourceId,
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
    DateTime? SourceUpdatedAt)
{
    public int? ActualDurationMinutes { get; init; }
    public LmsTeacherAttendanceDetail? Attendance { get; init; }
    public decimal? TeacherHourlyRate { get; init; }
    public decimal? ClassHourlyRateOverride { get; init; }
}

public sealed record LmsTeacherAttendanceDetail(
    bool Required,
    DateTime? CheckInAt,
    string? CheckInStatus,
    int? LateMinutes,
    DateTime? CheckOutAt,
    string? CheckOutStatus,
    int? EarlyLeaveMinutes,
    bool PayrollEligible,
    string? AdminOverrideStatus = null,
    string? AdminOverrideNote = null);

public sealed record LmsTeacherCostReport(
    string SourceSystem,
    DateTime CalculatedAt,
    bool IncludeProjected,
    IReadOnlyList<LmsTeacherCostItem> Items);

public sealed record LmsTeacherSettlementPaymentEvent(
    string ExternalPaymentId,
    string Period,
    decimal CashAmount,
    decimal AdvanceAppliedAmount,
    decimal TotalSettledAmount,
    decimal BonusAmount,
    decimal DeductionAmount,
    decimal RemainingAfter,
    string PaymentStatus,
    string? PaymentMethod,
    string? TransferReference,
    string? ReceiptCode,
    string? Notes,
    string? ProofUrl,
    string? ProofFileName,
    DateTime PaidAt);

public sealed record LmsTeacherSettlementUpdate(
    long TeacherLmsId,
    decimal BonusAmount,
    decimal DeductionAmount,
    string PaymentStatus,
    string? Notes = null,
    DateTime? PaidAt = null,
    string Period = "all",
    decimal? PaidAmount = null,
    decimal? AdvanceAppliedAmount = null,
    decimal? RemainingAmount = null,
    string? ProofUrl = null,
    string? ProofFileName = null,
    string? LastPaymentReference = null,
    string? SourceSystem = "internal_management",
    DateTime? SourceUpdatedAt = null,
    LmsTeacherSettlementPaymentEvent? PaymentEvent = null);
