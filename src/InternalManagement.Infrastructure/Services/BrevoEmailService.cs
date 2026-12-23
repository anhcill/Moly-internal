using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using InternalManagement.Application.Common.Interfaces;

namespace InternalManagement.Infrastructure.Services;

public sealed class BrevoEmailService : ITransactionalEmailService
{
    private const string DefaultEndpoint = "https://api.brevo.com/v3/smtp/email";
    private const string DefaultSenderEmail = "notification@molystudio.online";
    private const string DefaultSenderName = "MOLY Enterprise OS";
    private const string DefaultFallbackSenderName = "MOLY Enterprise OS Security";

    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<BrevoEmailService> _logger;

    public BrevoEmailService(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<BrevoEmailService> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _logger = logger;

        var timeoutSeconds = Math.Clamp(
            _configuration.GetValue<int?>("Integrations:Brevo:TimeoutSeconds") ?? 15,
            5,
            60);
        _httpClient.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
    }

    public bool IsConfigured => !IsSuppressedForTesting() && GetActiveChannels().Count > 0;

    public async Task<EmailDeliveryResult> SendHtmlAsync(
        string toEmail,
        string? toName,
        string subject,
        string htmlContent,
        string? textContent = null,
        CancellationToken ct = default)
    {
        if (!EmailAddressHelper.IsDeliverableExternalEmail(toEmail))
        {
            return new EmailDeliveryResult(false, "None", Error: "Email nội bộ hoặc không thể gửi ra ngoài.");
        }

        if (IsSuppressedForTesting())
        {
            return new EmailDeliveryResult(false, "TestingSuppressed", Error: "Bỏ qua gửi email ngoài trong môi trường Testing.");
        }

        var channels = GetActiveChannels();
        if (channels.Count == 0)
        {
            return new EmailDeliveryResult(false, "None", Error: "Chưa cấu hình Brevo API key trên máy chủ.");
        }

        var endpoint = _configuration["Integrations:Brevo:Endpoint"];
        if (string.IsNullOrWhiteSpace(endpoint))
            endpoint = DefaultEndpoint;

        string? lastError = null;
        foreach (var channel in channels)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
                request.Headers.Add("api-key", channel.ApiKey);
                request.Headers.Add("accept", "application/json");

                var recipient = string.IsNullOrWhiteSpace(toName)
                    ? new Dictionary<string, string> { ["email"] = toEmail.Trim() }
                    : new Dictionary<string, string> { ["email"] = toEmail.Trim(), ["name"] = toName.Trim() };

                var payload = new Dictionary<string, object>
                {
                    ["sender"] = new Dictionary<string, string>
                    {
                        ["name"] = channel.SenderName,
                        ["email"] = channel.SenderEmail
                    },
                    ["to"] = new[] { recipient },
                    ["subject"] = subject.Trim(),
                    ["htmlContent"] = htmlContent
                };

                if (!string.IsNullOrWhiteSpace(textContent))
                    payload["textContent"] = textContent;

                request.Content = JsonContent.Create(payload);

                using var response = await _httpClient.SendAsync(request, ct);
                var body = await response.Content.ReadAsStringAsync(ct);

                if (response.IsSuccessStatusCode)
                {
                    string? messageId = null;
                    try
                    {
                        using var doc = JsonDocument.Parse(body);
                        if (doc.RootElement.TryGetProperty("messageId", out var mid))
                            messageId = mid.GetString();
                    }
                    catch (JsonException) { }

                    _logger.LogInformation(
                        "Brevo email sent via {Channel} to {MaskedRecipient} (MessageId: {MessageId})",
                        channel.Label,
                        EmailAddressHelper.MaskEmail(toEmail),
                        messageId ?? "n/a");

                    return new EmailDeliveryResult(true, channel.Label, messageId);
                }

                lastError = $"Brevo ({channel.Label}) HTTP {(int)response.StatusCode}";
                _logger.LogWarning(
                    "Brevo email failed via {Channel} to {MaskedRecipient}: HTTP {StatusCode}",
                    channel.Label,
                    EmailAddressHelper.MaskEmail(toEmail),
                    (int)response.StatusCode);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                lastError = $"Brevo ({channel.Label}): {ex.GetType().Name}";
                _logger.LogWarning(
                    "Brevo email exception via {Channel} to {MaskedRecipient}",
                    channel.Label,
                    EmailAddressHelper.MaskEmail(toEmail));
            }
        }

        return new EmailDeliveryResult(false, "Brevo", Error: lastError ?? "Không thể gửi email qua Brevo.");
    }

    private bool IsSuppressedForTesting()
    {
        var env = _configuration["ASPNETCORE_ENVIRONMENT"]
            ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        return string.Equals(env, "Testing", StringComparison.OrdinalIgnoreCase)
            && !_configuration.GetValue<bool>("Integrations:Brevo:AllowInTesting");
    }

    private List<BrevoChannel> GetActiveChannels()
    {
        var list = new List<BrevoChannel>(2);

        var primaryKey = FirstNonEmpty(
            _configuration["Integrations:Brevo:ApiKey"],
            _configuration["BREVO_API_KEY"],
            Environment.GetEnvironmentVariable("BREVO_API_KEY"));
        var primarySender = FirstNonEmpty(
            _configuration["Integrations:Brevo:SenderEmail"],
            _configuration["EMAIL_SENDER"],
            Environment.GetEnvironmentVariable("EMAIL_SENDER"),
            DefaultSenderEmail);
        var primaryName = FirstNonEmpty(
            _configuration["Integrations:Brevo:SenderName"],
            _configuration["EMAIL_SENDER_NAME"],
            Environment.GetEnvironmentVariable("EMAIL_SENDER_NAME"),
            DefaultSenderName)!;

        if (!string.IsNullOrWhiteSpace(primaryKey) && EmailAddressHelper.IsDeliverableExternalEmail(primarySender))
        {
            list.Add(new BrevoChannel("BrevoPrimary", primaryKey.Trim(), primarySender!.Trim(), primaryName.Trim()));
        }

        var fallbackKey = FirstNonEmpty(
            _configuration["Integrations:Brevo:FallbackApiKey"],
            _configuration["BREVO_CRITICAL_API_KEY"],
            Environment.GetEnvironmentVariable("BREVO_CRITICAL_API_KEY"));
        var fallbackSender = FirstNonEmpty(
            _configuration["Integrations:Brevo:FallbackSenderEmail"],
            _configuration["EMAIL_CRITICAL_SENDER"],
            Environment.GetEnvironmentVariable("EMAIL_CRITICAL_SENDER"));
        var fallbackName = FirstNonEmpty(
            _configuration["Integrations:Brevo:FallbackSenderName"],
            _configuration["EMAIL_CRITICAL_SENDER_NAME"],
            Environment.GetEnvironmentVariable("EMAIL_CRITICAL_SENDER_NAME"),
            DefaultFallbackSenderName)!;

        if (!string.IsNullOrWhiteSpace(fallbackKey)
            && EmailAddressHelper.IsDeliverableExternalEmail(fallbackSender)
            && !string.Equals(fallbackKey.Trim(), primaryKey?.Trim(), StringComparison.Ordinal))
        {
            list.Add(new BrevoChannel("BrevoFallback", fallbackKey.Trim(), fallbackSender!.Trim(), fallbackName.Trim()));
        }

        return list;
    }

    private static string? FirstNonEmpty(params string?[] candidates)
        => candidates.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private sealed record BrevoChannel(string Label, string ApiKey, string SenderEmail, string SenderName);
}
