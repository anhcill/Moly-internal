using System.Globalization;
using System.Net.Http.Json;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    public sealed record MolySubjectItem(int Id, string Code, string Name, string? Slug);

    public sealed record MolyVipPackageItem(
        int Id,
        string Name,
        string Tier,
        int DurationDays,
        decimal Price,
        IReadOnlyList<string> AllowedSubjects,
        bool RequiresSubjectChoice);

    public sealed record MolyVipClassOverviewItem(
        Guid ClassId,
        string Code,
        string Name,
        string Batch,
        string CourseTitle,
        string ClassType,
        string Status,
        bool IsTrialEffective,
        DateTime? StartDate,
        DateTime? EndDate,
        string LifecycleStatus,
        int? DaysRemaining,
        string? MolySubjectCode,
        string? SuggestedSubjectCode,
        string SubjectDisplay,
        int TotalStudents,
        int StudentsWithEmail,
        int EligiblePendingApprovalCount,
        int CoveredVipCount)
    {
        public string LifecycleDisplay => LifecycleStatus switch
        {
            "Ended" => DaysRemaining.HasValue ? $"Đã kết thúc ({Math.Abs(DaysRemaining.Value)}n trước)" : "Đã kết thúc",
            "EndingSoon" => DaysRemaining.HasValue ? $"Sắp kết thúc (còn {DaysRemaining.Value}n)" : "Sắp kết thúc",
            "NoEndDate" => "Chưa đặt ngày KT",
            _ => DaysRemaining.HasValue ? $"Đang học (còn {DaysRemaining.Value}n)" : "Đang học"
        };

        public string EndDateDisplay => EndDate.HasValue
            ? EndDate.Value.ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            : "—";
    }

    public sealed record MolyVipStudentEnrollmentItem(
        Guid ClassId,
        Guid StudentRecordId,
        string ClassCode,
        string ClassName,
        string Batch,
        string ClassType,
        string ClassStatus,
        bool IsTrialEffective,
        DateTime? EndDate,
        string LifecycleStatus,
        int? DaysRemaining,
        string? MolySubjectCode,
        string? SuggestedSubjectCode,
        int PaymentStatus,
        decimal PaidAmount,
        decimal PayableAmount);

    public sealed record MolyVipLiveStudentItem(
        string Email,
        string StudentName,
        string? PhoneNumber,
        string? StudentCode,
        IReadOnlyList<MolyVipStudentEnrollmentItem> Enrollments,
        IReadOnlyList<string> RequiredSubjects,
        IReadOnlyList<string> MolyCurrentSubjects,
        IReadOnlyList<string> MolyPendingSubjects,
        IReadOnlyList<string> MissingSubjects,
        bool MolyExists,
        int? MolyUserId,
        bool MolyIsActiveVip,
        bool MolyIsExpiredVip,
        string MolyTier,
        DateTime? MolyExpiresAt,
        int PendingGrantCount,
        string SyncStatus,
        string SyncStatusLabel,
        bool HasUnmappedClass,
        bool HasEndedClassOnly,
        bool HasEndingSoonClass,
        DateTime? SuggestedEndDate);

    public sealed record MolyVipWorkspaceSummaryItem(
        int TotalStudents,
        int NeedsApprovalCount,
        int MissingSubjectsCount,
        int NeedsPendingAccountCount,
        int PendingWaitingCount,
        int CoveredCount,
        int UnmappedClassCount,
        int EndingSoonClassCount,
        int EndedClassCount,
        int StudentsMissingEmailCount);

    public sealed record MolyVipCatalogResponseItem(
        bool Connected,
        string? ConnectionMessage,
        IReadOnlyList<MolySubjectItem> Subjects,
        IReadOnlyList<MolyVipPackageItem> Packages,
        IReadOnlyList<MolyVipClassOverviewItem> Classes,
        int SyncedSubjectsCount);

    public sealed record MolyVipLiveStudentsResponseItem(
        bool Connected,
        string? ConnectionMessage,
        MolyVipWorkspaceSummaryItem Summary,
        IReadOnlyList<MolySubjectItem> Subjects,
        IReadOnlyList<MolyVipPackageItem> Packages,
        IReadOnlyList<MolyVipClassOverviewItem> Classes,
        IReadOnlyList<MolyVipLiveStudentItem> Students);

    public sealed record AutoMapSubjectsResultItem(
        int UpdatedCount,
        int UnresolvedCount,
        IReadOnlyList<string> UpdatedClasses,
        IReadOnlyList<string> UnresolvedClasses);

    public sealed record GrantMolyVipTargetPayload(
        string Email,
        string? StudentName = null,
        IReadOnlyList<string>? OverrideSubjects = null,
        string? SourceClassCodes = null,
        DateTime? FixedExpiresAt = null);

    public sealed record GrantMolyVipPayload(
        IReadOnlyList<GrantMolyVipTargetPayload> Targets,
        Guid? ApproveClassId = null,
        string SubjectMode = "MissingOnly",
        string Tier = "vip",
        int DurationDays = 90,
        bool UseClassEndDate = false,
        DateTime? FixedExpiresAt = null,
        bool AllowPending = true,
        bool SendEmail = true,
        string? Reason = null,
        string PaymentFilter = "PaidOrPartial",
        string ClassTypeFilter = "LIVE",
        bool IncludeTrial = false,
        bool IncludeEndedClasses = true);

    public sealed record GrantMolyVipItemResult(
        string Email,
        string StudentName,
        bool Success,
        string Status,
        string Message,
        IReadOnlyList<string> GrantedSubjects,
        DateTime? VipExpiresAt,
        bool EmailSent = false,
        string? EmailWarning = null,
        bool Idempotent = false);

    public sealed record GrantMolyVipResponseItem(
        int Total,
        int GrantedCount,
        int PendingCount,
        int SkippedCount,
        int FailedCount,
        IReadOnlyList<GrantMolyVipItemResult> Results,
        int EmailSentCount = 0,
        int EmailFailedCount = 0);

    public sealed record RevokeMolyVipResponseItem(
        bool Success,
        string Message,
        int? RevokedUserId,
        int CancelledPendingCount);

    public sealed record MolyVipGrantLogItem(
        Guid Id,
        string StudentEmail,
        string StudentName,
        IReadOnlyList<string> GrantedSubjects,
        string Tier,
        int DurationDays,
        string Mode,
        string? SourceClassCodes,
        string? Reason,
        DateTime? MolyExpiresAt,
        string PerformedBy,
        string? ErrorMessage,
        DateTime CreatedAt)
    {
        public string SubjectsDisplay => FormatMolySubjectList(GrantedSubjects);
        public string TierDisplay => string.Equals(Tier, "premium", StringComparison.OrdinalIgnoreCase)
            ? "Premium"
            : string.Equals(Tier, "vip", StringComparison.OrdinalIgnoreCase) ? "VIP" : Tier;
        public string CreatedAtLocalDisplay => DateTime.SpecifyKind(CreatedAt, DateTimeKind.Utc)
            .ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        public string MolyExpiresDisplay => MolyExpiresAt.HasValue
            ? DateTime.SpecifyKind(MolyExpiresAt.Value, DateTimeKind.Utc).ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            : "—";
        public string ModeDisplay => Mode switch
        {
            "GrantedImmediate" => "Đã cấp ngay",
            "PendingCreated" => "Tạo Pending (Chờ HV)",
            "Revoked" => "Đã thu hồi",
            "Failed" => "Lỗi",
            _ => Mode
        };
    }

    public static string FormatMolySubjectList(IEnumerable<string>? codes)
    {
        if (codes is null) return "—";
        var list = codes.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim().ToUpperInvariant()).Distinct().ToList();
        if (list.Count == 0) return "—";
        if (list.Contains("*") || list.Contains("ALL")) return "Tất cả môn";
        return string.Join(", ", list.Select(c => c switch
        {
            "MATH" => "Toán",
            "PHYSICS" => "Vật lý",
            "CHEMISTRY" => "Hóa học",
            "CHINESE_SOC" => "Tiếng Trung XH",
            "CHINESE_SCI" => "Tiếng Trung TN",
            _ => c
        }));
    }

    public async Task<MolyVipCatalogResponseItem?> SyncMolyVipCatalogAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync("api/v1/csca/moly-vip/catalog", ct), ct);
        await EnsureCscaSuccessAsync(response, "Đồng bộ danh mục môn & gói VIP Moly thất bại", ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<MolyVipCatalogResponseItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<MolyVipLiveStudentsResponseItem?> GetMolyVipLiveStudentsAsync(
        string? search = null,
        string? batch = null,
        Guid? classId = null,
        string? subjectCode = null,
        string? syncStatus = null,
        string classType = "LIVE",
        string paymentFilter = "PaidOrPartial",
        string classLifecycle = "ALL",
        bool includeTrial = false,
        bool includeEndedClasses = true,
        CancellationToken ct = default)
    {
        var parts = new List<string>
        {
            $"classType={Uri.EscapeDataString(classType)}",
            $"paymentFilter={Uri.EscapeDataString(paymentFilter)}",
            $"classLifecycle={Uri.EscapeDataString(classLifecycle)}",
            $"includeTrial={includeTrial.ToString().ToLowerInvariant()}",
            $"includeEndedClasses={includeEndedClasses.ToString().ToLowerInvariant()}"
        };
        if (!string.IsNullOrWhiteSpace(search)) parts.Add($"search={Uri.EscapeDataString(search.Trim())}");
        if (!string.IsNullOrWhiteSpace(batch)) parts.Add($"batch={Uri.EscapeDataString(batch.Trim())}");
        if (classId.HasValue) parts.Add($"classId={classId.Value:D}");
        if (!string.IsNullOrWhiteSpace(subjectCode)) parts.Add($"subjectCode={Uri.EscapeDataString(subjectCode)}");
        if (!string.IsNullOrWhiteSpace(syncStatus)) parts.Add($"syncStatus={Uri.EscapeDataString(syncStatus)}");

        var url = "api/v1/csca/moly-vip/live-students?" + string.Join("&", parts);
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        await EnsureCscaSuccessAsync(response, "Tải danh sách duyệt VIP Moly thất bại", ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<MolyVipLiveStudentsResponseItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<MolyVipClassOverviewItem?> UpdateClassMolySubjectAsync(
        Guid classId, string? molySubjectCode, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(
            () => _httpClient.PutAsJsonAsync($"api/v1/csca/moly-vip/classes/{classId:D}/subject", new { MolySubjectCode = molySubjectCode }, _jsonOptions, ct),
            ct);
        await EnsureCscaSuccessAsync(response, "Cập nhật môn học Moly cho lớp thất bại", ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<MolyVipClassOverviewItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<AutoMapSubjectsResultItem?> AutoMapClassMolySubjectsAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(
            () => _httpClient.PostAsync("api/v1/csca/moly-vip/classes/auto-map-subjects", null, ct),
            ct);
        await EnsureCscaSuccessAsync(response, "Tự động gán môn cho lớp thất bại", ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<AutoMapSubjectsResultItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<GrantMolyVipResponseItem?> GrantMolyVipAsync(GrantMolyVipPayload payload, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(
            () => _httpClient.PostAsJsonAsync("api/v1/csca/moly-vip/grant", payload, _jsonOptions, ct),
            ct);
        await EnsureCscaSuccessAsync(response, "Duyệt cấp VIP Moly thất bại", ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<GrantMolyVipResponseItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<RevokeMolyVipResponseItem?> RevokeMolyVipAsync(
        string email, bool cancelPending = true, string? reason = null, bool revokeAllSources = false, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(
            () => _httpClient.PostAsJsonAsync("api/v1/csca/moly-vip/revoke", new { Email = email, CancelPending = cancelPending, Reason = reason, RevokeAllSources = revokeAllSources }, _jsonOptions, ct),
            ct);
        await EnsureCscaSuccessAsync(response, "Thu hồi VIP Moly thất bại", ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<RevokeMolyVipResponseItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<List<MolyVipGrantLogItem>?> GetMolyVipGrantHistoryAsync(
        string? search = null, int limit = 100, CancellationToken ct = default)
    {
        var url = $"api/v1/csca/moly-vip/history?limit={limit}";
        if (!string.IsNullOrWhiteSpace(search)) url += $"&search={Uri.EscapeDataString(search.Trim())}";
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        await EnsureCscaSuccessAsync(response, "Tải lịch sử cấp VIP Moly thất bại", ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<MolyVipGrantLogItem>>>(_jsonOptions, ct);
        return envelope?.Data;
    }
}
