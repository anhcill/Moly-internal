using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Saas.DTOs;
using InternalManagement.Application.Features.Saas.Services;
using InternalManagement.Domain.Common;
using InternalManagement.Domain.Entities.Identity;
using InternalManagement.Domain.Entities.Saas;

namespace InternalManagement.Infrastructure.Services;

public sealed partial class SaasBillingService : ISaasBillingService
{
    private static readonly SemaphoreSlim PlanSeedGate = new(1, 1);
    private static readonly SemaphoreSlim SubscriptionSeedGate = new(1, 1);

    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly ITenantQuotaService _quotaService;
    private readonly IConfiguration _configuration;

    public SaasBillingService(
        IApplicationDbContext context,
        ICurrentUserService currentUserService,
        ITenantQuotaService quotaService,
        IConfiguration configuration)
    {
        _context = context;
        _currentUserService = currentUserService;
        _quotaService = quotaService;
        _configuration = configuration;
    }

    public async Task<Result<BillingOverviewDto>> GetBillingOverviewAsync(CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result<BillingOverviewDto>.Failure("Không xác định được doanh nghiệp hiện tại.");

        var plans = await EnsurePlansSeededAsync(ct);
        var subscription = await EnsureSubscriptionAsync(companyId.Value, plans, ct);
        var usage = await _quotaService.GetUsageAsync(companyId.Value, ct);
        var sePayConfig = BuildSePayConfig();

        var invoices = await _context.TenantInvoices
            .AsNoTracking()
            .Include(i => i.TargetPlan)
            .Where(i => i.CompanyId == companyId.Value)
            .OrderByDescending(i => i.CreatedAt)
            .Take(25)
            .ToListAsync(ct);

        var planDtos = plans
            .OrderBy(p => p.SortOrder)
            .Select(p => new SaasPlanDto(
                p.Id,
                p.Code,
                p.Name,
                p.Description,
                p.MonthlyPrice,
                p.YearlyPrice,
                p.MaxUsers,
                p.MaxEmployees,
                p.MaxClasses,
                p.MaxStorageMb,
                ParseModules(p.IncludedModulesJson),
                p.Id == subscription.PlanId))
            .ToList();

        var invoiceDtos = invoices
            .Select(i => MapInvoice(i, sePayConfig))
            .ToList();

        return Result<BillingOverviewDto>.Success(new BillingOverviewDto(
            MapSubscription(subscription),
            usage,
            sePayConfig,
            planDtos,
            invoiceDtos));
    }

    public async Task<Result<TenantInvoiceDto>> CreateUpgradeOrRenewInvoiceAsync(CreateInvoiceRequest request, CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result<TenantInvoiceDto>.Failure("Không xác định được doanh nghiệp hiện tại.");

        var planCode = (request.PlanCode ?? string.Empty).Trim().ToUpperInvariant();
        var cycle = string.Equals(request.BillingCycle, "Yearly", StringComparison.OrdinalIgnoreCase) ? "Yearly" : "Monthly";

        var plans = await EnsurePlansSeededAsync(ct);
        var targetPlan = plans.FirstOrDefault(p => string.Equals(p.Code, planCode, StringComparison.OrdinalIgnoreCase) && p.IsActive);
        if (targetPlan is null)
            return Result<TenantInvoiceDto>.Failure($"Không tìm thấy gói dịch vụ '{planCode}'.");

        var subscription = await EnsureSubscriptionAsync(companyId.Value, plans, ct);
        var amount = cycle == "Yearly" ? targetPlan.YearlyPrice : targetPlan.MonthlyPrice;
        var sePayConfig = BuildSePayConfig();

        var invoiceNumber = $"INV{DateTime.UtcNow:yyMMdd}{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}";
        var paymentRef = $"MOLYSAAS {invoiceNumber}";

        var invoice = new TenantInvoice
        {
            CompanyId = companyId.Value,
            SubscriptionId = subscription.Id,
            TargetPlanId = targetPlan.Id,
            BillingCycle = cycle,
            InvoiceNumber = invoiceNumber,
            Amount = amount,
            Status = amount <= 0m ? "Paid" : "Pending",
            PaymentReference = paymentRef,
            PaymentChannel = amount <= 0m ? "FreeTier" : (sePayConfig.WebhookConfigured ? "SePayHybrid" : "ManualBankTransfer"),
            PaidAt = amount <= 0m ? DateTime.UtcNow : null
        };

        _context.TenantInvoices.Add(invoice);

        if (amount <= 0m)
        {
            await ActivateSubscriptionInternalAsync(subscription, targetPlan, cycle, ct);
        }

        await _context.SaveChangesAsync(ct);
        return Result<TenantInvoiceDto>.Success(MapInvoice(invoice, sePayConfig, targetPlan));
    }

