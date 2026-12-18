using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Finance.Services;
using InternalManagement.Application.Features.HrPayroll.DTOs;
using InternalManagement.Application.Features.HrPayroll.Services;
using InternalManagement.Application.Features.Integration.Interfaces;
using InternalManagement.Application.Features.Integration.Models;
using InternalManagement.Domain.Entities.HrPayroll;
using InternalManagement.Domain.Entities.CscaInterview;
using InternalManagement.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace InternalManagement.Infrastructure.Services;

public sealed class CscaTeacherCostSnapshotService : ICscaTeacherCostSnapshotService
{
    private const string SourceSystem = "CSCA_COURSE";
    private static readonly string[] SettlementStatuses = ["pending", "processing", "partial", "paid", "hold"];
    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly ICscaCourseLmsClient _lmsClient;
    private readonly ILogger<CscaTeacherCostSnapshotService> _logger;
    private readonly ILmsOutboxDispatcher? _lmsOutboxDispatcher;

    public CscaTeacherCostSnapshotService(
        IApplicationDbContext db,
        ICurrentUserService currentUser,
        ICscaCourseLmsClient lmsClient,
        ILogger<CscaTeacherCostSnapshotService> logger,
        ILmsOutboxDispatcher? lmsOutboxDispatcher = null)
    {
        _db = db;
        _currentUser = currentUser;
        _lmsClient = lmsClient;
        _logger = logger;
        _lmsOutboxDispatcher = lmsOutboxDispatcher;
    }

