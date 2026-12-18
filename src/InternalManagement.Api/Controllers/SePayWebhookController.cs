using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Saas.Services;
using InternalManagement.Domain.Entities.Integration;
using InternalManagement.Infrastructure.Integration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace InternalManagement.Api.Controllers;

[ApiController]
public sealed class SePayWebhookController(
    SePayOutgoingPayoutStore store,
    IApplicationDbContext db,
    ISaasBillingService saasBillingService,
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
    public async Task<IActionResult> ReceiveWebhook([FromBody] SePayWebhookPayload payload, CancellationToken ct)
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

        var content = !string.IsNullOrWhiteSpace(payload.Content)
            ? payload.Content.Trim()
            : (payload.Description ?? string.Empty).Trim();
        var referenceCode = !string.IsNullOrWhiteSpace(payload.ReferenceCode)
            ? payload.ReferenceCode.Trim()
            : (payload.Id > 0 ? $"SEPAY-{payload.Id}" : string.Empty);

        var txDateUtc = ParseSePayDateUtc(payload.TransactionDate);
        var transferType = (payload.TransferType ?? string.Empty).Trim().ToLowerInvariant();
        var gateway = (payload.Gateway ?? string.Empty).Trim();
        var accountNumber = (payload.AccountNumber ?? string.Empty).Trim();

        // Persist transaction durably to PostgreSQL (dedup by SePayId when > 0) so API restarts never lose bank history
        var existingTx = payload.Id > 0
            ? await db.SePayBankTransactions.FirstOrDefaultAsync(x => x.SePayId == payload.Id, ct)
            : null;

        if (existingTx is null)
        {
            existingTx = new SePayBankTransaction
            {
                SePayId = payload.Id,
                TransferType = string.IsNullOrWhiteSpace(transferType) ? "unknown" : transferType,
                TransferAmount = payload.TransferAmount,
                Gateway = gateway,
                AccountNumber = accountNumber,
                ReferenceCode = referenceCode,
                Content = content,
                Code = payload.Code?.Trim(),
                TransactionDateUtc = txDateUtc,
                ReceivedAtUtc = DateTime.UtcNow
            };
            db.SePayBankTransactions.Add(existingTx);
            await db.SaveChangesAsync(ct);
        }

        // Incoming transfer: automatically match MOLYSAAS <InvoiceNumber> subscription payments
        if (transferType == "in")
        {
            var match = await saasBillingService.TryMatchIncomingSePayPaymentAsync(
                payload.Id,
                payload.TransferAmount,
                content,
                referenceCode,
                payload.Gateway,
                ct);

            if (match.Matched)
            {
                existingTx.CompanyId = match.CompanyId;
                existingTx.MatchedEntityType = "TenantInvoice";
                await db.SaveChangesAsync(ct);

                logger.LogInformation(
                    "Auto-activated SaaS invoice {InvoiceNumber} via SePay incoming webhook ({Amount} VND).",
                    match.InvoiceNumber,
                    payload.TransferAmount);
                return Ok(new { success = true, matched = true, invoiceNumber = match.InvoiceNumber, planCode = match.ActivatedPlanCode, message = match.Message });
            }

            return Ok(new { success = true, matched = false, ignored = true, reason = match.Message });
        }

        if (transferType != "out")
        {
            return Ok(new { success = true, ignored = true, reason = "Unsupported transfer type." });
        }

        var record = new SePayOutgoingTransactionRecord(
            SePayId: payload.Id,
            Gateway: gateway,
            AccountNumber: accountNumber,
            ReferenceCode: referenceCode,
            TransferAmount: payload.TransferAmount,
            Content: content,
            Code: payload.Code?.Trim(),
            TransactionDateUtc: txDateUtc,
            ReceivedAtUtc: existingTx.ReceivedAtUtc);

        store.Record(record);
        logger.LogInformation(
            "Recorded SePay outgoing transfer {RefCode} ({Amount} VND via {Gateway}) to DB & memory cache.",
            record.ReferenceCode,
            record.TransferAmount,
            record.Gateway);

        return Ok(new { success = true });
    }

    [HttpGet("api/v1/finance/workspace/sepay-outgoing-match")]
    [Authorize]
    [HasPermission(Permissions.FinanceTransactionsManage)]
    public async Task<IActionResult> CheckOutgoingMatch(
        [FromQuery] string trackingCode,
        [FromQuery] decimal? expectedAmount = null,
        CancellationToken ct = default)
    {
        var configured = !string.IsNullOrWhiteSpace(GetConfiguredApiKey());
        SePayOutgoingTransactionRecord? matched = null;

        if (!string.IsNullOrWhiteSpace(trackingCode))
        {
            var needle = trackingCode.Trim().ToLowerInvariant();
            var cutoff = DateTime.UtcNow.AddDays(-7);

            // Query durable PostgreSQL table first (survives API restarts & multi-instance deployments)
            var dbCandidates = await db.SePayBankTransactions
                .AsNoTracking()
                .Where(x => x.TransferType == "out" && x.ReceivedAtUtc >= cutoff)
                .OrderByDescending(x => x.ReceivedAtUtc)
                .Take(200)
                .ToListAsync(ct);

            var dbHit = dbCandidates.FirstOrDefault(r =>
                ((!string.IsNullOrWhiteSpace(r.Content) && r.Content.Contains(needle, StringComparison.OrdinalIgnoreCase))
                 || (!string.IsNullOrWhiteSpace(r.Code) && r.Code.Contains(needle, StringComparison.OrdinalIgnoreCase))
                 || (!string.IsNullOrWhiteSpace(r.ReferenceCode) && r.ReferenceCode.Equals(needle, StringComparison.OrdinalIgnoreCase)))
                && (!expectedAmount.HasValue || expectedAmount.Value <= 0m || Math.Abs(r.TransferAmount - expectedAmount.Value) <= 1m));

            if (dbHit is not null)
            {
                matched = new SePayOutgoingTransactionRecord(
                    dbHit.SePayId,
                    dbHit.Gateway,
                    dbHit.AccountNumber,
                    dbHit.ReferenceCode,
                    dbHit.TransferAmount,
                    dbHit.Content,
                    dbHit.Code,
                    dbHit.TransactionDateUtc,
                    dbHit.ReceivedAtUtc);
            }
            else
            {
                matched = store.FindMatch(trackingCode, expectedAmount);
            }
        }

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
