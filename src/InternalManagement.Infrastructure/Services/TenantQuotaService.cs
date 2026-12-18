using Microsoft.EntityFrameworkCore;
using InternalManagement.Application.Common.Exceptions;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Features.Saas.DTOs;
using InternalManagement.Application.Features.Saas.Services;

namespace InternalManagement.Infrastructure.Services;

public sealed class TenantQuotaService : ITenantQuotaService
{
    private readonly IApplicationDbContext _context;

    public TenantQuotaService(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<QuotaCheckResult> CheckQuotaAsync(
        Guid companyId,
        QuotaResource resource,
        long additionalBytes = 0,
        CancellationToken ct = default)
    {
        var previousBypass = _context.BypassTenantFilter;
        _context.BypassTenantFilter = true;
        try
        {
            var subscription = await _context.TenantSubscriptions
                .AsNoTracking()
                .Include(s => s.Plan)
                .FirstOrDefaultAsync(s => s.CompanyId == companyId, ct);

            if (subscription?.Plan is null)
            {
                // Legacy company without a subscription row yet -> allow safely
                return new QuotaCheckResult(true, null, 0, int.MaxValue);
            }

            var plan = subscription.Plan;
            var usage = await ComputeUsageInternalAsync(companyId, ct);

            var (current, limit, label) = resource switch
            {
                QuotaResource.Users => (usage.UsersUsed, plan.MaxUsers, "tài khoản người dùng"),
                QuotaResource.Employees => (usage.EmployeesUsed, plan.MaxEmployees, "hồ sơ nhân sự"),
                QuotaResource.Classes => (usage.ClassesUsed, plan.MaxClasses, "lớp học CSCA"),
                QuotaResource.StorageMb => (usage.StorageUsedMb + (int)Math.Ceiling(additionalBytes / (1024d * 1024d)), plan.MaxStorageMb, "MB dung lượng lưu trữ"),
                _ => (0, int.MaxValue, "tài nguyên")
            };

            if (limit <= 0)
                return new QuotaCheckResult(true, null, current, 0);

            var projected = resource == QuotaResource.StorageMb ? current : current + 1;
            if (projected > limit)
            {
                var message = $"Đã đạt giới hạn {limit} {label} của gói {plan.Name} — vui lòng nâng cấp gói trong mục Cài đặt công ty → Gói dịch vụ để tiếp tục.";
                return new QuotaCheckResult(false, message, current, limit);
            }

            return new QuotaCheckResult(true, null, current, limit);
        }
        finally
        {
            _context.BypassTenantFilter = previousBypass;
        }
    }

    public async Task EnsureWithinQuotaAsync(
        Guid companyId,
        QuotaResource resource,
        long additionalBytes = 0,
        CancellationToken ct = default)
    {
        var check = await CheckQuotaAsync(companyId, resource, additionalBytes, ct);
        if (!check.Allowed)
        {
            throw new QuotaExceededException(
                check.ErrorMessage ?? "Đã vượt giới hạn gói dịch vụ hiện tại.",
                resource.ToString(),
                check.CurrentUsage,
                check.Limit);
        }
    }

    public async Task<TenantUsageDto> GetUsageAsync(Guid companyId, CancellationToken ct = default)
    {
        var previousBypass = _context.BypassTenantFilter;
        _context.BypassTenantFilter = true;
        try
        {
            var subscription = await _context.TenantSubscriptions
                .AsNoTracking()
                .Include(s => s.Plan)
                .FirstOrDefaultAsync(s => s.CompanyId == companyId, ct);

            var plan = subscription?.Plan;
            var raw = await ComputeUsageInternalAsync(companyId, ct);
            return new TenantUsageDto(
                raw.UsersUsed,
                plan?.MaxUsers ?? 500,
                raw.EmployeesUsed,
                plan?.MaxEmployees ?? 1000,
                raw.ClassesUsed,
                plan?.MaxClasses ?? 2000,
                raw.StorageUsedMb,
                plan?.MaxStorageMb ?? 102400);
        }
        finally
        {
            _context.BypassTenantFilter = previousBypass;
        }
    }

    public async Task<bool> IsCompanyReadOnlyAsync(Guid companyId, CancellationToken ct = default)
    {
        var previousBypass = _context.BypassTenantFilter;
        _context.BypassTenantFilter = true;
        try
        {
            var subscription = await _context.TenantSubscriptions
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.CompanyId == companyId, ct);

            if (subscription is null)
                return false;

            if (string.Equals(subscription.Status, "Suspended", StringComparison.OrdinalIgnoreCase)
                || string.Equals(subscription.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(subscription.Status, "PastDue", StringComparison.OrdinalIgnoreCase)
                && subscription.CurrentPeriodEnd.AddDays(7) < DateTime.UtcNow)
            {
                return true;
            }

            return false;
        }
        finally
        {
            _context.BypassTenantFilter = previousBypass;
        }
    }

    private async Task<(int UsersUsed, int EmployeesUsed, int ClassesUsed, int StorageUsedMb)> ComputeUsageInternalAsync(Guid companyId, CancellationToken ct)
    {
        var usersCount = await _context.Users.CountAsync(u => u.CompanyId == companyId && !u.IsDeleted, ct);
        var employeesCount = await _context.Employees.CountAsync(e => e.CompanyId == companyId && !e.IsDeleted, ct);
        var classesCount = await _context.CscaClasses.CountAsync(c => c.CompanyId == companyId && !c.IsDeleted, ct);
        var docBytes = await _context.Documents
            .Where(d => d.CompanyId == companyId)
            .SumAsync(d => (long?)d.FileSizeBytes, ct) ?? 0L;

        var storageMb = (int)Math.Ceiling(docBytes / (1024d * 1024d));
        return (usersCount, employeesCount, classesCount, storageMb);
    }
}
