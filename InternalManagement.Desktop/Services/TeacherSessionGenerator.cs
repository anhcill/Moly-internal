using System.Globalization;
using System.Text.RegularExpressions;

namespace InternalManagement.Desktop.Services;

public enum GeneratedSessionPayableMode
{
    AllPayable = 0,
    PastAndTodayOnly = 1,
    AllScheduled = 2
}

public sealed record TeacherSessionBatchSpec(
    long ClassLmsId,
    string ClassTitle,
    string? CourseTitle,
    string SessionTitlePrefix,
    int StartIndex,
    string TeachingRole,
    DateTime StartDate,
    DateTime? EndDate,
    int SessionCount,
    bool UseDateRange,
    IReadOnlyCollection<DayOfWeek> Weekdays,
    TimeSpan StartTimeOfDay,
    decimal DurationHours,
    decimal HourlyRate,
    GeneratedSessionPayableMode PayableMode = GeneratedSessionPayableMode.AllPayable,
    string? Note = null);

public sealed record GeneratedTeacherSession(
    long ClassLmsId,
    string ClassTitle,
    string? CourseTitle,
    string SessionTitle,
    string TeachingRole,
    DateTime LocalStart,
    DateTime LocalEnd,
    decimal DurationHours,
    decimal HourlyRate,
    bool IsPayable,
    string Note)
{
    public decimal EstimatedAmount => IsPayable ? Math.Round(DurationHours * Math.Max(0m, HourlyRate), 0) : 0m;
    public decimal ProjectedAmount => Math.Round(DurationHours * Math.Max(0m, HourlyRate), 0);

    public ApiClient.AddTeacherManualSessionPayload ToAddPayload() => new(
        ClassLmsId: ClassLmsId,
        ClassTitle: ClassTitle,
        CourseTitle: CourseTitle,
        SessionTitle: SessionTitle,
        TeachingRole: TeachingRole,
        StartTimeUtc: DateTime.SpecifyKind(LocalStart.AddHours(-7), DateTimeKind.Utc),
        EndTimeUtc: DateTime.SpecifyKind(LocalEnd.AddHours(-7), DateTimeKind.Utc),
        DurationHours: DurationHours,
        HourlyRate: Math.Max(0m, HourlyRate),
        CustomAmount: null,
        IsPayable: IsPayable,
        Note: Note);
}

public sealed record TeacherPayrollCandidate(
    Guid EmployeeId,
    string FullName,
    string EmployeeCode,
    string Email,
    string? Phone,
    string? Position,
    decimal SuggestedHourlyRate,
    bool IsTeachingRole,
    bool HasExistingPayroll,
    int ExistingSessionCount,
    string? BankHint)
{
    public string DisplayLabel
    {
        get
        {
            var code = string.IsNullOrWhiteSpace(EmployeeCode) ? string.Empty : $" ({EmployeeCode})";
            var pos = string.IsNullOrWhiteSpace(Position) ? string.Empty : $" · {Position}";
            var status = HasExistingPayroll
                ? (ExistingSessionCount > 0 ? $" [Đã có BL · {ExistingSessionCount}b]" : " [Đã có BL]")
                : " [Chưa có bảng lương]";
            return $"{FullName}{code}{pos}{status}";
        }
    }
}

public static partial class TeacherSessionGenerator
{
    public const int MaxSessionsPerBatch = 60;

    [GeneratedRegex(@"^(.*?)(\d+)(\s*)$", RegexOptions.Compiled)]
    private static partial Regex TrailingNumberRegex();

