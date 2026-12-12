using InternalManagement.Domain.Common;

namespace InternalManagement.Domain.Entities.CscaInterview;

/// <summary>
/// Nhật ký các lần quản trị viên duyệt tay cấp / thu hồi VIP trên CSCA-MOLI.STUDIO
/// cho học viên lớp học CSCA trong InternalManagement.
/// </summary>
public class MolyVipGrantLog : BaseEntity, ITenantScoped
{
    public Guid CompanyId { get; set; }
    public Guid? BusinessUnitId { get; set; }

    public string StudentEmail { get; set; } = string.Empty;
    public string StudentName { get; set; } = string.Empty;
    public string GrantedSubjectsJson { get; set; } = "[]";
    public string Tier { get; set; } = "vip";
    public int DurationDays { get; set; }
    public DateTime? FixedExpiresAt { get; set; }
    public string Mode { get; set; } = "GrantedImmediate"; // GrantedImmediate, PendingCreated, Revoked, Failed
    public string? SourceClassCodes { get; set; }
    public string? Reason { get; set; }

    public int? MolyUserId { get; set; }
    public string? MolyPendingGrantIdsJson { get; set; }
    public DateTime? MolyExpiresAt { get; set; }
    public string PerformedBy { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
