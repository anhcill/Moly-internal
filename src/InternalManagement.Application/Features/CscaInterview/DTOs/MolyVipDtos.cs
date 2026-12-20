using InternalManagement.Domain.Enums;

namespace InternalManagement.Application.Features.CscaInterview.DTOs;

public sealed record MolySubjectDto(int Id, string Code, string Name, string? Slug);

public sealed record MolyVipPackageDto(
    int Id,
    string Name,
    string Tier,
    int DurationDays,
    decimal Price,
    IReadOnlyList<string> AllowedSubjects,
    bool RequiresSubjectChoice);

public sealed record MolyVipClassOverviewDto
{
    public Guid ClassId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Batch { get; init; } = string.Empty;
    public string CourseTitle { get; init; } = string.Empty;
    public string ClassType { get; init; } = "LIVE";
    public string Status { get; init; } = "Active";
    public bool IsTrialEffective { get; init; }
    public DateTime? StartDate { get; init; }
    public DateTime? EndDate { get; init; }
    /// <summary>Active | EndingSoon | Ended | NoEndDate</summary>
    public string LifecycleStatus { get; init; } = "Active";
    public int? DaysRemaining { get; init; }
    public string? MolySubjectCode { get; init; }
    public string? SuggestedSubjectCode { get; init; }
    public string SubjectDisplay { get; init; } = "Chưa gán môn";
    public int TotalStudents { get; init; }
    public int StudentsWithEmail { get; init; }
    public int EligiblePendingApprovalCount { get; init; }
    public int CoveredVipCount { get; init; }
}

public sealed record MolyVipCatalogDto
{
    public bool Connected { get; init; }
    public string? ConnectionMessage { get; init; }
    public IReadOnlyList<MolySubjectDto> Subjects { get; init; } = [];
    public IReadOnlyList<MolyVipPackageDto> Packages { get; init; } = [];
    public IReadOnlyList<MolyVipClassOverviewDto> Classes { get; init; } = [];
    public int SyncedSubjectsCount { get; init; }
}

public sealed record MolyVipStudentEnrollmentDto
{
    public Guid ClassId { get; init; }
    public Guid StudentRecordId { get; init; }
    public string ClassCode { get; init; } = string.Empty;
    public string ClassName { get; init; } = string.Empty;
    public string Batch { get; init; } = string.Empty;
    public string ClassType { get; init; } = "LIVE";
    public string ClassStatus { get; init; } = "Active";
    public bool IsTrialEffective { get; init; }
    public DateTime? EndDate { get; init; }
    public string LifecycleStatus { get; init; } = "Active";
    public int? DaysRemaining { get; init; }
    public string? MolySubjectCode { get; init; }
    public string? SuggestedSubjectCode { get; init; }
    public PaymentStatus PaymentStatus { get; init; }
    public decimal PaidAmount { get; init; }
    public decimal PayableAmount { get; init; }
}

public sealed record MolyVipLiveStudentDto
{
    public string Email { get; init; } = string.Empty;
    public string StudentName { get; init; } = string.Empty;
    public string? PhoneNumber { get; init; }
    public string? StudentCode { get; init; }
    public IReadOnlyList<MolyVipStudentEnrollmentDto> Enrollments { get; init; } = [];
    public IReadOnlyList<string> RequiredSubjects { get; init; } = [];
    public IReadOnlyList<string> MolyCurrentSubjects { get; init; } = [];
    public IReadOnlyList<string> MolyPendingSubjects { get; init; } = [];
    public IReadOnlyList<string> MissingSubjects { get; init; } = [];
    public bool MolyExists { get; init; }
    public int? MolyUserId { get; init; }
    public bool MolyIsActiveVip { get; init; }
    public bool MolyIsExpiredVip { get; init; }
    public string MolyTier { get; init; } = "basic";
    public DateTime? MolyExpiresAt { get; init; }
    public int PendingGrantCount { get; init; }
    /// <summary>NeedsGrant | MissingSubjects | NeedsPending | PendingCreated | Covered | Expired | UnmappedSubject</summary>
    public string SyncStatus { get; init; } = "NeedsGrant";
    public string SyncStatusLabel { get; init; } = string.Empty;
    public bool HasUnmappedClass { get; init; }
    public bool HasEndedClassOnly { get; init; }
    public bool HasEndingSoonClass { get; init; }
    public DateTime? SuggestedEndDate { get; init; }
}

public sealed record MolyVipWorkspaceSummaryDto
{
    public int TotalStudents { get; init; }
    public int NeedsApprovalCount { get; init; }
    public int MissingSubjectsCount { get; init; }
    public int NeedsPendingAccountCount { get; init; }
    public int PendingWaitingCount { get; init; }
    public int CoveredCount { get; init; }
    public int UnmappedClassCount { get; init; }
    public int EndingSoonClassCount { get; init; }
    public int EndedClassCount { get; init; }
    public int StudentsMissingEmailCount { get; init; }
}