    public static IReadOnlyList<GeneratedTeacherSession> Generate(
        TeacherSessionBatchSpec spec,
        DateTime? todayLocalOverride = null)
    {
        var today = (todayLocalOverride ?? DateTime.Today).Date;
        var hours = Math.Clamp(Math.Round(spec.DurationHours, 2), 0.25m, 16m);
        var rate = Math.Max(0m, Math.Round(spec.HourlyRate, 0));
        var classTitle = string.IsNullOrWhiteSpace(spec.ClassTitle)
            ? "Lớp dạy bổ sung"
            : spec.ClassTitle.Trim();
        var prefix = string.IsNullOrWhiteSpace(spec.SessionTitlePrefix)
            ? "Buổi"
            : spec.SessionTitlePrefix.Trim();
        var role = string.IsNullOrWhiteSpace(spec.TeachingRole) ? "lead" : spec.TeachingRole.Trim();
        var note = string.IsNullOrWhiteSpace(spec.Note) ? "Tạo thủ công trên bảng lương" : spec.Note.Trim();
        var startIndex = Math.Max(1, spec.StartIndex);

        var weekdays = spec.Weekdays is { Count: > 0 }
            ? spec.Weekdays.ToHashSet()
            : new HashSet<DayOfWeek> { spec.StartDate.Date.DayOfWeek };

        var dates = new List<DateTime>();
        var cursor = spec.StartDate.Date;

        if (spec.UseDateRange)
        {
            var end = (spec.EndDate ?? spec.StartDate.Date.AddMonths(1).AddDays(-1)).Date;
            if (end < cursor) end = cursor;
            while (cursor <= end && dates.Count < MaxSessionsPerBatch)
            {
                if (weekdays.Contains(cursor.DayOfWeek))
                    dates.Add(cursor);
                cursor = cursor.AddDays(1);
            }
        }
        else
        {
            var targetCount = Math.Clamp(spec.SessionCount, 1, MaxSessionsPerBatch);
            var guardDays = 0;
            while (dates.Count < targetCount && guardDays < 400)
            {
                if (weekdays.Contains(cursor.DayOfWeek))
                    dates.Add(cursor);
                cursor = cursor.AddDays(1);
                guardDays++;
            }
        }

        var results = new List<GeneratedTeacherSession>(dates.Count);
        for (var i = 0; i < dates.Count; i++)
        {
            var date = dates[i];
            var localStart = date.Add(spec.StartTimeOfDay);
            var localEnd = localStart.AddHours((double)hours);
            var isPayable = spec.PayableMode switch
            {
                GeneratedSessionPayableMode.AllPayable => true,
                GeneratedSessionPayableMode.AllScheduled => false,
                _ => date <= today
            };
            var title = dates.Count == 1 && !string.Equals(prefix, "Buổi", StringComparison.OrdinalIgnoreCase)
                ? prefix
                : $"{prefix} {startIndex + i}";

            results.Add(new GeneratedTeacherSession(
                ClassLmsId: spec.ClassLmsId,
                ClassTitle: classTitle,
                CourseTitle: string.IsNullOrWhiteSpace(spec.CourseTitle) ? null : spec.CourseTitle.Trim(),
                SessionTitle: title,
                TeachingRole: role,
                LocalStart: localStart,
                LocalEnd: localEnd,
                DurationHours: hours,
                HourlyRate: rate,
                IsPayable: isPayable,
                Note: note));
        }

        return results;
    }

    public static string SuggestNextDuplicateTitle(string? previousTitle)
    {
        if (string.IsNullOrWhiteSpace(previousTitle))
            return "Buổi dạy bổ sung";

        var trimmed = previousTitle.Trim();
        var match = TrailingNumberRegex().Match(trimmed);
        if (match.Success && int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num))
        {
            return $"{match.Groups[1].Value}{num + 1}";
        }

        if (trimmed.EndsWith("(Bổ sung)", StringComparison.OrdinalIgnoreCase))
            return trimmed;

