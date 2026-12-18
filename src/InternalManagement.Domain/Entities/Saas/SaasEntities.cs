using InternalManagement.Domain.Common;
using InternalManagement.Domain.Entities.Identity;

namespace InternalManagement.Domain.Entities.Saas;

public class SaasPlan : BaseEntity, IAuditableEntity
{
    public string Code { get; set; } = string.Empty; // FREE, STARTER, PRO, ENTERPRISE
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal MonthlyPrice { get; set; }
    public decimal YearlyPrice { get; set; }
    public int MaxUsers { get; set; } = 5;
    public int MaxEmployees { get; set; } = 20;
    public int MaxClasses { get; set; } = 20;
    public int MaxStorageMb { get; set; } = 1024;
    public string IncludedModulesJson { get; set; } = "[]";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }

    public ICollection<TenantSubscription> Subscriptions { get; set; } = new List<TenantSubscription>();
}

public class TenantSubscription : BaseEntity, IAuditableEntity
{
    public Guid CompanyId { get; set; }
    public Company Company { get; set; } = null!;

    public Guid PlanId { get; set; }
    public SaasPlan Plan { get; set; } = null!;

    public string BillingCycle { get; set; } = "Monthly"; // Monthly, Yearly
    public string Status { get; set; } = "Active"; // Trialing, Active, PastDue, Suspended, Cancelled
    public DateTime? TrialEndsAt { get; set; }
    public DateTime CurrentPeriodStart { get; set; } = DateTime.UtcNow;
    public DateTime CurrentPeriodEnd { get; set; } = DateTime.UtcNow.AddMonths(1);
    public bool AutoRenew { get; set; } = true;
    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }

    public ICollection<TenantInvoice> Invoices { get; set; } = new List<TenantInvoice>();
}

public class TenantInvoice : BaseEntity, IAuditableEntity
{
    public Guid CompanyId { get; set; }
    public Company Company { get; set; } = null!;

    public Guid SubscriptionId { get; set; }
    public TenantSubscription Subscription { get; set; } = null!;

    public Guid TargetPlanId { get; set; }
    public SaasPlan TargetPlan { get; set; } = null!;

    public string BillingCycle { get; set; } = "Monthly";
    public string InvoiceNumber { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Status { get; set; } = "Pending"; // Pending, PendingVerification, Paid, Void
    public string PaymentReference { get; set; } = string.Empty; // MOLYSAAS <InvoiceNumber>
    public string PaymentChannel { get; set; } = "SePayVietQR"; // SePayWebhook, ManualBankTransfer, AdminGrant
    public string? CustomerTransferNote { get; set; }
    public DateTime? SubmittedProofAt { get; set; }
    public DateTime? PaidAt { get; set; }
    public long? SePayTransactionId { get; set; }
    public string? SePayReferenceCode { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}
