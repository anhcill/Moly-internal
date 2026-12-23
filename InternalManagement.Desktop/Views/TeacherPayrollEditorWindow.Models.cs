using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public sealed class EditableTeacherSessionRow : INotifyPropertyChanged
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    private bool _countForPay;
    private DateTime _localStartTime;
    private DateTime _localEndTime;
    private string _classTitle;
    private string _sessionTitle;
    private string _teachingDateText;
    private string _timeRangeText;
    private string _durationText;
    private string _hourlyRateText;
    private string _customAmountText;
    private string _note;
    private bool _timeEdited;
    private bool _metaEdited;
    private bool _isResetRequested;
    private bool _isDirty;
    private bool _isDeleted;
    private bool _suppressNotify;

    public EditableTeacherSessionRow(ApiClient.FinanceMolyTeacherSessionItem source, bool isNewManual = false)
    {
        Source = source;
        IsNewManual = isNewManual;
        OriginalCountForPay = source.IsCompleted && source.IsPayable;
        OriginalDurationHours = source.DurationHours;
        OriginalHourlyRate = source.EffectiveHourlyRate;
        OriginalCustomAmount = source.CustomAmount;
        OriginalNote = source.SessionOverrideNote ?? string.Empty;

        _classTitle = string.IsNullOrWhiteSpace(source.ClassTitle) ? "Lớp dạy bổ sung" : source.ClassTitle;
        _sessionTitle = source.SessionTitle ?? string.Empty;
        _localStartTime = source.LocalStartTime;
        _localEndTime = source.LocalEndTime > source.LocalStartTime
            ? source.LocalEndTime
            : source.LocalStartTime.AddHours((double)Math.Max(0.25m, source.DurationHours));
        _teachingDateText = _localStartTime.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        _timeRangeText = $"{_localStartTime:HH:mm}–{_localEndTime:HH:mm}";

        _countForPay = OriginalCountForPay;
        _durationText = source.DurationHours.ToString("0.##", CultureInfo.InvariantCulture);
        _hourlyRateText = FormatMoney(source.EffectiveHourlyRate);
        _customAmountText = source.CustomAmount.HasValue
            ? FormatMoney(source.CustomAmount.Value)
            : string.Empty;
        _note = OriginalNote;
        _isDirty = isNewManual;
    }

    public bool IsNewManual { get; }
    public bool IsManualSession => IsNewManual || Source.IsManualSession;
    public Visibility ManualInlineEditVisibility => IsManualSession ? Visibility.Visible : Visibility.Collapsed;
    public Visibility SyncedReadOnlyVisibility => IsManualSession ? Visibility.Collapsed : Visibility.Visible;
    public bool IsDeleted => _isDeleted;

    public static string BuildClassScopeKey(long classLmsId, string? classTitle)
        => classLmsId > 0
            ? $"lms:{classLmsId}"
            : $"manual:{(string.IsNullOrWhiteSpace(classTitle) ? "buoi-bo-sung" : classTitle.Trim().ToLowerInvariant())}";

    public string ClassScopeKey => BuildClassScopeKey(ClassLmsId, _classTitle);

    public static EditableTeacherSessionRow CreateManual(
        ApiClient.FinanceTeacherCostItem teacher,
        long classLmsId,
        string classTitle,
        string? courseTitle,
        string sessionTitle,
        string teachingRole,
        DateTime localStart,
        decimal durationHours,
        decimal hourlyRate,
        decimal? customAmount = null,
        string? note = null,
        bool isPayable = true)
    {
        var clampedHours = Math.Clamp(Math.Round(durationHours, 2), 0.25m, 16m);
        var localEnd = localStart.AddHours((double)clampedHours);
        var startUtc = DateTime.SpecifyKind(localStart.AddHours(-7), DateTimeKind.Utc);
        var endUtc = DateTime.SpecifyKind(localEnd.AddHours(-7), DateTimeKind.Utc);
        var baseAmount = customAmount ?? Math.Round(clampedHours * Math.Max(0m, hourlyRate), 0);
        var accrued = isPayable ? baseAmount : 0m;
        var item = new ApiClient.FinanceMolyTeacherSessionItem(
            SnapshotId: Guid.Empty,
            EmployeeId: teacher.EmployeeId,
            TeacherLmsId: teacher.TeacherLmsId ?? 0,
            TeacherName: teacher.TeacherName,
            TeacherUsername: teacher.TeacherUsername,
            CourseTitle: courseTitle,
            ClassSourceId: classLmsId > 0 ? $"lms:{classLmsId}" : "manual-class",
            ClassLmsId: classLmsId,
            ClassTitle: string.IsNullOrWhiteSpace(classTitle) ? "Buổi bổ sung / Ngoài lịch" : classTitle.Trim(),
            TeachingRole: string.IsNullOrWhiteSpace(teachingRole) ? "lead" : teachingRole.Trim(),
            SessionSourceId: $"manual:{Guid.NewGuid():N}",
            SessionLmsId: 0,
            SessionTitle: string.IsNullOrWhiteSpace(sessionTitle) ? "Buổi dạy bổ sung" : sessionTitle.Trim(),
            StartTime: startUtc,
            EndTime: endUtc,
            Status: isPayable ? "completed" : "scheduled",
            IsCompleted: isPayable,
            DurationHours: clampedHours,
            EffectiveHourlyRate: Math.Max(0m, hourlyRate),
            AccruedAmount: accrued,
            ProjectedAmount: baseAmount,
            BonusAmount: teacher.BonusAmount,
            DeductionAmount: teacher.DeductionAmount,
            PaymentStatus: "pending",
            PaidAt: null,
            SyncedAt: DateTime.UtcNow,
            IsPayable: isPayable,
            CustomAmount: customAmount,
            SessionOverrideNote: string.IsNullOrWhiteSpace(note) ? "Thêm thủ công" : note.Trim());
        return new EditableTeacherSessionRow(item, isNewManual: true);
    }

    public void MarkDeleted(bool deleted)
    {
        if (_isDeleted == deleted) return;
        _isDeleted = deleted;
        _isDirty = true;
        NotifyCalculated();
        RowEdited?.Invoke();
    }

    public ApiClient.AddTeacherManualSessionPayload ToAddedPayload() => new(
        ClassLmsId: ClassLmsId,
        ClassTitle: _classTitle,
        CourseTitle: Source.CourseTitle,
        SessionTitle: string.IsNullOrWhiteSpace(_sessionTitle) ? "Buổi dạy bổ sung" : _sessionTitle.Trim(),
        TeachingRole: Source.TeachingRole,
        StartTimeUtc: StartTime,
        EndTimeUtc: EndTime,
        DurationHours: ParsedDurationHours,
        HourlyRate: ParsedHourlyRate,
        CustomAmount: ParsedCustomAmount,
        IsPayable: _countForPay,
        Note: _note?.Trim());

    public ApiClient.FinanceMolyTeacherSessionItem Source { get; }
    public Guid SnapshotId => Source.SnapshotId;
    public long SessionLmsId => Source.SessionLmsId;
    public long ClassLmsId => Source.ClassLmsId;
    public string ClassTitle
    {
        get => _classTitle;
        set
        {
            var next = string.IsNullOrWhiteSpace(value) ? "Lớp dạy bổ sung" : value.Trim();
            if (string.Equals(_classTitle, next, StringComparison.Ordinal)) return;
            _classTitle = next;
            _metaEdited = true;
            _isResetRequested = false;
            MarkEdited();
        }
    }
    public string SessionTitle
    {
        get => _sessionTitle;
        set
        {
            var next = (value ?? string.Empty).Trim();
            if (string.Equals(_sessionTitle, next, StringComparison.Ordinal)) return;
            _sessionTitle = next;
            _metaEdited = true;
            _isResetRequested = false;
            MarkEdited();
        }
    }
    public DateTime StartTime => _timeEdited
        ? DateTime.SpecifyKind(_localStartTime.AddHours(-7), DateTimeKind.Utc)
        : Source.StartTime;
    public DateTime EndTime => _timeEdited
        ? DateTime.SpecifyKind(_localEndTime.AddHours(-7), DateTimeKind.Utc)
        : Source.EndTime;
    public DateTime LocalStartTime => _localStartTime;
    public string TeachingDateDisplay => _teachingDateText;
    public string ScheduleTimeDisplay => _timeRangeText;
    public string AttendanceSummaryDisplay => IsManualSession
        ? $"Thủ công · {RoleLabel}"
        : $"{Source.AttendanceTimeDisplay} · {Source.AttendanceStatusDisplay}";
    public string ClassAndSessionDisplay => string.IsNullOrWhiteSpace(_sessionTitle)
        ? _classTitle
        : $"{_classTitle} · {_sessionTitle}";
    public string RoleLabel => Source.RoleLabel;

    public bool OriginalCountForPay { get; }
    public decimal OriginalDurationHours { get; }
    public decimal OriginalHourlyRate { get; }
    public decimal? OriginalCustomAmount { get; }
    public string OriginalNote { get; }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? RowEdited;

    public bool CountForPay
    {
        get => _countForPay;
        set
        {
            if (_countForPay == value) return;
            _countForPay = value;
            _isResetRequested = false;
            MarkEdited();
        }
    }

    public string TeachingDateText
    {
        get => _teachingDateText;
        set
        {
            var raw = (value ?? string.Empty).Trim();
            if (string.Equals(_teachingDateText, raw, StringComparison.Ordinal)) return;
            if (TryParseLocalDate(raw, out var parsedDate))
            {
                var span = _localEndTime > _localStartTime
                    ? _localEndTime - _localStartTime
                    : TimeSpan.FromHours((double)ParsedDurationHours);
                _localStartTime = parsedDate.Date.Add(_localStartTime.TimeOfDay);
                _localEndTime = _localStartTime.Add(span);
                _teachingDateText = _localStartTime.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
                _timeEdited = true;
                _isResetRequested = false;
                MarkEdited();
            }
            else
            {
                // Revert invalid date text smoothly without throwing.
                OnPropertyChanged();
            }
        }
    }

    public string TimeRangeText
    {
        get => _timeRangeText;
        set
        {
            var raw = (value ?? string.Empty).Trim();
            if (string.Equals(_timeRangeText, raw, StringComparison.Ordinal)) return;
            if (TryParseTimeRange(raw, out var startTod, out var endTod))
            {
                var nextStart = _localStartTime.Date.Add(startTod);
                var nextEnd = _localStartTime.Date.Add(endTod);
                if (nextEnd <= nextStart)
                    nextEnd = nextEnd.AddDays(1);
                var hours = Math.Clamp(Math.Round((decimal)(nextEnd - nextStart).TotalHours, 2), 0.25m, 16m);
                _localStartTime = nextStart;
                _localEndTime = nextStart.AddHours((double)hours);
                _timeRangeText = $"{_localStartTime:HH:mm}–{_localEndTime:HH:mm}";
                _durationText = hours.ToString("0.##", CultureInfo.InvariantCulture);
                _timeEdited = true;
                _isResetRequested = false;
                MarkEdited();
            }
            else
            {
                OnPropertyChanged();
            }
        }
    }

    public string DurationText
    {
        get => _durationText;
        set
        {
            var next = (value ?? string.Empty).Trim();
            if (_durationText == next) return;
            var normalized = next.Replace(',', '.');
            if (decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) && parsed > 0m)
            {
                var clamped = Math.Clamp(Math.Round(parsed, 2), 0.25m, 16m);
                _durationText = clamped.ToString("0.##", CultureInfo.InvariantCulture);
                _localEndTime = _localStartTime.AddHours((double)clamped);
                _timeRangeText = $"{_localStartTime:HH:mm}–{_localEndTime:HH:mm}";
                _timeEdited = true;
                _isResetRequested = false;
                MarkEdited();
            }
            else
            {
                OnPropertyChanged();
            }
        }
    }

    public string HourlyRateText
    {
        get => _hourlyRateText;
        set
        {
            var next = value ?? string.Empty;
            if (_hourlyRateText == next) return;
            _hourlyRateText = PromptDialog.TryParseVnd(next, 0m, 100_000_000m, out var parsed)
                ? FormatMoney(parsed)
                : next;
            _isResetRequested = false;
            MarkEdited();
        }
    }

    public string CustomAmountText
    {
        get => _customAmountText;
        set
        {
            var next = (value ?? string.Empty).Trim();
            if (_customAmountText == next) return;
            if (string.IsNullOrWhiteSpace(next))
            {
                _customAmountText = string.Empty;
            }
            else if (PromptDialog.TryParseVnd(next, 0m, 500_000_000m, out var parsed))
            {
                _customAmountText = FormatMoney(parsed);
            }
            else
            {
                _customAmountText = next;
            }
            _isResetRequested = false;
            MarkEdited();
        }
    }

    public string Note
    {
        get => _note;
        set
        {
            var next = value ?? string.Empty;
            if (_note == next) return;
            _note = next;
            _isResetRequested = false;
            MarkEdited();
        }
    }

    public bool IsDirty => _isDirty;
    public bool IsResetRequested => _isResetRequested;
    public Visibility DirtyVisibility => _isDirty ? Visibility.Visible : Visibility.Collapsed;
    public Visibility CustomAmountPlaceholderVisibility => string.IsNullOrWhiteSpace(_customAmountText) ? Visibility.Visible : Visibility.Collapsed;
    public Visibility NotePlaceholderVisibility => string.IsNullOrWhiteSpace(_note) ? Visibility.Visible : Visibility.Collapsed;

    public decimal ParsedDurationHours
    {
        get
        {
            var raw = (_durationText ?? string.Empty).Trim().Replace(',', '.');
            if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) && parsed > 0m)
                return Math.Clamp(Math.Round(parsed, 2), 0.25m, 16m);
            return OriginalDurationHours;
        }
    }

    public decimal ParsedHourlyRate =>
        PromptDialog.TryParseVnd(_hourlyRateText, 0m, 100_000_000m, out var parsed)
            ? parsed
            : OriginalHourlyRate;

    public decimal? ParsedCustomAmount =>
        !string.IsNullOrWhiteSpace(_customAmountText) &&
        PromptDialog.TryParseVnd(_customAmountText, 0m, 500_000_000m, out var parsed)
            ? Math.Round(parsed, 0)
            : null;

    public decimal ComputedBaseAmount =>
        ParsedCustomAmount ?? Math.Round(ParsedDurationHours * ParsedHourlyRate, 0);

    public decimal EffectiveEarnedAmount => _countForPay ? ComputedBaseAmount : 0m;
    public decimal EffectiveSettledAmount => Math.Min(EffectiveEarnedAmount, Source.EffectiveSettledAmount);
    public decimal EffectiveUnpaidAmount => Math.Max(0m, EffectiveEarnedAmount - EffectiveSettledAmount);
    public bool IsPaidOut =>
        !IsNewManual
        && !_isDirty
        && _countForPay
        && EffectiveEarnedAmount > 0m
        && EffectiveUnpaidAmount <= 0m;
    public string EffectiveSettledDisplay => $"{FormatMoney(EffectiveSettledAmount)} đ";
    public string PaidAtDisplay => Source.PaidAt.HasValue
        ? Source.PaidAt.Value.AddHours(7).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
        : (EffectiveSettledAmount > 0m ? "Đã thanh toán" : "—");

    public string ComputedAmountDisplay => $"{FormatMoney(EffectiveEarnedAmount)} đ";
    public bool HasPositiveEarned => EffectiveEarnedAmount > 0m;

    public string RowStatusDisplay
    {
        get
        {
            if (_isResetRequested) return "Đặt lại";
            if (_isDirty) return _countForPay ? "Đã sửa" : "Tắt công";
            if (!_countForPay) return Source.IsCompleted ? "Không tính" : "Dự kiến";
            if (Source.IsSettled) return "Đã trả";
            return ParsedCustomAmount.HasValue ? "Cố định" : "Tính công";
        }
    }

    public string RowStatusTone
    {
        get
        {
            if (_isDirty) return "Accent";
            if (!_countForPay) return "Muted";
            if (Source.IsSettled) return "Success";
            return ParsedCustomAmount.HasValue ? "Warning" : "Success";
        }
    }

    public void StepDuration(decimal deltaHours)
    {
        var next = Math.Clamp(Math.Round(ParsedDurationHours + deltaHours, 2), 0.25m, 16m);
        SetDuration(next);
    }

    public void SetDuration(decimal hours)
    {
        var clamped = Math.Clamp(Math.Round(hours, 2), 0.25m, 16m);
        _suppressNotify = true;
        try
        {
            _durationText = clamped.ToString("0.##", CultureInfo.InvariantCulture);
            _localEndTime = _localStartTime.AddHours((double)clamped);
            _timeRangeText = $"{_localStartTime:HH:mm}–{_localEndTime:HH:mm}";
            _timeEdited = true;
            _isResetRequested = false;
            _isDirty = true;
        }
        finally
        {
            _suppressNotify = false;
        }
        NotifyCalculated();
        RowEdited?.Invoke();
    }

    public void ApplyRateWithoutCustomAmount(decimal newHourlyRate)
    {
        _suppressNotify = true;
        try
        {
            _hourlyRateText = FormatMoney(Math.Max(0m, newHourlyRate));
            _customAmountText = string.Empty;
            _isResetRequested = false;
            _isDirty = true;
        }
        finally
        {
            _suppressNotify = false;
        }
        NotifyCalculated();
        RowEdited?.Invoke();
    }

    public void ApplyDeltaAmount(decimal deltaAmount, string reason)
    {
        var current = ComputedBaseAmount;
        var next = Math.Max(0m, Math.Round(current + deltaAmount, 0));
        _suppressNotify = true;
        try
        {
            _customAmountText = FormatMoney(next);
            _countForPay = true;
            if (!string.IsNullOrWhiteSpace(reason))
            {
                _note = string.IsNullOrWhiteSpace(_note)
                    ? reason.Trim()
                    : $"{_note}; {reason.Trim()}";
            }
            _isResetRequested = false;
            _isDirty = true;
        }
        finally
        {
            _suppressNotify = false;
        }
        NotifyCalculated();
        RowEdited?.Invoke();
    }

    public void MarkReset(decimal fallbackHourlyRate)
    {
        _suppressNotify = true;
        try
        {
            _localStartTime = Source.LocalStartTime;
            _localEndTime = Source.LocalEndTime > Source.LocalStartTime
                ? Source.LocalEndTime
                : Source.LocalStartTime.AddHours((double)Math.Max(0.25m, OriginalDurationHours));
            _teachingDateText = _localStartTime.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            _timeRangeText = $"{_localStartTime:HH:mm}–{_localEndTime:HH:mm}";
            var plannedHours = Source.EndTime > Source.StartTime
                ? Math.Clamp(Math.Round((decimal)(Source.EndTime - Source.StartTime).TotalHours, 2), 0.25m, 12m)
                : OriginalDurationHours;
            _durationText = plannedHours.ToString("0.##", CultureInfo.InvariantCulture);
            _hourlyRateText = FormatMoney(Math.Max(0m, fallbackHourlyRate));
            _customAmountText = string.Empty;
            _countForPay = Source.IsCompleted;
            _note = string.Empty;
            _timeEdited = false;
            _isResetRequested = true;
            _isDirty = true;
        }
        finally
        {
            _suppressNotify = false;
        }
        NotifyCalculated();
        RowEdited?.Invoke();
    }

    public ApiClient.UpdateTeacherSessionSalaryPayload ToPayload()
    {
        if (_isDeleted)
        {
            return new ApiClient.UpdateTeacherSessionSalaryPayload(
                SnapshotId,
                SessionLmsId,
                Note: string.IsNullOrWhiteSpace(_note) ? "Đã xóa khỏi bảng lương" : _note.Trim(),
                Delete: true);
        }

        if (_isResetRequested)
        {
            return new ApiClient.UpdateTeacherSessionSalaryPayload(
                SnapshotId,
                SessionLmsId,
                Reset: true);
        }

        return new ApiClient.UpdateTeacherSessionSalaryPayload(
            SnapshotId,
            SessionLmsId,
            DurationHours: ParsedDurationHours,
            HourlyRateOverride: ParsedHourlyRate,
            CustomAmount: ParsedCustomAmount,
            IsPayable: _countForPay,
            IsCompletedOverride: _countForPay,
            Note: _note?.Trim() ?? string.Empty,
            Reset: false,
            StartTimeUtc: _timeEdited ? StartTime : null,
            EndTimeUtc: _timeEdited ? EndTime : null,
            Delete: false,
            ClassTitle: IsManualSession && _metaEdited ? _classTitle : null,
            SessionTitle: IsManualSession && _metaEdited ? _sessionTitle : null);
    }

    public static bool TryParseTimeRange(string input, out TimeSpan start, out TimeSpan end)
    {
        start = default;
        end = default;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var cleaned = input.Replace('–', '-').Replace('—', '-').Replace("đến", "-", StringComparison.OrdinalIgnoreCase);
        var parts = cleaned.Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2) return false;
        return TryParseTimeOfDay(parts[0], out start) && TryParseTimeOfDay(parts[1], out end);
    }

    private static bool TryParseTimeOfDay(string raw, out TimeSpan value)
    {
        value = default;
        var normalized = raw.Trim().Replace('h', ':').Replace('H', ':');
        if (normalized.EndsWith(':')) normalized += "00";
        if (!normalized.Contains(':')) normalized += ":00";
        var formats = new[] { @"h\:mm", @"hh\:mm", @"h\:m", @"hh\:m" };
        return TimeSpan.TryParseExact(normalized, formats, CultureInfo.InvariantCulture, out value)
            && value >= TimeSpan.Zero && value < TimeSpan.FromHours(24);
    }

    public static bool TryParseLocalDate(string raw, out DateTime date)
    {
        var formats = new[] { "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "yyyy-MM-dd" };
        return DateTime.TryParseExact(raw.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    private void MarkEdited()
    {
        _isDirty = true;
        if (_suppressNotify) return;
        NotifyCalculated();
        RowEdited?.Invoke();
    }

    private void NotifyCalculated()
    {
        OnPropertyChanged(nameof(ClassTitle));
        OnPropertyChanged(nameof(SessionTitle));
        OnPropertyChanged(nameof(ClassAndSessionDisplay));
        OnPropertyChanged(nameof(CountForPay));
        OnPropertyChanged(nameof(TeachingDateText));
        OnPropertyChanged(nameof(TeachingDateDisplay));
        OnPropertyChanged(nameof(TimeRangeText));
        OnPropertyChanged(nameof(ScheduleTimeDisplay));
        OnPropertyChanged(nameof(DurationText));
        OnPropertyChanged(nameof(HourlyRateText));
        OnPropertyChanged(nameof(CustomAmountText));
        OnPropertyChanged(nameof(CustomAmountPlaceholderVisibility));
        OnPropertyChanged(nameof(Note));
        OnPropertyChanged(nameof(NotePlaceholderVisibility));
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(DirtyVisibility));
        OnPropertyChanged(nameof(EffectiveEarnedAmount));
        OnPropertyChanged(nameof(ComputedAmountDisplay));
        OnPropertyChanged(nameof(HasPositiveEarned));
        OnPropertyChanged(nameof(RowStatusDisplay));
        OnPropertyChanged(nameof(RowStatusTone));
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private static string FormatMoney(decimal value) => string.Format(Vi, "{0:N0}", Math.Round(value, 0));
}

public sealed record EditableTeacherClassOption(
    long ClassLmsId,
    string ClassTitle,
    decimal CurrentRate,
    string? ScopeKeyOverride = null)
{
    public string ScopeKey => ScopeKeyOverride ?? EditableTeacherSessionRow.BuildClassScopeKey(ClassLmsId, ClassTitle);
    public bool IsManualClass => ClassLmsId <= 0;
    public string DisplayLabel => IsManualClass
        ? $"{ClassTitle} [Thủ công] ({string.Format(CultureInfo.GetCultureInfo("vi-VN"), "{0:N0}", CurrentRate)} đ/h)"
        : $"{ClassTitle} ({string.Format(CultureInfo.GetCultureInfo("vi-VN"), "{0:N0}", CurrentRate)} đ/h)";
}