        return $"{trimmed} (Bổ sung)";
    }

    public static bool IsLikelyTeacherPosition(string? position, int employmentType)
    {
        if (employmentType == 1) return true;
        if (string.IsNullOrWhiteSpace(position)) return false;
        var p = position.Trim();
        return p.Contains("giáo viên", StringComparison.OrdinalIgnoreCase)
            || p.Contains("giảng viên", StringComparison.OrdinalIgnoreCase)
            || p.Contains("trợ giảng", StringComparison.OrdinalIgnoreCase)
            || p.Contains("teacher", StringComparison.OrdinalIgnoreCase)
            || p.Contains("mentor", StringComparison.OrdinalIgnoreCase)
            || p.Contains("tutor", StringComparison.OrdinalIgnoreCase)
            || p.Contains("gv", StringComparison.OrdinalIgnoreCase);
    }

    public static List<TeacherPayrollCandidate> BuildCandidates(
        IEnumerable<ApiClient.EmployeeItem>? employees,
        IEnumerable<ApiClient.FinanceTeacherCostItem>? existingTeachers,
        decimal fallbackHourlyRate = 200_000m)
    {
        var existingById = (existingTeachers ?? [])
            .Where(t => t.EmployeeId != Guid.Empty)
            .GroupBy(t => t.EmployeeId)
            .ToDictionary(g => g.Key, g => g.First());

        var candidates = new List<TeacherPayrollCandidate>();
        var seen = new HashSet<Guid>();

        foreach (var emp in employees ?? [])
        {
            if (emp.Id == Guid.Empty || !seen.Add(emp.Id)) continue;
            var hasExisting = existingById.TryGetValue(emp.Id, out var existing);
            var suggestedRate = emp.PartTimeUnitRate is > 0m
                ? emp.PartTimeUnitRate.Value
                : existing?.HourlyRate is > 0m
                    ? existing.HourlyRate.Value
                    : fallbackHourlyRate;
            var bankHint = existing is not null && !string.IsNullOrWhiteSpace(existing.BankAccountNumber)
                ? $"{existing.BankName ?? "NH"} · {existing.BankAccountNumber}"
                : null;

            candidates.Add(new TeacherPayrollCandidate(
                EmployeeId: emp.Id,
                FullName: emp.FullName,
                EmployeeCode: emp.EmployeeCode,
                Email: emp.Email,
                Phone: emp.Phone,
                Position: emp.Position,
                SuggestedHourlyRate: suggestedRate,
                IsTeachingRole: IsLikelyTeacherPosition(emp.Position, emp.EmploymentType),
                HasExistingPayroll: hasExisting,
                ExistingSessionCount: existing?.TotalSessionCount ?? 0,
                BankHint: bankHint));
        }

        foreach (var existing in existingById.Values)
        {
            if (!seen.Add(existing.EmployeeId)) continue;
            var bankHint = !string.IsNullOrWhiteSpace(existing.BankAccountNumber)
                ? $"{existing.BankName ?? "NH"} · {existing.BankAccountNumber}"
                : null;
            candidates.Add(new TeacherPayrollCandidate(
                EmployeeId: existing.EmployeeId,
                FullName: existing.TeacherName,
                EmployeeCode: existing.EmployeeCode ?? string.Empty,
                Email: existing.Email ?? string.Empty,
                Phone: existing.Phone,
                Position: existing.Position,
                SuggestedHourlyRate: existing.HourlyRate is > 0m ? existing.HourlyRate.Value : fallbackHourlyRate,
                IsTeachingRole: true,
                HasExistingPayroll: true,
                ExistingSessionCount: existing.TotalSessionCount,
                BankHint: bankHint));
        }

        return candidates
            .OrderBy(c => c.HasExistingPayroll ? 1 : 0)
            .ThenByDescending(c => c.IsTeachingRole)
            .ThenBy(c => c.FullName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static string ShortDayLabel(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "T2",
        DayOfWeek.Tuesday => "T3",
        DayOfWeek.Wednesday => "T4",
        DayOfWeek.Thursday => "T5",
        DayOfWeek.Friday => "T6",
        DayOfWeek.Saturday => "T7",
        _ => "CN"
    };
}
