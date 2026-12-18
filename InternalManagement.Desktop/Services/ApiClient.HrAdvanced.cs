using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    public sealed record LeaveRequestItem(
        Guid Id,
        Guid EmployeeId,
        string EmployeeCode,
        string EmployeeName,
        string LeaveType,
        DateOnly StartDate,
        DateOnly EndDate,
        decimal TotalDays,
        string Reason,
        string Status,
        Guid? ApprovedByUserId,
        DateTime? ApprovedAt,
        string? RejectionReason,
        DateTime CreatedAt)
    {
        public string LeaveTypeLabel => LeaveType switch
        {
            "Annual" => "Nghỉ phép năm",
            "Sick" => "Nghỉ ốm",
            "Unpaid" => "Nghỉ không lương",
            "Maternity" => "Thai sản",
            _ => LeaveType
        };

        public string DateRangeDisplay => $"{StartDate:dd/MM/yyyy} → {EndDate:dd/MM/yyyy}";
        public string DaysDisplay => $"{TotalDays:0.##} ngày";
        public string StatusLabel => Status switch
        {
            "Approved" => "Đã duyệt",
            "Rejected" => "Từ chối",
            _ => "Chờ duyệt"
        };
    }

    public sealed record OvertimeRequestItem(
        Guid Id,
        Guid EmployeeId,
        string EmployeeCode,
        string EmployeeName,
        DateOnly WorkDate,
        decimal Hours,
        decimal Multiplier,
        string Reason,
        string Status,
        Guid? ApprovedByUserId,
        DateTime? ApprovedAt,
        string? RejectionReason,
        DateTime CreatedAt)
    {
        public string WorkDateDisplay => WorkDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        public string HoursDisplay => $"{Hours:0.##} giờ";
        public string MultiplierDisplay => $"×{Multiplier:0.0}";
        public string StatusLabel => Status switch
        {
            "Approved" => "Đã duyệt",
            "Rejected" => "Từ chối",
            _ => "Chờ duyệt"
        };
    }

    public sealed record EmployeeContractItem(
        Guid Id,
        Guid EmployeeId,
        string EmployeeCode,
        string EmployeeName,
        string ContractNumber,
        string ContractType,
        DateOnly StartDate,
        DateOnly? EndDate,
        decimal SignedSalary,
        Guid? AttachmentDocumentId,
        string Status,
        bool IsExpiringSoon,
        int? DaysRemaining,
        string? Notes,
        DateTime CreatedAt)
    {
        public string ContractTypeLabel => ContractType switch
        {
            "Probation" => "Thử việc",
            "FixedTerm" => "Có thời hạn",
            "Indefinite" => "Không thời hạn",
            "Collaborator" => "Cộng tác viên",
            _ => ContractType
        };

        public string PeriodDisplay => EndDate.HasValue
            ? $"{StartDate:dd/MM/yyyy} → {EndDate.Value:dd/MM/yyyy}"
            : $"{StartDate:dd/MM/yyyy} → Không thời hạn";

        public string SignedSalaryDisplay => SignedSalary.ToString("#,##0", CultureInfo.GetCultureInfo("vi-VN")) + " đ";

        public string ExpiryStatusLabel
        {
            get
            {
                if (Status == "Terminated") return "Đã thanh lý";
                if (Status == "Expired" || (DaysRemaining.HasValue && DaysRemaining.Value < 0)) return "Đã hết hạn";
                if (IsExpiringSoon && DaysRemaining.HasValue) return $"Còn {DaysRemaining.Value} ngày";
                return "Đang hiệu lực";
            }
        }
    }

    public async Task<List<LeaveRequestItem>?> GetLeaveRequestsAsync(string? status = null, CancellationToken ct = default)
    {
        var url = string.IsNullOrWhiteSpace(status)
            ? "api/v1/hr/leave-requests"
            : $"api/v1/hr/leave-requests?status={Uri.EscapeDataString(status)}";
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            (_lastApiError.Value ??= new ApiFailureScope()).Message = "Máy chủ API hiện tại chưa cập nhật endpoint Đơn nghỉ phép (404). Hãy deploy bản mới lên Railway.";
            return null;
        }
        if (!await CheckManagementResponseAsync(response, "Tải danh sách đơn nghỉ phép", ct)) return null;
        var env = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<LeaveRequestItem>>>(_jsonOptions, ct);
        return env?.Data;
    }

    public async Task<LeaveRequestItem?> CreateLeaveRequestAsync(object payload, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync("api/v1/hr/leave-requests", payload, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Tạo đơn nghỉ phép", ct)) return null;
        var env = await response.Content.ReadFromJsonAsync<ApiEnvelope<LeaveRequestItem>>(_jsonOptions, ct);
        return env?.Data;
    }

    public async Task<bool> ApproveLeaveRequestAsync(Guid id, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsync($"api/v1/hr/leave-requests/{id:D}/approve", null, ct), ct);
        return await CheckManagementResponseAsync(response, "Duyệt đơn nghỉ phép", ct);
    }

    public async Task<bool> RejectLeaveRequestAsync(Guid id, string? reason, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync($"api/v1/hr/leave-requests/{id:D}/reject", new { Reason = reason }, _jsonOptions, ct), ct);
        return await CheckManagementResponseAsync(response, "Từ chối đơn nghỉ phép", ct);
    }

    public async Task<List<OvertimeRequestItem>?> GetOvertimeRequestsAsync(string? status = null, CancellationToken ct = default)
    {
        var url = string.IsNullOrWhiteSpace(status)
            ? "api/v1/hr/overtime-requests"
            : $"api/v1/hr/overtime-requests?status={Uri.EscapeDataString(status)}";
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (!await CheckManagementResponseAsync(response, "Tải danh sách tăng ca OT", ct)) return null;
        var env = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<OvertimeRequestItem>>>(_jsonOptions, ct);
        return env?.Data;
    }

    public async Task<OvertimeRequestItem?> CreateOvertimeRequestAsync(object payload, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync("api/v1/hr/overtime-requests", payload, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Tạo đơn tăng ca (OT)", ct)) return null;
        var env = await response.Content.ReadFromJsonAsync<ApiEnvelope<OvertimeRequestItem>>(_jsonOptions, ct);
        return env?.Data;
    }

    public async Task<bool> ApproveOvertimeRequestAsync(Guid id, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsync($"api/v1/hr/overtime-requests/{id:D}/approve", null, ct), ct);
        return await CheckManagementResponseAsync(response, "Duyệt tăng ca (OT)", ct);
    }

    public async Task<bool> RejectOvertimeRequestAsync(Guid id, string? reason, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync($"api/v1/hr/overtime-requests/{id:D}/reject", new { Reason = reason }, _jsonOptions, ct), ct);
        return await CheckManagementResponseAsync(response, "Từ chối tăng ca (OT)", ct);
    }

    public async Task<List<EmployeeContractItem>?> GetEmployeeContractsAsync(bool expiringOnly = false, CancellationToken ct = default)
    {
        var url = $"api/v1/hr/contracts?expiringOnly={expiringOnly.ToString().ToLowerInvariant()}";
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (!await CheckManagementResponseAsync(response, "Tải danh sách hợp đồng lao động", ct)) return null;
        var env = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<EmployeeContractItem>>>(_jsonOptions, ct);
        return env?.Data;
    }

    public async Task<EmployeeContractItem?> CreateEmployeeContractAsync(object payload, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync("api/v1/hr/contracts", payload, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Tạo hợp đồng lao động", ct)) return null;
        var env = await response.Content.ReadFromJsonAsync<ApiEnvelope<EmployeeContractItem>>(_jsonOptions, ct);
        return env?.Data;
    }

    public async Task<bool> DeleteEmployeeContractAsync(Guid id, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.DeleteAsync($"api/v1/hr/contracts/{id:D}", ct), ct);
        return await CheckManagementResponseAsync(response, "Xóa hợp đồng lao động", ct);
    }
}
