using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Web;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    public sealed record AuditLogEntryItem(
        Guid Id,
        Guid? UserId,
        string? Username,
        string? UserFullName,
        string Action,
        string EntityName,
        string? EntityId,
        string? OldValues,
        string? NewValues,
        string? IpAddress,
        DateTime CreatedAt)
    {
        public string CreatedAtDisplay => CreatedAt.AddHours(7).ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture);

        public string ActionLabel => Action switch
        {
            "Create" => "Tạo mới",
            "Update" => "Cập nhật",
            "Delete" => "Xóa",
            _ => Action
        };

        public string EntityDisplayName => EntityName switch
        {
            "Employee" => "Nhân sự",
            "Payslip" => "Phiếu lương",
            "PayrollPeriod" => "Kỳ lương",
            "PayrollAdjustment" => "Điều chỉnh lương",
            "FinanceTransaction" => "Giao dịch tài chính",
            "TeacherPayment" => "Thanh toán giáo viên",
            "CscaClass" => "Lớp học CSCA",
            "CscaClassStudent" => "Học viên CSCA",
            "User" => "Tài khoản",
            "Role" => "Vai trò RBAC",
            "SalesOrder" => "Đơn hàng",
            "InventoryMovement" => "Biến động kho",
            "Branch" => "Chi nhánh",
            "TenantSetting" => "Cài đặt công ty",
            "CompanyModule" => "Phân hệ",
            _ => EntityName
        };

        public string ActorDisplay
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(UserFullName) && !string.IsNullOrWhiteSpace(Username))
                    return $"{UserFullName} ({Username})";
                if (!string.IsNullOrWhiteSpace(UserFullName))
                    return UserFullName;
                if (!string.IsNullOrWhiteSpace(Username))
                    return Username;
                return "Hệ thống";
            }
        }

        public string ShortEntityId
        {
            get
            {
                if (string.IsNullOrWhiteSpace(EntityId)) return "—";
                return EntityId.Length > 12 ? EntityId[..8] + "…" : EntityId;
            }
        }
    }

    public sealed record AppNotificationItem(
        Guid Id,
        string Category,
        string Severity,
        string Title,
        string Message,
        string? TargetType,
        string? TargetId,
        bool IsRead,
        DateTime? ReadAt,
        DateTime CreatedAt)
    {
        public string CreatedAtDisplay => CreatedAt.AddHours(7).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

        public string CategoryLabel => Category switch
        {
            "Debt" => "Công nợ",
            "Inventory" or "Stock" => "Tồn kho",
            "Payroll" => "Bảng lương",
            "DeadLetter" or "Sync" => "Đồng bộ",
            "Security" => "Bảo mật",
            _ => "Hệ thống"
        };
    }

    public sealed record NotificationFeedResult(
        int UnreadCount,
        IReadOnlyList<AppNotificationItem> Items);

    public sealed record AlertsScanSummary(
        int CreatedCount,
        int DebtAlerts,
        int InventoryAlerts,
        int PayrollAlerts,
        int DeadLetterAlerts,
        DateTime ScannedAtUtc);

    public async Task<PaginatedData<AuditLogEntryItem>?> GetAuditLogsAsync(
        string? entityName = null,
        string? action = null,
        string? search = null,
        int pageIndex = 1,
        int pageSize = 80,
        CancellationToken ct = default)
    {
        var query = new List<string>
        {
            $"pageIndex={Math.Max(1, pageIndex)}",
            $"pageSize={Math.Clamp(pageSize, 10, 200)}"
        };
        if (!string.IsNullOrWhiteSpace(entityName))
            query.Add($"entityName={Uri.EscapeDataString(entityName.Trim())}");
        if (!string.IsNullOrWhiteSpace(action))
            query.Add($"action={Uri.EscapeDataString(action.Trim())}");
        if (!string.IsNullOrWhiteSpace(search))
            query.Add($"search={Uri.EscapeDataString(search.Trim())}");

        var url = "api/v1/audit-logs?" + string.Join("&", query);
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            (_lastApiError.Value ??= new ApiFailureScope()).Message = "Máy chủ API hiện tại chưa cập nhật endpoint Audit Logs (404). Hãy deploy bản mới lên Railway.";
            return null;
        }
        if (!await CheckManagementResponseAsync(response, "Tải nhật ký kiểm toán", ct)) return null;

        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<PaginatedData<AuditLogEntryItem>>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<byte[]?> DownloadAuditLogsCsvAsync(
        string? entityName = null,
        string? action = null,
        string? search = null,
        CancellationToken ct = default)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(entityName))
            query.Add($"entityName={Uri.EscapeDataString(entityName.Trim())}");
        if (!string.IsNullOrWhiteSpace(action))
            query.Add($"action={Uri.EscapeDataString(action.Trim())}");
        if (!string.IsNullOrWhiteSpace(search))
            query.Add($"search={Uri.EscapeDataString(search.Trim())}");

        var url = query.Count > 0
            ? "api/v1/audit-logs/export-csv?" + string.Join("&", query)
            : "api/v1/audit-logs/export-csv";

        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Xuất CSV nhật ký kiểm toán", ct)) return null;
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task<NotificationFeedResult?> GetNotificationsAsync(
        bool unreadOnly = false,
        string? category = null,
        int limit = 60,
        bool silentIfNotFound = false,
        CancellationToken ct = default)
    {
        var query = new List<string>
        {
            $"unreadOnly={unreadOnly.ToString().ToLowerInvariant()}",
            $"limit={Math.Clamp(limit, 1, 120)}"
        };
        if (!string.IsNullOrWhiteSpace(category))
            query.Add($"category={Uri.EscapeDataString(category.Trim())}");

        var url = "api/v1/notifications?" + string.Join("&", query);
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            if (!silentIfNotFound)
                (_lastApiError.Value ??= new ApiFailureScope()).Message = "Máy chủ API hiện tại chưa cập nhật Trung tâm Thông báo (404). Hãy deploy bản mới lên Railway.";
            return null;
        }
        if (silentIfNotFound && !response.IsSuccessStatusCode) return null;
        if (!await CheckManagementResponseAsync(response, "Tải trung tâm thông báo", ct)) return null;

        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<NotificationFeedResult>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<bool> MarkNotificationReadAsync(Guid id, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsync($"api/v1/notifications/{id:D}/read", null, ct), ct);
        return await CheckManagementResponseAsync(response, "Đánh dấu đã đọc thông báo", ct);
    }

    public async Task<int?> MarkAllNotificationsReadAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsync("api/v1/notifications/read-all", null, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Đánh dấu đã đọc tất cả thông báo", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<int>>(_jsonOptions, ct);
        return envelope?.Data ?? 0;
    }

    public async Task<AlertsScanSummary?> ScanOperationalAlertsAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsync("api/v1/notifications/scan", null, ct), ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            (_lastApiError.Value ??= new ApiFailureScope()).Message = "Máy chủ API hiện tại chưa cập nhật endpoint quét nhắc việc tự động (404). Hãy deploy bản mới lên Railway.";
            return null;
        }
        if (!await CheckManagementResponseAsync(response, "Quét cảnh báo vận hành", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<AlertsScanSummary>>(_jsonOptions, ct);
        return envelope?.Data;
    }
}
