using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Saas.DTOs;

namespace InternalManagement.Application.Features.Saas.Services;

public interface ITenantQuotaService
{
    Task<QuotaCheckResult> CheckQuotaAsync(Guid companyId, QuotaResource resource, long additionalBytes = 0, CancellationToken ct = default);
    Task EnsureWithinQuotaAsync(Guid companyId, QuotaResource resource, long additionalBytes = 0, CancellationToken ct = default);
    Task<TenantUsageDto> GetUsageAsync(Guid companyId, CancellationToken ct = default);
    Task<bool> IsCompanyReadOnlyAsync(Guid companyId, CancellationToken ct = default);
}

public interface ISaasBillingService
{
    Task<Result<BillingOverviewDto>> GetBillingOverviewAsync(CancellationToken ct = default);
    Task<Result<TenantInvoiceDto>> CreateUpgradeOrRenewInvoiceAsync(CreateInvoiceRequest request, CancellationToken ct = default);
    Task<Result<TenantInvoiceDto>> SubmitTransferProofAsync(Guid invoiceId, SubmitTransferProofRequest request, CancellationToken ct = default);
    Task<SePayIncomingMatchResult> TryMatchIncomingSePayPaymentAsync(
        long sePayTransactionId,
        decimal transferAmount,
        string content,
        string? referenceCode,
        string? gateway,
        CancellationToken ct = default);

    // SuperAdmin Control Plane
    Task<Result<AdminControlPlaneSummaryDto>> GetAdminTenantsOverviewAsync(CancellationToken ct = default);
    Task<Result<TenantSubscriptionDto>> AdminChangeTenantPlanAsync(Guid companyId, AdminChangePlanRequest request, CancellationToken ct = default);
    Task<Result<TenantSubscriptionDto>> AdminExtendSubscriptionAsync(Guid companyId, AdminExtendSubscriptionRequest request, CancellationToken ct = default);
    Task<Result<TenantSubscriptionDto>> AdminSuspendTenantAsync(Guid companyId, AdminSuspendTenantRequest request, CancellationToken ct = default);
    Task<Result<TenantInvoiceDto>> AdminMarkInvoicePaidAsync(Guid invoiceId, AdminMarkInvoicePaidRequest request, CancellationToken ct = default);
}
