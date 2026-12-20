using System.Security.Cryptography;
using System.Text;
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

public sealed partial class MolyVipSyncService : IMolyVipSyncService
{
    private const int MaxGrantTargetsPerRequest = 500;
    private static readonly SemaphoreSlim SubjectSyncGate = new(1, 1);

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
        var now = DateTime.UtcNow;

        // Scope classes for Tab 2 overview (before ClassId/Batch filter so Tab 2 counts remain accurate)
        var scopedClassesForOverview = classes.Where(c =>
            MatchesClassType(c, query.ClassTypeFilter)
            && (query.IncludeTrial || !MolySubjectClassifier.IsTrialEffective(c))).ToList();

        var matchingClasses = scopedClassesForOverview.Where(c =>
        {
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

        // Collect extra emails from overview classes (when ClassId filter is set) so lookup covers Tab 2 accurately too
        var allLookupEmails = new HashSet<string>(emailGroups.Keys, StringComparer.OrdinalIgnoreCase);
        foreach (var cls in scopedClassesForOverview)
        {
            foreach (var s in cls.Students)
            {
                if (!MatchesPaymentFilter(s.PaymentStatus, query.PaymentFilter)) continue;
                var norm = NormalizeEmail(s.Email);
                if (norm is not null) allLookupEmails.Add(norm);
            }
        }

        var lookupMap = new Dictionary<string, MolyStudioLookupUser>(StringComparer.OrdinalIgnoreCase);
        var connected = catalog.Connected;
        var connectionMessage = catalog.Message;

        if (connected && allLookupEmails.Count > 0)
        {
            try
            {
                var lookupResults = await _molyClient.LookupEmailsAsync(allLookupEmails.ToList(), ct);
                foreach (var item in lookupResults)
                {
                    var key = NormalizeEmail(item.EmailNormalized) ?? NormalizeEmail(item.Email);
                    if (key is not null)
                        lookupMap[key] = item;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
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
            var dto = BuildLiveStudentDto(emailNorm, rows, moly, connected, now);
            allStudents.Add(dto);
        }

        var classOverviews = scopedClassesForOverview
            .Select(c => BuildClassOverview(c, now, connected ? lookupMap : null, query.PaymentFilter))
            .OrderBy(c => c.LifecycleStatus switch { "EndingSoon" => 0, "Active" => 1, "NoEndDate" => 2, _ => 3 })
            .ThenByDescending(c => c.EligiblePendingApprovalCount)
            .ThenBy(c => c.Code)
            .ToList();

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

        IEnumerable<MolyVipLiveStudentDto> filtered = allStudents;
        if (!string.IsNullOrWhiteSpace(query.SubjectCode) && !string.Equals(query.SubjectCode, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var targetSubject = query.SubjectCode.Trim().ToUpperInvariant();
            filtered = filtered.Where(s =>
                s.RequiredSubjects.Contains(targetSubject, StringComparer.OrdinalIgnoreCase)
                || s.RequiredSubjects.Contains("*", StringComparer.OrdinalIgnoreCase)
                || s.RequiredSubjects.Contains("ALL", StringComparer.OrdinalIgnoreCase));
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
                "Disconnected" => 6,
                _ => 7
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
        var rawTargets = request.Targets ?? [];

        if (!request.ApproveClassId.HasValue && rawTargets.Count > MaxGrantTargetsPerRequest)
            return Result<GrantMolyVipResponseDto>.Failure($"Mỗi lần duyệt tối đa {MaxGrantTargetsPerRequest} học viên.");

        // Respect the exact active scope filters (never silently over-grant hidden Trial/Recording/Ended classes).
        // When approving a specific class explicitly, load that class regardless of ClassType/Trial filter.
        var workspace = await GetLiveStudentsWorkspaceAsync(new MolyVipLiveStudentsQuery(
            ClassId: request.ApproveClassId,
            ClassTypeFilter: request.ApproveClassId.HasValue ? "ALL" : (string.IsNullOrWhiteSpace(request.ClassTypeFilter) ? "LIVE" : request.ClassTypeFilter),
            PaymentFilter: request.PaymentFilter,
            IncludeTrial: request.ApproveClassId.HasValue || request.IncludeTrial,
            IncludeEndedClasses: request.ApproveClassId.HasValue || request.IncludeEndedClasses), ct);

        if (!workspace.Connected)
            return Result<GrantMolyVipResponseDto>.Failure(workspace.ConnectionMessage ?? "Không thể kết nối CSCA-MOLI.STUDIO.");

        var studentMap = workspace.Students.ToDictionary(s => s.Email.ToLowerInvariant(), s => s);
        var resolvedTargets = new List<(MolyVipLiveStudentDto Student, GrantMolyVipTargetRequest Target)>();
        var skippedResults = new List<GrantMolyVipItemResultDto>();

        if (request.ApproveClassId.HasValue)
        {
            foreach (var student in workspace.Students)
            {
                var needsPremiumUpgrade = tier == "premium"
                    && (!student.MolyIsActiveVip || !string.Equals(student.MolyTier, "premium", StringComparison.OrdinalIgnoreCase));
                if (request.SubjectMode == "MissingOnly" && student.MissingSubjects.Count == 0 && !needsPremiumUpgrade)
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
            var seenEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var target in rawTargets)
            {
                var norm = NormalizeEmail(target.Email);
                if (norm is null || !seenEmails.Add(norm)) continue;
                if (!studentMap.TryGetValue(norm, out var found))
                {
                    skippedResults.Add(new GrantMolyVipItemResultDto(
                        norm,
                        target.StudentName ?? norm,
                        false,
                        "rejected",
                        "Email không thuộc học viên đủ điều kiện trong phạm vi lớp học của doanh nghiệp.",
                        [],
                        null));
                    continue;
                }
                resolvedTargets.Add((found, target));
            }
        }

        if (resolvedTargets.Count == 0 && skippedResults.Count == 0)
            return Result<GrantMolyVipResponseDto>.Failure("Không có học viên nào cần cấp VIP theo lựa chọn hiện tại.");

        var utcNow = DateTime.UtcNow;
        var batchItems = new List<MolyStudioGrantRequestItem>();
        var itemContext = new Dictionary<string, GrantItemContext>(StringComparer.OrdinalIgnoreCase);

        foreach (var (student, target) in resolvedTargets)
        {
            var email = student.Email.Trim().ToLowerInvariant();
            var name = student.StudentName;
            var classCodes = target.SourceClassCodes
                ?? string.Join(", ", student.Enrollments.Select(e => e.ClassCode).Distinct());

            IReadOnlyList<string> subjectsToGrant;
            if (tier == "premium")
            {
                subjectsToGrant = ["*"];
            }
            else if (request.SubjectMode == "CustomOverride" && target.OverrideSubjects is { Count: > 0 })
            {
                subjectsToGrant = NormalizeOutboundSubjects(target.OverrideSubjects);
            }
            else if (request.SubjectMode == "AllEnrolledSubjects" && student.RequiredSubjects.Count > 0)
            {
                subjectsToGrant = NormalizeOutboundSubjects(student.RequiredSubjects);
            }
            else if (student.MissingSubjects.Count > 0)
            {
                subjectsToGrant = NormalizeOutboundSubjects(student.MissingSubjects);
            }
            else
            {
                skippedResults.Add(new GrantMolyVipItemResultDto(
                    email, name, true, "skipped", "Học viên đã đủ toàn bộ môn đang học hoặc lớp chưa gán môn.", [], student.MolyExpiresAt));
                continue;
            }

            if (subjectsToGrant.Count == 0)
            {
                skippedResults.Add(new GrantMolyVipItemResultDto(
                    email, name, false, "failed", "Chưa xác định được môn học hợp lệ cần cấp (hãy gán môn cho lớp trước).", [], null));
                continue;
            }

            var rawFixedExp = target.FixedExpiresAt
                ?? (request.UseClassEndDate ? student.SuggestedEndDate : request.FixedExpiresAt);
            var fixedExp = NormalizeFixedExpiryUtc(rawFixedExp, request.UseClassEndDate);
            if (fixedExp.HasValue && fixedExp.Value <= utcNow)
                fixedExp = null;

            var classNames = string.Join(", ", student.Enrollments.Select(e => e.ClassName).Distinct());
            var reason = string.IsNullOrWhiteSpace(request.Reason)
                ? $"Duyệt tay lớp Live ({classNames})"
                : $"{request.Reason.Trim()}{(string.IsNullOrWhiteSpace(classCodes) ? "" : $" [{classCodes}]")}";

            var extRef = BuildDeterministicExternalRef(utcNow, email, tier, subjectsToGrant, classCodes);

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
                extRef));

            itemContext[email] = new GrantItemContext(email, name, subjectsToGrant, classCodes, reason, fixedExp);
        }

        var finalResults = new List<GrantMolyVipItemResultDto>(skippedResults);

        // Execute in chunks of 100 and persist audit logs after EACH chunk so partial failures never lose earlier logs
        foreach (var chunk in batchItems.Chunk(100))
        {
            MolyStudioBatchGrantResult batchRes;
            try
            {
                batchRes = await _molyClient.GrantBatchAsync(actorName, chunk, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
            {
                _logger.LogError(ex, "Moly Studio VIP grant batch failed for {Count} students", chunk.Length);
                foreach (var failedItem in chunk)
                {
                    itemContext.TryGetValue(failedItem.Email, out var ctx);
                    var errMsg = Truncate($"Lỗi kết nối CSCA-MOLI.STUDIO: {ex.Message}", 1000);
                    _db.MolyVipGrantLogs.Add(new MolyVipGrantLog
                    {
                        CompanyId = companyId,
                        BusinessUnitId = businessUnitId,
                        StudentEmail = Truncate(failedItem.Email, 255)!,
                        StudentName = Truncate(ctx?.Name ?? failedItem.Email, 200)!,
                        GrantedSubjectsJson = JsonSerializer.Serialize(ctx?.Subjects ?? failedItem.AllowedSubjects),
                        Tier = tier,
                        DurationDays = durationDays,
                        FixedExpiresAt = EnsureUtc(ctx?.FixedExp),
                        Mode = "Failed",
                        SourceClassCodes = Truncate(ctx?.ClassCodes, 500),
                        Reason = Truncate(ctx?.Reason, 1000),
                        PerformedBy = Truncate(actorName, 200)!,
                        ErrorMessage = errMsg,
                        CreatedAt = DateTime.UtcNow
                    });
                    finalResults.Add(new GrantMolyVipItemResultDto(
                        failedItem.Email,
                        ctx?.Name ?? failedItem.Email,
                        false,
                        "failed",
                        errMsg ?? "Lỗi kết nối CSCA-MOLI.STUDIO.",
                        ctx?.Subjects ?? failedItem.AllowedSubjects,
                        null));
                }
                await _db.SaveChangesAsync(ct);
                continue;
            }

            foreach (var r in batchRes.Results)
            {
                var rEmail = NormalizeEmail(r.Email) ?? r.Email?.Trim() ?? string.Empty;
                itemContext.TryGetValue(rEmail, out var ctx);
                var mode = !r.Success ? "Failed"
                    : string.Equals(r.Status, "pending_created", StringComparison.OrdinalIgnoreCase) ? "PendingCreated"
                    : "GrantedImmediate";

                var pendingIdsJson = r.PendingGrantIds is { Count: > 0 }
                    ? Truncate(JsonSerializer.Serialize(r.PendingGrantIds), 500)
                    : null;

                var auditError = !r.Success
                    ? Truncate(r.Message, 1000)
                    : !string.IsNullOrWhiteSpace(r.EmailWarning)
                        ? Truncate($"[Cảnh báo email] {r.EmailWarning}", 1000)
                        : null;

                _db.MolyVipGrantLogs.Add(new MolyVipGrantLog
                {
                    CompanyId = companyId,
                    BusinessUnitId = businessUnitId,
                    StudentEmail = Truncate(rEmail, 255)!,
                    StudentName = Truncate(ctx?.Name ?? rEmail, 200)!,
                    GrantedSubjectsJson = JsonSerializer.Serialize(r.AllowedSubjects ?? ctx?.Subjects ?? []),
                    Tier = tier,
                    DurationDays = durationDays,
                    FixedExpiresAt = EnsureUtc(ctx?.FixedExp),
                    Mode = mode,
                    SourceClassCodes = Truncate(ctx?.ClassCodes, 500),
                    Reason = Truncate(ctx?.Reason, 1000),
                    MolyUserId = r.UserId,
                    MolyPendingGrantIdsJson = pendingIdsJson,
                    MolyExpiresAt = EnsureUtc(r.VipExpiresAt),
                    PerformedBy = Truncate(actorName, 200)!,
                    ErrorMessage = auditError,
                    CreatedAt = DateTime.UtcNow
                });

                finalResults.Add(new GrantMolyVipItemResultDto(
                    rEmail,
                    ctx?.Name ?? rEmail,
                    r.Success,
                    r.Status ?? (r.Success ? "granted" : "failed"),
                    r.Message ?? (r.Success ? "Thành công" : "Thất bại"),
                    r.AllowedSubjects ?? ctx?.Subjects ?? [],
                    EnsureUtc(r.VipExpiresAt),
                    r.EmailSent,
                    r.EmailWarning,
                    r.Idempotent));
            }

            await _db.SaveChangesAsync(ct);
        }

        var grantedCount = finalResults.Count(x => x.Success && !string.Equals(x.Status, "pending_created", StringComparison.OrdinalIgnoreCase) && !string.Equals(x.Status, "skipped", StringComparison.OrdinalIgnoreCase));
        var pendingCount = finalResults.Count(x => x.Success && string.Equals(x.Status, "pending_created", StringComparison.OrdinalIgnoreCase));
        var skippedCount = finalResults.Count(x => x.Success && string.Equals(x.Status, "skipped", StringComparison.OrdinalIgnoreCase));
        var failedCount = finalResults.Count(x => !x.Success);
        var emailSentCount = finalResults.Count(x => x.Success && x.EmailSent);
        var emailFailedCount = finalResults.Count(x => x.Success && !string.IsNullOrWhiteSpace(x.EmailWarning));

        return Result<GrantMolyVipResponseDto>.Success(new GrantMolyVipResponseDto(
            finalResults.Count,
            grantedCount,
            pendingCount,
            skippedCount,
            failedCount,
            finalResults,
            emailSentCount,
            emailFailedCount));
    }

    public async Task<Result<RevokeMolyVipResponseDto>> RevokeVipAsync(
        RevokeMolyVipRequest request, CancellationToken ct = default)
    {
        if (!_molyClient.IsConfigured)
            return Result<RevokeMolyVipResponseDto>.Failure("Chưa cấu hình Integrations:CscaMoliStudio:IntegrationKey.");
        var normalizedEmail = NormalizeEmail(request.Email);
        if (normalizedEmail is null)
            return Result<RevokeMolyVipResponseDto>.Failure("Email không hợp lệ hoặc đang để trống.");

        var (companyId, businessUnitId) = await GetContextAsync(ct);

        // Security: verify email belongs to a student or historical VIP grant of this company
        var isCompanyStudent = await _db.CscaClassStudents
            .AsNoTracking()
            .AnyAsync(s => s.Class.CompanyId == companyId && s.Email != null && s.Email.Trim().ToLower() == normalizedEmail, ct)
            || await _db.MolyVipGrantLogs
            .AsNoTracking()
            .AnyAsync(l => l.CompanyId == companyId && l.StudentEmail.ToLower() == normalizedEmail, ct);

        if (!isCompanyStudent)
            return Result<RevokeMolyVipResponseDto>.Failure("Email này không thuộc học viên hoặc lịch sử cấp VIP của doanh nghiệp.");

        var studentName = await _db.CscaClassStudents
            .AsNoTracking()
            .Where(s => s.Class.CompanyId == companyId && s.Email != null && s.Email.Trim().ToLower() == normalizedEmail)
            .OrderByDescending(s => s.JoinedAt)
            .Select(s => s.StudentName)
            .FirstOrDefaultAsync(ct) ?? normalizedEmail;

        var actorName = _currentUser.Username ?? "InternalAdmin";
        var reasonText = string.IsNullOrWhiteSpace(request.Reason)
            ? (request.RevokeAllSources ? "Thu hồi toàn bộ VIP từ InternalManagement" : "Thu hồi VIP lớp Live từ InternalManagement")
            : request.Reason.Trim();

        RevokeMolyVipResponseDto outcome;
        try
        {
            outcome = await _molyClient.RevokeAsync(
                normalizedEmail,
                request.CancelPending,
                actorName,
                reasonText,
                request.RevokeAllSources,
                ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            _logger.LogError(ex, "Revoke VIP failed on CSCA-MOLI.STUDIO for {Email}", normalizedEmail);
            _db.MolyVipGrantLogs.Add(new MolyVipGrantLog
            {
                CompanyId = companyId,
                BusinessUnitId = businessUnitId,
                StudentEmail = Truncate(normalizedEmail, 255)!,
                StudentName = Truncate(studentName, 200)!,
                GrantedSubjectsJson = "[]",
                Tier = "basic",
                DurationDays = 0,
                Mode = "Failed",
                Reason = Truncate(reasonText, 1000),
                PerformedBy = Truncate(actorName, 200)!,
                ErrorMessage = Truncate($"Lỗi thu hồi VIP trên CSCA-MOLI.STUDIO: {ex.Message}", 1000),
                CreatedAt = DateTime.UtcNow
            });
            await _db.SaveChangesAsync(ct);
            return Result<RevokeMolyVipResponseDto>.Failure($"Không thể thu hồi VIP trên CSCA-MOLI.STUDIO: {ex.Message}");
        }

        _db.MolyVipGrantLogs.Add(new MolyVipGrantLog
        {
            CompanyId = companyId,
            BusinessUnitId = businessUnitId,
            StudentEmail = Truncate(normalizedEmail, 255)!,
            StudentName = Truncate(studentName, 200)!,
            GrantedSubjectsJson = "[]",
            Tier = "basic",
            DurationDays = 0,
            Mode = outcome.Success ? "Revoked" : "Failed",
            Reason = Truncate(reasonText, 1000),
            MolyUserId = outcome.RevokedUserId,
            PerformedBy = Truncate(actorName, 200)!,
            ErrorMessage = outcome.Success ? null : Truncate(outcome.Message, 1000),
            CreatedAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync(ct);

        return outcome.Success
            ? Result<RevokeMolyVipResponseDto>.Success(outcome)
            : Result<RevokeMolyVipResponseDto>.Failure(outcome.Message);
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

    private sealed record GrantItemContext(
        string Email,
        string Name,
        IReadOnlyList<string> Subjects,
        string ClassCodes,
        string Reason,
        DateTime? FixedExp);
}
