using InternalManagement.Domain.Common;
using InternalManagement.Domain.Entities.HrPayroll;
using InternalManagement.Domain.Entities.InternalData;
using InternalManagement.Domain.Entities.MasterData;

namespace InternalManagement.Domain.Entities.Crm;

public static class CrmLeadStages
{
    public const string New = "New";
    public const string Contacted = "Contacted";
    public const string TrialScheduled = "TrialScheduled";
    public const string Quoted = "Quoted";
    public const string Won = "Won";
    public const string Lost = "Lost";

    public static readonly string[] All = [New, Contacted, TrialScheduled, Quoted, Won, Lost];

    public static bool IsValid(string? stage)
        => !string.IsNullOrWhiteSpace(stage) && All.Any(s => string.Equals(s, stage.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string Normalize(string? stage)
    {
        if (string.IsNullOrWhiteSpace(stage)) return New;
        return All.FirstOrDefault(s => string.Equals(s, stage.Trim(), StringComparison.OrdinalIgnoreCase)) ?? New;
    }
}

public static class CrmLeadSources
{
    public const string Facebook = "Facebook";
    public const string TikTok = "TikTok";
    public const string Zalo = "Zalo";
    public const string Website = "Website";
    public const string Referral = "Referral";
    public const string WalkIn = "WalkIn";

    public static readonly string[] All = [Facebook, TikTok, Zalo, Website, Referral, WalkIn];
}

public static class CrmInterestTypes
{
    public const string CscaClass = "CSCA_CLASS";
    public const string MockInterview = "MOCK_INTERVIEW";
    public const string FashionOrder = "FASHION_ORDER";
}

public sealed class CrmLead : BaseEntity, IAuditableEntity, ITenantScoped, ISoftDeletable
{
    public Guid CompanyId { get; set; }
    public Guid? BusinessUnitId { get; set; }
    public BusinessSegment BusinessSegment { get; set; } = BusinessSegment.TECHNOLOGY_EDUCATION;

    public Guid? PartyId { get; set; }
    public Party? Party { get; set; }

    public string LeadCode { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Email { get; set; }

    /// <summary>Facebook, TikTok, Zalo, Website, Referral, WalkIn</summary>
    public string Source { get; set; } = CrmLeadSources.Facebook;

    /// <summary>CSCA_CLASS, MOCK_INTERVIEW, FASHION_ORDER</summary>
    public string InterestType { get; set; } = CrmInterestTypes.CscaClass;

    /// <summary>Optional subject code e.g. TOAN, VAT_LY, HOA_HOC, TIENG_TRUNG_TN, TIENG_TRUNG_XH</summary>
    public string? InterestedSubjectCode { get; set; }

    /// <summary>New, Contacted, TrialScheduled, Quoted, Won, Lost</summary>
    public string Stage { get; set; } = CrmLeadStages.New;

    public Guid? AssignedEmployeeId { get; set; }
    public Employee? AssignedEmployee { get; set; }

    public decimal EstimatedValue { get; set; }
    public DateTime? NextFollowUpAt { get; set; }
    public string? LostReason { get; set; }
    public string? Notes { get; set; }

    public string? ConvertedEntityType { get; set; }
    public Guid? ConvertedEntityId { get; set; }
    public DateTime? ConvertedAt { get; set; }

    public decimal CommissionAmount { get; set; }
    public Guid? CommissionWorkEntryId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public string? DeletedBy { get; set; }

    public ICollection<CrmLeadActivity> Activities { get; set; } = new List<CrmLeadActivity>();
}

public sealed class CrmLeadActivity : BaseEntity
{
    public Guid CompanyId { get; set; }
    public Guid LeadId { get; set; }
    public CrmLead Lead { get; set; } = null!;

    /// <summary>Call, Zalo, Email, Note, StageChanged, Converted</summary>
    public string ActivityType { get; set; } = "Note";
    public string Content { get; set; } = string.Empty;
    public DateTime? NextFollowUpAt { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
