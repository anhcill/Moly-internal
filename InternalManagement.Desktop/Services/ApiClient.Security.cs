using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    public sealed record TwoFactorSetupItem(string SharedKey, string FormattedKey, string OtpAuthUri);
    public sealed record TwoFactorEnableItem(bool Enabled, IReadOnlyList<string> RecoveryCodes);

    public sealed record ActiveSessionItem(
        Guid Id,
        string DeviceName,
        string? IpAddress,
        string? UserAgent,
        DateTime CreatedAt,
        DateTime? LastUsedAt,
        DateTime ExpiresAt)
    {
        public string CreatedAtDisplay => CreatedAt.AddHours(7).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        public string LastUsedDisplay => (LastUsedAt ?? CreatedAt).AddHours(7).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        public string ExpiresDisplay => ExpiresAt.AddHours(7).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    }

    public async Task<LoginResult> VerifyTwoFactorLoginAsync(string pendingToken, string code, CancellationToken ct = default)
    {
        try
        {
            using var response = await _httpClient.PostAsJsonAsync(
                "api/v1/auth/2fa/verify-login",
                new { PendingToken = pendingToken, Code = code },
                _jsonOptions,
                ct);

            var body = await response.Content.ReadAsStringAsync(ct);
            var envelope = JsonSerializer.Deserialize<ApiEnvelope<LoginResponse>>(body, _jsonOptions);
            if (!response.IsSuccessStatusCode || envelope?.Success != true || envelope.Data is null)
            {
                return LoginResult.Failed(envelope?.Message ?? (response.StatusCode == HttpStatusCode.Unauthorized ? "Mã OTP 2FA không chính xác." : "Xác thực 2FA thất bại."));
            }

            SetSession(envelope.Data);
            return LoginResult.Success(envelope.Data);
        }
        catch (Exception ex)
        {
            return LoginResult.Failed("Lỗi xác thực 2FA: " + ex.Message);
        }
    }

    public async Task<TwoFactorSetupItem?> SetupTwoFactorAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsync("api/v1/auth/2fa/setup", null, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Khởi tạo khóa 2FA", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<TwoFactorSetupItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<TwoFactorEnableItem?> EnableTwoFactorAsync(string code, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync("api/v1/auth/2fa/enable", new { Code = code }, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Kích hoạt xác thực 2 lớp (2FA)", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<TwoFactorEnableItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<bool> DisableTwoFactorAsync(string currentPassword, string code, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(
            () => _httpClient.PostAsJsonAsync("api/v1/auth/2fa/disable", new { CurrentPassword = currentPassword, Code = code }, _jsonOptions, ct), ct);
        return await CheckManagementResponseAsync(response, "Tắt xác thực 2 lớp (2FA)", ct);
    }

    public async Task<List<ActiveSessionItem>?> GetActiveSessionsAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync("api/v1/auth/sessions", ct), ct);
        if (!await CheckManagementResponseAsync(response, "Tải danh sách thiết bị đang đăng nhập", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<ActiveSessionItem>>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<bool> RevokeSessionAsync(Guid sessionId, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.DeleteAsync($"api/v1/auth/sessions/{sessionId:D}", ct), ct);
        return await CheckManagementResponseAsync(response, "Đăng xuất thiết bị từ xa", ct);
    }
}
