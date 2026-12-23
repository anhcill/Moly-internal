using Microsoft.EntityFrameworkCore;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Dashboard.DTOs;
using InternalManagement.Application.Features.Dashboard.Services;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Application.Features.Finance.Services;
using InternalManagement.Application.Features.HrPayroll.DTOs;
using InternalManagement.Application.Features.Integration.DTOs;
using InternalManagement.Application.Features.Integration.Interfaces;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Services;

/// <summary>
/// Consolidated, SQL-aggregated dashboard summary that replaces 14+ heavy paginated desktop calls
/// with a single lightweight endpoint. All queries run sequentially on the scoped DbContext with
/// AsNoTracking() and strict CompanyId/IsDeleted/RBAC permission enforcement.
/// </summary>
public sealed partial class DashboardSummaryService : IDashboardSummaryService
{
    private const string CompanyScope = "company";
    private const string EducationScope = "education";
    private const string FashionScope = "fashion";

    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly IFinanceLedgerService _financeLedgerService;
    private readonly IDeadLetterService _deadLetterService;
    private readonly TimeProvider _clock;

    public DashboardSummaryService(
        IApplicationDbContext db,
        ICurrentUserService currentUser,
        IFinanceLedgerService financeLedgerService,
        IDeadLetterService deadLetterService,
        TimeProvider? clock = null)
    {
        _db = db;
        _currentUser = currentUser;
        _financeLedgerService = financeLedgerService;
        _deadLetterService = deadLetterService;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<Result<DashboardSummaryDto>> GetSummaryAsync(
        string? scope,
        int? year,
        CancellationToken ct = default)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        if (!companyId.HasValue)
            return Result<DashboardSummaryDto>.Failure("Chưa xác định được công ty hiện tại.");

        var normalizedScope = NormalizeScope(scope);
        var nowUtc = DateTime.UtcNow;
        var vnToday = nowUtc.AddHours(7).Date;
        var activeYear = Math.Clamp(year ?? vnToday.Year, 2020, vnToday.Year + 2);

        var yearStartUtc = new DateTime(activeYear, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var yearEndExclusiveUtc = activeYear == vnToday.Year
            ? DateTime.SpecifyKind(vnToday.AddDays(1), DateTimeKind.Utc)
            : new DateTime(activeYear + 1, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        var monthStart = new DateOnly(vnToday.Year, vnToday.Month, 1);
        var monthEnd = DateOnly.FromDateTime(vnToday);

        var includeEducation = normalizedScope is CompanyScope or EducationScope;
        var includeFashion = normalizedScope is CompanyScope or FashionScope;

        var activeBusinessUnits = await _db.BusinessUnits
            .AsNoTracking()
            .Where(b => b.CompanyId == companyId.Value && !b.IsDeleted && b.IsActive)
            .Select(b => new BusinessUnitMeta(b.Id, b.Code.ToUpper()))
            .ToListAsync(ct);

        // 1. Finance Overview + 12-Month Actual Cash Flow (pure SQL GroupBy)
        CompanyFinancialOverviewDto? financeOverview = null;
        IReadOnlyList<DashboardMonthlyCashFlowDto> monthlyCashFlow = BuildEmptyYearMonths();
        if (_currentUser.HasPermission(Permissions.FinanceReportsView))
        {
            var overviewResult = await _financeLedgerService.GetCompanyFinancialOverviewAsync(
                yearStartUtc, yearEndExclusiveUtc, ct);
            if (overviewResult.Succeeded)
                financeOverview = overviewResult.Value;

            monthlyCashFlow = await BuildMonthlyCashFlowAsync(companyId.Value, activeYear, nowUtc, ct);
        }

        // 2. Sync Runs summary (latest 50 runs, slim 3-column projection)
        DashboardSyncSummaryDto? syncSummary = null;
        if (_currentUser.HasPermission(Permissions.SystemSyncView))
        {
            var recentRuns = await _db.IntegrationRuns
                .AsNoTracking()
                .OrderByDescending(r => r.StartedAt)
                .Take(50)
                .Select(r => new { r.Status, r.RecordsWritten, r.RecordsFailed })
                .ToListAsync(ct);

            syncSummary = new DashboardSyncSummaryDto(
                recentRuns.Count,
                recentRuns.Count > 0 ? recentRuns[0].Status.ToString() : null,
                recentRuns.Sum(x => (long)x.RecordsWritten),
                recentRuns.Sum(x => (long)x.RecordsFailed));
        }

        // 3. Unresolved Dead Letters (total count + page 1 for queue alert & drill-down)
        PaginatedResult<DeadLetterDto>? deadLetters = null;
        if (_currentUser.HasPermission(Permissions.DeadLettersManage))
        {
            deadLetters = await _deadLetterService.GetListAsync(null, false, 1, 50, ct);
        }

        // 4. People & Attendance (pure SQL GroupBy, scoped by segment + RBAC BU)
        DashboardPeopleSummaryDto? peopleSummary = null;
        AttendanceSummaryDto? attendanceSummary = null;
        if (_currentUser.HasPermission(Permissions.EmployeesView))
        {
            var scopedUnitIds = ResolveScopedBusinessUnitIds(activeBusinessUnits, normalizedScope);
            peopleSummary = await BuildPeopleSummaryAsync(companyId.Value, scopedUnitIds, ct);
            attendanceSummary = await BuildAttendanceSummaryAsync(
                companyId.Value, scopedUnitIds, monthStart, monthEnd, ct);
        }

        // 5. Education metrics (SQL COUNT + 2 slim CSCA queries)
        DashboardEducationSummaryDto? educationSummary = null;
        if (includeEducation)
        {
            educationSummary = await BuildEducationSummaryAsync(companyId.Value, ct);
        }

        // 6. Fashion metrics (SQL COUNT + 2 slim inventory queries)
        DashboardFashionSummaryDto? fashionSummary = null;
        if (includeFashion)
        {
            var fashionBuId = activeBusinessUnits
                .FirstOrDefault(b => b.Code == "FASHION")?.Id
                ?? _currentUser.BusinessUnitId;
            fashionSummary = await BuildFashionSummaryAsync(companyId.Value, fashionBuId, ct);
        }

        return Result<DashboardSummaryDto>.Success(new DashboardSummaryDto(
            normalizedScope,
            activeYear,
            nowUtc,
            financeOverview,
            monthlyCashFlow,
            syncSummary,
            deadLetters,
            peopleSummary,
            attendanceSummary,
            educationSummary,
            fashionSummary));
    }

    private async Task<IReadOnlyList<DashboardMonthlyCashFlowDto>> BuildMonthlyCashFlowAsync(
        Guid companyId,
        int year,
        DateTime nowUtc,
        CancellationToken ct)
    {
        var vnYearStartUtc = new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-7);
        var vnYearEndUtc = new DateTime(year + 1, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-7);
        if (nowUtc < vnYearStartUtc)
            return BuildEmptyYearMonths();

        var unitId = _currentUser.BusinessUnitId;
        var query = _db.FinanceTransactions
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId
                && x.TransactionDate >= vnYearStartUtc
                && x.TransactionDate < vnYearEndUtc
                && x.TransactionDate <= nowUtc);

        if (unitId.HasValue)
            query = query.Where(x => x.BusinessUnitId == unitId.Value);

        // Group by UTC calendar day + (Hour >= 17) so UTC+7 month boundaries are 100% exact
        // while keeping SQL translation portable across PostgreSQL and EF InMemory.
        var dailyBuckets = await query
            .GroupBy(x => new
            {
                x.TransactionDate.Year,
                x.TransactionDate.Month,
                x.TransactionDate.Day,
                IsNextVnDay = x.TransactionDate.Hour >= 17,
                x.TransactionType
            })
            .Select(g => new
            {
                g.Key.Year,
                g.Key.Month,
                g.Key.Day,
                g.Key.IsNextVnDay,
                g.Key.TransactionType,
                Total = g.Sum(x => x.Amount)
            })
            .ToListAsync(ct);

        var inflows = new decimal[13];
        var outflows = new decimal[13];
        foreach (var bucket in dailyBuckets)
        {
            var vnDate = new DateOnly(bucket.Year, bucket.Month, bucket.Day);
            if (bucket.IsNextVnDay)
                vnDate = vnDate.AddDays(1);
            if (vnDate.Year != year)
                continue;

            if (bucket.TransactionType == TransactionType.Income)
                inflows[vnDate.Month] += Math.Max(0m, bucket.Total);
            else if (bucket.TransactionType == TransactionType.Expense)
                outflows[vnDate.Month] += Math.Max(0m, bucket.Total);
        }

        var result = new DashboardMonthlyCashFlowDto[12];
        for (var m = 1; m <= 12; m++)
            result[m - 1] = new DashboardMonthlyCashFlowDto(m, inflows[m], outflows[m]);
        return result;
    }

