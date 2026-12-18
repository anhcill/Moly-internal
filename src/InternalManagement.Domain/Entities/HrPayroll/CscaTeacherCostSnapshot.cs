using InternalManagement.Domain.Common;

namespace InternalManagement.Domain.Entities.HrPayroll;

/// <summary>
/// Read-only payroll projection imported from CSCA Course. The LMS remains the
/// owner of session duration, hourly rates and settlement adjustments.
/// </summary>
public sealed class CscaTeacherCostSnapshot : BaseEntity, ITenantScoped
{
    public Guid CompanyId { get; set; }
    public Guid? BusinessUnitId { get; set; }
    public Guid? EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public string SourceSystem { get; set; } = "CSCA_COURSE";
    public string SourceKey { get; set; } = string.Empty;
    public string? TeacherSourceId { get; set; }
    public long TeacherLmsId { get; set; }
    public string TeacherName { get; set; } = string.Empty;
    public string? TeacherUsername { get; set; }
    public string? CourseSourceId { get; set; }
    public string? CourseTitle { get; set; }
    public string ClassSourceId { get; set; } = string.Empty;
    public long ClassLmsId { get; set; }
    public string ClassTitle { get; set; } = string.Empty;
    public string TeachingRole { get; set; } = "lead";
    public string SessionSourceId { get; set; } = string.Empty;
    public long SessionLmsId { get; set; }
    public string? SessionTitle { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public string Status { get; set; } = string.Empty;
    public bool IsCompleted { get; set; }
    public decimal DurationHours { get; set; }
    public decimal EffectiveHourlyRate { get; set; }
    public decimal AccruedAmount { get; set; }
    public decimal? ProjectedAmount { get; set; }
    public decimal BonusAmount { get; set; }
    public decimal DeductionAmount { get; set; }
    public string PaymentStatus { get; set; } = "pending";
    public DateTime? PaidAt { get; set; }
    public DateTime? SourceUpdatedAt { get; set; }
    public DateTime SourceCalculatedAt { get; set; }
    public DateTime SyncedAt { get; set; }
    public bool IsCurrent { get; set; } = true;
    // Local settlement writes use this token without changing LMS-owned cost facts.
    public int LocalSettlementVersion { get; set; }

    // Attendance / Face ID verification facts synced from CSCA Course LMS.
    public int? ActualDurationMinutes { get; set; }
    public bool? AttendanceRequired { get; set; }
    public DateTime? CheckInAt { get; set; }
    public string? CheckInStatus { get; set; }
    public int? LateMinutes { get; set; }
    public decimal? CheckInLivenessScore { get; set; }
    public decimal? CheckInFaceSimilarity { get; set; }
    public string? CheckInProvider { get; set; }
    public DateTime? CheckOutAt { get; set; }
    public string? CheckOutStatus { get; set; }
    public int? EarlyLeaveMinutes { get; set; }
    public decimal? CheckOutLivenessScore { get; set; }
    public decimal? CheckOutFaceSimilarity { get; set; }
    public string? CheckOutProvider { get; set; }
    public bool? PayrollEligible { get; set; }
    public string? AdminOverrideStatus { get; set; }
    public string? AdminOverrideNote { get; set; }

    // Per-session & teacher payroll edit fields synced bidirectionally with CSCA Course.
    public bool IsPayable { get; set; } = true;
    public decimal? CustomAmount { get; set; }
    public string? SessionOverrideNote { get; set; }
    public string? SettlementNotes { get; set; }
    public bool? SalaryVisibleToTeacher { get; set; }
}
