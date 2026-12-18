using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace InternalManagement.Desktop.Services;

public sealed record CscaSubjectOption(
    string Code,
    string Label,
    string ClassPrefix,
    string AccentHex,
    string BgHex,
    string BorderHex);

public static class CscaCatalogHelper
{
    public const string SubjectAll = "ALL";
    public const string SubjectMath = "MATH";
    public const string SubjectPhysics = "PHYSICS";
    public const string SubjectChemistry = "CHEMISTRY";
    public const string SubjectChineseSci = "CHINESE_SCI";
    public const string SubjectChineseSoc = "CHINESE_SOC";

    public static readonly IReadOnlyList<CscaSubjectOption> CanonicalSubjects =
    [
        new(SubjectMath, "Toán", "Toán CSCA", "#3B82F6", "#172554", "#2563EB"),
        new(SubjectPhysics, "Vật lý", "Vật lý CSCA", "#A855F7", "#2E1065", "#7E22CE"),
        new(SubjectChemistry, "Hóa học", "Hóa học CSCA", "#10B981", "#064E3B", "#059669"),
        new(SubjectChineseSci, "Tiếng Trung Tự nhiên", "Tiếng Trung Tự nhiên", "#F59E0B", "#451A03", "#D97706"),
        new(SubjectChineseSoc, "Tiếng Trung Xã hội", "Tiếng Trung Xã hội", "#EC4899", "#500724", "#DB2777"),
    ];

    public static readonly CscaSubjectOption GeneralSubject =
        new(SubjectAll, "Tổng hợp nhiều môn", "CSCA Tổng hợp", "#64748B", "#1E293B", "#475569");

    public static IReadOnlyList<CscaSubjectOption> ClassSubjectOptions { get; } =
        CanonicalSubjects.Concat([GeneralSubject]).ToArray();