    private async Task<DashboardPeopleSummaryDto> BuildPeopleSummaryAsync(
        Guid companyId,
        List<Guid>? scopedUnitIds,
        CancellationToken ct)
    {
        if (scopedUnitIds is { Count: 0 })
            return new DashboardPeopleSummaryDto(0, 0);

        var query = _db.Employees
            .AsNoTracking()
            .Where(e => !e.IsDeleted && e.CompanyId == companyId);

        if (scopedUnitIds != null)
            query = query.Where(e => e.BusinessUnitId.HasValue && scopedUnitIds.Contains(e.BusinessUnitId.Value));

        var statusCounts = await query
            .GroupBy(e => e.Status.ToUpper())
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var total = statusCounts.Sum(x => x.Count);
        var active = statusCounts.Where(x => x.Status == "ACTIVE").Sum(x => x.Count);
        return new DashboardPeopleSummaryDto(total, active);
    }

    private async Task<AttendanceSummaryDto> BuildAttendanceSummaryAsync(
        Guid companyId,
        List<Guid>? scopedUnitIds,
        DateOnly monthStart,
        DateOnly monthEnd,
        CancellationToken ct)
    {
        if (scopedUnitIds is { Count: 0 })
            return new AttendanceSummaryDto(0, 0, 0, 0, 0, 0m);

        var query = _db.AttendanceRecords
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.Date >= monthStart && a.Date <= monthEnd);

