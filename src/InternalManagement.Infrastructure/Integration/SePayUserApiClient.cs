using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using InternalManagement.Application.Features.Integration.DTOs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace InternalManagement.Infrastructure.Integration;

public sealed record SePayApiTransactionRecord(
    long SePayId,
    string TransferType,
    decimal TransferAmount,
    string Gateway,
    string AccountNumber,
    string ReferenceCode,
    string Content,
    string? Code,
    DateTime TransactionDateUtc);

/// <summary>
/// Client for SePay User API (https://my.sepay.vn/userapi/*) used for live bank-account diagnostics,
/// on-demand statement backfill/sync, and resilient outgoing payout lookup when a webhook is delayed.
/// </summary>
public sealed class SePayUserApiClient
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<SePayUserApiClient> _logger;

    public SePayUserApiClient(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<SePayUserApiClient> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _logger = logger;
        _httpClient.Timeout = TimeSpan.FromSeconds(12);
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(GetToken());

    public string? GetToken()
    {
        var candidates = new[]
        {
            _configuration["Integrations:SePay:UserApiToken"],
            _configuration["SEPAY_USER_API_TOKEN"]
        };
        foreach (var raw in candidates)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var cleaned = raw.Trim().Trim('\uFEFF', '\u200B', '\u200C', '\u200D').Trim();
            if (!string.IsNullOrWhiteSpace(cleaned))
                return cleaned;
        }
        return null;
    }

    private string BaseUrl =>
        (_configuration["Integrations:SePay:UserApiBaseUrl"] ?? "https://my.sepay.vn").Trim().TrimEnd('/');

    public async Task<IReadOnlyList<SePayBankAccountSummaryDto>> GetBankAccountsAsync(CancellationToken ct = default)
    {
        var token = GetToken();
        if (string.IsNullOrWhiteSpace(token))
            return [];

        using var req = new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}/userapi/bankaccounts/list");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var res = await _httpClient.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode)
        {
            _logger.LogWarning("SePay bankaccounts/list returned HTTP {StatusCode}.", (int)res.StatusCode);
            return [];
        }

        await using var stream = await res.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (!doc.RootElement.TryGetProperty("bankaccounts", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return [];

        var results = new List<SePayBankAccountSummaryDto>();
        foreach (var item in arr.EnumerateArray())
        {
            var id = ReadString(item, "id");
            var bank = ReadString(item, "bank_brand_name", "bank_short_name", "bank_full_name");
            var acc = ReadString(item, "account_number");
            var holder = ReadString(item, "account_holder_name");
            var accumulated = ReadDecimal(item, "accumulated");
            var activeRaw = ReadString(item, "active");
            var active = string.IsNullOrWhiteSpace(activeRaw)
                || activeRaw == "1"
                || string.Equals(activeRaw, "true", StringComparison.OrdinalIgnoreCase);

            results.Add(new SePayBankAccountSummaryDto(id, bank, acc, holder, accumulated, active));
        }

        return results;
    }

    public async Task<IReadOnlyList<SePayApiTransactionRecord>> GetTransactionsAsync(int limit = 100, CancellationToken ct = default)
    {
        var token = GetToken();
        if (string.IsNullOrWhiteSpace(token))
            return [];

        var clamped = Math.Clamp(limit, 1, 200);
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}/userapi/transactions/list?limit={clamped}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var res = await _httpClient.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode)
        {
            var errBody = await res.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"SePay API trả lỗi HTTP {(int)res.StatusCode}: {errBody}");
        }

        await using var stream = await res.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (!doc.RootElement.TryGetProperty("transactions", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return [];

        var results = new List<SePayApiTransactionRecord>();
        foreach (var item in arr.EnumerateArray())
        {
            var sePayId = ReadLong(item, "id");
            var amountIn = ReadDecimal(item, "amount_in");
            var amountOut = ReadDecimal(item, "amount_out");
            var transferType = amountIn > 0m ? "in" : amountOut > 0m ? "out" : "unknown";
            var transferAmount = amountIn > 0m ? amountIn : amountOut;
            var gateway = ReadString(item, "bank_brand_name", "gateway");
            var accountNumber = ReadString(item, "account_number");
            var content = ReadString(item, "transaction_content", "content");
            var refNum = ReadString(item, "reference_number", "referenceCode");
            if (string.IsNullOrWhiteSpace(refNum) && sePayId > 0)
                refNum = $"SEPAY-{sePayId}";
            var code = ReadString(item, "code");
            var txDateUtc = ParseSePayDateUtc(ReadString(item, "transaction_date", "transactionDate"));

            if (IsSyntheticTestPing(sePayId, gateway, code, content))
                continue;

            results.Add(new SePayApiTransactionRecord(
                SePayId: sePayId,
                TransferType: transferType,
                TransferAmount: transferAmount,
                Gateway: gateway,
                AccountNumber: accountNumber,
                ReferenceCode: refNum,
                Content: content,
                Code: string.IsNullOrWhiteSpace(code) ? null : code,
                TransactionDateUtc: txDateUtc));
        }

        return results;
    }

    public static bool IsSyntheticTestPing(long sePayId, string? gateway, string? code, string? content)
    {
        if (sePayId > 0) return false;
        return string.Equals(gateway?.Trim(), "SePay", StringComparison.OrdinalIgnoreCase)
            || string.Equals(code?.Trim(), "SEPAYTEST", StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(content) && content.Contains("SEPAY TEST WEBHOOK", StringComparison.OrdinalIgnoreCase));
    }

    public static DateTime ParseSePayDateUtc(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return DateTime.UtcNow;
        var formats = new[] { "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "dd/MM/yyyy HH:mm:ss" };
        if (DateTime.TryParseExact(raw.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var localVn))
        {
            return DateTime.SpecifyKind(localVn.AddHours(-7), DateTimeKind.Utc);
        }
        return DateTime.TryParse(raw.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed
            : DateTime.UtcNow;
    }

    private static string ReadString(JsonElement obj, params string[] names)
    {
        foreach (var name in names)
        {
            if (!obj.TryGetProperty(name, out var prop)) continue;
            if (prop.ValueKind == JsonValueKind.String)
                return (prop.GetString() ?? string.Empty).Trim();
            if (prop.ValueKind == JsonValueKind.Number || prop.ValueKind == JsonValueKind.True || prop.ValueKind == JsonValueKind.False)
                return prop.ToString().Trim();
        }
        return string.Empty;
    }

    private static long ReadLong(JsonElement obj, params string[] names)
    {
        foreach (var name in names)
        {
            if (!obj.TryGetProperty(name, out var prop)) continue;
            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var n)) return n;
            if (prop.ValueKind == JsonValueKind.String && long.TryParse(prop.GetString()?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                return parsed;
        }
        return 0;
    }

    private static decimal ReadDecimal(JsonElement obj, params string[] names)
    {
        foreach (var name in names)
        {
            if (!obj.TryGetProperty(name, out var prop)) continue;
            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDecimal(out var d)) return d;
            if (prop.ValueKind == JsonValueKind.String && decimal.TryParse(prop.GetString()?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
                return parsed;
        }
        return 0m;
    }
}
