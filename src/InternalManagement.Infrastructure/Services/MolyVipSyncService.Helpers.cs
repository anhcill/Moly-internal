using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using InternalManagement.Application.Features.CscaInterview.DTOs;
using InternalManagement.Domain.Entities.CscaInterview;
using InternalManagement.Domain.Entities.EdTech;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Services;

public sealed partial class MolyVipSyncService
{
    private async Task<List<CscaClass>> LoadScopedClassesAsync(
        Guid companyId, Guid? businessUnitId, CancellationToken ct)
    {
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
        await SubjectSyncGate.WaitAsync(ct);
        try
        {
            var existing = await _db.Subjects
                .Where(s => s.CompanyId == companyId)
                .ToListAsync(ct);
            var existingByCode = existing
                .GroupBy(s => s.Code.Trim().ToUpperInvariant(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var count = 0;
            foreach (var remote in remoteSubjects)
            {
                if (string.IsNullOrWhiteSpace(remote.Code) || string.IsNullOrWhiteSpace(remote.Name))
                    continue;
                var code = remote.Code.Trim().ToUpperInvariant();
                if (!existingByCode.TryGetValue(code, out var match))
                {
                    var created = new Subject
                    {
                        CompanyId = companyId,
                        BusinessUnitId = businessUnitId,
                        Code = code,
                        Name = remote.Name.Trim()
                    };
                    _db.Subjects.Add(created);
                    existingByCode[code] = created;
                    count++;
                }
                else if (!string.Equals(match.Name, remote.Name.Trim(), StringComparison.Ordinal))
                {
                    match.Name = remote.Name.Trim();
                    count++;
                }
            }

            if (count > 0)
            {
                try
                {
                    await _db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException)
                {
                    // Another concurrent catalog sync inserted the same subject first; detach added rows safely.
                    if (_db is DbContext dbCtx)
                    {
                        foreach (var entry in dbCtx.ChangeTracker.Entries<Subject>().Where(e => e.State == EntityState.Added).ToList())
                            entry.State = EntityState.Detached;
                    }
                    return 0;
                }
            }
            return count;
        }
        finally
        {
            SubjectSyncGate.Release();
        }
    }

    private static MolyVipClassOverviewDto BuildClassOverview(
        CscaClass cls,
        DateTime utcNow,
        Dictionary<string, MolyStudioLookupUser>? lookupMap,
        string paymentFilter = "PaidOrPartial")
    {
        var (lifecycle, daysRemaining) = MolySubjectClassifier.EvaluateClassLifecycle(cls.Status, cls.EndDate, utcNow);
        var suggested = cls.MolySubjectCode ?? MolySubjectClassifier.InferSubjectCode(cls.Name, cls.Course?.Title, cls.Code);
        var classSubject = (cls.MolySubjectCode ?? suggested)?.Trim().ToUpperInvariant();
        if (classSubject == "ALL") classSubject = "*";

        var activeStudents = cls.Students.Where(s => MatchesPaymentFilter(s.PaymentStatus, paymentFilter)).ToList();
        var withEmail = activeStudents.Count(s => NormalizeEmail(s.Email) is not null);

        var eligiblePending = 0;
        var covered = 0;
        if (lookupMap is not null && !string.IsNullOrWhiteSpace(classSubject))
        {
            var seenEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in activeStudents)
            {
                var norm = NormalizeEmail(s.Email);
                if (norm is null || !seenEmails.Add(norm)) continue;
                lookupMap.TryGetValue(norm, out var moly);
                if (IsSubjectCoveredByMoly(classSubject, moly, utcNow))
                    covered++;
                else
                    eligiblePending++;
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

    private static bool IsSubjectCoveredByMoly(string requiredSubject, MolyStudioLookupUser? moly, DateTime utcNow)
    {
        if (moly is null) return false;
        var currentSubjects = moly.IsActiveVip
            ? (moly.AllowedSubjects ?? []).Select(s => s.Trim().ToUpperInvariant()).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : [];
        var activePendingGrants = (moly.PendingGrants ?? [])
            .Where(p => !p.FixedExpiresAt.HasValue || EnsureUtc(p.FixedExpiresAt)!.Value > utcNow)
            .ToList();
        var pendingSubjects = activePendingGrants
            .SelectMany(p => p.AllowedSubjects ?? [])
            .Select(s => s.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var coveredAllCurrent = moly.IsActiveVip && (
            currentSubjects.Contains("*")
            || currentSubjects.Contains("ALL")
            || string.Equals(moly.SubscriptionTier, "premium", StringComparison.OrdinalIgnoreCase)
            || CoversAllCanonicalSubjects(currentSubjects));
        var coveredAllPending = pendingSubjects.Contains("*")
            || pendingSubjects.Contains("ALL")
            || activePendingGrants.Any(p => string.Equals(p.Tier, "premium", StringComparison.OrdinalIgnoreCase))
            || CoversAllCanonicalSubjects(pendingSubjects);

        if (coveredAllCurrent || coveredAllPending) return true;
        if (requiredSubject is "*" or "ALL") return false;
        return currentSubjects.Contains(requiredSubject, StringComparer.OrdinalIgnoreCase)
            || pendingSubjects.Contains(requiredSubject, StringComparer.OrdinalIgnoreCase);
    }

    private static MolyVipLiveStudentDto BuildLiveStudentDto(
        string emailNorm,
        List<(CscaClass Class, CscaClassStudent Student)> rows,
        MolyStudioLookupUser? moly,
        bool connected,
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

        // Convert EndDate to end-of-day Vietnam (23:59:59+07:00 = 16:59:59Z) so VIP covers the full final day of class
        var suggestedEndDate = enrollments
            .Where(e => e.EndDate.HasValue)
            .Select(e => ToVietnamEndOfDayUtc(e.EndDate!.Value))
            .Where(d => d > utcNow)
            .OrderByDescending(d => d)
            .Cast<DateTime?>()
            .FirstOrDefault();

        var currentSubjects = moly?.IsActiveVip == true
            ? (moly.AllowedSubjects ?? []).Select(s => s.Trim().ToUpperInvariant()).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : new List<string>();
        var activePendingGrants = (moly?.PendingGrants ?? [])
            .Where(p => !p.FixedExpiresAt.HasValue || EnsureUtc(p.FixedExpiresAt)!.Value > utcNow)
            .ToList();
        var pendingSubjects = activePendingGrants
            .SelectMany(p => p.AllowedSubjects ?? [])
            .Select(s => s.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var coveredByCurrent = moly?.IsActiveVip == true && (
            currentSubjects.Contains("*")
            || currentSubjects.Contains("ALL")
            || string.Equals(moly.SubscriptionTier, "premium", StringComparison.OrdinalIgnoreCase)
            || CoversAllCanonicalSubjects(currentSubjects));
        var coveredByPending = pendingSubjects.Contains("*")
            || pendingSubjects.Contains("ALL")
            || activePendingGrants.Any(p => string.Equals(p.Tier, "premium", StringComparison.OrdinalIgnoreCase))
            || CoversAllCanonicalSubjects(pendingSubjects);

        var missingFromCurrent = coveredByCurrent
            ? new List<string>()
            : requiredSubjects.Where(req =>
                !currentSubjects.Contains(req, StringComparer.OrdinalIgnoreCase)).ToList();

        var missingSubjects = (coveredByCurrent || coveredByPending)
            ? new List<string>()
            : missingFromCurrent.Where(req =>
                !pendingSubjects.Contains(req, StringComparer.OrdinalIgnoreCase)).ToList();

        string syncStatus;
        string syncStatusLabel;
        if (!connected)
        {
            syncStatus = "Disconnected";
            syncStatusLabel = "Chưa kết nối Moly Studio";
        }
        else if (requiredSubjects.Count == 0 && hasUnmapped)
        {
            syncStatus = "UnmappedSubject";
            syncStatusLabel = "Lớp chưa gán môn";
        }
        else if (missingSubjects.Count == 0)
        {
            if (missingFromCurrent.Count == 0 && moly?.IsActiveVip == true)
            {
                syncStatus = "Covered";
                syncStatusLabel = hasUnmapped ? "Đã đủ môn (còn lớp chưa gán)" : "Đã đủ môn VIP";
            }
            else if (activePendingGrants.Count > 0)
            {
                syncStatus = "PendingCreated";
                syncStatusLabel = moly?.IsActiveVip == true
                    ? "VIP + Pending chờ HV vào web"
                    : "Đã cấp Pending (Chờ HV vào web)";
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
            MolyExpiresAt = EnsureUtc(moly?.VipExpiresAt),
            PendingGrantCount = activePendingGrants.Count,
            SyncStatus = syncStatus,
            SyncStatusLabel = syncStatusLabel,
            HasUnmappedClass = hasUnmapped,
            HasEndedClassOnly = hasEndedOnly,
            HasEndingSoonClass = hasEndingSoon,
            SuggestedEndDate = suggestedEndDate
        };
    }

    private static bool CoversAllCanonicalSubjects(IReadOnlyCollection<string> subjects)
        => MolySubjectClassifier.CanonicalSubjectCodes.All(c => subjects.Contains(c, StringComparer.OrdinalIgnoreCase));

    private static IReadOnlyList<string> NormalizeOutboundSubjects(IEnumerable<string> raw)
        => raw
            .Select(MolySubjectClassifier.NormalizeSubjectCode)
            .Where(s => s is not null)
            .Select(s => s == "ALL" ? "*" : s!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static DateTime ToVietnamEndOfDayUtc(DateTime rawDate)
    {
        var vnDate = DateTime.SpecifyKind(rawDate, DateTimeKind.Utc).AddHours(7).Date;
        // 23:59:59+07:00 == 16:59:59Z on the same Vietnam calendar date
        return new DateTime(vnDate.Year, vnDate.Month, vnDate.Day, 16, 59, 59, DateTimeKind.Utc);
    }

    private static DateTime? NormalizeFixedExpiryUtc(DateTime? raw, bool useClassEndDate)
    {
        if (!raw.HasValue) return null;
        var utc = EnsureUtc(raw.Value)!.Value;
        // If caller passed a date-only midnight timestamp from class EndDate, extend to end-of-day Vietnam
        if (useClassEndDate && utc.TimeOfDay == TimeSpan.Zero)
            return ToVietnamEndOfDayUtc(utc);
        return utc;
    }

    private static DateTime? EnsureUtc(DateTime? dt)
    {
        if (!dt.HasValue) return null;
        return dt.Value.Kind switch
        {
            DateTimeKind.Utc => dt.Value,
            DateTimeKind.Local => dt.Value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt.Value, DateTimeKind.Utc)
        };
    }

    private static string BuildDeterministicExternalRef(
        DateTime utcNow,
        string emailNorm,
        string tier,
        IReadOnlyList<string> subjects,
        string classCodes)
    {
        var sortedSubjects = string.Join(",", subjects.OrderBy(s => s, StringComparer.OrdinalIgnoreCase));
        var fingerprintSource = $"{utcNow:yyyyMMdd}|{emailNorm}|{tier}|{sortedSubjects}|{classCodes.Trim().ToUpperInvariant()}";
        var hashHex = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprintSource)))[..16];
        var extRef = $"im:{utcNow:yyyyMMdd}:{hashHex}:{sortedSubjects}";
        return extRef.Length <= 120 ? extRef : extRef[..120];
    }

    private static string? Truncate(string? value, int maxLen)
    {
        if (value is null) return null;
        return value.Length <= maxLen ? value : value[..maxLen];
    }

    private static bool MatchesClassType(CscaClass cls, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter) || string.Equals(filter, "ALL", StringComparison.OrdinalIgnoreCase))
            return true;
        return string.Equals(cls.ClassType, filter, StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesPaymentFilter(PaymentStatus status, string? filter)
    {
        return filter switch
        {
            "PaidOnly" => status == PaymentStatus.Paid,
            "CancelledOrRefunded" => status is PaymentStatus.Cancelled or PaymentStatus.Refunded,
            "All" => true,
            _ => status is PaymentStatus.Paid or PaymentStatus.Partial
        };
    }

    private static string? NormalizeEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var cleaned = email.Trim().Trim('\uFEFF', '\u200B', '\u200C', '\u200D').Trim().ToLowerInvariant();
        if (cleaned.Length < 5 || cleaned.Length > 254 || cleaned.Any(char.IsWhiteSpace)) return null;
        var atIdx = cleaned.IndexOf('@');
        if (atIdx <= 0 || atIdx != cleaned.LastIndexOf('@') || atIdx >= cleaned.Length - 3) return null;
        var domain = cleaned[(atIdx + 1)..];
        if (!domain.Contains('.') || domain.StartsWith('.') || domain.EndsWith('.')) return null;
        return cleaned;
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
            throw new UnauthorizedAccessException("Không xác định được doanh nghiệp (CompanyId) của phiên đăng nhập.");
        }
        var resolvedCompanyId = companyId.Value;
        var cscaBusinessUnitId = await _db.BusinessUnits
            .AsNoTracking()
            .Where(bu => bu.CompanyId == resolvedCompanyId && bu.Code == "CSCA")
            .Select(bu => (Guid?)bu.Id)
            .FirstOrDefaultAsync(ct);
        return (resolvedCompanyId, cscaBusinessUnitId ?? _currentUser.BusinessUnitId);
    }
}