    public async Task<Result<TenantInvoiceDto>> SubmitTransferProofAsync(Guid invoiceId, SubmitTransferProofRequest request, CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result<TenantInvoiceDto>.Failure("Không xác định được doanh nghiệp hiện tại.");

        var invoice = await _context.TenantInvoices
            .Include(i => i.TargetPlan)
            .FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == companyId.Value, ct);

        if (invoice is null)
            return Result<TenantInvoiceDto>.Failure("Không tìm thấy hóa đơn thanh toán.");

        if (string.Equals(invoice.Status, "Paid", StringComparison.OrdinalIgnoreCase))
            return Result<TenantInvoiceDto>.Success(MapInvoice(invoice, BuildSePayConfig()));

        if (string.Equals(invoice.Status, "Void", StringComparison.OrdinalIgnoreCase))
            return Result<TenantInvoiceDto>.Failure("Hóa đơn đã bị hủy.");

        invoice.Status = "PendingVerification";
        invoice.PaymentChannel = "ManualBankTransfer";
        invoice.CustomerTransferNote = string.IsNullOrWhiteSpace(request.TransferNote)
            ? "Khách hàng xác nhận đã chuyển khoản VietQR (chế độ SePay Miễn phí / đối soát thủ công)."
            : request.TransferNote.Trim();
        invoice.SubmittedProofAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(ct);
        return Result<TenantInvoiceDto>.Success(MapInvoice(invoice, BuildSePayConfig()));
    }

    public async Task<SePayIncomingMatchResult> TryMatchIncomingSePayPaymentAsync(
        long sePayTransactionId,
        decimal transferAmount,
        string content,
        string? referenceCode,
        string? gateway,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(content))
            return new SePayIncomingMatchResult(false, null, null, null, "Nội dung chuyển khoản trống.");

        var match = MolySaasInvoiceRegex().Match(content);
        if (!match.Success)
            return new SePayIncomingMatchResult(false, null, null, null, "Không chứa mã MOLYSAAS.");

        var invoiceNumber = match.Groups[1].Value.Trim().ToUpperInvariant();

        var previousBypass = _context.BypassTenantFilter;
        _context.BypassTenantFilter = true;
        try
        {
            var invoice = await _context.TenantInvoices
                .Include(i => i.Subscription)
                .Include(i => i.TargetPlan)
                .FirstOrDefaultAsync(i => i.InvoiceNumber.ToUpper() == invoiceNumber, ct);

            if (invoice is null)
                return new SePayIncomingMatchResult(false, invoiceNumber, null, null, $"Không tìm thấy hóa đơn {invoiceNumber}.");

            if (string.Equals(invoice.Status, "Paid", StringComparison.OrdinalIgnoreCase))
                return new SePayIncomingMatchResult(true, invoice.InvoiceNumber, invoice.CompanyId, invoice.TargetPlan.Code, "Hóa đơn đã được kích hoạt trước đó.", invoice.Id);

            if (transferAmount < invoice.Amount)
                return new SePayIncomingMatchResult(false, invoice.InvoiceNumber, invoice.CompanyId, null, $"Số tiền nhận ({transferAmount:N0}) nhỏ hơn số tiền hóa đơn ({invoice.Amount:N0}).");

            invoice.Status = "Paid";
            invoice.PaymentChannel = "SePayWebhook";
            invoice.PaidAt = DateTime.UtcNow;
            invoice.SePayTransactionId = sePayTransactionId;
            invoice.SePayReferenceCode = string.IsNullOrWhiteSpace(referenceCode) ? $"SEPAY-{sePayTransactionId}" : referenceCode.Trim();
            invoice.CustomerTransferNote = $"Tự động khớp giao dịch SePay ({gateway}) · {invoice.SePayReferenceCode}";

            await ActivateSubscriptionInternalAsync(invoice.Subscription, invoice.TargetPlan, invoice.BillingCycle, ct);

            _context.AuditLogs.Add(new AuditLog
            {
                CompanyId = invoice.CompanyId,
                Action = "SaasInvoiceAutoPaidSePay",
                EntityName = nameof(TenantInvoice),
                EntityId = invoice.Id.ToString("D"),
                NewValues = JsonSerializer.Serialize(new
                {
                    invoice.InvoiceNumber,
                    invoice.Amount,
                    PlanCode = invoice.TargetPlan.Code,
                    invoice.BillingCycle,
                    sePayTransactionId,
                    gateway
                })
            });

            await _context.SaveChangesAsync(ct);
            return new SePayIncomingMatchResult(true, invoice.InvoiceNumber, invoice.CompanyId, invoice.TargetPlan.Code, $"Đã tự động kích hoạt gói {invoice.TargetPlan.Name} cho hóa đơn {invoice.InvoiceNumber}.", invoice.Id);
        }
        finally
        {
            _context.BypassTenantFilter = previousBypass;
        }
    }

    // ── SuperAdmin Control Plane ──

    public async Task<Result<AdminControlPlaneSummaryDto>> GetAdminTenantsOverviewAsync(CancellationToken ct = default)
    {
        var previousBypass = _context.BypassTenantFilter;
        _context.BypassTenantFilter = true;
        try
        {
            var plans = await EnsurePlansSeededAsync(ct);
            var companies = await _context.Companies
                .AsNoTracking()
                .Where(c => !c.IsDeleted)
                .OrderBy(c => c.Code)
                .ToListAsync(ct);

            var subscriptions = await _context.TenantSubscriptions
                .AsNoTracking()
                .Include(s => s.Plan)
                .ToListAsync(ct);

            var invoices = await _context.TenantInvoices
                .AsNoTracking()
                .Include(i => i.TargetPlan)
                .Include(i => i.Company)
                .OrderByDescending(i => i.CreatedAt)
                .ToListAsync(ct);

            var userCounts = await _context.Users
                .Where(u => !u.IsDeleted)
                .GroupBy(u => u.CompanyId)
                .Select(g => new { CompanyId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.CompanyId, x => x.Count, ct);

            var empCounts = await _context.Employees
                .Where(e => !e.IsDeleted)
                .GroupBy(e => e.CompanyId)
                .Select(g => new { CompanyId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.CompanyId, x => x.Count, ct);

            var classCounts = await _context.CscaClasses
                .Where(c => !c.IsDeleted)
                .GroupBy(c => c.CompanyId)
                .Select(g => new { CompanyId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.CompanyId, x => x.Count, ct);

            var subLookup = subscriptions.ToDictionary(s => s.CompanyId);
            var tenantRows = new List<AdminTenantOverviewDto>();

            foreach (var company in companies)
            {
                subLookup.TryGetValue(company.Id, out var sub);
                var companyInvoices = invoices.Where(i => i.CompanyId == company.Id).ToList();
                var pendingCount = companyInvoices.Count(i => i.Status is "Pending" or "PendingVerification");
                var revenue = companyInvoices.Where(i => i.Status == "Paid").Sum(i => i.Amount);
                var status = sub?.Status ?? "Active";
                var periodEnd = sub?.CurrentPeriodEnd ?? DateTime.UtcNow.AddDays(30);
                var isReadOnly = IsSubscriptionReadOnly(status, periodEnd);

                tenantRows.Add(new AdminTenantOverviewDto(
                    company.Id,
                    company.Code,
                    company.Name,
                    sub?.Plan?.Code ?? "FREE",
                    sub?.Plan?.Name ?? "Chưa gán gói",
                    status,
                    sub?.BillingCycle ?? "Monthly",
                    periodEnd,
                    userCounts.GetValueOrDefault(company.Id),
                    empCounts.GetValueOrDefault(company.Id),
                    classCounts.GetValueOrDefault(company.Id),
                    pendingCount,
                    revenue,
                    isReadOnly));
            }

            var pendingInvoices = invoices
                .Where(i => i.Status is "Pending" or "PendingVerification")
                .Take(50)
                .Select(i => new AdminPendingInvoiceDto(
                    i.Id,
                    i.CompanyId,
                    i.Company.Code,
                    i.Company.Name,
                    i.InvoiceNumber,
                    i.TargetPlan.Code,
                    i.BillingCycle,
                    i.Amount,
                    i.Status,
                    i.PaymentReference,
                    i.CustomerTransferNote,
                    i.SubmittedProofAt,
                    i.CreatedAt))
                .ToList();

            var summary = new AdminControlPlaneSummaryDto(
                TotalTenants: tenantRows.Count,
                ActiveTenants: tenantRows.Count(t => t.SubscriptionStatus == "Active"),
                TrialingTenants: tenantRows.Count(t => t.SubscriptionStatus == "Trialing"),
                SuspendedOrPastDueTenants: tenantRows.Count(t => t.SubscriptionStatus is "PastDue" or "Suspended" or "Cancelled"),
                TotalRevenueVnd: tenantRows.Sum(t => t.TotalPaidRevenue),
                PendingVerificationCount: pendingInvoices.Count(i => i.Status == "PendingVerification"),
                Tenants: tenantRows,
                PendingInvoices: pendingInvoices);

            return Result<AdminControlPlaneSummaryDto>.Success(summary);
        }
        finally
        {
            _context.BypassTenantFilter = previousBypass;
        }
    }

    public async Task<Result<TenantSubscriptionDto>> AdminChangeTenantPlanAsync(Guid companyId, AdminChangePlanRequest request, CancellationToken ct = default)
    {
        var previousBypass = _context.BypassTenantFilter;
        _context.BypassTenantFilter = true;
        try
        {
            var plans = await EnsurePlansSeededAsync(ct);
            var targetPlan = plans.FirstOrDefault(p => string.Equals(p.Code, request.PlanCode, StringComparison.OrdinalIgnoreCase));
            if (targetPlan is null)
                return Result<TenantSubscriptionDto>.Failure($"Không tìm thấy gói '{request.PlanCode}'.");

            var company = await _context.Companies.FirstOrDefaultAsync(c => c.Id == companyId && !c.IsDeleted, ct);
            if (company is null)
                return Result<TenantSubscriptionDto>.Failure("Không tìm thấy doanh nghiệp.");

            var subscription = await EnsureSubscriptionAsync(companyId, plans, ct);
            var cycle = string.Equals(request.BillingCycle, "Yearly", StringComparison.OrdinalIgnoreCase) ? "Yearly" : "Monthly";
            var days = request.DurationDays ?? (cycle == "Yearly" ? 365 : 30);

            subscription.PlanId = targetPlan.Id;
            subscription.BillingCycle = cycle;
            subscription.Status = string.IsNullOrWhiteSpace(request.Status) ? "Active" : request.Status.Trim();
            subscription.CurrentPeriodStart = DateTime.UtcNow;
            subscription.CurrentPeriodEnd = DateTime.UtcNow.AddDays(days);
            if (!string.IsNullOrWhiteSpace(request.Notes))
                subscription.Notes = request.Notes.Trim();

            await SyncCompanyModulesFromPlanAsync(companyId, targetPlan, ct);
            await _context.SaveChangesAsync(ct);

            return Result<TenantSubscriptionDto>.Success(MapSubscription(subscription, targetPlan));
        }
        finally
        {
            _context.BypassTenantFilter = previousBypass;
        }
    }

    public async Task<Result<TenantSubscriptionDto>> AdminExtendSubscriptionAsync(Guid companyId, AdminExtendSubscriptionRequest request, CancellationToken ct = default)
    {
        if (request.AdditionalDays <= 0 || request.AdditionalDays > 3650)
            return Result<TenantSubscriptionDto>.Failure("Số ngày gia hạn phải nằm trong khoảng 1 đến 3650 ngày.");

        var previousBypass = _context.BypassTenantFilter;
        _context.BypassTenantFilter = true;
        try
        {
            var plans = await EnsurePlansSeededAsync(ct);
            var subscription = await EnsureSubscriptionAsync(companyId, plans, ct);

            var baseDate = subscription.CurrentPeriodEnd > DateTime.UtcNow
                ? subscription.CurrentPeriodEnd
                : DateTime.UtcNow;

            subscription.CurrentPeriodEnd = baseDate.AddDays(request.AdditionalDays);
            subscription.Status = "Active";
            if (!string.IsNullOrWhiteSpace(request.Notes))
                subscription.Notes = request.Notes.Trim();

            await _context.SaveChangesAsync(ct);
            return Result<TenantSubscriptionDto>.Success(MapSubscription(subscription));
        }
        finally
        {
            _context.BypassTenantFilter = previousBypass;
        }
    }

    public async Task<Result<TenantSubscriptionDto>> AdminSuspendTenantAsync(Guid companyId, AdminSuspendTenantRequest request, CancellationToken ct = default)
    {
        var previousBypass = _context.BypassTenantFilter;
        _context.BypassTenantFilter = true;
        try
        {
            var plans = await EnsurePlansSeededAsync(ct);
            var subscription = await EnsureSubscriptionAsync(companyId, plans, ct);

            subscription.Status = request.Suspend ? "Suspended" : "Active";
            if (!string.IsNullOrWhiteSpace(request.Reason))
                subscription.Notes = request.Reason.Trim();

            await _context.SaveChangesAsync(ct);
            return Result<TenantSubscriptionDto>.Success(MapSubscription(subscription));
        }
        finally
        {
            _context.BypassTenantFilter = previousBypass;
        }
    }

    public async Task<Result<TenantInvoiceDto>> AdminMarkInvoicePaidAsync(Guid invoiceId, AdminMarkInvoicePaidRequest request, CancellationToken ct = default)
    {
        var previousBypass = _context.BypassTenantFilter;
        _context.BypassTenantFilter = true;
        try
        {
            var invoice = await _context.TenantInvoices
                .Include(i => i.Subscription)
                .Include(i => i.TargetPlan)
                .FirstOrDefaultAsync(i => i.Id == invoiceId, ct);

            if (invoice is null)
                return Result<TenantInvoiceDto>.Failure("Không tìm thấy hóa đơn.");

            if (string.Equals(invoice.Status, "Paid", StringComparison.OrdinalIgnoreCase))
                return Result<TenantInvoiceDto>.Success(MapInvoice(invoice, BuildSePayConfig()));

            invoice.Status = "Paid";
            invoice.PaymentChannel = "AdminManualConfirm";
            invoice.PaidAt = DateTime.UtcNow;
            invoice.SePayReferenceCode = string.IsNullOrWhiteSpace(request.ReferenceCode)
                ? $"MANUAL-{DateTime.UtcNow:yyyyMMddHHmmss}"
                : request.ReferenceCode.Trim();
            if (!string.IsNullOrWhiteSpace(request.Note))
                invoice.CustomerTransferNote = request.Note.Trim();

            await ActivateSubscriptionInternalAsync(invoice.Subscription, invoice.TargetPlan, invoice.BillingCycle, ct);

            _context.AuditLogs.Add(new AuditLog
            {
                CompanyId = invoice.CompanyId,
                UserId = _currentUserService.UserId,
                Action = "SaasInvoiceAdminConfirmed",
                EntityName = nameof(TenantInvoice),
                EntityId = invoice.Id.ToString("D"),
                NewValues = JsonSerializer.Serialize(new
                {
                    invoice.InvoiceNumber,
                    invoice.Amount,
                    PlanCode = invoice.TargetPlan.Code,
                    invoice.BillingCycle,
                    request.ReferenceCode,
                    request.Note
                })
            });

            await _context.SaveChangesAsync(ct);
            return Result<TenantInvoiceDto>.Success(MapInvoice(invoice, BuildSePayConfig()));
        }
        finally
        {
            _context.BypassTenantFilter = previousBypass;
        }
    }

    // ── Internal Helpers ──

    private async Task ActivateSubscriptionInternalAsync(TenantSubscription subscription, SaasPlan targetPlan, string billingCycle, CancellationToken ct)
    {
        var days = string.Equals(billingCycle, "Yearly", StringComparison.OrdinalIgnoreCase) ? 365 : 30;
        var isSamePlanAndActive = subscription.PlanId == targetPlan.Id
            && subscription.Status == "Active"
            && subscription.CurrentPeriodEnd > DateTime.UtcNow;

        subscription.PlanId = targetPlan.Id;
        subscription.BillingCycle = billingCycle;
        subscription.Status = "Active";
        subscription.TrialEndsAt = null;
        if (isSamePlanAndActive)
        {
            subscription.CurrentPeriodEnd = subscription.CurrentPeriodEnd.AddDays(days);
        }
        else
        {
            subscription.CurrentPeriodStart = DateTime.UtcNow;
            subscription.CurrentPeriodEnd = DateTime.UtcNow.AddDays(days);
        }

        await SyncCompanyModulesFromPlanAsync(subscription.CompanyId, targetPlan, ct);
    }

    private async Task SyncCompanyModulesFromPlanAsync(Guid companyId, SaasPlan plan, CancellationToken ct)
    {
        var included = ParseModules(plan.IncludedModulesJson);
        if (included.Count == 0) return;

        var existingModules = await _context.CompanyModules
            .Where(m => m.CompanyId == companyId)
            .ToListAsync(ct);

        foreach (var moduleCode in included)
        {
            var existing = existingModules.FirstOrDefault(m => string.Equals(m.ModuleCode, moduleCode, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                _context.CompanyModules.Add(new CompanyModule
                {
                    CompanyId = companyId,
                    ModuleCode = moduleCode,
                    IsEnabled = true
                });
            }
            else if (!existing.IsEnabled)
            {
                existing.IsEnabled = true;
            }
        }
    }

    private async Task<List<SaasPlan>> EnsurePlansSeededAsync(CancellationToken ct)
    {
        var plans = await _context.SaasPlans.OrderBy(p => p.SortOrder).ToListAsync(ct);
        if (plans.Count > 0) return plans;

        await PlanSeedGate.WaitAsync(ct);
        try
        {
            plans = await _context.SaasPlans.OrderBy(p => p.SortOrder).ToListAsync(ct);
            if (plans.Count > 0) return plans;

            var allModulesJson = "[\"EDTECH_CSCA\",\"FASHION_RETAIL\",\"HR_PAYROLL\",\"FINANCE_PRO\",\"CRM\"]";
            var starterModulesJson = "[\"EDTECH_CSCA\",\"HR_PAYROLL\",\"FINANCE_PRO\"]";
            var freeModulesJson = "[\"EDTECH_CSCA\",\"HR_PAYROLL\"]";

            var defaults = new List<SaasPlan>
            {
                new() { Code = "FREE", Name = "Miễn phí (Free)", Description = "Dùng thử cơ bản cho nhóm nhỏ.", MonthlyPrice = 0m, YearlyPrice = 0m, MaxUsers = 3, MaxEmployees = 5, MaxClasses = 5, MaxStorageMb = 256, IncludedModulesJson = freeModulesJson, SortOrder = 1, IsActive = true },
                new() { Code = "STARTER", Name = "Khởi nghiệp (Starter)", Description = "Trung tâm & đội ngũ tối đa 20 nhân sự.", MonthlyPrice = 490_000m, YearlyPrice = 4_900_000m, MaxUsers = 10, MaxEmployees = 20, MaxClasses = 30, MaxStorageMb = 2048, IncludedModulesJson = starterModulesJson, SortOrder = 2, IsActive = true },
                new() { Code = "PRO", Name = "Chuyên nghiệp (Pro)", Description = "Đầy đủ 5 phân hệ ERP (150 nhân sự, 200 lớp).", MonthlyPrice = 1_490_000m, YearlyPrice = 14_900_000m, MaxUsers = 50, MaxEmployees = 150, MaxClasses = 200, MaxStorageMb = 10240, IncludedModulesJson = allModulesJson, SortOrder = 3, IsActive = true },
                new() { Code = "ENTERPRISE", Name = "Doanh nghiệp (Enterprise)", Description = "Quy mô lớn, đa chi nhánh không giới hạn.", MonthlyPrice = 3_990_000m, YearlyPrice = 39_900_000m, MaxUsers = 500, MaxEmployees = 1000, MaxClasses = 2000, MaxStorageMb = 102400, IncludedModulesJson = allModulesJson, SortOrder = 4, IsActive = true }
            };

            _context.SaasPlans.AddRange(defaults);
            try
            {
                await _context.SaveChangesAsync(ct);
                return defaults;
            }
            catch (DbUpdateException)
            {
                DetachAddedEntities<SaasPlan>();
                return await _context.SaasPlans.OrderBy(p => p.SortOrder).ToListAsync(ct);
            }
        }
        finally
        {
            PlanSeedGate.Release();
        }
    }

    private async Task<TenantSubscription> EnsureSubscriptionAsync(Guid companyId, List<SaasPlan> plans, CancellationToken ct)
    {
        var existing = await _context.TenantSubscriptions
            .Include(s => s.Plan)
            .FirstOrDefaultAsync(s => s.CompanyId == companyId, ct);

        if (existing is not null)
            return existing;

        await SubscriptionSeedGate.WaitAsync(ct);
        try
        {
            existing = await _context.TenantSubscriptions
                .Include(s => s.Plan)
                .FirstOrDefaultAsync(s => s.CompanyId == companyId, ct);
            if (existing is not null)
                return existing;

            var isPlatformCompany = await _context.Companies.AsNoTracking()
                .AnyAsync(c => c.Id == companyId && (c.Code == "MOLI" || c.Code == "MOLY"), ct);
            var defaultPlan = isPlatformCompany
                ? (plans.FirstOrDefault(p => p.Code == "ENTERPRISE") ?? plans[^1])
                : (plans.FirstOrDefault(p => p.Code == "STARTER") ?? plans[0]);

            var now = DateTime.UtcNow;
            var created = new TenantSubscription
            {
                CompanyId = companyId,
                PlanId = defaultPlan.Id,
                BillingCycle = isPlatformCompany ? "Yearly" : "Monthly",
                Status = isPlatformCompany ? "Active" : "Trialing",
                TrialEndsAt = isPlatformCompany ? null : now.AddDays(14),
                CurrentPeriodStart = now,
                CurrentPeriodEnd = isPlatformCompany ? now.AddYears(1) : now.AddDays(14),
                AutoRenew = true,
                Notes = isPlatformCompany
                    ? "Gói Enterprise nội bộ MOLY Group"
                    : "Gói dùng thử 14 ngày tự động khởi tạo"
            };
            _context.TenantSubscriptions.Add(created);
            try
            {
                await _context.SaveChangesAsync(ct);
                return await _context.TenantSubscriptions
                    .Include(s => s.Plan)
                    .FirstAsync(s => s.Id == created.Id, ct);
            }
            catch (DbUpdateException)
            {
                DetachAddedEntities<TenantSubscription>();
                var loaded = await _context.TenantSubscriptions
                    .Include(s => s.Plan)
                    .FirstOrDefaultAsync(s => s.CompanyId == companyId, ct);
                if (loaded is not null) return loaded;
                throw;
            }
        }
        finally
        {
            SubscriptionSeedGate.Release();
        }
    }

    private void DetachAddedEntities<TEntity>() where TEntity : class
    {
        if (_context is not DbContext dbContext) return;
        foreach (var entry in dbContext.ChangeTracker.Entries<TEntity>()
                     .Where(e => e.State == EntityState.Added)
                     .ToList())
        {
            entry.State = EntityState.Detached;
        }
    }

    private SePayBillingConfigDto BuildSePayConfig()
    {
        var apiKey = _configuration["Integrations:SePay:ApiKey"] ?? _configuration["SEPAY_API_KEY"];
        var webhookConfigured = !string.IsNullOrWhiteSpace(apiKey);
        var tier = (_configuration["Integrations:SePay:SaaSTier"] ?? _configuration["SEPAY_SAAS_TIER"] ?? "Free").Trim();
        var bankCode = (_configuration["Integrations:SePay:SaaSBankCode"] ?? _configuration["SEPAY_SAAS_BANK_CODE"] ?? "MB").Trim().ToUpperInvariant();
        var accountNumber = (_configuration["Integrations:SePay:SaaSAccountNumber"] ?? _configuration["SEPAY_SAAS_ACCOUNT_NUMBER"] ?? "0000123456789").Trim();
        var accountName = (_configuration["Integrations:SePay:SaaSAccountName"] ?? _configuration["SEPAY_SAAS_ACCOUNT_NAME"] ?? "CONG TY TNHH MOLY GROUP").Trim();

        var isPaid = string.Equals(tier, "Paid", StringComparison.OrdinalIgnoreCase);
        var modeDescription = isPaid && webhookConfigured
            ? "Chế độ SePay Trả phí (Tự động 24/7): Khách quét VietQR sẽ tự động kích hoạt gói trong 5–15 giây qua Webhook."
            : "Chế độ SePay Miễn phí (Hybrid): Tạo mã VietQR miễn phí không giới hạn · Tự động khớp Webhook trong hạn mức miễn phí + Luôn có nút 'Tôi đã chuyển khoản' để Admin duyệt 1-click khi hết hạn mức.";

        var upgradeHint = isPaid
            ? "SePay đang hoạt động ở chế độ nâng cao (Auto Webhook 24/7)."
            : "Khi nâng cấp SePay lên gói trả phí: chỉ cần đặt biến môi trường SEPAY_SAAS_TIER=Paid (và giữ nguyên webhook /api/v1/integrations/sepay/webhook) — không cần sửa code!";

        return new SePayBillingConfigDto(tier, webhookConfigured, bankCode, accountNumber, accountName, modeDescription, upgradeHint);
    }

    private static string BuildVietQrUrl(SePayBillingConfigDto cfg, decimal amount, string paymentReference)
    {
        var amountInt = Math.Max(0, (long)Math.Round(amount, MidpointRounding.AwayFromZero));
        return $"https://qr.sepay.vn/img?acc={Uri.EscapeDataString(cfg.AccountNumber)}&bank={Uri.EscapeDataString(cfg.BankCode)}&amount={amountInt.ToString(CultureInfo.InvariantCulture)}&des={Uri.EscapeDataString(paymentReference)}&template=compact";
    }

    private static TenantInvoiceDto MapInvoice(TenantInvoice i, SePayBillingConfigDto cfg, SaasPlan? targetPlanOverride = null)
    {
        var plan = targetPlanOverride ?? i.TargetPlan;
        return new(
            i.Id,
            i.InvoiceNumber,
            plan?.Code ?? "STARTER",
            plan?.Name ?? "Gói dịch vụ",
            i.BillingCycle,
            i.Amount,
            i.Status,
            i.PaymentReference,
            i.PaymentChannel,
            i.CustomerTransferNote,
            i.SubmittedProofAt,
            i.PaidAt,
            i.SePayTransactionId,
            i.SePayReferenceCode,
            i.CreatedAt,
            BuildVietQrUrl(cfg, i.Amount, i.PaymentReference));
    }

    private static TenantSubscriptionDto MapSubscription(TenantSubscription s, SaasPlan? planOverride = null)
    {
        var plan = planOverride ?? s.Plan;
        var daysRemaining = (int)Math.Ceiling((s.CurrentPeriodEnd - DateTime.UtcNow).TotalDays);
        return new TenantSubscriptionDto(
            s.Id,
            s.PlanId,
            plan?.Code ?? "STARTER",
            plan?.Name ?? "Starter",
            s.BillingCycle,
            s.Status,
            s.TrialEndsAt,
            s.CurrentPeriodStart,
            s.CurrentPeriodEnd,
            s.AutoRenew,
            IsSubscriptionReadOnly(s.Status, s.CurrentPeriodEnd),
            daysRemaining,
            s.Notes);
    }

    private static bool IsSubscriptionReadOnly(string status, DateTime periodEnd)
    {
        if (string.Equals(status, "Suspended", StringComparison.OrdinalIgnoreCase)
            || string.Equals(status, "Cancelled", StringComparison.OrdinalIgnoreCase))
            return true;

        return string.Equals(status, "PastDue", StringComparison.OrdinalIgnoreCase)
            && periodEnd.AddDays(7) < DateTime.UtcNow;
    }

    private static IReadOnlyList<string> ParseModules(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch
        {
            return [];
        }
    }

    [GeneratedRegex(@"MOLYSAAS[\s\-_]*([A-Z0-9]{6,30})", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MolySaasInvoiceRegex();
}
