using System.Globalization;
using System.Text;
using InternalManagement.Domain.Entities.CscaInterview;

namespace InternalManagement.Infrastructure.Services;

/// <summary>
/// Chuẩn hóa và nhận diện môn học CSCA khớp 1-1 với bảng subjects của CSCA-MOLI.STUDIO,
/// đồng thời phân loại lớp học thử và vòng đời lớp (Active / EndingSoon / Ended).
/// </summary>
public static class MolySubjectClassifier
{
    public const int EndingSoonThresholdDays = 14;

    public static readonly IReadOnlyDictionary<string, string> SubjectLabels =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["MATH"] = "Toán",
            ["PHYSICS"] = "Vật lý",
            ["CHEMISTRY"] = "Hóa học",
            ["CHINESE_SOC"] = "Tiếng Trung Xã hội",
            ["CHINESE_SCI"] = "Tiếng Trung Tự nhiên",
            ["*"] = "Tất cả môn",
            ["ALL"] = "Tất cả môn",
        };

    public static readonly IReadOnlyList<string> CanonicalSubjectCodes =
        ["MATH", "PHYSICS", "CHEMISTRY", "CHINESE_SOC", "CHINESE_SCI"];

    public static string? NormalizeSubjectCode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var upper = raw.Trim().ToUpperInvariant();
        if (upper is "*" or "ALL") return "ALL";
        return SubjectLabels.ContainsKey(upper) ? upper : null;
    }

    public static string GetSubjectLabel(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "Chưa gán môn";
        return SubjectLabels.TryGetValue(code.Trim(), out var label) ? label : code.Trim().ToUpperInvariant();
    }

    public static string FormatSubjectList(IEnumerable<string>? codes)
    {
        if (codes is null) return "—";
        var normalized = codes
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (normalized.Count == 0) return "—";
        if (normalized.Contains("*") || normalized.Contains("ALL")) return "Tất cả môn";
        return string.Join(", ", normalized.Select(GetSubjectLabel));
    }

    /// <summary>
    /// Nhận diện môn học từ tên lớp / khóa học (không dấu, không phân biệt hoa/thường).
    /// Ưu tiên kiểm tra Tiếng Trung XH/TN trước, sau đó Toán / Vật lý / Hóa học.
    /// </summary>
    public static string? InferSubjectCode(string? className, string? courseTitle = null, string? classCode = null)
    {
        var primary = NormalizeForMatch(className);
        var fallback = NormalizeForMatch($"{courseTitle} {classCode}");
        return InferFromNormalized(primary) ?? InferFromNormalized(fallback);
    }

    public static bool IsTrialEffective(CscaClass cls)
        => IsTrialEffective(cls.IsTrial, cls.TuitionFee, cls.Name);

    public static bool IsTrialEffective(bool isTrialFlag, decimal tuitionFee, string? className)
    {
        if (isTrialFlag || tuitionFee <= 0m) return true;
        var norm = NormalizeForMatch(className);
        return norm.Contains("hoc thu", StringComparison.Ordinal)
               || norm.Contains("trial", StringComparison.Ordinal)
               || norm.Contains("mien phi", StringComparison.Ordinal);
    }

    public static (string LifecycleStatus, int? DaysRemaining) EvaluateClassLifecycle(
        string? classStatus, DateTime? endDate, DateTime utcNow)
    {
        if (string.Equals(classStatus, "Completed", StringComparison.OrdinalIgnoreCase)
            || string.Equals(classStatus, "Cancelled", StringComparison.OrdinalIgnoreCase))
        {
            var days = endDate.HasValue ? (int)Math.Ceiling((endDate.Value.Date - utcNow.Date).TotalDays) : (int?)null;
            return ("Ended", days);
        }

        if (!endDate.HasValue)
            return ("NoEndDate", null);

        var remaining = (int)Math.Ceiling((endDate.Value.Date - utcNow.Date).TotalDays);
        if (remaining < 0)
            return ("Ended", remaining);
        if (remaining <= EndingSoonThresholdDays)
            return ("EndingSoon", remaining);
        return ("Active", remaining);
    }

    private static string? InferFromNormalized(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        // Tiếng Trung Xã hội / Tự nhiên
        if (text.Contains("ttxh", StringComparison.Ordinal)
            || text.Contains("chinese_soc", StringComparison.Ordinal)
            || text.Contains("xa hoi", StringComparison.Ordinal)
            || text.Contains("tieng trung xh", StringComparison.Ordinal))
        {
            return "CHINESE_SOC";
        }

        if (text.Contains("tttn", StringComparison.Ordinal)
            || text.Contains("chinese_sci", StringComparison.Ordinal)
            || text.Contains("tu nhien", StringComparison.Ordinal)
            || text.Contains("tieng trung tn", StringComparison.Ordinal))
        {
            return "CHINESE_SCI";
        }

        if (ContainsWord(text, "toan") || ContainsWord(text, "math"))
            return "MATH";

        if (ContainsWord(text, "vat ly")
            || ContainsWord(text, "vat li")
            || ContainsWord(text, "physics")
            || ContainsWord(text, "ly"))
        {
            return "PHYSICS";
        }

        if (ContainsWord(text, "hoa hoc")
            || ContainsWord(text, "chemistry")
            || ContainsWord(text, "hoa"))
        {
            return "CHEMISTRY";
        }

        return null;
    }

    private static bool ContainsWord(string text, string word)
    {
        var idx = text.IndexOf(word, StringComparison.Ordinal);
        while (idx >= 0)
        {
            var leftOk = idx == 0 || !char.IsLetterOrDigit(text[idx - 1]);
            var rightPos = idx + word.Length;
            var rightOk = rightPos >= text.Length || !char.IsLetterOrDigit(text[rightPos]);
            if (leftOk && rightOk) return true;
            idx = text.IndexOf(word, idx + 1, StringComparison.Ordinal);
        }
        return false;
    }

    private static string NormalizeForMatch(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        var formD = input.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        foreach (var ch in formD)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            if (ch == 'đ') sb.Append('d');
            else if (char.IsLetterOrDigit(ch) || ch == '_') sb.Append(ch);
            else sb.Append(' ');
        }
        return sb.ToString();
    }
}