        if (scopedUnitIds != null)
            query = query.Where(a => a.Employee.BusinessUnitId.HasValue && scopedUnitIds.Contains(a.Employee.BusinessUnitId.Value));

        var grouped = await query
            .GroupBy(a => a.Status)
            .Select(g => new { Status = g.Key, Count = g.Count(), WorkHours = g.Sum(x => x.WorkHours) })
            .ToListAsync(ct);

        var total = grouped.Sum(x => x.Count);
        var present = grouped.FirstOrDefault(x => x.Status == "Present")?.Count ?? 0;
        var late = grouped.FirstOrDefault(x => x.Status == "Late")?.Count ?? 0;
        var absent = grouped.FirstOrDefault(x => x.Status == "Absent")?.Count ?? 0;
        var leave = grouped.FirstOrDefault(x => x.Status == "Leave")?.Count ?? 0;
        var totalHours = grouped.Sum(x => x.WorkHours);
        return new AttendanceSummaryDto(total, present, late, absent, leave, totalHours);
    }

    private async Task<DashboardEducationSummaryDto> BuildEducationSummaryAsync(
        Guid companyId,
        CancellationToken ct)
    {
        int? coursesCount = _currentUser.HasPermission(Permissions.CoursesView)
            ? await _db.Courses.AsNoTracking().CountAsync(c => c.CompanyId == companyId && !c.IsDeleted, ct)
            : null;

        int? questionsCount = _currentUser.HasPermission(Permissions.QuestionsView)
            ? await _db.Questions.AsNoTracking().CountAsync(q => q.QuestionBank.CompanyId == companyId, ct)
            : null;

        int? customersCount = _currentUser.HasPermission(Permissions.EdTechCustomersView)
            ? await _db.EdTechCustomers.AsNoTracking().CountAsync(c => c.CompanyId == companyId, ct)
            : null;

        DashboardCscaClassesSummaryDto? classesSummary = null;
        if (_currentUser.HasPermission(Permissions.CscaClassesView))
        {
            var classes = await _db.CscaClasses
                .AsNoTracking()
                .Where(c => !c.IsDeleted && c.CompanyId == companyId)
                .Select(c => new
                {
                    c.Id,
                    c.Name,
                    CourseTitle = c.Course != null ? c.Course.Title : string.Empty,
                    c.IsTrial,
                    c.TuitionFee
                })
                .ToListAsync(ct);

            var studentAggregates = classes.Count == 0
                ? new Dictionary<Guid, StudentClassAggregate>()
                : await _db.CscaClassStudents
                    .AsNoTracking()
                    .Where(s => !s.Class.IsDeleted && s.Class.CompanyId == companyId)
                    .GroupBy(s => s.ClassId)
                    .Select(g => new StudentClassAggregate(
                        g.Key,
                        g.Count(),
                        g.Sum(s => s.DiscountAmount),
                        g.Sum(s => s.PaidAmount)))
                    .ToDictionaryAsync(x => x.ClassId, ct);

            var totalStudents = 0;
            var totalDebt = 0m;
            var classRows = new List<(string Name, string CourseTitle, int StudentCount)>(classes.Count);

            foreach (var cls in classes)
            {
                var agg = studentAggregates.GetValueOrDefault(cls.Id);
                var count = agg?.StudentCount ?? 0;
                totalStudents += count;
                if (!cls.IsTrial && cls.TuitionFee > 0m && agg is not null)
                {
                    var expected = (count * cls.TuitionFee) - agg.DiscountSum;
                    var debt = Math.Max(0m, expected - agg.PaidSum);
                    totalDebt += debt;
                }

                classRows.Add((cls.Name, cls.CourseTitle, count));
            }

            var topClasses = classRows
                .OrderByDescending(x => x.StudentCount)
                .Take(5)
                .Select(x => new DashboardRankPointDto(x.Name, x.StudentCount))
                .ToList();

            var studentsByCourse = classRows
                .GroupBy(x => x.CourseTitle)
                .Select(g => new DashboardMixPointDto(g.Key, g.Sum(x => Math.Max(0, x.StudentCount))))
                .Where(x => x.Count > 0)
                .OrderByDescending(x => x.Count)
                .ToList();

            classesSummary = new DashboardCscaClassesSummaryDto(
                classes.Count,
                totalStudents,
                totalDebt,
                topClasses,
                studentsByCourse);
        }

        return new DashboardEducationSummaryDto(coursesCount, questionsCount, customersCount, classesSummary);
    }

    private async Task<DashboardFashionSummaryDto> BuildFashionSummaryAsync(
        Guid companyId,
        Guid? fashionBusinessUnitId,
        CancellationToken ct)
    {
        var canViewProducts = _currentUser.HasPermission(Permissions.ProductsView);
        var canViewOrders = _currentUser.HasPermission(Permissions.OrdersView);

        int? productsCount = canViewProducts
            ? await _db.Products.AsNoTracking()
                .CountAsync(p => !p.IsDeleted && p.CompanyId == companyId && p.BusinessUnitId == fashionBusinessUnitId, ct)
            : null;

        int? ordersCount = canViewOrders
            ? await _db.SalesOrders.AsNoTracking()
                .CountAsync(o => o.CompanyId == companyId && o.BusinessUnitId == fashionBusinessUnitId, ct)
            : null;

        DashboardFashionInventorySummaryDto? inventorySummary = null;
        if (canViewProducts)
        {
            var variants = await _db.ProductVariants
                .AsNoTracking()
                .Where(v => v.IsActive
                    && v.Product.IsActive
                    && !v.Product.IsDeleted
                    && v.Product.CompanyId == companyId
                    && v.Product.BusinessUnitId == fashionBusinessUnitId)
                .Select(v => new
                {
                    v.Id,
                    v.Sku,
                    ProductName = v.Product.Name
                })
                .ToListAsync(ct);

            var stockByVariant = variants.Count == 0
                ? new Dictionary<Guid, int>()
                : await _db.InventoryBalances
                    .AsNoTracking()
                    .Where(b => b.CompanyId == companyId
                        && b.ProductVariant.IsActive
                        && b.ProductVariant.Product.IsActive
                        && !b.ProductVariant.Product.IsDeleted
                        && b.ProductVariant.Product.BusinessUnitId == fashionBusinessUnitId)
                    .GroupBy(b => b.ProductVariantId)
                    .Select(g => new { VariantId = g.Key, OnHand = g.Sum(b => b.OnHandQuantity) })
                    .ToDictionaryAsync(x => x.VariantId, x => x.OnHand, ct);

            var totalStock = 0;
            var outOfStockCount = 0;
            var skuRows = new List<(string Sku, string ProductName, int OnHand)>(variants.Count);

            foreach (var v in variants)
            {
                var onHand = stockByVariant.GetValueOrDefault(v.Id, 0);
                if (onHand > 0)
                    totalStock += onHand;
                else
                    outOfStockCount++;

                skuRows.Add((v.Sku, v.ProductName, onHand));
            }

            var topSkus = skuRows
                .OrderByDescending(x => x.OnHand)
                .Take(5)
                .Select(x => new DashboardRankPointDto(x.Sku, x.OnHand))
                .ToList();

            var stockByProduct = skuRows
                .GroupBy(x => x.ProductName)
                .Select(g => new DashboardMixPointDto(g.Key, g.Sum(x => Math.Max(0, x.OnHand))))
                .Where(x => x.Count > 0)
                .OrderByDescending(x => x.Count)
                .ToList();

            inventorySummary = new DashboardFashionInventorySummaryDto(
                variants.Count,
                totalStock,
                outOfStockCount,
                topSkus,
                stockByProduct);
        }

        return new DashboardFashionSummaryDto(productsCount, ordersCount, inventorySummary);
    }

    private List<Guid>? ResolveScopedBusinessUnitIds(
        IReadOnlyList<BusinessUnitMeta> activeBusinessUnits,
        string normalizedScope)
    {
        List<Guid>? requestedScope = normalizedScope switch
        {
            FashionScope => activeBusinessUnits
                .Where(b => b.Code == "FASHION")
                .Select(b => b.Id)
                .ToList(),
            EducationScope => activeBusinessUnits
                .Where(b => b.Code is "EDTECH" or "CSCA" or "INTERVIEW")
                .Select(b => b.Id)
                .ToList(),
            _ => null
        };

        if (_currentUser.HasPermission(Permissions.UsersManage))
            return requestedScope;

        if (_currentUser.BusinessUnitId is not { } currentUnitId || currentUnitId == Guid.Empty)
            return requestedScope;

        var isActiveUnit = activeBusinessUnits.Any(b => b.Id == currentUnitId);
        if (!isActiveUnit)
            return [];

        if (requestedScope is null)
            return [currentUnitId];

        return requestedScope.Contains(currentUnitId) ? [currentUnitId] : [];
    }

    private async Task<Guid?> ResolveCompanyIdAsync(CancellationToken ct)
    {
        if (_currentUser.CompanyId is { } companyId && companyId != Guid.Empty)
            return companyId;

        var companyIds = await _db.Companies
            .AsNoTracking()
            .Select(x => x.Id)
            .Take(2)
            .ToListAsync(ct);

        return companyIds.Count == 1 ? companyIds[0] : null;
    }

    private static string NormalizeScope(string? scope) => scope?.Trim().ToLowerInvariant() switch
    {
        EducationScope => EducationScope,
        FashionScope => FashionScope,
        _ => CompanyScope
    };

    private static DashboardMonthlyCashFlowDto[] BuildEmptyYearMonths()
    {
        var months = new DashboardMonthlyCashFlowDto[12];
        for (var m = 1; m <= 12; m++)
            months[m - 1] = new DashboardMonthlyCashFlowDto(m, 0m, 0m);
        return months;
    }

    private sealed record BusinessUnitMeta(Guid Id, string Code);
    private sealed record StudentClassAggregate(Guid ClassId, int StudentCount, decimal DiscountSum, decimal PaidSum);
}
