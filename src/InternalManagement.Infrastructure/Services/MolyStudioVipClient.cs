using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using InternalManagement.Application.Features.CscaInterview.DTOs;

namespace InternalManagement.Infrastructure.Services;

public interface IMolyStudioVipClient
{
    bool IsConfigured { get; }
    Task<MolyStudioCatalogResult> GetCatalogAsync(CancellationToken ct = default);
    Task<IReadOnlyList<MolyStudioLookupUser>> LookupEmailsAsync(IReadOnlyList<string> emails, CancellationToken ct = default);
    Task<MolyStudioBatchGrantResult> GrantBatchAsync(string actorName, IReadOnlyList<MolyStudioGrantRequestItem> items, CancellationToken ct = default);
    Task<RevokeMolyVipResponseDto> RevokeAsync(
        string email,
        bool cancelPending,
        string actorName,
        string? reason = null,
        bool revokeAllSources = false,
        CancellationToken ct = default);
}

public sealed record MolyStudioCatalogResult(
    bool Connected,
    string? Message,
    IReadOnlyList<MolySubjectDto> Subjects,
    IReadOnlyList<MolyVipPackageDto> Packages);

public sealed record MolyStudioPendingGrant(
    int Id,
    int? PackageId,
    string PackageName,
    string Tier,
    int DurationDays,
    DateTime? FixedExpiresAt,
    IReadOnlyList<string> AllowedSubjects,
    string? Reason,
    string? Source,
    DateTime CreatedAt);

public sealed record MolyStudioLookupUser(
    string Email,
    string EmailNormalized,
    bool ExistsInMoly,
    int? UserId,
    string? FullName,
    bool IsActiveVip,
    bool IsExpiredVip,
    string SubscriptionTier,
    DateTime? VipExpiresAt,
    IReadOnlyList<string> AllowedSubjects,
    IReadOnlyList<MolyStudioPendingGrant> PendingGrants);

public sealed record MolyStudioGrantRequestItem(
    string Email,
    string? FullName,
    string Tier,
    int DurationDays,
    DateTime? FixedExpiresAt,
    IReadOnlyList<string> AllowedSubjects,
    string Reason,
    bool AllowPending,
    bool SendEmail,
    string? ExternalRef);

public sealed record MolyStudioGrantResultItem(
    string Email,
    bool Success,
    string Status,
    string? Message,
    int? UserId,
    DateTime? VipExpiresAt,
    IReadOnlyList<string>? AllowedSubjects,
    IReadOnlyList<int>? PendingGrantIds,
    bool EmailSent = false,
    string? EmailWarning = null,
    bool Idempotent = false);

public sealed record MolyStudioBatchGrantResult(
    bool Success,
    IReadOnlyList<MolyStudioGrantResultItem> Results);

