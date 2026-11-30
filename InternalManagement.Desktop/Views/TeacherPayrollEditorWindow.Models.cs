using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public sealed class EditableTeacherSessionRow : INotifyPropertyChanged
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    private bool _countForPay;
    private string _durationText;
    private string _hourlyRateText;
    private string _customAmountText;
    private string _note;
    private bool _isResetRequested;
    private bool _isDirty;
    private bool _suppressNotify;

    public EditableTeacherSessionRow(ApiClient.FinanceMolyTeacherSessionItem source)
    {
        Source = source;
        OriginalCountForPay = source.IsCompleted && source.IsPayable;
        OriginalDurationHours = source.DurationHours;
        OriginalHourlyRate = source.EffectiveHourlyRate;
        OriginalCustomAmount = source.CustomAmount;
        OriginalNote = source.SessionOverrideNote ?? string.Empty;

        _countForPay = OriginalCountForPay;
        _durationText = source.DurationHours.ToString("0.##", CultureInfo.InvariantCulture);
        _hourlyRateText = FormatMoney(source.EffectiveHourlyRate);
        _customAmountText = source.CustomAmount.HasValue
            ? FormatMoney(source.CustomAmount.Value)
            : string.Empty;
        _note = OriginalNote;
    }

    public ApiClient.FinanceMolyTeacherSessionItem Source { get; }
    public Guid SnapshotId => Source.SnapshotId;
    public long SessionLmsId => Source.SessionLmsId;
    public long ClassLmsId => Source.ClassLmsId;
    public string ClassTitle => Source.ClassTitle;
    public DateTime StartTime => Source.StartTime;
    public DateTime LocalStartTime => Source.LocalStartTime;
    public string TeachingDateDisplay => Source.TeachingDateDisplay;
    public string ScheduleTimeDisplay => Source.ScheduleTimeDisplay;
    public string AttendanceSummaryDisplay => $"{Source.AttendanceTimeDisplay} · {Source.AttendanceStatusDisplay}";
    public string ClassAndSessionDisplay => Source.ClassAndSessionDisplay;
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

    public string DurationText
    {
        get => _durationText;
        set
        {
            var next = value ?? string.Empty;
            if (_durationText == next) return;
            _durationText = next;
            _isResetRequested = false;
            MarkEdited();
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

    public string ComputedAmountDisplay => $"{FormatMoney(EffectiveEarnedAmount)} đ";

    public string RowStatusDisplay
    {
        get
        {
            if (_isResetRequested) return "Đặt lại mặc định";
            if (_isDirty) return _countForPay ? "Đã chỉnh · Tính công" : "Đã chỉnh · Không tính";
            if (!_countForPay) return Source.IsCompleted ? "Không tính công" : "Chưa dạy / Dự kiến";
            return ParsedCustomAmount.HasValue ? "Giá cố định" : "Tính công";
        }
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
            var plannedHours = Source.EndTime > Source.StartTime
                ? Math.Clamp(Math.Round((decimal)(Source.EndTime - Source.StartTime).TotalHours, 2), 0.25m, 12m)
                : OriginalDurationHours;
            _durationText = plannedHours.ToString("0.##", CultureInfo.InvariantCulture);
            _hourlyRateText = FormatMoney(Math.Max(0m, fallbackHourlyRate));
            _customAmountText = string.Empty;
            _countForPay = Source.IsCompleted;
            _note = string.Empty;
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
            Reset: false);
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
        OnPropertyChanged(nameof(CountForPay));
        OnPropertyChanged(nameof(DurationText));
        OnPropertyChanged(nameof(HourlyRateText));
        OnPropertyChanged(nameof(CustomAmountText));
        OnPropertyChanged(nameof(Note));
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(EffectiveEarnedAmount));
        OnPropertyChanged(nameof(ComputedAmountDisplay));
        OnPropertyChanged(nameof(RowStatusDisplay));
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private static string FormatMoney(decimal value) => string.Format(Vi, "{0:N0}", Math.Round(value, 0));
}

public sealed record EditableTeacherClassOption(long ClassLmsId, string ClassTitle, decimal CurrentRate)
{
    public string DisplayLabel => $"{ClassTitle} ({string.Format(CultureInfo.GetCultureInfo("vi-VN"), "{0:N0}", CurrentRate)} đ/h)";
}
