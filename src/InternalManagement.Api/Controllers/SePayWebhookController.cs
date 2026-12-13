using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Infrastructure.Integration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InternalManagement.Api.Controllers;

[ApiController]
public sealed class SePayWebhookController(
    SePayOutgoingPayoutStore store,
    IConfiguration configuration,
    ILogger<SePayWebhookController> logger) : ControllerBase
{
    public sealed class SePayWebhookPayload
    {
        [JsonPropertyName("id")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public long Id { get; init; }
        [JsonPropertyName("gateway")] public string? Gateway { get; init; }
        [JsonPropertyName("transactionDate")] public string? TransactionDate { get; init; }
        [JsonPropertyName("accountNumber")] public string? AccountNumber { get; init; }
        [JsonPropertyName("code")] public string? Code { get; init; }
        [JsonPropertyName("content")] public string? Content { get; init; }
        [JsonPropertyName("transferType")] public string? TransferType { get; init; }
        [JsonPropertyName("transferAmount")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public decimal TransferAmount { get; init; }
        [JsonPropertyName("referenceCode")] public string? ReferenceCode { get; init; }
        [JsonPropertyName("description")] public string? Description { get; init; }
    }

    public sealed record SePayOutgoingMatchResponse(
        bool WebhookConfigured,
        bool Matched,
        SePayOutgoingTransactionRecord? Transaction);

    [HttpPost("api/v1/integrations/sepay/webhook")]
    [AllowAnonymous]
    public IActionResult ReceiveWebhook([FromBody] SePayWebhookPayload payload)
    {
        var configuredKey = GetConfiguredApiKey();
        if (string.IsNullOrWhiteSpace(configuredKey))
        {
            logger.LogWarning("SePay webhook rejected because Integrations:SePay:ApiKey is not configured.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { success = false, message = "SePay webhook is not configured." });
        }

        if (!ValidateAuthorizationHeader(Request.Headers.Authorization.ToString(), configuredKey))
        {
            logger.LogWarning("SePay webhook rejected due to invalid Authorization header.");
            return Unauthorized(new { success = false, message = "Invalid SePay API key." });
        }

        if (!string.Equals(payload.TransferType, "out", StringComparison.OrdinalIgnoreCase))
        {
            return Ok(new { success = true, ignored = true, reason = "Not an outgoing transfer." });
        }

        var txDateUtc = ParseSePayDateUtc(payload.TransactionDate);
        var content = !string.IsNullOrWhiteSpace(payload.Content)
            ? payload.Content.Trim()
            : (payload.Description ?? string.Empty).Trim();
        var referenceCode = !string.IsNullOrWhiteSpace(payload.ReferenceCode)
            ? payload.ReferenceCode.Trim()
            : (payload.Id > 0 ? $"SEPAY-{payload.Id}" : string.Empty);

        var record = new SePayOutgoingTransactionRecord(
            SePayId: payload.Id,
            Gateway: (payload.Gateway ?? string.Empty).Trim(),
            AccountNumber: (payload.AccountNumber ?? string.Empty).Trim(),
            ReferenceCode: referenceCode,
            TransferAmount: payload.TransferAmount,
            Content: content,
            Code: payload.Code?.Trim(),
            TransactionDateUtc: txDateUtc,
            ReceivedAtUtc: DateTime.UtcNow);

        store.Record(record);
        logger.LogInformation(
            "Recorded SePay outgoing transfer {RefCode} ({Amount} VND via {Gateway}).",
            record.ReferenceCode,
            record.TransferAmount,
            record.Gateway);

        return Ok(new { success = true });
    }

    [HttpGet("api/v1/finance/workspace/sepay-outgoing-match")]
    [Authorize]
    [HasPermission(Permissions.FinanceTransactionsManage)]
    public IActionResult CheckOutgoingMatch(
        [FromQuery] string trackingCode,
        [FromQuery] decimal? expectedAmount = null)
    {
        var configured = !string.IsNullOrWhiteSpace(GetConfiguredApiKey());
        var matched = store.FindMatch(trackingCode, expectedAmount);
        var dto = new SePayOutgoingMatchResponse(configured, matched is not null, matched);
        return Ok(ApiResponse<SePayOutgoingMatchResponse>.Ok(dto, matched is not null ? "Đã khớp giao dịch SePay." : "Chưa nhận được biến động chuyển tiền."));
    }

    private string? GetConfiguredApiKey()
    {
        var candidates = new[]
        {
            configuration["Integrations:SePay:ApiKey"],
            configuration["SEPAY_API_KEY"]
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

    private static bool ValidateAuthorizationHeader(string headerValue, string expectedKey)
    {
        if (string.IsNullOrWhiteSpace(headerValue)) return false;
        var token = headerValue.Trim();
        if (token.StartsWith("Apikey ", StringComparison.OrdinalIgnoreCase))
            token = token[7..].Trim();
        else if (token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            token = token[7..].Trim();

        var actualBytes = Encoding.UTF8.GetBytes(token);
        var expectedBytes = Encoding.UTF8.GetBytes(expectedKey);
        return actualBytes.Length == expectedBytes.Length
            && CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes);
    }

    private static DateTime ParseSePayDateUtc(string? raw)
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
}