public sealed class MolyStudioVipClient : IMolyStudioVipClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly HttpClient _httpClient;
    private readonly ILogger<MolyStudioVipClient> _logger;
    private readonly string? _integrationKey;
    private readonly string? _bearerToken;

    public MolyStudioVipClient(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<MolyStudioVipClient> logger)
    {
        _httpClient = httpClient;
        _logger = logger;

        var section = configuration.GetSection("Integrations:CscaMoliStudio");
        var baseUrl = SanitizeConfigValue(section["BaseUrl"]) ?? "https://csca-molistudio-production.up.railway.app";
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri))
            throw new InvalidOperationException("Invalid Integrations:CscaMoliStudio:BaseUrl.");

        _httpClient.BaseAddress = uri;
        var timeoutSeconds = int.TryParse(section["TimeoutSeconds"], out var configuredTimeout) && configuredTimeout is >= 10 and <= 300
            ? configuredTimeout
            : 60;
        _httpClient.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
        _integrationKey = FirstNonEmpty(
            section["IntegrationKey"],
            configuration["CSCA_MOLI_STUDIO_INTEGRATION_KEY"],
            configuration["CSCAMOLISTUDIO_INTEGRATION_KEY"]);
        _bearerToken = FirstNonEmpty(
            section["BearerToken"],
            configuration["CSCA_MOLI_STUDIO_BEARER_TOKEN"],
            configuration["CSCAMOLISTUDIO_BEARER_TOKEN"]);
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_integrationKey);

    public async Task<MolyStudioCatalogResult> GetCatalogAsync(CancellationToken ct = default)
    {
        if (!IsConfigured)
        {
            return new MolyStudioCatalogResult(
                false,
                "Chưa cấu hình Integrations:CscaMoliStudio:IntegrationKey để kết nối CSCA-MOLI.STUDIO.",
                [],
                []);
        }

        try
        {
            using var request = CreateRequest(HttpMethod.Get, "/api/integrations/v1/vip/catalog");
            using var response = await _httpClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                return new MolyStudioCatalogResult(false, $"CSCA-MOLI.STUDIO trả HTTP {(int)response.StatusCode}.", [], []);
            }

            var payload = await response.Content.ReadFromJsonAsync<CatalogEnvelope>(JsonOptions, ct);
            if (payload is null || !payload.Success)
            {
                return new MolyStudioCatalogResult(false, "CSCA-MOLI.STUDIO trả về kết quả catalog không hợp lệ.", [], []);
            }
            var subjects = payload.Data?.Subjects ?? [];
            var packages = payload.Data?.Packages ?? [];
            return new MolyStudioCatalogResult(true, "Đã kết nối CSCA-MOLI.STUDIO.", subjects, packages);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            _logger.LogWarning(ex, "Không thể lấy VIP catalog từ CSCA-MOLI.STUDIO");
            return new MolyStudioCatalogResult(false, $"Lỗi kết nối CSCA-MOLI.STUDIO: {ex.Message}", [], []);
        }
    }

    public async Task<IReadOnlyList<MolyStudioLookupUser>> LookupEmailsAsync(
        IReadOnlyList<string> emails, CancellationToken ct = default)
    {
        if (!IsConfigured || emails.Count == 0) return [];

        var results = new List<MolyStudioLookupUser>();
        foreach (var chunk in emails.Chunk(200))
        {
            using var request = CreateRequest(HttpMethod.Post, "/api/integrations/v1/vip/lookup");
            request.Content = JsonContent.Create(new { emails = chunk }, options: JsonOptions);
            using var response = await _httpClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"Moly Studio VIP lookup returned HTTP {(int)response.StatusCode}.");
            }
            var envelope = await response.Content.ReadFromJsonAsync<LookupEnvelope>(JsonOptions, ct);
            if (envelope is null || !envelope.Success)
            {
                throw new HttpRequestException("Moly Studio VIP lookup returned unsuccessful response.");
            }
            if (envelope.Data is not null)
                results.AddRange(envelope.Data);
        }
        return results;
    }

    public async Task<MolyStudioBatchGrantResult> GrantBatchAsync(
        string actorName,
        IReadOnlyList<MolyStudioGrantRequestItem> items,
        CancellationToken ct = default)
    {
        if (!IsConfigured)
            throw new InvalidOperationException("Chưa cấu hình Integrations:CscaMoliStudio:IntegrationKey.");

        var allResults = new List<MolyStudioGrantResultItem>();
        foreach (var chunk in items.Chunk(100))
        {
            using var request = CreateRequest(HttpMethod.Post, "/api/integrations/v1/vip/grant");
            request.Content = JsonContent.Create(new { actorName, items = chunk }, options: JsonOptions);
            using var response = await _httpClient.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"Moly Studio VIP grant returned HTTP {(int)response.StatusCode}: {body}");
            }
            var envelope = JsonSerializer.Deserialize<GrantEnvelope>(body, JsonOptions);
            if (envelope is null || !envelope.Success || envelope.Results is null)
            {
                throw new HttpRequestException($"Moly Studio VIP grant returned unexpected payload: {body}");
            }
            allResults.AddRange(envelope.Results);
        }

        return new MolyStudioBatchGrantResult(true, allResults);
    }

    public async Task<RevokeMolyVipResponseDto> RevokeAsync(
        string email,
        bool cancelPending,
        string actorName,
        string? reason = null,
        bool revokeAllSources = false,
        CancellationToken ct = default)
    {
        if (!IsConfigured)
            throw new InvalidOperationException("Chưa cấu hình Integrations:CscaMoliStudio:IntegrationKey.");

        using var request = CreateRequest(HttpMethod.Post, "/api/integrations/v1/vip/revoke");
        request.Content = JsonContent.Create(new
        {
            email,
            cancelPending,
            killSessions = true,
            actorName,
            reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            source = revokeAllSources ? null : "internal_live_sync",
            revokeAllSources
        }, options: JsonOptions);

        using var response = await _httpClient.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Moly Studio VIP revoke returned HTTP {(int)response.StatusCode}: {body}");
        }

        var envelope = JsonSerializer.Deserialize<RevokeEnvelope>(body, JsonOptions);
        return new RevokeMolyVipResponseDto(
            envelope?.Success ?? false,
            envelope?.Message ?? (envelope?.Success == true ? "Đã thu hồi VIP." : "Thu hồi VIP thất bại."),
            envelope?.Data?.RevokedUserId,
            envelope?.Data?.CancelledPendingCount ?? 0);
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string path)
    {
        var req = new HttpRequestMessage(method, path);
        if (!string.IsNullOrWhiteSpace(_integrationKey))
            req.Headers.TryAddWithoutValidation("X-Integration-Key", _integrationKey);
        if (!string.IsNullOrWhiteSpace(_bearerToken))
        {
            var token = _bearerToken.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                ? _bearerToken[7..].Trim()
                : _bearerToken.Trim();
            if (!string.IsNullOrWhiteSpace(token) && !token.Any(char.IsWhiteSpace))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }
        }
        return req;
    }

    private static string? FirstNonEmpty(params string?[] values)
        => values.Select(SanitizeConfigValue).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static string? SanitizeConfigValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var cleaned = value.Trim().Trim('\uFEFF', '\u200B', '\u200C', '\u200D').Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? null : cleaned;
    }

    private sealed record CatalogData(List<MolySubjectDto>? Subjects, List<MolyVipPackageDto>? Packages);
    private sealed record CatalogEnvelope(bool Success, CatalogData? Data);
    private sealed record LookupEnvelope(bool Success, List<MolyStudioLookupUser>? Data);
    private sealed record GrantEnvelope(bool Success, List<MolyStudioGrantResultItem>? Results);
    private sealed record RevokeData(int? RevokedUserId, int CancelledPendingCount);
    private sealed record RevokeEnvelope(bool Success, string? Message, RevokeData? Data);
}
