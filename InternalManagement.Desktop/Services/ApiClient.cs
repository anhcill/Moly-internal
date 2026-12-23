using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net;
using System.Text.Json;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly object _authHeaderLock = new();
    private int _authenticationExpired;

    public string? CurrentAccessToken { get; private set; }
    public string? CurrentRefreshToken { get; private set; }
    public DateTime? TokenExpiresAt { get; private set; }
    public LoginResponse? CurrentSession { get; private set; }
    public bool RequiresAuthentication => Volatile.Read(ref _authenticationExpired) == 1;

    public event EventHandler<LoginResponse>? SessionRefreshed;
    public event EventHandler? AuthenticationExpired;

    public ApiClient(string baseUrl, TimeSpan? timeout = null)
        : this(new HttpClient(new ApiWakeHandler(
            new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Brotli | DecompressionMethods.Deflate
            },
            TimeProvider.System))
        {
            BaseAddress = new Uri(baseUrl, UriKind.Absolute),
            Timeout = timeout ?? TimeSpan.FromSeconds(30)
        }, ownsHttpClient: true)
    {
    }

    public ApiClient(HttpClient httpClient)
        : this(httpClient, ownsHttpClient: false)
    {
    }

    private ApiClient(HttpClient httpClient, bool ownsHttpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _ownsHttpClient = ownsHttpClient;
        if (_httpClient.DefaultRequestHeaders.UserAgent.Count == 0)
        {
            _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "MOLY-Desktop/1.0 (Windows)");
        }
    }

    public void SetBearerToken(string? token)
    {
        lock (_authHeaderLock)
        {
            CurrentAccessToken = token;
            if (!string.IsNullOrWhiteSpace(token))
            {
                _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }
            else
            {
                _httpClient.DefaultRequestHeaders.Authorization = null;
                CurrentRefreshToken = null;
                TokenExpiresAt = null;
                CurrentSession = null;
            }
        }
    }

    private static string? FirstLine(string? value) => string.IsNullOrWhiteSpace(value)
        ? null
        : value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();

    private static DateTime NormalizeUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private (string? AccessToken, string? RefreshToken, DateTime? ExpiresAt) GetAuthSnapshot()
    {
        lock (_authHeaderLock)
        {
            return (CurrentAccessToken, CurrentRefreshToken, TokenExpiresAt);
        }
    }

    private void SetSession(LoginResponse response)
    {
        lock (_authHeaderLock)
        {
            CurrentAccessToken = response.AccessToken;
            CurrentRefreshToken = response.RefreshToken;
            TokenExpiresAt = NormalizeUtc(response.ExpiresAt);
            CurrentSession = response;
            _httpClient.DefaultRequestHeaders.Authorization = !string.IsNullOrWhiteSpace(response.AccessToken)
                ? new AuthenticationHeaderValue("Bearer", response.AccessToken)
                : null;
        }
        Interlocked.Exchange(ref _authenticationExpired, 0);
    }

    private void ExpireAuthentication()
    {
        lock (_authHeaderLock)
        {
            CurrentAccessToken = null;
            CurrentRefreshToken = null;
            TokenExpiresAt = null;
            CurrentSession = null;
            _httpClient.DefaultRequestHeaders.Authorization = null;
        }

        if (Interlocked.Exchange(ref _authenticationExpired, 1) == 0)
        {
            AuthenticationExpired?.Invoke(this, EventArgs.Empty);
        }
    }

    public void RestoreSession(LoginResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        SetSession(response);
    }

    public Task<bool> RefreshTokenAsync(bool force = false, CancellationToken ct = default)
        => RefreshTokenCoreAsync(force, checkFailedAccessToken: false, failedAccessToken: null, ct);

    private async Task<bool> RefreshTokenCoreAsync(
        bool force,
        bool checkFailedAccessToken,
        string? failedAccessToken,
        CancellationToken ct)
    {
        var initial = GetAuthSnapshot();
        if (string.IsNullOrWhiteSpace(initial.RefreshToken)) return false;

        await _refreshLock.WaitAsync(ct);
        try
        {
            var current = GetAuthSnapshot();
            if (string.IsNullOrWhiteSpace(current.RefreshToken))
            {
                return false;
            }

            var hasUsableAccessToken = !string.IsNullOrWhiteSpace(current.AccessToken)
                && (!current.ExpiresAt.HasValue || current.ExpiresAt.Value > DateTime.UtcNow.AddSeconds(30));

            // Another request may have refreshed the rotating token while this one waited.
            if (force)
            {
                var refreshRotated = !string.Equals(current.RefreshToken, initial.RefreshToken, StringComparison.Ordinal);
                var accessRotated = checkFailedAccessToken
                    && !string.IsNullOrWhiteSpace(current.AccessToken)
                    && !string.Equals(current.AccessToken, failedAccessToken, StringComparison.Ordinal);
                if ((refreshRotated || accessRotated) && hasUsableAccessToken)
                {
                    return true;
                }
            }
            else if (hasUsableAccessToken)
            {
                return true;
            }

            using var response = await _httpClient.PostAsJsonAsync(
                "api/v1/auth/refresh-token",
                new { RefreshToken = current.RefreshToken },
                _jsonOptions,
                ct);
            if (!response.IsSuccessStatusCode)
            {
                if ((int)response.StatusCode >= 500 || (int)response.StatusCode is 408 or 429)
                    throw new HttpRequestException("Máy chủ chưa sẵn sàng. Vui lòng thử lại.", null, response.StatusCode);
                ExpireAuthentication();
                return false;
            }

            ApiEnvelope<LoginResponse>? envelope;
            try
            {
                envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<LoginResponse>>(_jsonOptions, ct);
            }
            catch (JsonException)
            {
                ExpireAuthentication();
                return false;
            }

            if (envelope?.Success != true || envelope.Data is null)
            {
                ExpireAuthentication();
                return false;
            }

            SetSession(envelope.Data);
            SessionRefreshed?.Invoke(this, envelope.Data);
            return true;
        }
        catch (HttpRequestException)
        {
            throw;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private async Task<HttpResponseMessage> SendWithRefreshAsync(
        Func<Task<HttpResponseMessage>> send,
        CancellationToken ct)
    {
        var authBefore = GetAuthSnapshot();
        var needsProactiveRefresh = !string.IsNullOrWhiteSpace(authBefore.RefreshToken)
            && (string.IsNullOrWhiteSpace(authBefore.AccessToken)
                || (authBefore.ExpiresAt.HasValue && authBefore.ExpiresAt.Value <= DateTime.UtcNow.AddSeconds(30)));
        if (needsProactiveRefresh && !await RefreshTokenCoreAsync(force: false, checkFailedAccessToken: false, failedAccessToken: null, ct))
        {
            ExpireAuthentication();
            var unauthorized = new HttpResponseMessage(HttpStatusCode.Unauthorized);
            await RememberApiFailureAsync(unauthorized, ct);
            return unauthorized;
        }

        var accessTokenUsed = GetAuthSnapshot().AccessToken;
        var response = await send();
        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            await RememberApiFailureAsync(response, ct);
            return response;
        }

        if (string.IsNullOrWhiteSpace(GetAuthSnapshot().RefreshToken))
        {
            ExpireAuthentication();
            await RememberApiFailureAsync(response, ct);
            return response;
        }

        var failedRequest = response.RequestMessage;
        response.Dispose();

        if (!await RefreshTokenCoreAsync(force: true, checkFailedAccessToken: true, failedAccessToken: accessTokenUsed, ct))
        {
            ExpireAuthentication();
            response = new HttpResponseMessage(HttpStatusCode.Unauthorized) { RequestMessage = failedRequest };
            await RememberApiFailureAsync(response, ct);
            return response;
        }

        response = await send();
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            ExpireAuthentication();
        }
        await RememberApiFailureAsync(response, ct);
        return response;
    }

    private sealed class ApiFailureScope
    {
        public string? Message { get; set; }
    }

    private readonly AsyncLocal<ApiFailureScope?> _lastApiError = new();

    public void ClearLastApiError() => _lastApiError.Value = new ApiFailureScope();

    public string? TakeLastApiError()
    {
        var error = _lastApiError.Value?.Message;
        if (_lastApiError.Value is { } scope) scope.Message = null;
        return error;
    }

    private async Task RememberApiFailureAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;

        var method = response.RequestMessage?.Method.Method ?? "API";
        var uri = response.RequestMessage?.RequestUri;
        var path = uri is null ? "phiên đăng nhập" :
            uri.IsAbsoluteUri ? uri.AbsolutePath : uri.ToString();
        var detail = await TryExtractErrorMessageAsync(response, ct);
        if (string.IsNullOrWhiteSpace(detail))
            detail = response.StatusCode == HttpStatusCode.Unauthorized
                ? "Phiên đăng nhập đã hết hạn. Đăng nhập lại rồi thử thao tác."
                : response.ReasonPhrase ?? "Máy chủ không trả chi tiết lỗi.";
        (_lastApiError.Value ??= new ApiFailureScope()).Message =
            $"{method} {path} → HTTP {(int)response.StatusCode}: {detail}";
    }

    public async Task<HealthResult> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _httpClient.GetAsync("health", cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var isMaintenance = response.Headers.Contains("X-Maintenance-Mode");
            return new HealthResult(response.IsSuccessStatusCode && !isMaintenance, body, isMaintenance);
        }
        catch (Exception ex)
        {
            return new HealthResult(false, ex.Message);
        }
    }

    public async Task<LoginResult> LoginAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _httpClient.PostAsJsonAsync(
                "api/v1/auth/login",
                new LoginRequest(username, password),
                _jsonOptions,
                cancellationToken);

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var envelope = JsonSerializer.Deserialize<ApiEnvelope<LoginResponse>>(body, _jsonOptions);

            if (!response.IsSuccessStatusCode || envelope?.Success != true || envelope.Data is null)
            {
                return LoginResult.Failed(response.StatusCode == HttpStatusCode.Unauthorized
                    ? "INVALID_CREDENTIALS"
                    : "LOGIN_FAILED");
            }

            if (envelope.Data.RequiresTwoFactor && !string.IsNullOrWhiteSpace(envelope.Data.PendingTwoFactorToken))
            {
                return LoginResult.TwoFactorChallenge(envelope.Data);
            }

            SetSession(envelope.Data);
            return LoginResult.Success(envelope.Data);
        }
        catch (TaskCanceledException)
        {
            return LoginResult.Failed("LOGIN_TIMEOUT");
        }
        catch (HttpRequestException)
        {
            return LoginResult.Failed("LOGIN_UNAVAILABLE");
        }
        catch (JsonException)
        {
            return LoginResult.Failed("LOGIN_UNAVAILABLE");
        }
        catch (Exception)
        {
            return LoginResult.Failed("LOGIN_FAILED");
        }
    }

    public sealed record PasswordResetSubmitResult(
        bool Succeeded,
        string Message);

    public async Task<PasswordResetSubmitResult> RequestPasswordResetAsync(
        string usernameOrEmail,
        string? fullName,
        string? phoneNumber,
        string? note,
        CancellationToken ct = default)
    {
        try
        {
            var payload = new
            {
                UsernameOrEmail = usernameOrEmail,
                FullName = fullName,
                PhoneNumber = phoneNumber,
                Note = note
            };

            using var response = await _httpClient.PostAsJsonAsync(
                "api/v1/auth/forgot-password",
                payload,
                _jsonOptions,
                ct);

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return new PasswordResetSubmitResult(
                    false,
                    "Bạn vừa gửi quá nhiều yêu cầu liên tiếp. Vui lòng chờ 1 phút rồi thử lại.");
            }

            var body = await response.Content.ReadAsStringAsync(ct);
            ApiEnvelope<string>? envelope = null;
            if (!string.IsNullOrWhiteSpace(body))
            {
                try { envelope = JsonSerializer.Deserialize<ApiEnvelope<string>>(body, _jsonOptions); }
                catch (JsonException) { }
            }

            if (!response.IsSuccessStatusCode || envelope?.Success != true)
            {
                return new PasswordResetSubmitResult(
                    false,
                    envelope?.Message ?? "Yêu cầu cấp lại mật khẩu chưa hoàn tất. Vui lòng thử lại sau.");
            }

            return new PasswordResetSubmitResult(true, envelope.Message ?? "Đã nhận yêu cầu đặt lại mật khẩu.");
        }
        catch (Exception ex)
        {
            return new PasswordResetSubmitResult(
                false,
                "Không thể gửi yêu cầu cấp lại mật khẩu: " + ex.Message);
        }
    }

    public async Task<(bool Succeeded, string Message)> CompletePasswordResetAsync(
        string token,
        string newPassword,
        CancellationToken ct = default)
    {
        try
        {
            var payload = new
            {
                Token = token,
                NewPassword = newPassword
            };

            using var response = await _httpClient.PostAsJsonAsync(
                "api/v1/auth/reset-password",
                payload,
                _jsonOptions,
                ct);

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return (false, "Bạn vừa thử quá nhiều lần. Vui lòng chờ 1 phút rồi thử lại.");
            }

            var body = await response.Content.ReadAsStringAsync(ct);
            ApiEnvelope<string>? envelope = null;
            if (!string.IsNullOrWhiteSpace(body))
            {
                try { envelope = JsonSerializer.Deserialize<ApiEnvelope<string>>(body, _jsonOptions); }
                catch (JsonException) { }
            }

            if (!response.IsSuccessStatusCode || envelope?.Success != true)
            {
                return (false, envelope?.Message ?? "Mã xác nhận không hợp lệ hoặc đã hết hạn.");
            }

            return (true, envelope.Message ?? "Đặt lại mật khẩu thành công. Bạn có thể đăng nhập bằng mật khẩu mới.");
        }
        catch (Exception ex)
        {
            return (false, "Không thể đặt lại mật khẩu: " + ex.Message);
        }
    }

    public void Dispose()
    {
        _refreshLock.Dispose();
        if (_ownsHttpClient) _httpClient.Dispose();
    }

}
