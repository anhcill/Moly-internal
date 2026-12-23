using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    public sealed record UserRoleSummaryItem(Guid Id, string Code, string Name);

    public sealed record UserManagementItem(
        Guid Id,
        string Username,
        string Email,
        string FullName,
        string? PhoneNumber,
        bool IsActive,
        bool MustChangePassword,
        Guid? DefaultBusinessUnitId,
        string? DefaultBusinessUnitCode,
        string? DefaultBusinessUnitName,
        Guid? LinkedEmployeeId,
        string? LinkedEmployeeCode,
        string? LinkedEmployeeName,
        DateTime? LastLoginAt,
        int FailedLoginCount,
        DateTime? LockoutEndAt,
        DateTime CreatedAt,
        IReadOnlyList<UserRoleSummaryItem> Roles)
    {
        public bool IsLockedOut => LockoutEndAt.HasValue && LockoutEndAt.Value > DateTime.UtcNow;
        public string RolesDisplay => Roles is { Count: > 0 } ? string.Join(", ", Roles.Select(r => r.Name)) : "Chưa gán vai trò";
        public string LinkedEmployeeDisplay => !string.IsNullOrWhiteSpace(LinkedEmployeeName)
            ? $"{LinkedEmployeeCode} · {LinkedEmployeeName}"
            : "—";
        public string BusinessUnitDisplay => !string.IsNullOrWhiteSpace(DefaultBusinessUnitName)
            ? DefaultBusinessUnitName
            : "Toàn công ty";
        public string LastLoginDisplay => LastLoginAt.HasValue
            ? LastLoginAt.Value.AddHours(7).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
            : "Chưa đăng nhập";
        public string StatusDisplay => !IsActive
            ? "Đã khóa"
            : IsLockedOut
                ? "Tạm khóa sai MK"
                : MustChangePassword
                    ? "Cần đổi MK"
                    : "Hoạt động";
        public string StatusToneKey => !IsActive || IsLockedOut
            ? "FAILED"
            : MustChangePassword
                ? "PENDING"
                : "ACTIVE";
    }

    public sealed record CreateUserResult(UserManagementItem User, string? TemporaryPassword);

    public sealed record AdminResetPasswordResult(
        Guid UserId,
        string Username,
        string TemporaryPassword,
        bool MustChangePassword,
        bool EmailSent = false,
        string? EmailDeliveryNote = null);

    public sealed record RoleItem(
        Guid Id,
        string Code,
        string Name,
        string? Description,
        bool IsSystem,
        int UserCount,
        IReadOnlyList<Guid> PermissionIds,
        IReadOnlyList<string> PermissionCodes)
    {
        public string ScopeBadge => IsSystem ? "Hệ thống" : "Tùy chỉnh";
        public string SummaryDisplay => $"{UserCount} tài khoản · {PermissionIds.Count} quyền";
    }

    public sealed record PermissionItem(Guid Id, string Code, string Name, string Category);

    public sealed record PasswordResetRequestItem(
        Guid AuditLogId,
        Guid? MatchedUserId,
        string UsernameOrEmail,
        string? MatchedUsername,
        string? FullName,
        string? PhoneNumber,
        string? Note,
        string? IpAddress,
        DateTime RequestedAtUtc,
        string Status,
        bool EmailCodeSent = false)
    {
        public string RequestedAtDisplay => RequestedAtUtc.AddHours(7).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        public string RequesterDisplay => !string.IsNullOrWhiteSpace(FullName)
            ? $"{FullName}{(string.IsNullOrWhiteSpace(PhoneNumber) ? "" : $" ({PhoneNumber})")}"
            : (MatchedUsername ?? "—");
        public string NoteDisplay
        {
            get
            {
                var prefix = EmailCodeSent ? "[Đã gửi mã Email] " : string.Empty;
                return string.IsNullOrWhiteSpace(Note)
                    ? (EmailCodeSent ? "Đã gửi mã xác nhận qua Email" : "—")
                    : prefix + Note.Trim();
            }
        }
        public bool IsResolved => string.Equals(Status, "Đã cấp lại", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Status, "Đã tự đặt lại", StringComparison.OrdinalIgnoreCase);
        public bool IsPending => string.Equals(Status, "Chờ xử lý", StringComparison.OrdinalIgnoreCase);
        public string StatusToneKey => IsResolved
            ? "COMPLETED"
            : (MatchedUserId.HasValue ? "PENDING" : "FAILED");
        public bool CanQuickReset => MatchedUserId.HasValue && !IsResolved;
    }

    public async Task<PaginatedData<UserManagementItem>?> GetUsersAsync(
        string? search = null,
        Guid? roleId = null,
        bool? isActive = null,
        int pageIndex = 1,
        int pageSize = 100,
        CancellationToken ct = default)
    {
        var url = $"api/v1/users?pageIndex={pageIndex}&pageSize={pageSize}";
        if (!string.IsNullOrWhiteSpace(search)) url += $"&search={Uri.EscapeDataString(search.Trim())}";
        if (roleId.HasValue && roleId.Value != Guid.Empty) url += $"&roleId={roleId.Value:D}";
        if (isActive.HasValue) url += $"&isActive={isActive.Value.ToString().ToLowerInvariant()}";

        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Tải danh sách tài khoản", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<PaginatedData<UserManagementItem>>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<CreateUserResult?> CreateUserAsync(
        string username,
        string email,
        string fullName,
        string? phoneNumber,
        string? password,
        Guid? defaultBusinessUnitId,
        IReadOnlyList<Guid> roleIds,
        Guid? employeeId = null,
        bool mustChangePassword = true,
        CancellationToken ct = default)
    {
        var req = new
        {
            Username = username,
            Email = email,
            FullName = fullName,
            PhoneNumber = phoneNumber,
            Password = password,
            DefaultBusinessUnitId = defaultBusinessUnitId,
            RoleIds = roleIds,
            EmployeeId = employeeId,
            MustChangePassword = mustChangePassword
        };
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync("api/v1/users", req, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Tạo tài khoản người dùng", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CreateUserResult>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<UserManagementItem?> UpdateUserAsync(
        Guid userId,
        string email,
        string fullName,
        string? phoneNumber,
        Guid? defaultBusinessUnitId,
        IReadOnlyList<Guid> roleIds,
        Guid? employeeId = null,
        CancellationToken ct = default)
    {
        var req = new
        {
            Email = email,
            FullName = fullName,
            PhoneNumber = phoneNumber,
            DefaultBusinessUnitId = defaultBusinessUnitId,
            RoleIds = roleIds,
            EmployeeId = employeeId
        };
        using var response = await SendWithRefreshAsync(() => _httpClient.PutAsJsonAsync($"api/v1/users/{userId:D}", req, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Cập nhật tài khoản", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<UserManagementItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<UserManagementItem?> ToggleUserActiveAsync(Guid userId, bool isActive, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(
            () => _httpClient.PostAsJsonAsync($"api/v1/users/{userId:D}/toggle-active", new { IsActive = isActive }, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, isActive ? "Mở khóa tài khoản" : "Khóa tài khoản", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<UserManagementItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<UserManagementItem?> UnlockUserAsync(Guid userId, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsync($"api/v1/users/{userId:D}/unlock", null, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Gỡ khóa đăng nhập", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<UserManagementItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<AdminResetPasswordResult?> AdminResetPasswordAsync(
        Guid userId,
        string? newPassword = null,
        bool mustChangePassword = true,
        bool sendEmail = false,
        CancellationToken ct = default)
    {
        var req = new { NewPassword = newPassword, MustChangePassword = mustChangePassword, SendEmail = sendEmail };
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync($"api/v1/users/{userId:D}/reset-password", req, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Đặt lại mật khẩu tài khoản", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<AdminResetPasswordResult>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<bool> DeleteUserAsync(Guid userId, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.DeleteAsync($"api/v1/users/{userId:D}", ct), ct);
        return await CheckManagementResponseAsync(response, "Xóa tài khoản", ct);
    }

    public async Task<List<PasswordResetRequestItem>?> GetPasswordResetRequestsAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync("api/v1/users/password-reset-requests", ct), ct);
        if (!await CheckManagementResponseAsync(response, "Tải yêu cầu cấp lại mật khẩu", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<PasswordResetRequestItem>>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<List<RoleItem>?> GetRolesAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync("api/v1/roles", ct), ct);
        if (!await CheckManagementResponseAsync(response, "Tải danh sách vai trò", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<RoleItem>>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<List<PermissionItem>?> GetPermissionsAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync("api/v1/roles/permissions", ct), ct);
        if (!await CheckManagementResponseAsync(response, "Tải danh sách quyền", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<PermissionItem>>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<RoleItem?> CreateRoleAsync(string code, string name, string? description, IReadOnlyList<Guid>? permissionIds = null, CancellationToken ct = default)
    {
        var req = new { Code = code, Name = name, Description = description, PermissionIds = permissionIds };
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync("api/v1/roles", req, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Tạo vai trò mới", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<RoleItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<RoleItem?> UpdateRoleAsync(Guid roleId, string name, string? description, CancellationToken ct = default)
    {
        var req = new { Name = name, Description = description };
        using var response = await SendWithRefreshAsync(() => _httpClient.PutAsJsonAsync($"api/v1/roles/{roleId:D}", req, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Cập nhật vai trò", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<RoleItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<bool> DeleteRoleAsync(Guid roleId, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.DeleteAsync($"api/v1/roles/{roleId:D}", ct), ct);
        return await CheckManagementResponseAsync(response, "Xóa vai trò", ct);
    }

    public async Task<RoleItem?> UpdateRolePermissionsAsync(Guid roleId, IReadOnlyList<Guid> permissionIds, CancellationToken ct = default)
    {
        var req = new { PermissionIds = permissionIds };
        using var response = await SendWithRefreshAsync(() => _httpClient.PutAsJsonAsync($"api/v1/roles/{roleId:D}/permissions", req, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Cập nhật ma trận quyền", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<RoleItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<(bool Succeeded, string Message)> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default)
    {
        var req = new { CurrentPassword = currentPassword, NewPassword = newPassword };
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync("api/v1/auth/change-password", req, _jsonOptions, ct), ct);
        if (response.IsSuccessStatusCode)
        {
            var rawBody = await response.Content.ReadAsStringAsync(ct);
            string? serverMessage = null;
            if (!string.IsNullOrWhiteSpace(rawBody))
            {
                try
                {
                    var envelope = System.Text.Json.JsonSerializer.Deserialize<ApiEnvelope<LoginResponse>>(rawBody, _jsonOptions);
                    serverMessage = envelope?.Message;
                    if (envelope?.Success == true
                        && envelope.Data is { AccessToken.Length: > 0, RefreshToken.Length: > 0 } rotated)
                    {
                        SetSession(rotated);
                        SessionRefreshed?.Invoke(this, rotated);
                    }
                }
                catch (System.Text.Json.JsonException)
                {
                    // Legacy servers return ApiResponse<string>; keep backwards compatibility.
                }
            }

            return (true, string.IsNullOrWhiteSpace(serverMessage)
                ? "Đổi mật khẩu thành công. Phiên hiện tại đã được làm mới an toàn, các thiết bị khác đã bị đăng xuất."
                : serverMessage);
        }

        var error = await TryExtractErrorMessageAsync(response, ct);
        return (false, string.IsNullOrWhiteSpace(error) ? "Đổi mật khẩu thất bại. Kiểm tra lại mật khẩu hiện tại." : error);
    }
}
