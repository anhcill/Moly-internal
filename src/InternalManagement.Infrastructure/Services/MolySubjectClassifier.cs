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
        return InferFromText(className) ?? InferFromText($"{courseTitle} {classCode}");
    }

    public static bool IsTrialEffective(CscaClass cls)
        => IsTrialEffective(cls.IsTrial, cls.TuitionFee, cls.Name);

    public static bool IsTrialEffective(bool isTrialFlag, decimal tuitionFee, string? className)
    {
        if (isTrialFlag || tuitionFee <= 0m) return true;
        var norm = NormalizeForMatch(className);
        return ContainsWord(norm, "hoc thu")
               || ContainsWord(norm, "trial");
    }

    public static (string LifecycleStatus, int? DaysRemaining) EvaluateClassLifecycle(
        string? classStatus, DateTime? endDate, DateTime utcNow)
    {
        var vnToday = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc).AddHours(7).Date;
        var endVnDate = endDate.HasValue
            ? DateTime.SpecifyKind(endDate.Value, DateTimeKind.Utc).AddHours(7).Date
            : (DateTime?)null;

        if (string.Equals(classStatus, "Completed", StringComparison.OrdinalIgnoreCase)
            || string.Equals(classStatus, "Cancelled", StringComparison.OrdinalIgnoreCase))
        {
            var days = endVnDate.HasValue ? (int)(endVnDate.Value - vnToday).TotalDays : (int?)null;
            return ("Ended", days);
        }

        if (!endVnDate.HasValue)
            return ("NoEndDate", null);

        var remaining = (int)(endVnDate.Value - vnToday).TotalDays;
        if (remaining < 0)
            return ("Ended", remaining);
        if (remaining <= EndingSoonThresholdDays)
            return ("EndingSoon", remaining);
        return ("Active", remaining);
    }

    private static string? InferFromText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var accented = raw.Trim().ToLowerInvariant();
        var norm = NormalizeForMatch(raw);

        var matches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Tiếng Trung Xã hội / Tự nhiên (must check explicitly before generic words)
        if (ContainsWord(norm, "ttxh")
            || ContainsWord(norm, "chinese_soc")
            || ContainsWord(norm, "tieng trung xa hoi")
            || ContainsWord(norm, "tieng trung xh")
            || (ContainsWord(norm, "xa hoi") && !ContainsWord(norm, "toan") && !ContainsWord(norm, "vat ly")))
        {
            matches.Add("CHINESE_SOC");
        }

        if (ContainsWord(norm, "tttn")
            || ContainsWord(norm, "chinese_sci")
            || ContainsWord(norm, "tieng trung tu nhien")
            || ContainsWord(norm, "tieng trung tn")
            || (ContainsWord(norm, "tu nhien") && !ContainsWord(norm, "toan") && !ContainsWord(norm, "vat ly")))
        {
            matches.Add("CHINESE_SCI");
        }

        // 2. Toán (avoid false positive on "toàn diện", "an toàn", "thầy Toàn")
        var hasAccentedNonMathToan = accented.Contains("toàn", StringComparison.Ordinal)
            || accented.Contains("toản", StringComparison.Ordinal)
            || accented.Contains("toạn", StringComparison.Ordinal);
        if (ContainsWord(accented, "toán")
            || ContainsWord(norm, "math")
            || (ContainsWord(norm, "toan") && !hasAccentedNonMathToan))
        {
            matches.Add("MATH");
        }

        // 3. Vật lý (avoid false positive on "quản lý", "xử lý", "lý thuyết", "thầy Lý")
        var hasNonPhysicsLy = ContainsWord(norm, "quan ly")
            || ContainsWord(norm, "xu ly")
            || ContainsWord(norm, "ly thuyet")
            || ContainsWord(norm, "thay ly")
            || ContainsWord(norm, "co ly");
        if (ContainsWord(norm, "vat ly")
            || ContainsWord(norm, "vat li")
            || ContainsWord(norm, "physics")
            || (ContainsWord(norm, "ly") && !hasNonPhysicsLy))
        {
            matches.Add("PHYSICS");
        }

        // 4. Hóa học (avoid false positive on "văn hóa", "tiếng Hoa", "hòa", "cô Hoa")
        var hasNonChemHoa = ContainsWord(norm, "van hoa")
            || ContainsWord(norm, "tieng hoa")
            || ContainsWord(norm, "co hoa")
            || ContainsWord(norm, "thay hoa")
            || accented.Contains("hòa", StringComparison.Ordinal)
            || accented.Contains("hoà", StringComparison.Ordinal);
        if (ContainsWord(accented, "hóa học")
            || ContainsWord(accented, "hoá học")
            || ContainsWord(norm, "hoa hoc")
            || ContainsWord(norm, "chemistry")
            || ((ContainsWord(accented, "hóa") || ContainsWord(accented, "hoá") || ContainsWord(norm, "hoa")) && !hasNonChemHoa))
        {
            matches.Add("CHEMISTRY");
        }

        // Multi-subject combo class (e.g. "Combo Toán - Lý - Hóa"): return null so Admin maps explicitly (or ALL)
        return matches.Count == 1 ? matches.First() : null;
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
