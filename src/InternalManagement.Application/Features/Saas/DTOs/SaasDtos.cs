namespace InternalManagement.Application.Features.Saas.DTOs;

public enum QuotaResource
{
    Users,
    Employees,
    Classes,
    StorageMb
}

public sealed record QuotaCheckResult(
    bool Allowed,
    string? ErrorMessage,
    int CurrentUsage,
    int Limit);

public sealed record SaasPlanDto(
    Guid Id,
    string Code,
    string Name,
    string? Description,
    decimal MonthlyPrice,
    decimal YearlyPrice,
    int MaxUsers,
    int MaxEmployees,
    int MaxClasses,
    int MaxStorageMb,
    IReadOnlyList<string> IncludedModules,
    bool IsCurrent);

public sealed record TenantUsageDto(
    int UsersUsed,
    int UsersLimit,
    int EmployeesUsed,
    int EmployeesLimit,
    int ClassesUsed,
    int ClassesLimit,
    int StorageUsedMb,
    int StorageLimitMb);

public sealed record TenantSubscriptionDto(
    Guid Id,
    Guid PlanId,
    string PlanCode,
    string PlanName,
    string BillingCycle,
    string Status,
    DateTime? TrialEndsAt,
    DateTime CurrentPeriodStart,
    DateTime CurrentPeriodEnd,
    bool AutoRenew,
    bool IsReadOnlyMode,
    int DaysRemaining,
    string? Notes);

public sealed record SePayBillingConfigDto(
    string SePayTier,
    bool WebhookConfigured,
    string BankCode,
    string AccountNumber,
    string AccountName,
    string ModeDescription,
    string UpgradeHint);

public sealed record TenantInvoiceDto(
    Guid Id,
    string InvoiceNumber,
    string TargetPlanCode,
    string TargetPlanName,
    string BillingCycle,
    decimal Amount,
    string Status,
    string PaymentReference,
    string PaymentChannel,
    string? CustomerTransferNote,
    DateTime? SubmittedProofAt,
    DateTime? PaidAt,
    long? SePayTransactionId,
    string? SePayReferenceCode,
    DateTime CreatedAt,
    string VietQrUrl);

public sealed record BillingOverviewDto(
    TenantSubscriptionDto Subscription,
    TenantUsageDto Usage,
    SePayBillingConfigDto SePayConfig,
    IReadOnlyList<SaasPlanDto> AvailablePlans,
    IReadOnlyList<TenantInvoiceDto> Invoices);

public sealed record CreateInvoiceRequest(
    string PlanCode,
    string BillingCycle = "Monthly");

public sealed record SubmitTransferProofRequest(
    string? TransferNote);

public sealed record SePayIncomingMatchResult(
    bool Matched,
    string? InvoiceNumber,
    Guid? CompanyId,
    string? ActivatedPlanCode,
    string Message,
    Guid? InvoiceId = null);

// ── SuperAdmin Control Plane DTOs ──

public sealed record AdminTenantOverviewDto(
    Guid CompanyId,
    string CompanyCode,
    string CompanyName,
    string PlanCode,
    string PlanName,
    string SubscriptionStatus,
    string BillingCycle,
    DateTime CurrentPeriodEnd,
    int UsersUsed,
    int EmployeesUsed,
    int ClassesUsed,
    int PendingInvoicesCount,
    decimal TotalPaidRevenue,
    bool IsReadOnlyMode);

public sealed record AdminPendingInvoiceDto(
    Guid InvoiceId,
    Guid CompanyId,
    string CompanyCode,
    string CompanyName,
    string InvoiceNumber,
    string TargetPlanCode,
    string BillingCycle,
    decimal Amount,
    string Status,
    string PaymentReference,
    string? CustomerTransferNote,
    DateTime? SubmittedProofAt,
    DateTime CreatedAt);

public sealed record AdminControlPlaneSummaryDto(
    int TotalTenants,
    int ActiveTenants,
    int TrialingTenants,
    int SuspendedOrPastDueTenants,
    decimal TotalRevenueVnd,
    int PendingVerificationCount,
    IReadOnlyList<AdminTenantOverviewDto> Tenants,
    IReadOnlyList<AdminPendingInvoiceDto> PendingInvoices);

public sealed record AdminChangePlanRequest(
    string PlanCode,
    string BillingCycle = "Monthly",
    string? Status = "Active",
    int? DurationDays = null,
    string? Notes = null);

public sealed record AdminExtendSubscriptionRequest(
    int AdditionalDays,
    string? Notes = null);

public sealed record AdminSuspendTenantRequest(
    bool Suspend,
    string? Reason = null);

public sealed record AdminMarkInvoicePaidRequest(
    string? Note = null,
    string? ReferenceCode = null);