public sealed record MolyVipLiveStudentsQuery(
    string? Search = null,
    string? Batch = null,
    Guid? ClassId = null,
    string? SubjectCode = null,
    string? SyncStatus = null,
    string ClassTypeFilter = "LIVE",          // LIVE | RECORDING | ALL
    string PaymentFilter = "PaidOrPartial",   // PaidOrPartial | PaidOnly | All
    string ClassLifecycleFilter = "ALL",      // ALL | Active | EndingSoon | Ended
    bool IncludeTrial = false,
    bool IncludeEndedClasses = true);

public sealed record MolyVipLiveStudentsResponseDto
{
    public bool Connected { get; init; }
    public string? ConnectionMessage { get; init; }
    public MolyVipWorkspaceSummaryDto Summary { get; init; } = new();
    public IReadOnlyList<MolySubjectDto> Subjects { get; init; } = [];
    public IReadOnlyList<MolyVipPackageDto> Packages { get; init; } = [];
    public IReadOnlyList<MolyVipClassOverviewDto> Classes { get; init; } = [];
    public IReadOnlyList<MolyVipLiveStudentDto> Students { get; init; } = [];
}

public sealed record UpdateClassMolySubjectRequest(string? MolySubjectCode);

public sealed record AutoMapSubjectsResultDto(int UpdatedCount, int UnresolvedCount, IReadOnlyList<string> UpdatedClasses, IReadOnlyList<string> UnresolvedClasses);

public sealed record GrantMolyVipTargetRequest(
    string Email,
    string? StudentName = null,
    IReadOnlyList<string>? OverrideSubjects = null,
    string? SourceClassCodes = null,
    DateTime? FixedExpiresAt = null);

public sealed record GrantMolyVipRequest
{
    /// <summary>Duyệt theo danh sách học viên chọn tay.</summary>
    public IReadOnlyList<GrantMolyVipTargetRequest> Targets { get; init; } = [];
    /// <summary>Hoặc duyệt cả 1 lớp học (backend sẽ lọc đúng các học viên đủ điều kiện trong lớp).</summary>
    public Guid? ApproveClassId { get; init; }
    /// <summary>MissingOnly | AllEnrolledSubjects | CustomOverride</summary>
    public string SubjectMode { get; init; } = "MissingOnly";
    public string Tier { get; init; } = "vip";
    public int DurationDays { get; init; } = 90;
    public bool UseClassEndDate { get; init; } = false;
    public DateTime? FixedExpiresAt { get; init; }
    public bool AllowPending { get; init; } = true;
    public bool SendEmail { get; init; } = true;
    public string? Reason { get; init; }
    /// <summary>Bộ lọc học phí khi duyệt theo lớp: PaidOrPartial | PaidOnly | All | CancelledOrRefunded.</summary>
    public string PaymentFilter { get; init; } = "PaidOrPartial";
    /// <summary>Phạm vi loại lớp áp dụng khi duyệt chọn học viên: LIVE | RECORDING | ALL.</summary>
    public string ClassTypeFilter { get; init; } = "LIVE";
    public bool IncludeTrial { get; init; } = false;
    public bool IncludeEndedClasses { get; init; } = true;
}

public sealed record GrantMolyVipItemResultDto(
    string Email,
    string StudentName,
    bool Success,
    string Status,
    string Message,
    IReadOnlyList<string> GrantedSubjects,
    DateTime? VipExpiresAt,
    bool EmailSent = false,
    string? EmailWarning = null,
    bool Idempotent = false);

public sealed record GrantMolyVipResponseDto(
    int Total,
    int GrantedCount,
    int PendingCount,
    int SkippedCount,
    int FailedCount,
    IReadOnlyList<GrantMolyVipItemResultDto> Results,
    int EmailSentCount = 0,
    int EmailFailedCount = 0);

public sealed record RevokeMolyVipRequest(
    string Email,
    bool CancelPending = true,
    string? Reason = null,
    bool RevokeAllSources = false);

public sealed record RevokeMolyVipResponseDto(bool Success, string Message, int? RevokedUserId, int CancelledPendingCount);

public sealed record MolyVipGrantLogDto
{
    public Guid Id { get; init; }
    public string StudentEmail { get; init; } = string.Empty;
    public string StudentName { get; init; } = string.Empty;
    public IReadOnlyList<string> GrantedSubjects { get; init; } = [];
    public string Tier { get; init; } = "vip";
    public int DurationDays { get; init; }
    public string Mode { get; init; } = string.Empty;
    public string? SourceClassCodes { get; init; }
    public string? Reason { get; init; }
    public DateTime? MolyExpiresAt { get; init; }
    public string PerformedBy { get; init; } = string.Empty;
    public string? ErrorMessage { get; init; }
    public DateTime CreatedAt { get; init; }
}