    public async Task<Result<CscaTeacherCostSyncResultDto>> SyncAsync(
        SyncCscaTeacherCostsRequest request,
        CancellationToken ct)
    {
        var validation = ValidatePeriod(request.From, request.To);
        if (validation != null)
            return Result<CscaTeacherCostSyncResultDto>.Failure(validation);

        var companyId = await GetCompanyIdAsync(ct);
        if (companyId == Guid.Empty)
            return Result<CscaTeacherCostSyncResultDto>.Failure("Không xác định được công ty để đồng bộ chi phí giảng viên.");

        await TryDispatchLmsOutboxAsync(ct);

        LmsTeacherCostReport report;
        var correlationId = Guid.NewGuid().ToString("N");
        try
        {
            report = await _lmsClient.QueryTeacherCostsAsync(
                new LmsTeacherCostQuery(
                    request.From,
                    request.To,
                    Normalize(request.CourseSourceId),
                    Normalize(request.ClassSourceId),
                    Normalize(request.TeacherSourceId),
                    request.IncludeProjected),
                new LmsOutboundRequestContext($"payroll-query:{correlationId}", correlationId),
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Unable to import CSCA Course teacher costs for company {CompanyId}", companyId);
            return Result<CscaTeacherCostSyncResultDto>.Failure(ex.Message);
        }

        if (!string.Equals(report.SourceSystem, SourceSystem, StringComparison.OrdinalIgnoreCase))
            return Result<CscaTeacherCostSyncResultDto>.Failure("Nguồn báo cáo lương không phải CSCA Course.");

        var companyEmployees = await _db.Employees.AsNoTracking()
            .Where(x => x.CompanyId == companyId && !x.IsDeleted)
            .Select(x => new
            {
                x.Id,
                x.EmployeeCode,
                x.Email,
                Username = x.User != null ? x.User.Username : null,
                x.PartTimeUnitRate,
                x.EmploymentType,
                x.PartTimeCalculationMethod
            })
            .ToListAsync(ct);

        var validEmployeeIds = companyEmployees.Select(x => x.Id).ToHashSet();
        var employeeByCode = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var employeeByEmail = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var employeeByUsername = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var employeeRatesById = new Dictionary<Guid, (decimal? Rate, EmploymentType Type, PartTimeCalculationMethod? Method)>();
        foreach (var emp in companyEmployees)
        {
            employeeRatesById[emp.Id] = (emp.PartTimeUnitRate, emp.EmploymentType, emp.PartTimeCalculationMethod);
            if (!string.IsNullOrWhiteSpace(emp.EmployeeCode))
                employeeByCode.TryAdd(emp.EmployeeCode.Trim(), emp.Id);
            if (!string.IsNullOrWhiteSpace(emp.Email))
                employeeByEmail.TryAdd(emp.Email.Trim(), emp.Id);
            if (!string.IsNullOrWhiteSpace(emp.Username))
                employeeByUsername.TryAdd(emp.Username.Trim(), emp.Id);
        }

        var employeeIdsToPushToWeb = new HashSet<Guid>();
        var employeeRatesToBackfill = new Dictionary<Guid, decimal>();
        foreach (var item in report.Items)
        {
            var matchedEmployeeId = ResolveEmployeeId(
                item,
                validEmployeeIds,
                employeeByCode,
                employeeByEmail,
                employeeByUsername);
            if (!matchedEmployeeId.HasValue || !employeeRatesById.TryGetValue(matchedEmployeeId.Value, out var empMeta))
                continue;

            if (item.TeacherHourlyRate == 0m && (empMeta.Rate ?? 0m) > 0m)
            {
                employeeIdsToPushToWeb.Add(matchedEmployeeId.Value);
            }
            else if (item.TeacherHourlyRate is > 0m &&
                     empMeta.Type == EmploymentType.PART_TIME &&
                     empMeta.Method != PartTimeCalculationMethod.OUTPUT &&
                     (!empMeta.Rate.HasValue || empMeta.Rate <= 0m))
            {
                employeeRatesToBackfill[matchedEmployeeId.Value] = item.TeacherHourlyRate.Value;
            }
        }

        if (_lmsOutboxDispatcher is not null && employeeIdsToPushToWeb.Count > 0)
        {
            var queuedRateUpserts = await LmsTeacherRosterSync.QueueTeacherRateUpsertsAsync(
                _db,
                _currentUser,
                companyId,
                employeeIdsToPushToWeb,
                correlationId,
                ct);
            if (queuedRateUpserts > 0)
            {
                await _db.SaveChangesAsync(ct);
                await TryDispatchLmsOutboxAsync(ct);
                try
                {
                    var reconciledReport = await _lmsClient.QueryTeacherCostsAsync(
                        new LmsTeacherCostQuery(
                            request.From,
                            request.To,
                            Normalize(request.CourseSourceId),
                            Normalize(request.ClassSourceId),
                            Normalize(request.TeacherSourceId),
                            request.IncludeProjected),
                        new LmsOutboundRequestContext($"payroll-query:{correlationId}:reconciled", correlationId),
                        ct);
                    if (string.Equals(reconciledReport.SourceSystem, SourceSystem, StringComparison.OrdinalIgnoreCase))
                        report = reconciledReport;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Re-querying CSCA Course teacher costs after syncing teacher rates failed; using initial report.");
                }
            }
        }

        if (employeeRatesToBackfill.Count > 0)
        {
            var targetIds = employeeRatesToBackfill.Keys.ToList();
            var trackedEmployees = await _db.Employees
                .Where(x => x.CompanyId == companyId && !x.IsDeleted && targetIds.Contains(x.Id))
                .ToListAsync(ct);
            var backfillNow = DateTime.UtcNow;
            var actor = _currentUser.Username ?? "System";
            foreach (var trackedEmp in trackedEmployees)
            {
                if ((!trackedEmp.PartTimeUnitRate.HasValue || trackedEmp.PartTimeUnitRate <= 0m) &&
                    employeeRatesToBackfill.TryGetValue(trackedEmp.Id, out var webRate))
                {
                    trackedEmp.PartTimeUnitRate = webRate;
                    trackedEmp.UpdatedAt = backfillNow;
                    trackedEmp.UpdatedBy = actor;
                }
            }
        }

        var scopeQuery = _db.CscaTeacherCostSnapshots
            .Where(x => x.CompanyId == companyId && x.SourceSystem == SourceSystem && x.IsCurrent);
        if (request.From.HasValue) scopeQuery = scopeQuery.Where(x => x.StartTime >= request.From.Value);
        if (request.To.HasValue) scopeQuery = scopeQuery.Where(x => x.StartTime < request.To.Value);
        if (!string.IsNullOrWhiteSpace(request.CourseSourceId))
            scopeQuery = scopeQuery.Where(x => x.CourseSourceId == request.CourseSourceId.Trim());
        if (!string.IsNullOrWhiteSpace(request.ClassSourceId))
            scopeQuery = scopeQuery.Where(x => x.ClassSourceId == request.ClassSourceId.Trim());
        if (!string.IsNullOrWhiteSpace(request.TeacherSourceId))
            scopeQuery = scopeQuery.Where(x => x.TeacherSourceId == request.TeacherSourceId.Trim());

        var existingScope = await scopeQuery.ToListAsync(ct);
        var affectedClassSourceIds = existingScope
            .Select(x => x.ClassSourceId)
            .Concat(report.Items.Select(x => x.ClassSourceId))
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        foreach (var stale in existingScope)
        {
            if (stale.SourceKey.StartsWith("manual:", StringComparison.OrdinalIgnoreCase))
                continue;
            stale.IsCurrent = false;
        }

        var keys = report.Items.Select(BuildSourceKey).Distinct(StringComparer.Ordinal).ToList();
        var existing = keys.Count == 0
            ? new List<CscaTeacherCostSnapshot>()
            : await _db.CscaTeacherCostSnapshots
                .Where(x => x.CompanyId == companyId && x.SourceSystem == SourceSystem && keys.Contains(x.SourceKey))
                .ToListAsync(ct);
        var byKey = existing.ToDictionary(x => x.SourceKey, StringComparer.Ordinal);

        var classSourceIds = report.Items
            .Select(x => x.ClassSourceId)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var classIds = classSourceIds
            .Select(ParseGuid)
            .Where(x => x.HasValue)
            .Select(x => x!.Value)
            .Distinct()
            .ToList();
        var classBusinessUnits = new Dictionary<string, Guid?>(StringComparer.OrdinalIgnoreCase);
        var cscaBusinessUnitId = await _db.BusinessUnits.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.Code == "CSCA" && x.IsActive)
            .Select(x => (Guid?)x.Id)
            .FirstOrDefaultAsync(ct);

        // LMS class IDs are often external mapping keys rather than the internal
        // CscaClass GUID; load mappings before querying CscaClasses so mapped
        // class IDs also resolve their actual BusinessUnitId.
        var mappings = classSourceIds.Count == 0
            ? []
            : await _db.ApplicationClassMaps.AsNoTracking()
                .Where(x => x.CompanyId == companyId && classSourceIds.Contains(x.ExternalClassId))
                .Select(x => new { x.ExternalClassId, x.CscaClassId })
                .ToListAsync(ct);
        var allClassIdsToLookup = classIds
            .Concat(mappings.Select(x => x.CscaClassId))
            .Distinct()
            .ToList();
        var classesById = allClassIdsToLookup.Count == 0
            ? new Dictionary<Guid, Guid?>()
            : await _db.CscaClasses.AsNoTracking()
                .Where(x => x.CompanyId == companyId && allClassIdsToLookup.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.BusinessUnitId, ct);
        foreach (var classId in allClassIdsToLookup)
        {
            var businessUnitId = classesById.GetValueOrDefault(classId) ?? cscaBusinessUnitId;
            classBusinessUnits[classId.ToString("D")] = businessUnitId;
            classBusinessUnits[classId.ToString("N")] = businessUnitId;
        }

        foreach (var mapping in mappings)
        {
            var businessUnitId = classesById.GetValueOrDefault(mapping.CscaClassId) ?? cscaBusinessUnitId;
            classBusinessUnits[mapping.ExternalClassId] = businessUnitId;
        }
        if (cscaBusinessUnitId.HasValue)
        {
            foreach (var sourceId in classSourceIds)
                classBusinessUnits.TryAdd(sourceId, cscaBusinessUnitId.Value);
        }

        var now = DateTime.UtcNow;
        var inserted = 0;
        var updated = 0;
        var unmappedTeachers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in report.Items)
        {
            var key = BuildSourceKey(item);
            if (!byKey.TryGetValue(key, out var entity))
            {
                entity = new CscaTeacherCostSnapshot
                {
                    Id = Guid.NewGuid(),
                    CompanyId = companyId,
                    SourceSystem = SourceSystem,
                    SourceKey = key
                };
                _db.CscaTeacherCostSnapshots.Add(entity);
                byKey[key] = entity;
                inserted++;
            }
            else
            {
                updated++;
            }

            var resolvedEmployeeId = ResolveEmployeeId(
                item,
                validEmployeeIds,
                employeeByCode,
                employeeByEmail,
                employeeByUsername);
            if (!resolvedEmployeeId.HasValue)
            {
                var label = !string.IsNullOrWhiteSpace(item.TeacherName)
                    ? $"{item.TeacherName} ({item.TeacherSourceId ?? item.TeacherUsername ?? $"LMS#{item.TeacherLmsId}"})"
                    : item.TeacherSourceId ?? item.TeacherUsername ?? $"LMS#{item.TeacherLmsId}";
                unmappedTeachers.Add(label);
            }

            Apply(entity, item, report.CalculatedAt, now, resolvedEmployeeId, classBusinessUnits);
        }

