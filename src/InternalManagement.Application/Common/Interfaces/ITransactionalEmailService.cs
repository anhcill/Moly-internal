namespace InternalManagement.Application.Common.Interfaces;

public sealed record EmailDeliveryResult(
    bool Sent,
    string Provider,
    string? MessageId = null,
    string? Error = null);

public interface ITransactionalEmailService
{
    bool IsConfigured { get; }

    Task<EmailDeliveryResult> SendHtmlAsync(
        string toEmail,
        string? toName,
        string subject,
        string htmlContent,
        string? textContent = null,
        CancellationToken ct = default);
}

public static class EmailAddressHelper
{
    private static readonly string[] NonDeliverableSuffixes =
    [
        ".internal",
        ".local",
        ".localhost",
        ".test",
        ".invalid",
        ".example",
        ".lan"
    ];

    public static bool IsDeliverableExternalEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return false;
        var trimmed = email.Trim();
        if (trimmed.Length > 254 || trimmed.Any(char.IsWhiteSpace)) return false;

        var atIndex = trimmed.IndexOf('@');
        if (atIndex <= 0 || atIndex != trimmed.LastIndexOf('@') || atIndex == trimmed.Length - 1)
            return false;

        var domain = trimmed[(atIndex + 1)..].ToLowerInvariant();
        var dotIndex = domain.LastIndexOf('.');
        if (dotIndex <= 0 || dotIndex >= domain.Length - 2)
            return false;

        foreach (var suffix in NonDeliverableSuffixes)
        {
            if (domain.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    public static string MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return string.Empty;
        var trimmed = email.Trim();
        var atIndex = trimmed.IndexOf('@');
        if (atIndex <= 0 || atIndex == trimmed.Length - 1)
            return trimmed;

        var local = trimmed[..atIndex];
        var domain = trimmed[(atIndex + 1)..];
        if (local.Length <= 2)
            return $"{local[0]}***@{domain}";
        if (local.Length <= 4)
            return $"{local[0]}***{local[^1]}@{domain}";

        return $"{local[..2]}***{local[^2..]}@{domain}";
    }
}
