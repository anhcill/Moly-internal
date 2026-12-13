using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.CscaInterview.DTOs;
using InternalManagement.Application.Features.CscaInterview.Services;
using InternalManagement.Domain.Entities.CscaInterview;
using InternalManagement.Domain.Entities.EdTech;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Services;

public sealed class MolyVipSyncService : IMolyVipSyncService
{
    private readonly ICscaDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly IMolyStudioVipClient _molyClient;
    private readonly ILogger<MolyVipSyncService> _logger;

    public MolyVipSyncService(
        ICscaDbContext db,
        ICurrentUserService currentUser,
        IMolyStudioVipClient molyClient,
        ILogger<MolyVipSyncService> logger)
    {
        _db = db;
        _currentUser = currentUser;
        _molyClient = molyClient;
        _logger = logger;
    }

    public async Task<MolyVipCatalogDto> GetCatalogAndSyncSubjectsAsync(CancellationToken ct = default)
    {
        var (companyId, businessUnitId) = await GetContextAsync(ct);
        var catalog = await _molyClient.GetCatalogAsync(ct);

        var syncedCount = 0;
        var subjects = catalog.Subjects.Count > 0 ? catalog.Subjects : BuildFallbackSubjects();
        if (catalog.Connected && catalog.Subjects.Count > 0)
        {
            syncedCount = await SyncSubjectsToLocalDbAsync(companyId, businessUnitId, catalog.Subjects, ct);
        }

        var classes = await LoadScopedClassesAsync(companyId, businessUnitId, ct);
        var now = DateTime.UtcNow;
        var classOverviews = classes.Select(c => BuildClassOverview(c, now, null)).ToList();

        return new MolyVipCatalogDto
        {
            Connected = catalog.Connected,
            ConnectionMessage = catalog.Message,
            Subjects = subjects,
            Packages = catalog.Packages,
            Classes = classOverviews,
            SyncedSubjectsCount = syncedCount
        };
    }