        await _db.SaveChangesAsync(ct);
        var syncedEmployeeIds = byKey.Values
            .Where(x => x.IsCurrent && x.EmployeeId.HasValue)
            .Select(x => x.EmployeeId!.Value)
            .Distinct()
            .ToList();
        var faceProjection = await CscaFaceAttendanceSyncHelper.ProjectDailyAttendanceAsync(
            _db,
            companyId,
            syncedEmployeeIds,
            request.From,
            request.To,
            ct);
        await RefreshClassProfitAllocationsAsync(companyId, affectedClassSourceIds, ct);
        var unmappedList = unmappedTeachers.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        return Result<CscaTeacherCostSyncResultDto>.Success(new(
            report.Items.Count,
            inserted,
            updated,
            report.CalculatedAt,
            now,
            unmappedList.Count,
            unmappedList,
            faceProjection.UpsertedDays));
    }

    public async Task<Result<CscaTeacherCostSummaryDto>> UpdateSettlementAsync(
        Guid employeeId,
        UpdateCscaTeacherSettlementRequest request,
        CancellationToken ct)
    {
        if (request.BonusAmount < 0 || request.DeductionAmount < 0)
            return Result<CscaTeacherCostSummaryDto>.Failure("Thưởng và khấu trừ không được âm.");

        var status = Normalize(request.PaymentStatus)?.ToLowerInvariant();
        if (status is null || !SettlementStatuses.Contains(status, StringComparer.Ordinal))
            return Result<CscaTeacherCostSummaryDto>.Failure("Trạng thái lương phải là pending, processing, paid hoặc hold.");
        if (request.Notes?.Length > 2000)
            return Result<CscaTeacherCostSummaryDto>.Failure("Ghi chú quyết toán không được vượt quá 2.000 ký tự.");
        var period = Normalize(request.Period) ?? "all";
        if (period.Length > 40)
            return Result<CscaTeacherCostSummaryDto>.Failure("Kỳ quyết toán không hợp lệ.");

        var companyId = await GetCompanyIdAsync(ct);
        var snapshot = await _db.CscaTeacherCostSnapshots.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.SourceSystem == SourceSystem
                && x.IsCurrent && x.EmployeeId == employeeId)
            .OrderByDescending(x => x.SourceUpdatedAt ?? x.SourceCalculatedAt)
            .FirstOrDefaultAsync(ct);
        if (snapshot is null)
            return Result<CscaTeacherCostSummaryDto>.Failure("Không tìm thấy bảng lương MolyCourse của giáo viên này.");

        var teacherSnapshots = await _db.CscaTeacherCostSnapshots.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.SourceSystem == SourceSystem && x.IsCurrent && x.EmployeeId == employeeId)
            .ToListAsync(ct);
        var activeFacts = teacherSnapshots
            .Where(x => !string.Equals(x.Status, "cancelled", StringComparison.OrdinalIgnoreCase) && !string.Equals(x.Status, "canceled", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var netEarnedWithAdjustment = Math.Max(0m, activeFacts.Sum(x => x.AccruedAmount) + request.BonusAmount - request.DeductionAmount);
        var localCashAndAdvancePaid = 0m;
        var openAdvancesOffset = 0m;
        if (_db is IFinanceDbContext financeDb)
        {
            localCashAndAdvancePaid = await financeDb.TeacherPayments.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.EmployeeId == employeeId)
                .SumAsync(x => x.Amount + x.AdvanceAppliedAmount, ct);
            openAdvancesOffset = await financeDb.TeacherAdvances.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.EmployeeId == employeeId && x.Status != "Cancelled")
                .SumAsync(x => x.Amount - x.ReturnedAmount - x.AppliedAmount, ct);
        }
        var effectivePaid = Math.Min(netEarnedWithAdjustment, localCashAndAdvancePaid + Math.Min(Math.Max(0m, openAdvancesOffset), Math.Max(0m, netEarnedWithAdjustment - localCashAndAdvancePaid)));
        var effectiveRemaining = Math.Max(0m, netEarnedWithAdjustment - effectivePaid);
        var syncedStatus = status;
        if (status != "hold" && localCashAndAdvancePaid > 0m)
            syncedStatus = effectiveRemaining == 0m ? "paid" : "partial";

        var correlationId = Guid.NewGuid().ToString("N");
        try
        {
            await _lmsClient.UpdateTeacherSettlementAsync(
                new LmsTeacherSettlementUpdate(
                    TeacherLmsId: snapshot.TeacherLmsId,
                    BonusAmount: request.BonusAmount,
                    DeductionAmount: request.DeductionAmount,
                    PaymentStatus: syncedStatus,
                    Notes: Normalize(request.Notes),
                    PaidAt: request.PaidAt,
                    Period: "all",
                    PaidAmount: effectivePaid,
                    AdvanceAppliedAmount: null,
                    RemainingAmount: effectiveRemaining,
                    SourceSystem: "internal_management",
                    SourceUpdatedAt: DateTime.UtcNow),
                new LmsOutboundRequestContext($"payroll-settlement:{correlationId}", correlationId),
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Unable to update CSCA Course teacher settlement for employee {EmployeeId}", employeeId);
            return Result<CscaTeacherCostSummaryDto>.Failure(ex.Message);
        }

        var synced = await SyncAsync(new SyncCscaTeacherCostsRequest(
            TeacherSourceId: snapshot.TeacherSourceId,
            IncludeProjected: true), ct);
        if (!synced.Succeeded)
            return Result<CscaTeacherCostSummaryDto>.Failure(
                $"MolyCourse đã cập nhật nhưng đồng bộ lại thất bại: {synced.Errors.FirstOrDefault()}");

        return await GetAsync(null, null, null, null, snapshot.TeacherSourceId, true, ct);
    }

    public async Task<Result<CscaTeacherCostSummaryDto>> GetAsync(
        DateTime? from,
        DateTime? to,
        string? courseSourceId,
        string? classSourceId,
        string? teacherSourceId,
        bool includeProjected,
        CancellationToken ct)
    {
        var validation = ValidatePeriod(from, to);
        if (validation != null)
            return Result<CscaTeacherCostSummaryDto>.Failure(validation);

        var companyId = await GetCompanyIdAsync(ct);
        var query = _db.CscaTeacherCostSnapshots.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.SourceSystem == SourceSystem && x.IsCurrent);
        if (from.HasValue) query = query.Where(x => x.StartTime >= from.Value);
        if (to.HasValue) query = query.Where(x => x.StartTime < to.Value);
        if (!string.IsNullOrWhiteSpace(courseSourceId)) query = query.Where(x => x.CourseSourceId == courseSourceId.Trim());
        if (!string.IsNullOrWhiteSpace(classSourceId)) query = query.Where(x => x.ClassSourceId == classSourceId.Trim());
        if (!string.IsNullOrWhiteSpace(teacherSourceId)) query = query.Where(x => x.TeacherSourceId == teacherSourceId.Trim());

        var rows = await query.OrderByDescending(x => x.StartTime).ToListAsync(ct);
        var teachers = rows.GroupBy(x => x.TeacherSourceId ?? $"lms:{x.TeacherLmsId}").ToList();
        var bonus = teachers.Sum(group => group.OrderByDescending(x => x.SourceUpdatedAt ?? x.SourceCalculatedAt).First().BonusAmount);
        var deduction = teachers.Sum(group => group.OrderByDescending(x => x.SourceUpdatedAt ?? x.SourceCalculatedAt).First().DeductionAmount);
        var accrued = rows.Sum(x => x.AccruedAmount);
        var projected = includeProjected ? rows.Sum(x => x.ProjectedAmount ?? 0) : 0;
        var netAccrued = teachers.Sum(group =>
        {
            var settlement = group.OrderByDescending(x => x.SourceUpdatedAt ?? x.SourceCalculatedAt).First();
            return Math.Max(0, group.Sum(x => x.AccruedAmount) + settlement.BonusAmount - settlement.DeductionAmount);
        });
        var classSummaries = rows
            .GroupBy(x => new
            {
                TeacherKey = x.TeacherSourceId ?? $"lms:{x.TeacherLmsId}",
                x.ClassSourceId
            })
            .Select(group => new CscaTeacherCostClassSummaryDto(
                group.Key.ClassSourceId,
                group.First().ClassTitle,
                group.First().CourseSourceId,
                group.First().CourseTitle,
                group.First().TeacherSourceId,
                group.First().TeacherLmsId,
                group.First().TeacherName,
                group.Count(),
                group.Count(x => x.IsCompleted),
                group.Sum(x => x.DurationHours),
                group.Where(x => x.IsCompleted).Sum(x => x.DurationHours),
                group.Sum(x => x.AccruedAmount),
                includeProjected ? group.Sum(x => x.ProjectedAmount ?? 0) : 0))
            .OrderBy(x => x.ClassTitle)
            .ThenBy(x => x.TeacherName)
            .ToList();

        return Result<CscaTeacherCostSummaryDto>.Success(new(
            rows.Count,
            teachers.Count,
            accrued,
            projected,
            bonus,
            deduction,
            netAccrued,
            rows.Count == 0 ? null : rows.Max(x => x.SyncedAt),
            rows.Select(Map).ToList(),
            classSummaries.Select(x => x.ClassSourceId).Distinct(StringComparer.Ordinal).Count(),
            accrued,
            projected,
            "teacher",
            "teacher",
            classSummaries));
    }

    private async Task<Guid> GetCompanyIdAsync(CancellationToken ct)
    {
        if (_currentUser.CompanyId is { } companyId && companyId != Guid.Empty) return companyId;
        return await _db.Companies.AsNoTracking()
            .Where(x => x.Code == "MOLI")
            .Select(x => x.Id)
            .FirstOrDefaultAsync(ct);
    }

    private static Guid? ResolveEmployeeId(
        LmsTeacherCostItem item,
        HashSet<Guid> validEmployeeIds,
        Dictionary<string, Guid> employeeByCode,
        Dictionary<string, Guid> employeeByEmail,
        Dictionary<string, Guid> employeeByUsername)
    {
        var teacherSourceId = Normalize(item.TeacherSourceId);
        if (teacherSourceId is not null)
        {
            var parsedGuid = ParseGuid(teacherSourceId);
            if (parsedGuid.HasValue && validEmployeeIds.Contains(parsedGuid.Value))
                return parsedGuid.Value;

            if (employeeByCode.TryGetValue(teacherSourceId, out var byCode))
                return byCode;

            if (employeeByEmail.TryGetValue(teacherSourceId, out var byEmail))
                return byEmail;

            if (employeeByUsername.TryGetValue(teacherSourceId, out var byUser))
                return byUser;
        }

        var teacherCode = Normalize(item.TeacherCode);
        if (teacherCode is not null && employeeByCode.TryGetValue(teacherCode, out var byExplicitCode))
            return byExplicitCode;

        var teacherEmail = Normalize(item.TeacherEmail);
        if (teacherEmail is not null && employeeByEmail.TryGetValue(teacherEmail, out var byExplicitEmail))
            return byExplicitEmail;

        var teacherUsername = Normalize(item.TeacherUsername);
        if (teacherUsername is not null)
        {
            if (employeeByUsername.TryGetValue(teacherUsername, out var byUsername))
                return byUsername;
            if (employeeByEmail.TryGetValue(teacherUsername, out var byEmail))
                return byEmail;
            if (employeeByCode.TryGetValue(teacherUsername, out var byCode))
                return byCode;
        }

        return null;
    }

    private static void Apply(
        CscaTeacherCostSnapshot entity,
        LmsTeacherCostItem item,
        DateTime calculatedAt,
        DateTime syncedAt,
        Guid? resolvedEmployeeId,
        Dictionary<string, Guid?> classBusinessUnits)
    {
        var classId = ParseGuid(item.ClassSourceId);
        entity.EmployeeId = resolvedEmployeeId;
        entity.BusinessUnitId = classBusinessUnits.TryGetValue(item.ClassSourceId, out var unitId)
            ? unitId
            : classId.HasValue && classBusinessUnits.TryGetValue(classId.Value.ToString("D"), out unitId)
                ? unitId
                : null;
        entity.TeacherSourceId = Normalize(item.TeacherSourceId);
        entity.TeacherLmsId = item.TeacherLmsId;
        entity.TeacherName = item.TeacherName;
        entity.TeacherUsername = Normalize(item.TeacherUsername);
        entity.CourseSourceId = Normalize(item.CourseSourceId);
        entity.CourseTitle = Normalize(item.CourseTitle);
        entity.ClassSourceId = item.ClassSourceId;
        entity.ClassLmsId = item.ClassLmsId;
        entity.ClassTitle = item.ClassTitle;
        entity.TeachingRole = item.TeachingRole;
        entity.SessionSourceId = item.SessionSourceId;
        entity.SessionLmsId = item.SessionLmsId;
        entity.SessionTitle = Normalize(item.SessionTitle);
        entity.StartTime = item.StartTime;
        entity.EndTime = item.EndTime;
        entity.Status = item.Status;
        entity.IsCompleted = item.IsCompleted;
        entity.DurationHours = item.DurationHours;
        entity.EffectiveHourlyRate = item.EffectiveHourlyRate;
        entity.AccruedAmount = item.AccruedAmount;
        // A query may deliberately omit projections; do not erase a projection
        // captured by an earlier full sync in that case.
        entity.ProjectedAmount = item.ProjectedAmount ?? entity.ProjectedAmount;
        entity.BonusAmount = item.BonusAmount;
        entity.DeductionAmount = item.DeductionAmount;
        entity.PaymentStatus = item.PaymentStatus;
        var isFullyPaidStatus = string.Equals(item.PaymentStatus, "paid", StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.PaymentStatus, "settled", StringComparison.OrdinalIgnoreCase);
        entity.PaidAt = isFullyPaidStatus ? item.PaidAt : null;
        entity.SourceUpdatedAt = item.SourceUpdatedAt;
        entity.SourceCalculatedAt = calculatedAt;
        entity.SyncedAt = syncedAt;
        entity.IsCurrent = true;
        entity.IsPayable = item.IsPayable ?? true;
        entity.CustomAmount = item.CustomAmount;
        entity.SessionOverrideNote = Normalize(item.SessionOverrideNote);
        entity.SettlementNotes = Normalize(item.SettlementNotes);
        entity.SalaryVisibleToTeacher = item.SalaryVisibleToTeacher ?? entity.SalaryVisibleToTeacher;
        entity.ActualDurationMinutes = item.ActualDurationMinutes;
        if (item.Attendance is { } attendance)
        {
            entity.AttendanceRequired = attendance.Required;
            entity.CheckInAt = attendance.CheckInAt;
            entity.CheckInStatus = Normalize(attendance.CheckInStatus);
            entity.LateMinutes = attendance.LateMinutes;
            entity.CheckInLivenessScore = attendance.CheckInLivenessScore;
            entity.CheckInFaceSimilarity = attendance.CheckInFaceSimilarity;
            entity.CheckInProvider = Normalize(attendance.CheckInProvider);
            entity.CheckOutAt = attendance.CheckOutAt;
            entity.CheckOutStatus = Normalize(attendance.CheckOutStatus);
            entity.EarlyLeaveMinutes = attendance.EarlyLeaveMinutes;
            entity.CheckOutLivenessScore = attendance.CheckOutLivenessScore;
            entity.CheckOutFaceSimilarity = attendance.CheckOutFaceSimilarity;
            entity.CheckOutProvider = Normalize(attendance.CheckOutProvider);
            entity.PayrollEligible = attendance.PayrollEligible;
            entity.AdminOverrideStatus = Normalize(attendance.AdminOverrideStatus);
            entity.AdminOverrideNote = Normalize(attendance.AdminOverrideNote);
        }
        else
        {
            entity.AttendanceRequired = null;
            entity.CheckInAt = null;
            entity.CheckInStatus = null;
            entity.LateMinutes = null;
            entity.CheckInLivenessScore = null;
            entity.CheckInFaceSimilarity = null;
            entity.CheckInProvider = null;
            entity.CheckOutAt = null;
            entity.CheckOutStatus = null;
            entity.EarlyLeaveMinutes = null;
            entity.CheckOutLivenessScore = null;
            entity.CheckOutFaceSimilarity = null;
            entity.CheckOutProvider = null;
            entity.PayrollEligible = null;
            entity.AdminOverrideStatus = null;
            entity.AdminOverrideNote = null;
        }
    }

    private static CscaTeacherCostSnapshotDto Map(CscaTeacherCostSnapshot x) => new(
        x.Id, x.EmployeeId, x.TeacherSourceId, x.TeacherLmsId, x.TeacherName,
        x.CourseSourceId, x.CourseTitle, x.ClassSourceId, x.ClassTitle,
        x.SessionSourceId, x.SessionTitle, x.StartTime, x.EndTime, x.Status,
        x.IsCompleted, x.DurationHours, x.EffectiveHourlyRate, x.AccruedAmount,
        x.ProjectedAmount, x.BonusAmount, x.DeductionAmount, x.PaymentStatus,
        x.PaidAt, x.SourceUpdatedAt, x.SyncedAt,
        x.ActualDurationMinutes, x.AttendanceRequired, x.CheckInAt, x.CheckInStatus,
        x.LateMinutes, x.CheckOutAt, x.CheckOutStatus, x.EarlyLeaveMinutes,
        x.PayrollEligible, x.AdminOverrideStatus, x.AdminOverrideNote,
        x.CheckInLivenessScore, x.CheckInFaceSimilarity, x.CheckInProvider,
        x.CheckOutLivenessScore, x.CheckOutFaceSimilarity, x.CheckOutProvider);

    private static string BuildSourceKey(LmsTeacherCostItem item) =>
        $"{item.TeacherLmsId}:{item.ClassLmsId}:{item.SessionLmsId}";

    private static Guid? ParseGuid(string? value) => Guid.TryParse(value, out var id) ? id : null;
    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? ValidatePeriod(DateTime? from, DateTime? to)
    {
        if (from.HasValue && to.HasValue && to.Value <= from.Value)
            return "Ngày kết thúc phải sau ngày bắt đầu.";
        if (from.HasValue && to.HasValue && to.Value - from.Value > TimeSpan.FromDays(366))
            return "Khoảng đồng bộ chi phí giảng viên không được vượt quá 366 ngày.";
        return null;
    }

    private async Task RefreshClassProfitAllocationsAsync(
        Guid companyId,
        IReadOnlyCollection<string> requestedSourceIds,
        CancellationToken ct)
    {
        var sourceIds = requestedSourceIds.Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.Ordinal).ToList();
        if (sourceIds.Count == 0) return;

        var mappings = await _db.ApplicationClassMaps.AsNoTracking()
            .Where(x => x.CompanyId == companyId && sourceIds.Contains(x.ExternalClassId))
            .Select(x => new { x.CscaClassId, x.ExternalClassId })
            .ToListAsync(ct);
        var sourceToClass = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var mapping in mappings)
        {
            sourceToClass[mapping.ExternalClassId] = mapping.CscaClassId;
            sourceToClass[mapping.CscaClassId.ToString("N")] = mapping.CscaClassId;
            sourceToClass[mapping.CscaClassId.ToString("D")] = mapping.CscaClassId;
        }
        foreach (var sourceId in sourceIds)
        {
            if (Guid.TryParse(sourceId, out var classId))
            {
                sourceToClass[sourceId] = classId;
                sourceToClass[classId.ToString("N")] = classId;
                sourceToClass[classId.ToString("D")] = classId;
            }
        }

        var classIds = sourceToClass.Values.Distinct().ToList();
        if (classIds.Count == 0) return;
        var mappedClassSourceIds = sourceToClass.Where(x => classIds.Contains(x.Value)).Select(x => x.Key).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var expenses = await _db.CscaTeacherCostSnapshots.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.SourceSystem == SourceSystem && x.IsCurrent && mappedClassSourceIds.Contains(x.ClassSourceId))
            .GroupBy(x => x.ClassSourceId)
            .Select(x => new { SourceId = x.Key, Amount = x.Sum(row => row.AccruedAmount) })
            .ToDictionaryAsync(x => x.SourceId, x => x.Amount, StringComparer.OrdinalIgnoreCase, ct);
        var classes = await _db.CscaClasses
            .Include(x => x.Students)
            .Where(x => x.CompanyId == companyId && classIds.Contains(x.Id))
            .ToListAsync(ct);
        var allocations = await _db.ProfitAllocations
            .Where(x => x.CompanyId == companyId && x.ReferenceType == "CscaClass" && classIds.Contains(x.ReferenceId))
            .ToDictionaryAsync(x => x.ReferenceId, ct);

        foreach (var cls in classes)
        {
            var classSources = sourceToClass.Where(x => x.Value == cls.Id).Select(x => x.Key);
            var expense = classSources.Sum(source => expenses.GetValueOrDefault(source));
            if (!allocations.TryGetValue(cls.Id, out var allocation))
            {
                allocation = new ProfitAllocation
                {
                    CompanyId = cls.CompanyId,
                    BusinessUnitId = cls.BusinessUnitId,
                    ReferenceType = "CscaClass",
                    ReferenceId = cls.Id
                };
                _db.ProfitAllocations.Add(allocation);
            }
            allocation.IncomeAmount = cls.Students.Sum(x => x.PaidAmount);
            allocation.ExpenseAmount = expense;
            allocation.AllocatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync(ct);
    }

    private async Task TryDispatchLmsOutboxAsync(CancellationToken ct)
    {
        if (_lmsOutboxDispatcher is null)
            return;
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
            await _lmsOutboxDispatcher.DispatchPendingAsync(10, timeoutCts.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Best-effort LMS outbox dispatch before teacher payroll sync failed; continuing with remote state.");
        }
    }
}