    public static string? NormalizeSubjectCode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var upper = raw.Trim().ToUpperInvariant();
        if (upper is "*" or "ALL") return SubjectAll;
        return CanonicalSubjects.Any(s => string.Equals(s.Code, upper, StringComparison.OrdinalIgnoreCase))
            ? upper
            : null;
    }

    public static string GetSubjectLabel(string? code)
    {
        var normalized = NormalizeSubjectCode(code);
        if (normalized is null) return "Chưa gán môn";
        if (normalized == SubjectAll) return GeneralSubject.Label;
        return CanonicalSubjects.First(s => s.Code == normalized).Label;
    }

    public static string GetSubjectClassPrefix(string? code)
    {
        var normalized = NormalizeSubjectCode(code);
        if (normalized is null || normalized == SubjectAll) return "CSCA";
        return CanonicalSubjects.First(s => s.Code == normalized).ClassPrefix;
    }

    public static string GetSubjectAccentHex(string? code)
    {
        var normalized = NormalizeSubjectCode(code);
        if (normalized is null || normalized == SubjectAll) return "#94A3B8";
        return CanonicalSubjects.First(s => s.Code == normalized).AccentHex;
    }

    public static string? InferSubjectCode(string? className, string? courseTitle = null, string? classCode = null)
    {
        var primary = NormalizeForMatch(className);
        var fallback = NormalizeForMatch($"{courseTitle} {classCode}");
        return InferFromNormalized(primary) ?? InferFromNormalized(fallback);
    }

    public static string FormatBatch(int year, int month)
        => $"Tháng {month:D2}/{year}";

    public static string FormatBatch(DateTime date)
        => FormatBatch(date.Year, date.Month);

    public static string GetDefaultBatch(DateTime? referenceDate = null)
    {
        var today = (referenceDate ?? DateTime.Today);
        var target = today.Day >= 20 ? today.AddMonths(1) : today;
        return FormatBatch(target.Year, target.Month);
    }

    public static bool TryParseBatchMonth(string? text, out int year, out int month)
    {
        year = 0;
        month = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var fullMatch = Regex.Match(text, @"(?:th[aá]ng\s*)?(1[0-2]|0?[1-9])\s*[/\-]\s*(20\d{2})\b", RegexOptions.IgnoreCase);
        if (fullMatch.Success &&
            int.TryParse(fullMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out month) &&
            int.TryParse(fullMatch.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out year))
        {
            return true;
        }

        var revMatch = Regex.Match(text, @"\b(20\d{2})\s*[/\-]\s*(1[0-2]|0?[1-9])\b", RegexOptions.IgnoreCase);
        if (revMatch.Success &&
            int.TryParse(revMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out year) &&
            int.TryParse(revMatch.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out month))
        {
            return true;
        }

        var monthOnlyMatch = Regex.Match(text, @"th[aá]ng\s*(1[0-2]|0?[1-9])\b", RegexOptions.IgnoreCase);
        if (monthOnlyMatch.Success &&
            int.TryParse(monthOnlyMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out month))
        {
            var today = DateTime.Today;
            year = month < today.Month - 2 ? today.Year + 1 : today.Year;
            return true;
        }

        return false;
    }

    public static string NormalizeBatchLabel(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        if (TryParseBatchMonth(raw, out var year, out var month))
            return FormatBatch(year, month);
        return raw.Trim();
    }

    public static IReadOnlyList<string> BuildBatchOptions(IEnumerable<string?>? existingBatches = null, string? currentBatch = null)
    {
        var anchor = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<string>();

        void Add(string? value)
        {
            var trimmed = value?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed)) return;
            if (set.Add(trimmed)) ordered.Add(trimmed);
        }

        for (var offset = -6; offset <= 18; offset++)
        {
            var dt = anchor.AddMonths(offset);
            Add(FormatBatch(dt.Year, dt.Month));
        }

        if (existingBatches is not null)
        {
            foreach (var raw in existingBatches)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var normalized = NormalizeBatchLabel(raw);
                Add(normalized);
            }
        }

        if (!string.IsNullOrWhiteSpace(currentBatch))
        {
            var normalized = NormalizeBatchLabel(currentBatch);
            Add(normalized);
        }

        return ordered
            .OrderByDescending(b => TryParseBatchMonth(b, out var y, out var m) ? y * 100 + m : 0)
            .ThenBy(b => b, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static string GenerateClassName(
        string? subjectCode,
        string? batch,
        bool isTrial,
        string learningMode,
        IReadOnlyList<ApiClient.CscaClassItem> existingClasses,
        Guid? excludeClassId = null)
    {
        var normalizedSubject = NormalizeSubjectCode(subjectCode) ?? SubjectAll;
        var subjectPrefix = GetSubjectClassPrefix(normalizedSubject);
        var normalizedBatch = string.IsNullOrWhiteSpace(batch) ? GetDefaultBatch() : NormalizeBatchLabel(batch);
        var isRecording = !isTrial && !string.Equals(learningMode, "LIVE", StringComparison.OrdinalIgnoreCase);

        var modePrefix = isTrial
            ? "Học thử "
            : isRecording
                ? "Record "
                : string.Empty;

        var matching = existingClasses.Where(c =>
        {
            if (excludeClassId.HasValue && c.Id == excludeClassId.Value) return false;
            var sameSubject = string.Equals(c.EffectiveSubjectCode ?? SubjectAll, normalizedSubject, StringComparison.OrdinalIgnoreCase);
            var sameBatch = string.Equals(NormalizeBatchLabel(c.Batch), normalizedBatch, StringComparison.OrdinalIgnoreCase);
            var sameTrial = c.IsTrialEffective == isTrial;
            var sameRecord = !c.IsTrialEffective && string.Equals(c.ClassType, "RECORDING", StringComparison.OrdinalIgnoreCase) == isRecording;
            return sameSubject && sameBatch && sameTrial && (isTrial || sameRecord);
        }).ToList();

        var maxNum = 0;
        foreach (var cls in matching)
        {
            var numMatch = Regex.Match(cls.Name ?? string.Empty, @"l[ơớởỡợo]p\s*0*(\d+)\b", RegexOptions.IgnoreCase);
            if (numMatch.Success && int.TryParse(numMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                if (parsed > maxNum) maxNum = parsed;
            }
        }

        var nextNumber = Math.Max(maxNum + 1, matching.Count + 1);
        return $"{modePrefix}{subjectPrefix} - {normalizedBatch} - Lớp {nextNumber:D2}";
    }

    public static string GenerateCourseTitle(string courseKind, string? subjectCode, string? batch)
    {
        var normalizedSubject = NormalizeSubjectCode(subjectCode);
        var subjectLabel = normalizedSubject is null || normalizedSubject == SubjectAll
            ? null
            : GetSubjectLabel(normalizedSubject);
        var batchSuffix = string.IsNullOrWhiteSpace(batch) ? string.Empty : $" - {NormalizeBatchLabel(batch)}";

        return courseKind switch
        {
            "RECORD" => subjectLabel is null
                ? $"Khóa Record Tổng hợp CSCA{batchSuffix}"
                : $"Khóa Record {subjectLabel} CSCA{batchSuffix}",
            "TRIAL" => subjectLabel is null
                ? $"Khóa Học thử CSCA{batchSuffix}"
                : $"Khóa Học thử {subjectLabel} CSCA{batchSuffix}",
            "COMBO" => subjectLabel is null
                ? $"Combo Khóa học CSCA{batchSuffix}"
                : $"Combo {subjectLabel} CSCA{batchSuffix}",
            _ => subjectLabel is null
                ? $"Khóa học CSCA{batchSuffix}"
                : $"Khóa Live {subjectLabel} CSCA{batchSuffix}"
        };
    }

    public static string GenerateCourseDescription(string courseKind, string? subjectCode, string? batch)
    {
        var normalizedSubject = NormalizeSubjectCode(subjectCode);
        var subjectPart = normalizedSubject is null || normalizedSubject == SubjectAll
            ? "tổng hợp các môn CSCA"
            : $"môn {GetSubjectLabel(normalizedSubject)}";
        var batchPart = string.IsNullOrWhiteSpace(batch) ? string.Empty : $", đợt {NormalizeBatchLabel(batch)}";

        return courseKind switch
        {
            "RECORD" => $"Khóa học video Record {subjectPart}{batchPart}. Học viên chủ động xem lại bài giảng và tài liệu.",
            "TRIAL" => $"Khóa học thử miễn phí {subjectPart}{batchPart} giúp học viên trải nghiệm phương pháp giảng dạy CSCA.",
            "COMBO" => $"Gói lộ trình Combo {subjectPart}{batchPart} tối ưu chi phí và mục tiêu điểm số CSCA.",
            _ => $"Khóa học Live tương tác trực tiếp {subjectPart}{batchPart} theo lịch cố định cùng giảng viên MOLY."
        };
    }

    public static string InferCourseKind(string? title)
    {
        var norm = NormalizeForMatch(title);
        if (norm.Contains("record", StringComparison.Ordinal) || norm.Contains("video", StringComparison.Ordinal))
            return "RECORD";
        if (norm.Contains("hoc thu", StringComparison.Ordinal) || norm.Contains("trial", StringComparison.Ordinal) || norm.Contains("mien phi", StringComparison.Ordinal))
            return "TRIAL";
        if (norm.Contains("combo", StringComparison.Ordinal) || norm.Contains("tron goi", StringComparison.Ordinal))
            return "COMBO";
        return "LIVE";
    }

    private static string? InferFromNormalized(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        if (text.Contains("ttxh", StringComparison.Ordinal)
            || text.Contains("chinese_soc", StringComparison.Ordinal)
            || text.Contains("xa hoi", StringComparison.Ordinal)
            || text.Contains("tieng trung xh", StringComparison.Ordinal))
        {
            return SubjectChineseSoc;
        }

        if (text.Contains("tttn", StringComparison.Ordinal)
            || text.Contains("chinese_sci", StringComparison.Ordinal)
            || text.Contains("tu nhien", StringComparison.Ordinal)
            || text.Contains("tieng trung tn", StringComparison.Ordinal))
        {
            return SubjectChineseSci;
        }

        if (ContainsWord(text, "toan") || ContainsWord(text, "math"))
            return SubjectMath;

        if (ContainsWord(text, "vat ly")
            || ContainsWord(text, "vat li")
            || ContainsWord(text, "physics")
            || ContainsWord(text, "ly"))
        {
            return SubjectPhysics;
        }

        if (ContainsWord(text, "hoa hoc")
            || ContainsWord(text, "chemistry")
            || ContainsWord(text, "hoa"))
        {
            return SubjectChemistry;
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