    public async Task<MolyVipLiveStudentsResponseDto> GetLiveStudentsWorkspaceAsync(
        MolyVipLiveStudentsQuery query, CancellationToken ct = default)
    {
        var (companyId, businessUnitId) = await GetContextAsync(ct);
        var catalogTask = _molyClient.GetCatalogAsync(ct);
        var classes = await LoadScopedClassesAsync(companyId, businessUnitId, ct);
        var catalog = await catalogTask;

        var subjects = catalog.Subjects.Count > 0 ? catalog.Subjects : BuildFallbackSubjects();
        if (catalog.Connected && catalog.Subjects.Count > 0)
        {
            await SyncSubjectsToLocalDbAsync(companyId, businessUnitId, catalog.Subjects, ct);
        }
        var now = DateTime.UtcNow;

        // Filter classes by ClassType & Trial & Lifecycle
        var matchingClasses = classes.Where(c =>
        {
            if (!MatchesClassType(c, query.ClassTypeFilter)) return false;
            if (!query.IncludeTrial && MolySubjectClassifier.IsTrialEffective(c)) return false;
            var (lifecycle, _) = MolySubjectClassifier.EvaluateClassLifecycle(c.Status, c.EndDate, now);
            if (!query.IncludeEndedClasses && lifecycle == "Ended") return false;
            if (!string.Equals(query.ClassLifecycleFilter, "ALL", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(lifecycle, query.ClassLifecycleFilter, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (!string.IsNullOrWhiteSpace(query.Batch)
                && !string.Equals(c.Batch, query.Batch.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (query.ClassId.HasValue && c.Id != query.ClassId.Value)
                return false;
            return true;
        }).ToList();

        var missingEmailCount = 0;
        var emailGroups = new Dictionary<string, List<(CscaClass Class, CscaClassStudent Student)>>(StringComparer.OrdinalIgnoreCase);

        foreach (var cls in matchingClasses)
        {
            foreach (var student in cls.Students)
            {
                if (!MatchesPaymentFilter(student.PaymentStatus, query.PaymentFilter))
                    continue;

                var normalizedEmail = NormalizeEmail(student.Email);
                if (normalizedEmail is null)
                {
                    missingEmailCount++;
                    continue;
                }

                if (!emailGroups.TryGetValue(normalizedEmail, out var list))
                {
                    list = [];
                    emailGroups[normalizedEmail] = list;
                }
                list.Add((cls, student));
            }
        }

        // Lookup real-time VIP status on CSCA-MOLI.STUDIO
        var lookupMap = new Dictionary<string, MolyStudioLookupUser>(StringComparer.OrdinalIgnoreCase);
        var connected = catalog.Connected;
        var connectionMessage = catalog.Message;

        if (connected && emailGroups.Count > 0)
        {
            try
            {
                var lookupResults = await _molyClient.LookupEmailsAsync(emailGroups.Keys.ToList(), ct);
                foreach (var item in lookupResults)
                {
                    lookupMap[item.EmailNormalized] = item;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                _logger.LogWarning(ex, "Lookup VIP status on CSCA-MOLI.STUDIO failed");
                connected = false;
                connectionMessage = $"Không thể đối chiếu trạng thái VIP trên Moly Studio: {ex.Message}";
            }
        }

        var allStudents = new List<MolyVipLiveStudentDto>();
        foreach (var (emailNorm, rows) in emailGroups)
        {
            lookupMap.TryGetValue(emailNorm, out var moly);
            var dto = BuildLiveStudentDto(emailNorm, rows, moly, now);
            allStudents.Add(dto);
        }

        // Class overviews enriched with pending-approval & covered counts
        var studentByEmail = allStudents.ToDictionary(s => s.Email.ToLowerInvariant(), s => s);
        var classOverviews = classes
            .Where(c => MatchesClassType(c, query.ClassTypeFilter) && (query.IncludeTrial || !MolySubjectClassifier.IsTrialEffective(c)))
            .Select(c => BuildClassOverview(c, now, studentByEmail))
            .OrderBy(c => c.LifecycleStatus switch { "EndingSoon" => 0, "Active" => 1, "NoEndDate" => 2, _ => 3 })
            .ThenByDescending(c => c.EligiblePendingApprovalCount)
            .ThenBy(c => c.Code)
            .ToList();

        // Compute KPI summary BEFORE search / sync-status / subject sub-filtering
        var summary = new MolyVipWorkspaceSummaryDto
        {
            TotalStudents = allStudents.Count,
            NeedsApprovalCount = allStudents.Count(s => s.SyncStatus is "NeedsGrant" or "MissingSubjects" or "NeedsPending" or "Expired"),
            MissingSubjectsCount = allStudents.Count(s => s.SyncStatus == "MissingSubjects"),
            NeedsPendingAccountCount = allStudents.Count(s => s.SyncStatus == "NeedsPending"),
            PendingWaitingCount = allStudents.Count(s => s.SyncStatus == "PendingCreated"),
            CoveredCount = allStudents.Count(s => s.SyncStatus == "Covered"),
            UnmappedClassCount = classOverviews.Count(c => string.IsNullOrWhiteSpace(c.MolySubjectCode)),
            EndingSoonClassCount = classOverviews.Count(c => c.LifecycleStatus == "EndingSoon"),
            EndedClassCount = classOverviews.Count(c => c.LifecycleStatus == "Ended"),
            StudentsMissingEmailCount = missingEmailCount
        };

        // Apply final filters (Search, SubjectCode, SyncStatus)
        IEnumerable<MolyVipLiveStudentDto> filtered = allStudents;
        if (!string.IsNullOrWhiteSpace(query.SubjectCode) && !string.Equals(query.SubjectCode, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var targetSubject = query.SubjectCode.Trim().ToUpperInvariant();
            filtered = filtered.Where(s => s.RequiredSubjects.Contains(targetSubject, StringComparer.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query.SyncStatus) && !string.Equals(query.SyncStatus, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            filtered = query.SyncStatus switch
            {
                "NeedsAction" => filtered.Where(s => s.SyncStatus is "NeedsGrant" or "MissingSubjects" or "NeedsPending" or "Expired"),
                _ => filtered.Where(s => string.Equals(s.SyncStatus, query.SyncStatus, StringComparison.OrdinalIgnoreCase))
            };
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            filtered = filtered.Where(s =>
                s.StudentName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || s.Email.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (s.PhoneNumber?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                || (s.StudentCode?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                || s.Enrollments.Any(e =>
                    e.ClassCode.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || e.ClassName.Contains(term, StringComparison.OrdinalIgnoreCase)));
        }

        var orderedStudents = filtered
            .OrderBy(s => s.SyncStatus switch
            {
                "MissingSubjects" => 0,
                "NeedsGrant" => 1,
                "NeedsPending" => 2,
                "Expired" => 3,
                "UnmappedSubject" => 4,
                "PendingCreated" => 5,
                _ => 6
            })
            .ThenBy(s => s.StudentName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new MolyVipLiveStudentsResponseDto
        {
            Connected = connected,
            ConnectionMessage = connectionMessage,
            Summary = summary,
            Subjects = subjects,
            Packages = catalog.Packages,
            Classes = classOverviews,
            Students = orderedStudents
        };
    }

    public async Task<Result<MolyVipClassOverviewDto>> UpdateClassMolySubjectAsync(
        Guid classId, string? molySubjectCode, CancellationToken ct = default)
    {
        var (companyId, _) = await GetContextAsync(ct);
        var cls = await _db.CscaClasses
            .Include(c => c.Course)
            .Include(c => c.Students)
            .FirstOrDefaultAsync(c => c.Id == classId && !c.IsDeleted && c.CompanyId == companyId, ct);

        if (cls is null)
            return Result<MolyVipClassOverviewDto>.Failure("Không tìm thấy lớp học CSCA.");

        string? normalized = null;
        if (!string.IsNullOrWhiteSpace(molySubjectCode))
        {
            normalized = MolySubjectClassifier.NormalizeSubjectCode(molySubjectCode);
            if (normalized is null)
                return Result<MolyVipClassOverviewDto>.Failure($"Mã môn học Moly không hợp lệ: '{molySubjectCode}'.");
        }

        cls.MolySubjectCode = normalized;
        cls.UpdatedAt = DateTime.UtcNow;
        cls.UpdatedBy = _currentUser.Username ?? "System";
        await _db.SaveChangesAsync(ct);

        return Result<MolyVipClassOverviewDto>.Success(BuildClassOverview(cls, DateTime.UtcNow, null));
    }

    public async Task<AutoMapSubjectsResultDto> AutoMapMissingClassSubjectsAsync(CancellationToken ct = default)
    {
        var (companyId, _) = await GetContextAsync(ct);
        var classes = await _db.CscaClasses
            .Include(c => c.Course)
            .Where(c => !c.IsDeleted && c.CompanyId == companyId
                && (c.MolySubjectCode == null || c.MolySubjectCode == ""))
            .ToListAsync(ct);

        var updated = new List<string>();
        var unresolved = new List<string>();
        var actor = _currentUser.Username ?? "System";

        foreach (var cls in classes)
        {
            var inferred = MolySubjectClassifier.InferSubjectCode(cls.Name, cls.Course?.Title, cls.Code);
            if (inferred is not null)
            {
                cls.MolySubjectCode = inferred;
                cls.UpdatedAt = DateTime.UtcNow;
                cls.UpdatedBy = actor;
                updated.Add($"{cls.Code} ({cls.Name}) → {MolySubjectClassifier.GetSubjectLabel(inferred)}");
            }
            else
            {
                unresolved.Add($"{cls.Code} ({cls.Name})");
            }
        }

        if (updated.Count > 0)
            await _db.SaveChangesAsync(ct);

        return new AutoMapSubjectsResultDto(updated.Count, unresolved.Count, updated, unresolved);
    }

    public async Task<Result<GrantMolyVipResponseDto>> GrantVipAsync(
        GrantMolyVipRequest request, CancellationToken ct = default)
    {
        if (!_molyClient.IsConfigured)
            return Result<GrantMolyVipResponseDto>.Failure("Chưa cấu hình Integrations:CscaMoliStudio:IntegrationKey trên API.");

        var (companyId, businessUnitId) = await GetContextAsync(ct);
        var actorName = _currentUser.Username ?? "InternalAdmin";
        var tier = string.Equals(request.Tier, "premium", StringComparison.OrdinalIgnoreCase) ? "premium" : "vip";
        var durationDays = Math.Clamp(request.DurationDays <= 0 ? 90 : request.DurationDays, 1, 3650);

        // Load workspace so we always have authoritative class subjects + live Moly status
        var workspace = await GetLiveStudentsWorkspaceAsync(new MolyVipLiveStudentsQuery(
            ClassId: request.ApproveClassId,
            ClassTypeFilter: request.ApproveClassId.HasValue ? "ALL" : "ALL",
            PaymentFilter: request.PaymentFilter,
            IncludeTrial: true,
            IncludeEndedClasses: true), ct);

        if (!workspace.Connected)
            return Result<GrantMolyVipResponseDto>.Failure(workspace.ConnectionMessage ?? "Không thể kết nối CSCA-MOLI.STUDIO.");

        var studentMap = workspace.Students.ToDictionary(s => s.Email.ToLowerInvariant(), s => s);
        var resolvedTargets = new List<(MolyVipLiveStudentDto? Student, GrantMolyVipTargetRequest Target)>();

        if (request.ApproveClassId.HasValue)
        {
            // Duyệt cả 1 lớp học (chỉ các học viên chưa đủ VIP cho môn lớp đó hoặc theo SubjectMode)
            foreach (var student in workspace.Students)
            {
                if (request.SubjectMode == "MissingOnly" && student.MissingSubjects.Count == 0)
                    continue;
                resolvedTargets.Add((student, new GrantMolyVipTargetRequest(
                    student.Email,
                    student.StudentName,
                    null,
                    string.Join(", ", student.Enrollments.Select(e => e.ClassCode).Distinct()),
                    request.UseClassEndDate ? student.SuggestedEndDate : request.FixedExpiresAt)));
            }
        }
        else
        {
            foreach (var target in request.Targets)
            {
                var norm = NormalizeEmail(target.Email);
                if (norm is null) continue;
                studentMap.TryGetValue(norm, out var found);
                resolvedTargets.Add((found, target));
            }
        }

        if (resolvedTargets.Count == 0)
            return Result<GrantMolyVipResponseDto>.Failure("Không có học viên nào cần cấp VIP theo lựa chọn hiện tại.");

        var batchItems = new List<MolyStudioGrantRequestItem>();
        var itemContext = new List<(string Email, string Name, IReadOnlyList<string> Subjects, string ClassCodes, string Reason, DateTime? FixedExp)>();
        var skippedResults = new List<GrantMolyVipItemResultDto>();

        foreach (var (student, target) in resolvedTargets)
        {
            var email = student?.Email ?? target.Email.Trim();
            var name = student?.StudentName ?? target.StudentName ?? email;
            var classCodes = target.SourceClassCodes
                ?? (student is not null ? string.Join(", ", student.Enrollments.Select(e => e.ClassCode).Distinct()) : string.Empty);

            IReadOnlyList<string> subjectsToGrant;
            if (tier == "premium")
            {
                subjectsToGrant = ["*"];
            }
            else if (request.SubjectMode == "CustomOverride" && target.OverrideSubjects is { Count: > 0 })
            {
                subjectsToGrant = target.OverrideSubjects
                    .Select(MolySubjectClassifier.NormalizeSubjectCode)
                    .Where(s => s is not null)
                    .Select(s => s == "ALL" ? "*" : s!)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            else if (request.SubjectMode == "AllEnrolledSubjects" && student is not null && student.RequiredSubjects.Count > 0)
            {
                subjectsToGrant = student.RequiredSubjects.Select(s => s == "ALL" ? "*" : s).ToList();
            }
            else if (student is not null && student.MissingSubjects.Count > 0)
            {
                subjectsToGrant = student.MissingSubjects.Select(s => s == "ALL" ? "*" : s).ToList();
            }
            else if (target.OverrideSubjects is { Count: > 0 })
            {
                subjectsToGrant = target.OverrideSubjects.ToList();
            }
            else
            {
                skippedResults.Add(new GrantMolyVipItemResultDto(
                    email, name, true, "skipped", "Học viên đã đủ toàn bộ môn đang học hoặc lớp chưa gán môn.", [], student?.MolyExpiresAt));
                continue;
            }

            if (subjectsToGrant.Count == 0)
            {
                skippedResults.Add(new GrantMolyVipItemResultDto(
                    email, name, false, "skipped", "Chưa xác định được môn học cần cấp (hãy gán môn cho lớp trước).", [], null));
                continue;
            }

            var fixedExp = target.FixedExpiresAt
                ?? (request.UseClassEndDate ? student?.SuggestedEndDate : request.FixedExpiresAt);
            if (fixedExp.HasValue && fixedExp.Value <= DateTime.UtcNow)
                fixedExp = null;

            var classNames = student is not null
                ? string.Join(", ", student.Enrollments.Select(e => e.ClassName).Distinct())
                : classCodes;
            var reason = string.IsNullOrWhiteSpace(request.Reason)
                ? $"Duyệt tay lớp Live ({classNames})"
                : $"{request.Reason.Trim()}{(string.IsNullOrWhiteSpace(classCodes) ? "" : $" [{classCodes}]")}";

            var extRef = $"im:{DateTime.UtcNow:yyyyMMddHHmmss}:{email.ToLowerInvariant()}:{string.Join("-", subjectsToGrant)}";

            batchItems.Add(new MolyStudioGrantRequestItem(
                email,
                name,
                tier,
                durationDays,
                fixedExp,
                subjectsToGrant,
                reason,
                request.AllowPending,
                request.SendEmail,
                extRef.Length <= 120 ? extRef : extRef[..120]));

            itemContext.Add((email, name, subjectsToGrant, classCodes, reason, fixedExp));
        }

        var finalResults = new List<GrantMolyVipItemResultDto>(skippedResults);

        if (batchItems.Count > 0)
        {
            var batchRes = await _molyClient.GrantBatchAsync(actorName, batchItems, ct);
            var ctxByEmail = itemContext.ToDictionary(c => c.Email.ToLowerInvariant(), c => c);

            foreach (var r in batchRes.Results)
            {
                ctxByEmail.TryGetValue(r.Email.ToLowerInvariant(), out var ctx);
                var mode = !r.Success ? "Failed"
                    : string.Equals(r.Status, "pending_created", StringComparison.OrdinalIgnoreCase) ? "PendingCreated"
                    : "GrantedImmediate";

                _db.MolyVipGrantLogs.Add(new MolyVipGrantLog
                {
                    CompanyId = companyId,
                    BusinessUnitId = businessUnitId,
                    StudentEmail = r.Email,
                    StudentName = ctx.Name ?? r.Email,
                    GrantedSubjectsJson = JsonSerializer.Serialize(r.AllowedSubjects ?? ctx.Subjects ?? []),
                    Tier = tier,
                    DurationDays = durationDays,
                    FixedExpiresAt = ctx.FixedExp,
                    Mode = mode,
                    SourceClassCodes = ctx.ClassCodes,
                    Reason = ctx.Reason,
                    MolyUserId = r.UserId,
                    MolyPendingGrantIdsJson = r.PendingGrantIds is { Count: > 0 } ? JsonSerializer.Serialize(r.PendingGrantIds) : null,
                    MolyExpiresAt = r.VipExpiresAt,
                    PerformedBy = actorName,
                    ErrorMessage = r.Success ? null : r.Message,
                    CreatedAt = DateTime.UtcNow
                });

                finalResults.Add(new GrantMolyVipItemResultDto(
                    r.Email,
                    ctx.Name ?? r.Email,
                    r.Success,
                    r.Status,
                    r.Message ?? (r.Success ? "Thành công" : "Thất bại"),
                    r.AllowedSubjects ?? ctx.Subjects ?? [],
                    r.VipExpiresAt));
            }

            await _db.SaveChangesAsync(ct);
        }

        return Result<GrantMolyVipResponseDto>.Success(new GrantMolyVipResponseDto(
            finalResults.Count,
            finalResults.Count(x => x.Success && x.Status == "granted"),
            finalResults.Count(x => x.Success && x.Status == "pending_created"),
            finalResults.Count(x => x.Status == "skipped"),
            finalResults.Count(x => !x.Success),
            finalResults));
    }

    public async Task<Result<RevokeMolyVipResponseDto>> RevokeVipAsync(
        RevokeMolyVipRequest request, CancellationToken ct = default)
    {
        if (!_molyClient.IsConfigured)
            return Result<RevokeMolyVipResponseDto>.Failure("Chưa cấu hình Integrations:CscaMoliStudio:IntegrationKey.");
        if (string.IsNullOrWhiteSpace(request.Email))
            return Result<RevokeMolyVipResponseDto>.Failure("Email không được trống.");

        var (companyId, businessUnitId) = await GetContextAsync(ct);
        var actorName = _currentUser.Username ?? "InternalAdmin";
        var outcome = await _molyClient.RevokeAsync(request.Email.Trim(), request.CancelPending, actorName, ct);

        _db.MolyVipGrantLogs.Add(new MolyVipGrantLog
        {
            CompanyId = companyId,
            BusinessUnitId = businessUnitId,
            StudentEmail = request.Email.Trim(),
            StudentName = request.Email.Trim(),
            GrantedSubjectsJson = "[]",
            Tier = "basic",
            DurationDays = 0,
            Mode = "Revoked",
            Reason = request.Reason ?? "Thu hồi VIP từ InternalManagement",
            MolyUserId = outcome.RevokedUserId,
            PerformedBy = actorName,
            CreatedAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync(ct);

        return Result<RevokeMolyVipResponseDto>.Success(outcome);
    }

    public async Task<IReadOnlyList<MolyVipGrantLogDto>> GetGrantHistoryAsync(
        string? search, int limit = 100, CancellationToken ct = default)
    {
        var (companyId, _) = await GetContextAsync(ct);
        var safeLimit = Math.Clamp(limit, 1, 300);

        var query = _db.MolyVipGrantLogs
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(x =>
                x.StudentEmail.ToLower().Contains(term)
                || x.StudentName.ToLower().Contains(term)
                || (x.SourceClassCodes != null && x.SourceClassCodes.ToLower().Contains(term))
                || (x.Reason != null && x.Reason.ToLower().Contains(term)));
        }

        var rows = await query
            .OrderByDescending(x => x.CreatedAt)
            .Take(safeLimit)
            .ToListAsync(ct);

        return rows.Select(x => new MolyVipGrantLogDto
        {
            Id = x.Id,
            StudentEmail = x.StudentEmail,
            StudentName = x.StudentName,
            GrantedSubjects = DeserializeStringList(x.GrantedSubjectsJson),
            Tier = x.Tier,
            DurationDays = x.DurationDays,
            Mode = x.Mode,
            SourceClassCodes = x.SourceClassCodes,
            Reason = x.Reason,
            MolyExpiresAt = x.MolyExpiresAt,
            PerformedBy = x.PerformedBy,
            ErrorMessage = x.ErrorMessage,
            CreatedAt = x.CreatedAt
        }).ToList();
    }

    private async Task<List<CscaClass>> LoadScopedClassesAsync(
        Guid companyId, Guid? businessUnitId, CancellationToken ct)
    {
        // Match CscaService.GetClassesAsync: CSCA classes are scoped by CompanyId
        // so HQ/SuperAdmin users whose JWT bu_id is HQ or EDTECH still see all CSCA Academy classes.
        _ = businessUnitId;
        return await _db.CscaClasses
            .AsNoTracking()
            .AsSplitQuery()
            .Include(c => c.Course)
            .Include(c => c.Students)
            .Where(c => !c.IsDeleted && c.CompanyId == companyId)
            .OrderBy(c => c.Code)
            .ToListAsync(ct);
    }

    private async Task<int> SyncSubjectsToLocalDbAsync(
        Guid companyId, Guid? businessUnitId, IReadOnlyList<MolySubjectDto> remoteSubjects, CancellationToken ct)
    {
        var existing = await _db.Subjects
            .Where(s => s.CompanyId == companyId)
            .ToListAsync(ct);

        var count = 0;
        foreach (var remote in remoteSubjects)
        {
            var code = remote.Code.Trim().ToUpperInvariant();
            var match = existing.FirstOrDefault(e => string.Equals(e.Code, code, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                _db.Subjects.Add(new Subject
                {
                    CompanyId = companyId,
                    BusinessUnitId = businessUnitId,
                    Code = code,
                    Name = remote.Name
                });
                count++;
            }
            else if (!string.Equals(match.Name, remote.Name, StringComparison.Ordinal))
            {
                match.Name = remote.Name;
                count++;
            }
        }

        if (count > 0)
            await _db.SaveChangesAsync(ct);
        return count;
    }

    private static MolyVipClassOverviewDto BuildClassOverview(
        CscaClass cls, DateTime utcNow, Dictionary<string, MolyVipLiveStudentDto>? studentMap)
    {
        var (lifecycle, daysRemaining) = MolySubjectClassifier.EvaluateClassLifecycle(cls.Status, cls.EndDate, utcNow);
        var suggested = cls.MolySubjectCode ?? MolySubjectClassifier.InferSubjectCode(cls.Name, cls.Course?.Title, cls.Code);
        var withEmail = cls.Students.Count(s => !string.IsNullOrWhiteSpace(s.Email));

        var eligiblePending = 0;
        var covered = 0;
        if (studentMap is not null)
        {
            foreach (var s in cls.Students)
            {
                var norm = NormalizeEmail(s.Email);
                if (norm is null || !studentMap.TryGetValue(norm, out var dto)) continue;
                if (dto.SyncStatus == "Covered") covered++;
                else if (dto.SyncStatus is "NeedsGrant" or "MissingSubjects" or "NeedsPending" or "Expired") eligiblePending++;
            }
        }

        return new MolyVipClassOverviewDto
        {
            ClassId = cls.Id,
            Code = cls.Code,
            Name = cls.Name,
            Batch = cls.Batch,
            CourseTitle = cls.Course?.Title ?? string.Empty,
            ClassType = cls.ClassType,
            Status = cls.Status,
            IsTrialEffective = MolySubjectClassifier.IsTrialEffective(cls),
            StartDate = cls.StartDate,
            EndDate = cls.EndDate,
            LifecycleStatus = lifecycle,
            DaysRemaining = daysRemaining,
            MolySubjectCode = cls.MolySubjectCode,
            SuggestedSubjectCode = suggested,
            SubjectDisplay = !string.IsNullOrWhiteSpace(cls.MolySubjectCode)
                ? MolySubjectClassifier.GetSubjectLabel(cls.MolySubjectCode)
                : (suggested is not null ? $"Gợi ý: {MolySubjectClassifier.GetSubjectLabel(suggested)}" : "Chưa gán môn"),
            TotalStudents = cls.Students.Count,
            StudentsWithEmail = withEmail,
            EligiblePendingApprovalCount = eligiblePending,
            CoveredVipCount = covered
        };
    }

    private static MolyVipLiveStudentDto BuildLiveStudentDto(
        string emailNorm,
        List<(CscaClass Class, CscaClassStudent Student)> rows,
        MolyStudioLookupUser? moly,
        DateTime utcNow)
    {
        var primary = rows.OrderByDescending(r => r.Student.JoinedAt).First().Student;
        var enrollments = rows.Select(r =>
        {
            var (lifecycle, daysRem) = MolySubjectClassifier.EvaluateClassLifecycle(r.Class.Status, r.Class.EndDate, utcNow);
            var suggested = r.Class.MolySubjectCode ?? MolySubjectClassifier.InferSubjectCode(r.Class.Name, r.Class.Course?.Title, r.Class.Code);
            var payable = MolySubjectClassifier.IsTrialEffective(r.Class) ? 0m : Math.Max(0m, r.Class.TuitionFee - r.Student.DiscountAmount);
            return new MolyVipStudentEnrollmentDto
            {
                ClassId = r.Class.Id,
                StudentRecordId = r.Student.Id,
                ClassCode = r.Class.Code,
                ClassName = r.Class.Name,
                Batch = r.Class.Batch,
                ClassType = r.Class.ClassType,
                ClassStatus = r.Class.Status,
                IsTrialEffective = MolySubjectClassifier.IsTrialEffective(r.Class),
                EndDate = r.Class.EndDate,
                LifecycleStatus = lifecycle,
                DaysRemaining = daysRem,
                MolySubjectCode = r.Class.MolySubjectCode,
                SuggestedSubjectCode = suggested,
                PaymentStatus = r.Student.PaymentStatus,
                PaidAmount = r.Student.PaidAmount,
                PayableAmount = payable
            };
        }).ToList();

        var effectiveSubjects = enrollments
            .Select(e => e.MolySubjectCode ?? e.SuggestedSubjectCode)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var requiredSubjects = effectiveSubjects.Contains("ALL") || effectiveSubjects.Contains("*")
            ? new List<string> { "*" }
            : effectiveSubjects;

        var hasUnmapped = enrollments.Any(e => string.IsNullOrWhiteSpace(e.MolySubjectCode) && string.IsNullOrWhiteSpace(e.SuggestedSubjectCode));
        var hasEndedOnly = enrollments.Count > 0 && enrollments.All(e => e.LifecycleStatus == "Ended");
        var hasEndingSoon = enrollments.Any(e => e.LifecycleStatus == "EndingSoon");
        var suggestedEndDate = enrollments.Where(e => e.EndDate.HasValue && e.EndDate.Value > utcNow)
            .Select(e => e.EndDate!.Value)
            .OrderByDescending(d => d)
            .Cast<DateTime?>()
            .FirstOrDefault();

        var currentSubjects = moly?.IsActiveVip == true
            ? (moly.AllowedSubjects ?? []).Select(s => s.Trim().ToUpperInvariant()).Distinct().ToList()
            : new List<string>();
        var pendingSubjects = (moly?.PendingGrants ?? [])
            .SelectMany(p => p.AllowedSubjects ?? [])
            .Select(s => s.Trim().ToUpperInvariant())
            .Distinct()
            .ToList();

        var coveredByCurrent = currentSubjects.Contains("*") || currentSubjects.Contains("ALL") || moly?.SubscriptionTier == "premium";
        var coveredByPending = pendingSubjects.Contains("*") || pendingSubjects.Contains("ALL");

        var missingSubjects = (coveredByCurrent || coveredByPending)
            ? new List<string>()
            : requiredSubjects.Where(req =>
                !currentSubjects.Contains(req, StringComparer.OrdinalIgnoreCase)
                && !pendingSubjects.Contains(req, StringComparer.OrdinalIgnoreCase)).ToList();

        string syncStatus;
        string syncStatusLabel;
        if (requiredSubjects.Count == 0 && hasUnmapped)
        {
            syncStatus = "UnmappedSubject";
            syncStatusLabel = "Lớp chưa gán môn";
        }
        else if (missingSubjects.Count == 0)
        {
            if (moly?.IsActiveVip == true)
            {
                syncStatus = "Covered";
                syncStatusLabel = "Đã đủ môn VIP";
            }
            else if ((moly?.PendingGrants?.Count ?? 0) > 0)
            {
                syncStatus = "PendingCreated";
                syncStatusLabel = "Đã cấp Pending (Chờ HV vào web)";
            }
            else
            {
                syncStatus = "Covered";
                syncStatusLabel = "Đã khớp";
            }
        }
        else if (moly?.ExistsInMoly == true)
        {
            if (moly.IsActiveVip)
            {
                syncStatus = "MissingSubjects";
                syncStatusLabel = $"Thiếu môn ({MolySubjectClassifier.FormatSubjectList(missingSubjects)})";
            }
            else if (moly.IsExpiredVip)
            {
                syncStatus = "Expired";
                syncStatusLabel = "VIP đã hết hạn";
            }
            else
            {
                syncStatus = "NeedsGrant";
                syncStatusLabel = "Chưa có VIP (Có TK Moly)";
            }
        }
        else
        {
            syncStatus = "NeedsPending";
            syncStatusLabel = "Chưa có TK Moly (Sẽ tạo Pending)";
        }

        return new MolyVipLiveStudentDto
        {
            Email = primary.Email?.Trim() ?? emailNorm,
            StudentName = primary.StudentName,
            PhoneNumber = primary.PhoneNumber,
            StudentCode = primary.StudentCode,
            Enrollments = enrollments,
            RequiredSubjects = requiredSubjects,
            MolyCurrentSubjects = currentSubjects,
            MolyPendingSubjects = pendingSubjects,
            MissingSubjects = missingSubjects,
            MolyExists = moly?.ExistsInMoly ?? false,
            MolyUserId = moly?.UserId,
            MolyIsActiveVip = moly?.IsActiveVip ?? false,
            MolyIsExpiredVip = moly?.IsExpiredVip ?? false,
            MolyTier = moly?.SubscriptionTier ?? "basic",
            MolyExpiresAt = moly?.VipExpiresAt,
            PendingGrantCount = moly?.PendingGrants?.Count ?? 0,
            SyncStatus = syncStatus,
            SyncStatusLabel = syncStatusLabel,
            HasUnmappedClass = hasUnmapped,
            HasEndedClassOnly = hasEndedOnly,
            HasEndingSoonClass = hasEndingSoon,
            SuggestedEndDate = suggestedEndDate
        };
    }

    private static bool MatchesClassType(CscaClass cls, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter) || string.Equals(filter, "ALL", StringComparison.OrdinalIgnoreCase))
            return true;
        return string.Equals(cls.ClassType, filter, StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesPaymentFilter(PaymentStatus status, string? filter)
    {
        if (status is PaymentStatus.Cancelled or PaymentStatus.Refunded)
            return false;
        return filter switch
        {
            "PaidOnly" => status == PaymentStatus.Paid,
            "All" => true,
            _ => status is PaymentStatus.Paid or PaymentStatus.Partial
        };
    }

    private static string? NormalizeEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var trimmed = email.Trim().ToLowerInvariant();
        return trimmed.Contains('@') ? trimmed : null;
    }

    private static IReadOnlyList<string> DeserializeStringList(string? json)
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

    private static IReadOnlyList<MolySubjectDto> BuildFallbackSubjects() =>
    [
        new(1, "MATH", "Toán", "toan"),
        new(2, "PHYSICS", "Vật lý", "vat-ly"),
        new(3, "CHEMISTRY", "Hóa học", "hoa"),
        new(4, "CHINESE_SOC", "Tiếng Trung Xã hội", "tiengtrung-xahoi"),
        new(5, "CHINESE_SCI", "Tiếng Trung Tự nhiên", "tiengtrung-tunhien"),
    ];

    private async Task<(Guid CompanyId, Guid? BusinessUnitId)> GetContextAsync(CancellationToken ct)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue || companyId.Value == Guid.Empty)
        {
            companyId = await _db.Companies.AsNoTracking().Select(c => c.Id).FirstOrDefaultAsync(ct);
        }
        var resolvedCompanyId = companyId ?? Guid.Empty;
        var cscaBusinessUnitId = await _db.BusinessUnits
            .AsNoTracking()
            .Where(bu => bu.CompanyId == resolvedCompanyId && bu.Code == "CSCA")
            .Select(bu => (Guid?)bu.Id)
            .FirstOrDefaultAsync(ct);
        return (resolvedCompanyId, cscaBusinessUnitId ?? _currentUser.BusinessUnitId);
    }
}
