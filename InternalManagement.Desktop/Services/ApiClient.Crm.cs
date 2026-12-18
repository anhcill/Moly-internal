using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    public sealed record CrmLeadActivityItem(
        Guid Id,
        Guid LeadId,
        string ActivityType,
        string Content,
        DateTime? NextFollowUpAt,
        string? CreatedBy,
        DateTime CreatedAt)
    {
        public string CreatedAtDisplay => CreatedAt.AddHours(7).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        public string NextFollowUpDisplay => NextFollowUpAt.HasValue
            ? NextFollowUpAt.Value.AddHours(7).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
            : "—";

        public string ActivityTypeLabel => ActivityType switch
        {
            "Call" => "Gọi điện",
            "Zalo" => "Zalo / Tin nhắn",
            "Email" => "Email",
            "StageChanged" => "Chuyển giai đoạn",
            "Converted" => "Chốt thành công",
            _ => "Ghi chú"
        };
    }

    public sealed record CrmLeadItem(
        Guid Id,
        string LeadCode,
        string BusinessSegment,
        Guid? PartyId,
        string FullName,
        string? Phone,
        string? Email,
        string Source,
        string InterestType,
        string? InterestedSubjectCode,
        string Stage,
        Guid? AssignedEmployeeId,
        string? AssignedEmployeeName,
        decimal EstimatedValue,
        DateTime? NextFollowUpAt,
        string? LostReason,
        string? Notes,
        string? ConvertedEntityType,
        Guid? ConvertedEntityId,
        DateTime? ConvertedAt,
        decimal CommissionAmount,
        Guid? CommissionWorkEntryId,
        int ActivityCount,
        DateTime CreatedAt,
        DateTime? UpdatedAt)
    {
        private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");

        public string StageLabel => Stage switch
        {
            "New" => "Mới",
            "Contacted" => "Đang tư vấn",
            "TrialScheduled" => "Học thử",
            "Quoted" => "Báo giá",
            "Won" => "Chốt thành công",
            "Lost" => "Thất bại",
            _ => Stage
        };

        public string InterestLabel => InterestType switch
        {
            "CSCA_CLASS" => string.IsNullOrWhiteSpace(InterestedSubjectCode) ? "Lớp CSCA" : $"CSCA · {InterestedSubjectCode}",
            "MOCK_INTERVIEW" => "Mock Interview",
            "FASHION_ORDER" => "Đơn Thời trang",
            _ => InterestType
        };

        public string ContactSummary => string.Join(" · ",
            new[] { Phone, Email }.Where(s => !string.IsNullOrWhiteSpace(s)));

        public string SaleDisplay => string.IsNullOrWhiteSpace(AssignedEmployeeName) ? "Chưa phân công" : AssignedEmployeeName;

        public string EstimatedValueDisplay => EstimatedValue > 0
            ? EstimatedValue.ToString("#,##0", ViCulture) + " đ"
            : "—";

        public string NextFollowUpDisplay => NextFollowUpAt.HasValue
            ? NextFollowUpAt.Value.AddHours(7).ToString("dd/MM HH:mm", CultureInfo.InvariantCulture)
            : "—";

        public bool IsDueToday
        {
            get
            {
                if (!NextFollowUpAt.HasValue || Stage is "Won" or "Lost") return false;
                var vnEndOfToday = DateTime.UtcNow.AddHours(7).Date.AddDays(1).AddTicks(-1);
                return NextFollowUpAt.Value.AddHours(7) <= vnEndOfToday;
            }
        }
    }

    public sealed record CrmLeadDetailItem(
        CrmLeadItem Lead,
        IReadOnlyList<CrmLeadActivityItem> Activities);

    public sealed record CrmConvertResultItem(
        CrmLeadItem Lead,
        string ConvertedEntityType,
        Guid ConvertedEntityId,
        decimal CommissionAmount,
        Guid? CommissionWorkEntryId);

    public sealed record CrmStageCountItem(string Stage, int Count, decimal EstimatedValue);

    public sealed record CrmSourceAnalyticsItem(
        string Source,
        int TotalLeads,
        int WonLeads,
        decimal ConversionRatePercent,
        decimal WonValue)
    {
        public string ConversionRateDisplay => ConversionRatePercent.ToString("0.0", CultureInfo.InvariantCulture) + "%";
        public string WonValueDisplay => WonValue.ToString("#,##0", CultureInfo.GetCultureInfo("vi-VN")) + " đ";
    }

    public sealed record CrmSaleLeaderboardItem(
        Guid? EmployeeId,
        string EmployeeName,
        int TotalLeads,
        int WonLeads,
        decimal ConversionRatePercent,
        decimal WonValue,
        decimal TotalCommission)
    {
        public string ConversionRateDisplay => ConversionRatePercent.ToString("0.0", CultureInfo.InvariantCulture) + "%";
        public string WonValueDisplay => WonValue.ToString("#,##0", CultureInfo.GetCultureInfo("vi-VN")) + " đ";
        public string CommissionDisplay => TotalCommission.ToString("#,##0", CultureInfo.GetCultureInfo("vi-VN")) + " đ";
    }

    public sealed record CrmMonthlyWonItem(int Month, int WonCount, decimal WonValue);

    public sealed record CrmAnalyticsItem(
        int Year,
        int TotalLeads,
        int DueTodayCount,
        int WonLeads,
        int LostLeads,
        decimal ConversionRatePercent,
        decimal TotalPipelineValue,
        decimal TotalWonValue,
        IReadOnlyList<CrmStageCountItem> ByStage,
        IReadOnlyList<CrmSourceAnalyticsItem> BySource,
        IReadOnlyList<CrmSaleLeaderboardItem> BySaleEmployee,
        IReadOnlyList<CrmMonthlyWonItem> MonthlyWon);

    public async Task<PaginatedData<CrmLeadItem>?> GetCrmLeadsAsync(
        string? businessSegment = null,
        string? stage = null,
        string? source = null,
        Guid? assignedEmployeeId = null,
        bool followUpTodayOnly = false,
        string? search = null,
        int pageIndex = 1,
        int pageSize = 100,
        CancellationToken ct = default)
    {
        var query = new List<string>
        {
            $"pageIndex={Math.Max(1, pageIndex)}",
            $"pageSize={Math.Clamp(pageSize, 10, 200)}",
            $"followUpTodayOnly={followUpTodayOnly.ToString().ToLowerInvariant()}"
        };
        if (!string.IsNullOrWhiteSpace(businessSegment))
            query.Add($"businessSegment={Uri.EscapeDataString(businessSegment.Trim())}");
        if (!string.IsNullOrWhiteSpace(stage))
            query.Add($"stage={Uri.EscapeDataString(stage.Trim())}");
        if (!string.IsNullOrWhiteSpace(source))
            query.Add($"source={Uri.EscapeDataString(source.Trim())}");
        if (assignedEmployeeId.HasValue && assignedEmployeeId.Value != Guid.Empty)
            query.Add($"assignedEmployeeId={assignedEmployeeId.Value:D}");
        if (!string.IsNullOrWhiteSpace(search))
            query.Add($"search={Uri.EscapeDataString(search.Trim())}");

        var url = "api/v1/crm/leads?" + string.Join("&", query);
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            (_lastApiError.Value ??= new ApiFailureScope()).Message = "Máy chủ API hiện tại chưa cập nhật phân hệ CRM (404). Hãy deploy bản mới lên Railway.";
            return null;
        }
        if (!await CheckManagementResponseAsync(response, "Tải danh sách khách tiềm năng CRM", ct)) return null;

        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<PaginatedData<CrmLeadItem>>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<CrmLeadDetailItem?> GetCrmLeadDetailAsync(Guid id, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync($"api/v1/crm/leads/{id:D}", ct), ct);
        if (!await CheckManagementResponseAsync(response, "Tải chi tiết Lead CRM", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CrmLeadDetailItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<CrmLeadItem?> CreateCrmLeadAsync(object payload, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync("api/v1/crm/leads", payload, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Tạo khách tiềm năng CRM", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CrmLeadItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<CrmLeadItem?> UpdateCrmLeadAsync(Guid id, object payload, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PutAsJsonAsync($"api/v1/crm/leads/{id:D}", payload, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Cập nhật Lead CRM", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CrmLeadItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<CrmLeadItem?> UpdateCrmLeadStageAsync(Guid id, string stage, string? note = null, string? lostReason = null, CancellationToken ct = default)
    {
        var req = new { Stage = stage, Note = note, LostReason = lostReason };
        using var response = await SendWithRefreshAsync(() => _httpClient.PatchAsJsonAsync($"api/v1/crm/leads/{id:D}/stage", req, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Chuyển giai đoạn Lead CRM", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CrmLeadItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<bool> DeleteCrmLeadAsync(Guid id, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.DeleteAsync($"api/v1/crm/leads/{id:D}", ct), ct);
        return await CheckManagementResponseAsync(response, "Xóa Lead CRM", ct);
    }

    public async Task<CrmLeadActivityItem?> AddCrmLeadActivityAsync(Guid leadId, string activityType, string content, DateTime? nextFollowUpAt = null, CancellationToken ct = default)
    {
        var req = new { ActivityType = activityType, Content = content, NextFollowUpAt = nextFollowUpAt };
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync($"api/v1/crm/leads/{leadId:D}/activities", req, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Ghi lịch sử chăm sóc Lead", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CrmLeadActivityItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<CrmConvertResultItem?> ConvertCrmLeadToCscaStudentAsync(Guid leadId, object payload, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync($"api/v1/crm/leads/{leadId:D}/convert-to-csca-student", payload, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Chốt Lead vào lớp CSCA", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CrmConvertResultItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<CrmConvertResultItem?> ConvertCrmLeadToSalesOrderAsync(Guid leadId, object payload, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync($"api/v1/crm/leads/{leadId:D}/convert-to-sales-order", payload, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Chốt Lead sang đơn Thời trang", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CrmConvertResultItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<CrmAnalyticsItem?> GetCrmAnalyticsAsync(string? businessSegment = null, int? year = null, CancellationToken ct = default)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(businessSegment))
            query.Add($"businessSegment={Uri.EscapeDataString(businessSegment.Trim())}");
        if (year.HasValue)
            query.Add($"year={year.Value}");

        var url = query.Count > 0 ? "api/v1/crm/analytics?" + string.Join("&", query) : "api/v1/crm/analytics";
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (!await CheckManagementResponseAsync(response, "Tải báo cáo CRM", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CrmAnalyticsItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }
}
