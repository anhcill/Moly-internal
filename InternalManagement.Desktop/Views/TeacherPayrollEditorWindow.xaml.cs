using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public partial class TeacherPayrollEditorWindow : Window
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    private readonly ApiClient _apiClient;
    private readonly Func<Task<ApiClient.FinanceWorkspaceReportItem?>> _reloadWorkspaceAsync;
    private readonly DateTime _selectedMonth;
    private readonly bool _canWrite;

    private ApiClient.FinanceWorkspaceReportItem _report;
    private ApiClient.FinanceTeacherCostItem? _currentTeacher;
    private List<EditableTeacherSessionRow> _allSessionRows = [];
    private readonly Dictionary<long, decimal?> _editedClassRates = new();
    private bool _loadingTeacher;
    private bool _hasHeaderEdits;
    private bool _saving;

    public bool DidMutateData { get; private set; }
    public bool CanWriteMode => _canWrite;
    public bool IsReadOnlyMode => !_canWrite;

    public TeacherPayrollEditorWindow(
        ApiClient apiClient,
        ApiClient.FinanceWorkspaceReportItem report,
        Guid initialEmployeeId,
        DateTime selectedMonth,
        bool canWrite,
        Func<Task<ApiClient.FinanceWorkspaceReportItem?>> reloadWorkspaceAsync)
    {
        InitializeComponent();
        _apiClient = apiClient;
        _report = report;
        _selectedMonth = new DateTime(selectedMonth.Year, selectedMonth.Month, 1);
        _canWrite = canWrite;
        _reloadWorkspaceAsync = reloadWorkspaceAsync;

        PromptDialog.AttachCurrencyFormatting(BaseHourlyRateBox);
        PromptDialog.AttachCurrencyFormatting(ClassRateOverrideBox);
        PromptDialog.AttachCurrencyFormatting(BonusBox);
        PromptDialog.AttachCurrencyFormatting(DeductionBox);
        PromptDialog.AttachCurrencyFormatting(AddSessionRateBox);

        if (!_canWrite)
        {
            SaveSyncButton.IsEnabled = false;
            PayTeacherButton.IsEnabled = false;
            SessionsEditorGrid.IsReadOnly = true;
            BaseHourlyRateBox.IsReadOnly = true;
            ClassRateOverrideBox.IsReadOnly = true;
            BonusBox.IsReadOnly = true;
            DeductionBox.IsReadOnly = true;
            SettlementNotesBox.IsReadOnly = true;
            SalaryVisibleCheck.IsEnabled = false;
            StatusCombo.IsEnabled = false;
            SelectedSessionQuickBar.IsEnabled = false;
            BatchGenerateSessionsButton.IsEnabled = false;
            AddSessionToggleButton.IsEnabled = false;
            DuplicateSessionButton.IsEnabled = false;
            BulkEnableButton.IsEnabled = false;
            BulkDisableFutureButton.IsEnabled = false;
            DeletePayrollButton.IsEnabled = false;
        }

        BindTeacherList(initialEmployeeId);
    }

    private bool HasUnsavedChanges =>
        _hasHeaderEdits || _editedClassRates.Count > 0 || _allSessionRows.Any(x => x.IsDirty);

    private void BindTeacherList(Guid? preferredEmployeeId)
    {
        _loadingTeacher = true;
        try
        {
            var ordered = _report.TeacherCosts
                .OrderByDescending(x => x.UnpaidEarned)
                .ThenBy(x => x.TeacherName)
                .ToList();
            TeacherSelectorCombo.ItemsSource = ordered;
            var target = preferredEmployeeId.HasValue
                ? ordered.FirstOrDefault(x => x.EmployeeId == preferredEmployeeId.Value)
                : null;
            target ??= ordered.FirstOrDefault();
            TeacherSelectorCombo.SelectedItem = target;
            LoadTeacherIntoEditor(target);
        }
        finally
        {
            _loadingTeacher = false;
        }
    }

    private void LoadTeacherIntoEditor(ApiClient.FinanceTeacherCostItem? teacher)
    {
        _loadingTeacher = true;
        try
        {
            _currentTeacher = teacher;
            _editedClassRates.Clear();
            _hasHeaderEdits = false;
            _allSessionRows = [];
            _activeClassScopeKey = null;
            _activePaidClassScopeKey = null;
            _checkedClassLmsIds.Clear();
            _classOptions = [];

            if (teacher is null)
            {
                SessionsEditorGrid.ItemsSource = null;
                ClassRateCombo.ItemsSource = null;
                ClassScopeCardsPanel?.Children.Clear();
                if (DeletePayrollButton is not null) DeletePayrollButton.Visibility = Visibility.Collapsed;
                if (ManualEmptySessionsOverlay is not null) ManualEmptySessionsOverlay.Visibility = Visibility.Collapsed;
                SubtitleText.Text = "Chưa có giáo viên nào trong báo cáo tài chính hiện tại.";
                return;
            }

            Title = $"Bảng Lương Chi Tiết · {teacher.TeacherName} — MOLY";
            var sourceSuffix = teacher.TeacherLmsId is > 0
                ? $" · LMS #{teacher.TeacherLmsId}" + (teacher.HasManualSessions ? " + Thủ công" : string.Empty)
                : " · Bảng lương thủ công";
            SubtitleText.Text = $"GV: {teacher.TeacherName}" +
                (!string.IsNullOrWhiteSpace(teacher.EmployeeCode) ? $" ({teacher.EmployeeCode})" : string.Empty) +
                sourceSuffix;

            if (SaveSyncButton is not null)
            {
                SaveSyncButton.Content = teacher.IsManualOnly ? "Lưu bảng lương" : "Lưu & Đồng bộ Course";
                SaveSyncButton.ToolTip = teacher.IsManualOnly
                    ? "Lưu mọi chỉnh sửa, thêm/xóa buổi, thời gian, đơn giá, thưởng/khấu trừ vào hệ thống"
                    : "Lưu mọi chỉnh sửa, thêm/xóa buổi, thời gian, đơn giá, thưởng/khấu trừ và đẩy sang CSCA Course";
            }

            if (DeletePayrollButton is not null)
            {
                var showDelete = _canWrite && (teacher.IsManualOnly || teacher.HasManualSessions);
                DeletePayrollButton.Visibility = showDelete ? Visibility.Visible : Visibility.Collapsed;
                DeletePayrollButton.Content = teacher.IsManualOnly ? "Xóa bảng lương" : "Xóa buổi thủ công";
                DeletePayrollButton.ToolTip = teacher.IsManualOnly
                    ? "Xóa bảng lương thủ công của giáo viên này (chỉ xóa được khi chưa có giao dịch chi/ứng)"
                    : "Xóa toàn bộ các buổi nhập thủ công chưa thanh toán của giáo viên này (giữ nguyên dữ liệu LMS)";
            }

            var bankParts = new[] { teacher.BankName, teacher.BankAccountNumber, teacher.BankAccountHolder }
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToArray();
            BankInfoHintText.Text = bankParts.Length > 0 ? $"TK: {string.Join(" · ", bankParts)}" : "Chưa khai báo STK";

            var teacherSessions = _report.TeacherSessionDetails
                .Where(x => x.EmployeeId == teacher.EmployeeId || (teacher.TeacherLmsId.HasValue && x.TeacherLmsId == teacher.TeacherLmsId.Value))
                .OrderByDescending(x => x.StartTime)
                .ToList();

            var defaultRate = teacher.HourlyRate is > 0m
                ? teacher.HourlyRate.Value
                : teacherSessions.Where(x => x.EffectiveHourlyRate > 0m).Select(x => x.EffectiveHourlyRate).FirstOrDefault();

            BaseHourlyRateBox.Text = FormatMoney(defaultRate);
            SalaryVisibleCheck.IsChecked = teacher.SalaryVisibleToTeacher ?? false;
            BonusBox.Text = FormatMoney(teacher.BonusAmount);
            DeductionBox.Text = FormatMoney(teacher.DeductionAmount);
            SettlementNotesBox.Text = teacher.SettlementNotes ?? string.Empty;

            var statusTag = (teacher.PaymentStatus ?? string.Empty).ToLowerInvariant() switch
            {
                "hold" => "hold",
                "processing" => "processing",
                _ => "auto"
            };
            foreach (ComboBoxItem item in StatusCombo.Items)
            {
                if (string.Equals(item.Tag?.ToString(), statusTag, StringComparison.Ordinal))
                {
                    StatusCombo.SelectedItem = item;
                    break;
                }
            }

            var classOptions = teacherSessions
                .GroupBy(x => EditableTeacherSessionRow.BuildClassScopeKey(x.ClassLmsId, x.ClassTitle))
                .Select(g =>
                {
                    var first = g.First();
                    return new EditableTeacherClassOption(
                        first.ClassLmsId,
                        string.IsNullOrWhiteSpace(first.ClassTitle) ? "Lớp dạy bổ sung" : first.ClassTitle,
                        g.Select(s => s.EffectiveHourlyRate).FirstOrDefault(r => r > 0m),
                        ScopeKeyOverride: g.Key);
                })
                .OrderBy(x => x.IsManualClass ? 1 : 0)
                .ThenBy(x => x.ClassTitle, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            _classOptions = classOptions;
            ClassRateCombo.ItemsSource = classOptions;
            ClassRateCombo.SelectedItem = classOptions.FirstOrDefault();
            ClassRateOverrideBox.Text = classOptions.FirstOrDefault() is { } firstClass
                ? FormatMoney(firstClass.CurrentRate)
                : FormatMoney(defaultRate);

            foreach (var session in teacherSessions)
            {
                var row = new EditableTeacherSessionRow(session);
                row.RowEdited += OnSessionRowEdited;
                _allSessionRows.Add(row);
            }

            UpdateActiveScopeBadge();
            ApplySessionFilter();
            RecalculateLiveKpis();
            RebuildClassScopeCards();
            RefreshPaidTab();
            UpdateDeletedUndoChip();
        }
        finally
        {
            _loadingTeacher = false;
        }
    }

    private void OnSessionRowEdited()
    {
        if (_loadingTeacher) return;
        SyncClassOptionsFromRows();
        RecalculateLiveKpis();
        RebuildClassScopeCards();
        RefreshPaidTab();
    }

    private void SyncClassOptionsFromRows()
    {
        var activeRows = _allSessionRows.Where(x => !x.IsDeleted).ToList();
        var byKey = _classOptions.ToDictionary(x => x.ScopeKey, StringComparer.Ordinal);
        var activeKeys = new HashSet<string>(StringComparer.Ordinal);
        var changed = false;

        foreach (var group in activeRows.GroupBy(x => x.ClassScopeKey))
        {
            activeKeys.Add(group.Key);
            var first = group.First();
            var rate = group.Select(r => r.ParsedHourlyRate).FirstOrDefault(r => r > 0m);
            if (!byKey.TryGetValue(group.Key, out var existing))
            {
                byKey[group.Key] = new EditableTeacherClassOption(first.ClassLmsId, first.ClassTitle, rate, ScopeKeyOverride: group.Key);
                changed = true;
            }
            else if (!string.Equals(existing.ClassTitle, first.ClassTitle, StringComparison.Ordinal))
            {
                byKey[group.Key] = existing with { ClassTitle = first.ClassTitle, CurrentRate = rate > 0m ? rate : existing.CurrentRate };
                changed = true;
            }
        }

        foreach (var key in byKey.Keys.Where(k => !activeKeys.Contains(k)).ToList())
        {
            byKey.Remove(key);
            changed = true;
        }

        if (!changed) return;

        var selectedKey = (ClassRateCombo.SelectedItem as EditableTeacherClassOption)?.ScopeKey;
        _classOptions = byKey.Values
            .OrderBy(x => x.IsManualClass ? 1 : 0)
            .ThenBy(x => x.ClassTitle, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var prevLoading = _loadingTeacher;
        _loadingTeacher = true;
        try
        {
            ClassRateCombo.ItemsSource = _classOptions;
            var restored = (!string.IsNullOrWhiteSpace(selectedKey)
                ? _classOptions.FirstOrDefault(x => string.Equals(x.ScopeKey, selectedKey, StringComparison.Ordinal))
                : null) ?? _classOptions.FirstOrDefault();
            ClassRateCombo.SelectedItem = restored;
        }
        finally
        {
            _loadingTeacher = prevLoading;
        }
        UpdateActiveScopeBadge();
    }

    private void TeacherSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingTeacher) return;
        _hasHeaderEdits = true;
        RecalculateLiveKpis();
    }

    private void SettlementInputChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingTeacher) return;
        _hasHeaderEdits = true;
        RecalculateLiveKpis();
    }

    private void StatusCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingTeacher) return;
        _hasHeaderEdits = true;
        RecalculateLiveKpis();
    }

    private void ClassRateCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingTeacher) return;
        if (ClassRateCombo.SelectedItem is EditableTeacherClassOption opt)
        {
            var rate = opt.ClassLmsId > 0 && _editedClassRates.TryGetValue(opt.ClassLmsId, out var edited) && edited.HasValue
                ? edited.Value
                : opt.CurrentRate;
            ClassRateOverrideBox.Text = FormatMoney(rate);
            SetActiveClassScope(opt.ScopeKey, syncRateCombo: false);
        }
    }

    private void ApplyBaseRateToAllSessions_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite || _currentTeacher is null) return;
        if (!PromptDialog.TryParseVnd(BaseHourlyRateBox.Text, 0m, 100_000_000m, out var rate))
        {
            MessageBox.Show(this, "Đơn giá chuẩn không hợp lệ.", "Kiểm tra số liệu", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        foreach (var row in _allSessionRows.Where(x => !x.IsPaidOut))
            row.ApplyRateWithoutCustomAmount(rate);
        _hasHeaderEdits = true;
        RecalculateLiveKpis();
        RebuildClassScopeCards();
    }

    private void ApplyClassRate_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite || _currentTeacher is null) return;
        if (ClassRateCombo.SelectedItem is not EditableTeacherClassOption opt)
        {
            MessageBox.Show(this, "Chưa có lớp học nào để áp đơn giá riêng.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!PromptDialog.TryParseVnd(ClassRateOverrideBox.Text, 0m, 100_000_000m, out var rate))
        {
            MessageBox.Show(this, "Đơn giá lớp không hợp lệ.", "Kiểm tra số liệu", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (opt.ClassLmsId > 0)
            _editedClassRates[opt.ClassLmsId] = rate;
        foreach (var row in _allSessionRows.Where(x => string.Equals(x.ClassScopeKey, opt.ScopeKey, StringComparison.Ordinal) && !x.IsPaidOut))
            row.ApplyRateWithoutCustomAmount(rate);
        _hasHeaderEdits = true;
        RecalculateLiveKpis();
        RebuildClassScopeCards();
    }

    private void QuickAddBonus_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite || sender is not Button { Tag: string raw } || !decimal.TryParse(raw, CultureInfo.InvariantCulture, out var delta))
            return;
        var current = PromptDialog.TryParseVnd(BonusBox.Text, 0m, 500_000_000m, out var parsed) ? parsed : 0m;
        BonusBox.Text = FormatMoney(current + delta);
    }

    private void QuickAddDeduction_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite || sender is not Button { Tag: string raw } || !decimal.TryParse(raw, CultureInfo.InvariantCulture, out var delta))
            return;
        var current = PromptDialog.TryParseVnd(DeductionBox.Text, 0m, 500_000_000m, out var parsed) ? parsed : 0m;
        DeductionBox.Text = FormatMoney(current + delta);
    }

    private void SessionsEditorGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => UpdateSelectedSessionQuickBar();

    private void UpdateSelectedSessionQuickBar()
    {
        if (SelectedSessionLabelText is null) return;
        if (SessionsEditorGrid?.SelectedItem is EditableTeacherSessionRow row)
        {
            SelectedSessionLabelText.Text = $"{row.TeachingDateDisplay} · {row.ScheduleTimeDisplay}";
        }
        else
        {
            SelectedSessionLabelText.Text = "Chọn 1 buổi để thao tác nhanh:";
        }
    }

    private void InlineCellInput_GotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox tb)
        {
            if (tb.DataContext is EditableTeacherSessionRow row)
                SessionsEditorGrid.SelectedItem = row;
            tb.Dispatcher.BeginInvoke(() => tb.SelectAll());
        }
    }

    private void InlineCellInput_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter || sender is not TextBox tb)
            return;
        tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        System.Windows.Input.Keyboard.ClearFocus();
        e.Handled = true;
    }

    private void InlinePayToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: EditableTeacherSessionRow row })
            SessionsEditorGrid.SelectedItem = row;
    }

    private void StepDurationDown_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite || sender is not FrameworkElement { DataContext: EditableTeacherSessionRow row }) return;
        SessionsEditorGrid.SelectedItem = row;
        row.StepDuration(-0.5m);
        UpdateSelectedSessionQuickBar();
    }

    private void StepDurationUp_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite || sender is not FrameworkElement { DataContext: EditableTeacherSessionRow row }) return;
        SessionsEditorGrid.SelectedItem = row;
        row.StepDuration(0.5m);
        UpdateSelectedSessionQuickBar();
    }

    private void InlineResetRow_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite || sender is not FrameworkElement { DataContext: EditableTeacherSessionRow row }) return;
        SessionsEditorGrid.SelectedItem = row;
        ResetSessionRow(row);
    }

    private EditableTeacherSessionRow? ResolveTargetSessionRow()
    {
        if (SessionsEditorGrid.SelectedItem is EditableTeacherSessionRow selected)
            return selected;
        if (SessionsEditorGrid.ItemsSource is IEnumerable<EditableTeacherSessionRow> visible)
        {
            var first = visible.FirstOrDefault();
            if (first is not null)
            {
                SessionsEditorGrid.SelectedItem = first;
                return first;
            }
        }
        return null;
    }

    private void QuickSetDuration_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite || sender is not Button { Tag: string raw } || !decimal.TryParse(raw, CultureInfo.InvariantCulture, out var hours))
            return;
        var row = ResolveTargetSessionRow();
        if (row is null) return;
        row.SetDuration(hours);
        UpdateSelectedSessionQuickBar();
    }

    private void QuickDeltaSession_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite || sender is not Button { Tag: string raw } || !decimal.TryParse(raw, CultureInfo.InvariantCulture, out var signed))
            return;
        var row = ResolveTargetSessionRow();
        if (row is null) return;
        var reason = signed > 0 ? $"Cộng +{FormatMoney(signed)}đ" : $"Trừ -{FormatMoney(Math.Abs(signed))}đ";
        row.ApplyDeltaAmount(signed, reason);
        UpdateSelectedSessionQuickBar();
    }

    private void InlineDeltaBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (InlineDeltaPlaceholder is not null)
            InlineDeltaPlaceholder.Visibility = string.IsNullOrWhiteSpace(InlineDeltaBox?.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
    }

    private void InlineDeltaBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter || !_canWrite) return;
        var raw = (InlineDeltaBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(raw)) return;

        var isNegative = raw.StartsWith('-') || raw.StartsWith('−');
        var cleaned = raw.TrimStart('+', '-', '−', ' ');
        var multiplier = 1m;
        if (cleaned.EndsWith("k", StringComparison.OrdinalIgnoreCase))
        {
            multiplier = 1000m;
            cleaned = cleaned[..^1].Trim();
        }
        if (!PromptDialog.TryParseVnd(cleaned, 1m, 500_000_000m, out var magnitude))
        {
            FooterStatusText.Text = "⚠ Nhập số tiền hợp lệ rồi Enter (VD: +150000, +150k, -50k).";
            return;
        }
        var row = ResolveTargetSessionRow();
        if (row is null) return;

        var signed = (isNegative ? -1m : 1m) * magnitude * multiplier;
        var reason = signed > 0 ? $"Cộng +{FormatMoney(signed)}đ" : $"Trừ -{FormatMoney(Math.Abs(signed))}đ";
        row.ApplyDeltaAmount(signed, reason);
        InlineDeltaBox.Text = string.Empty;
        UpdateSelectedSessionQuickBar();
        e.Handled = true;
    }

    private void ResetSelectedSession_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite) return;
        var row = ResolveTargetSessionRow();
        if (row is null) return;
        ResetSessionRow(row);
    }

    private void ResetSessionRow(EditableTeacherSessionRow row)
    {
        var fallbackRate = PromptDialog.TryParseVnd(BaseHourlyRateBox.Text, 0m, 100_000_000m, out var baseRate) && baseRate > 0m
            ? baseRate
            : row.OriginalHourlyRate;
        row.MarkReset(fallbackRate);
        ApplySessionFilter();
        RecalculateLiveKpis();
        RebuildClassScopeCards();
        UpdateSelectedSessionQuickBar();
    }

    private void SessionFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingTeacher) return;
        ApplySessionFilter();
    }

    private void ApplySessionFilter()
    {
        if (SessionsEditorGrid is null) return;
        var q = SessionSearchBox?.Text?.Trim() ?? string.Empty;
        if (SessionSearchPlaceholder is not null)
            SessionSearchPlaceholder.Visibility = string.IsNullOrEmpty(q) ? Visibility.Visible : Visibility.Collapsed;

        var mode = (SessionFilterCombo?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "All";
        // Paid-out sessions live exclusively in the dedicated "Đã thanh toán" tab.
        IEnumerable<EditableTeacherSessionRow> query = _allSessionRows.Where(x => !x.IsDeleted && !x.IsPaidOut);
        if (!string.IsNullOrWhiteSpace(_activeClassScopeKey))
        {
            query = query.Where(x => string.Equals(x.ClassScopeKey, _activeClassScopeKey, StringComparison.Ordinal));
        }
        if (FilterFromDateBox is not null && EditableTeacherSessionRow.TryParseLocalDate(FilterFromDateBox.Text, out var filterFrom))
        {
            query = query.Where(x => x.LocalStartTime.Date >= filterFrom.Date);
        }
        if (FilterToDateBox is not null && EditableTeacherSessionRow.TryParseLocalDate(FilterToDateBox.Text, out var filterTo))
        {
            query = query.Where(x => x.LocalStartTime.Date <= filterTo.Date);
        }
        if (mode == "SelectedMonth")
        {
            var startUtc = new DateTime(_selectedMonth.Year, _selectedMonth.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-7);
            var endUtc = startUtc.AddMonths(1);
            query = query.Where(x => x.StartTime >= startUtc && x.StartTime < endUtc);
        }
        else if (mode == "Payable")
        {
            query = query.Where(x => x.CountForPay);
        }
        else if (mode == "NotPayable")
        {
            query = query.Where(x => !x.CountForPay);
        }
        else if (mode == "Dirty")
        {
            query = query.Where(x => x.IsDirty);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            query = query.Where(x =>
                x.ClassAndSessionDisplay.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.TeachingDateDisplay.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Note.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        SessionsEditorGrid.ItemsSource = query.ToList();
        UpdateSelectedSessionQuickBar();
    }

    private void RecalculateLiveKpis()
    {
        if (_currentTeacher is null) return;
        var activeRows = _allSessionRows.Where(x => !x.IsDeleted).ToList();
        if (ManualEmptySessionsOverlay is not null)
            ManualEmptySessionsOverlay.Visibility = activeRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var isClassScoped = !string.IsNullOrWhiteSpace(_activeClassScopeKey);
        var scopedRows = isClassScoped
            ? activeRows.Where(x => string.Equals(x.ClassScopeKey, _activeClassScopeKey, StringComparison.Ordinal)).ToList()
            : activeRows;
        var payableRows = scopedRows.Where(x => x.CountForPay).ToList();
        var gross = payableRows.Sum(x => x.EffectiveEarnedAmount);
        var totalHours = payableRows.Sum(x => x.ParsedDurationHours);
        var bonus = PromptDialog.TryParseVnd(BonusBox.Text, 0m, 500_000_000m, out var parsedBonus) ? parsedBonus : 0m;
        var deduction = PromptDialog.TryParseVnd(DeductionBox.Text, 0m, 500_000_000m, out var parsedDed) ? parsedDed : 0m;

        decimal net;
        decimal settled;
        decimal remaining;
        if (isClassScoped)
        {
            net = gross;
            settled = payableRows.Sum(x => x.EffectiveSettledAmount);
            remaining = Math.Max(0m, gross - settled);
            KpiGrossLabelText.Text = "CÔNG ĐÃ DẠY (LỚP NÀY)";
            KpiNetLabelText.Text = "THÙ LAO LỚP NÀY";
            KpiNetHintText.Text = "Thưởng/trừ tính ở tổng kỳ";
            KpiSettledLabelText.Text = "ĐÃ TRẢ LỚP NÀY";
            KpiRemainingLabelText.Text = "CÒN CHUYỂN LỚP NÀY";
        }
        else
        {
            net = Math.Max(0m, gross + bonus - deduction);
            settled = Math.Min(net, _currentTeacher.SettledAmount);
            remaining = Math.Max(0m, net - settled);
            KpiGrossLabelText.Text = "CÔNG BUỔI ĐÃ DẠY";
            KpiNetLabelText.Text = "LƯƠNG THỰC NHẬN";
            KpiNetHintText.Text = "Công + Thưởng − Khấu trừ";
            KpiSettledLabelText.Text = "ĐÃ TRẢ & CẤN ỨNG";
            KpiRemainingLabelText.Text = "CÒN PHẢI CHUYỂN";
        }

        KpiGrossText.Text = $"{FormatMoney(gross)} đ";
        KpiSessionsHintText.Text = $"{payableRows.Count}/{scopedRows.Count} buổi · {totalHours:0.##} giờ";
        KpiBonusText.Text = $"{FormatMoney(bonus)} đ";
        KpiDeductionText.Text = $"{FormatMoney(deduction)} đ";
        KpiNetText.Text = $"{FormatMoney(net)} đ";
        KpiSettledText.Text = $"{FormatMoney(settled)} đ";
        KpiAdvanceHintText.Text = $"Ứng còn dư: {FormatMoney(_currentTeacher.RemainingAdvance)} đ";
        KpiRemainingText.Text = $"{FormatMoney(remaining)} đ";

        var statusTag = (StatusCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "auto";
        KpiStatusHintText.Text = statusTag == "hold"
            ? "Tạm giữ (Hold)"
            : remaining == 0m && settled > 0m
                ? "Đã thanh toán đủ"
                : settled > 0m && remaining > 0m
                    ? "Trả 1 phần (còn nợ)"
                    : "Chờ chuyển lương";

        var addedCount = _allSessionRows.Count(x => x.IsNewManual && !x.IsDeleted);
        var deletedCount = _allSessionRows.Count(x => !x.IsNewManual && x.IsDeleted);
        var editedCount = _allSessionRows.Count(x => !x.IsNewManual && !x.IsDeleted && x.IsDirty);
        var saveLabel = _currentTeacher.IsManualOnly ? "Lưu bảng lương" : "Lưu & Đồng bộ Course";
        if (HasUnsavedChanges)
        {
            var parts = new List<string>();
            if (addedCount > 0) parts.Add($"+{addedCount} thêm");
            if (editedCount > 0) parts.Add($"{editedCount} sửa");
            if (deletedCount > 0) parts.Add($"{deletedCount} xóa");
            var detail = parts.Count > 0 ? string.Join(" · ", parts) : "thông tin chung";
            FooterStatusText.Text = $"● Có thay đổi chưa lưu ({detail}) — bấm '{saveLabel}' để chốt.";
        }
        else
        {
            FooterStatusText.Text = _currentTeacher.IsManualOnly
                ? $"✓ Bảng lương thủ công đã lưu. Sửa trực tiếp từng ô, sinh nhanh nhiều buổi hoặc thêm/xóa buổi rồi bấm '{saveLabel}'."
                : $"✓ Đã đồng bộ mới nhất. Chỉnh trực tiếp ngày/giờ/tiền, thêm hoặc xóa buổi rồi bấm '{saveLabel}'.";
        }
    }

    private void TeacherSelectorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingTeacher) return;
        if (TeacherSelectorCombo.SelectedItem is not ApiClient.FinanceTeacherCostItem next) return;
        if (_currentTeacher is not null && next.EmployeeId == _currentTeacher.EmployeeId) return;

        if (HasUnsavedChanges)
        {
            var confirm = MessageBox.Show(
                this,
                $"Bạn đang có chỉnh sửa chưa lưu cho giáo viên {_currentTeacher?.TeacherName}. Chuyển sang {next.TeacherName} sẽ bỏ các thay đổi chưa lưu?",
                "Chưa lưu thay đổi",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes)
            {
                _loadingTeacher = true;
                TeacherSelectorCombo.SelectedItem = _currentTeacher;
                _loadingTeacher = false;
                return;
            }
        }

        LoadTeacherIntoEditor(next);
    }

    private async void SaveAndSync_Click(object sender, RoutedEventArgs e) => await SaveCurrentTeacherAsync(showSuccessMessage: true);

    private async Task<bool> SaveCurrentTeacherAsync(bool showSuccessMessage)
    {
        if (!_canWrite || _saving || _currentTeacher is null) return false;

        SessionsEditorGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        SessionsEditorGrid.CommitEdit(DataGridEditingUnit.Row, true);
        System.Windows.Input.Keyboard.ClearFocus();

        if (!PromptDialog.TryParseVnd(BaseHourlyRateBox.Text, 0m, 100_000_000m, out var baseRate))
        {
            MessageBox.Show(this, "Đơn giá chuẩn của giáo viên không hợp lệ.", "Kiểm tra số liệu", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        if (!PromptDialog.TryParseVnd(BonusBox.Text, 0m, 500_000_000m, out var bonus))
        {
            MessageBox.Show(this, "Tiền thưởng không hợp lệ.", "Kiểm tra số liệu", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        if (!PromptDialog.TryParseVnd(DeductionBox.Text, 0m, 500_000_000m, out var deduction))
        {
            MessageBox.Show(this, "Tiền khấu trừ không hợp lệ.", "Kiểm tra số liệu", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        var statusTag = (StatusCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "auto";
        var explicitStatus = statusTag == "auto" ? null : statusTag;
        var sessionPayloads = _allSessionRows
            .Where(x => !x.IsNewManual && x.IsDirty)
            .Select(x => x.ToPayload())
            .ToList();
        var addedPayloads = _allSessionRows
            .Where(x => x.IsNewManual && !x.IsDeleted)
            .Select(x => x.ToAddedPayload())
            .ToList();
        var classPayloads = _editedClassRates
            .Select(kv => new ApiClient.UpdateTeacherClassRatePayload(kv.Key, kv.Value))
            .ToList();

        var payload = new ApiClient.UpdateTeacherPayrollFullPayload(
            TeacherHourlyRate: baseRate,
            SalaryVisibleToTeacher: SalaryVisibleCheck.IsChecked == true,
            BonusAmount: bonus,
            DeductionAmount: deduction,
            PaymentStatus: explicitStatus,
            SettlementNotes: SettlementNotesBox.Text?.Trim() ?? string.Empty,
            ClassOverrides: classPayloads,
            SessionOverrides: sessionPayloads,
            AddedSessions: addedPayloads);

        try
        {
            _saving = true;
            SaveSyncButton.IsEnabled = false;
            FooterStatusText.Text = _currentTeacher.IsManualOnly
                ? "Đang lưu bảng lương giáo viên..."
                : "Đang lưu bảng lương và đồng bộ sang CSCA Course...";

            var result = await _apiClient.UpdateTeacherPayrollFullAsync(_currentTeacher.EmployeeId, payload);
            DidMutateData = true;

            var reloaded = await _reloadWorkspaceAsync();
            if (reloaded is not null)
                _report = reloaded;

            var employeeId = _currentTeacher.EmployeeId;
            var previousClassKey = _activeClassScopeKey;
            BindTeacherList(employeeId);
            if (!string.IsNullOrWhiteSpace(previousClassKey) && _classOptions.Any(x => string.Equals(x.ScopeKey, previousClassKey, StringComparison.Ordinal)))
                SetActiveClassScope(previousClassKey, syncRateCombo: true);

            if (showSuccessMessage)
            {
                if (result?.SyncedToLms == true)
                {
                    MessageBox.Show(
                        this,
                        $"Đã lưu toàn bộ bảng lương của {_currentTeacher?.TeacherName} và đồng bộ 100% sang CSCA Course!\nGiáo viên có thể thấy ngay số liệu mới nhất trên Course.",
                        "Lưu & Đồng bộ thành công",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                else if (string.IsNullOrWhiteSpace(result?.LmsSyncWarning))
                {
                    MessageBox.Show(
                        this,
                        $"Đã lưu toàn bộ bảng lương thủ công của {_currentTeacher?.TeacherName} thành công!",
                        "Lưu bảng lương thành công",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show(
                        this,
                        result.LmsSyncWarning,
                        "Đã lưu nội bộ · Cảnh báo đồng bộ Course",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Không thể lưu bảng lương", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        finally
        {
            _saving = false;
            SaveSyncButton.IsEnabled = _canWrite;
            RecalculateLiveKpis();
        }
    }

    private async void PayTeacher_Click(object sender, RoutedEventArgs e)
    {
        IReadOnlyCollection<long>? preselected = _checkedClassLmsIds.Count > 0
            ? _checkedClassLmsIds.ToList()
            : ActiveClassOption is { IsManualClass: false } activeOpt
                ? new[] { activeOpt.ClassLmsId }
                : null;
        await OpenPayTeacherFlowAsync(preselected);
    }

    private async Task OpenPayTeacherFlowAsync(IReadOnlyCollection<long>? preselectedClassLmsIds)
    {
        if (!_canWrite || _currentTeacher is null) return;
        if (HasUnsavedChanges)
        {
            var saveActionText = _currentTeacher.IsManualOnly ? "lưu bảng lương" : "lưu & đồng bộ sang Course";
            var saveFirst = MessageBox.Show(
                this,
                $"Bảng lương đang có chỉnh sửa chưa lưu. Bạn có muốn {saveActionText} trước khi chuyển lương không?",
                "Lưu trước khi chuyển lương",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);
            if (saveFirst == MessageBoxResult.Cancel) return;
            if (saveFirst == MessageBoxResult.Yes && !await SaveCurrentTeacherAsync(showSuccessMessage: false))
                return;
        }

        var teacher = _currentTeacher;
        if (teacher is null) return;
        var teacherSessions = _report.TeacherSessionDetails
            .Where(x => x.EmployeeId == teacher.EmployeeId || (teacher.TeacherLmsId.HasValue && x.TeacherLmsId == teacher.TeacherLmsId.Value))
            .ToList();
        if (!TeacherPayoutDialog.TryShow(this, teacher, _selectedMonth, out var submission, teacherSessions, preselectedClassLmsIds, _apiClient) || submission is null)
            return;

        try
        {
            _saving = true;
            PayTeacherButton.IsEnabled = false;
            var paidAtUtc = new DateTimeOffset(DateTime.SpecifyKind(submission.PaidDate, DateTimeKind.Unspecified), TimeSpan.FromHours(7)).UtcDateTime;
            var paidTeacher = await _apiClient.PayTeacherAsync(
                teacher.EmployeeId,
                submission.CashAmount,
                paidAtUtc,
                submission.Notes,
                Guid.NewGuid().ToString("N"),
                submission.ApplyAdvanceAmount,
                submission.PaymentMethod,
                submission.TransferReference,
                submission.PeriodLabel,
                submission.BonusAmount,
                submission.DeductionAmount,
                submission.TargetClassLmsIds);

            string? proofWarning = null;
            var paymentId = paidTeacher?.LatestPaymentId ?? paidTeacher?.Payments?.FirstOrDefault()?.Id;
            if (!string.IsNullOrWhiteSpace(submission.ProofFilePath) && paymentId.HasValue)
            {
                try
                {
                    await _apiClient.UploadTeacherPaymentProofAsync(paymentId.Value, submission.ProofFilePath);
                }
                catch (Exception ex)
                {
                    proofWarning = $"Chuyển lương đã ghi nhận nhưng chưa upload được ảnh bill lên Cloudinary: {ex.Message}";
                }
            }

            DidMutateData = true;
            var reloaded = await _reloadWorkspaceAsync();
            if (reloaded is not null)
                _report = reloaded;

            var previousClassKey = _activeClassScopeKey;
            BindTeacherList(teacher.EmployeeId);
            if (!string.IsNullOrWhiteSpace(previousClassKey) && _classOptions.Any(x => string.Equals(x.ScopeKey, previousClassKey, StringComparison.Ordinal)))
                SetActiveClassScope(previousClassKey, syncRateCombo: true);

            if (!string.IsNullOrWhiteSpace(proofWarning))
                MessageBox.Show(this, proofWarning, "Cảnh báo chứng từ", MessageBoxButton.OK, MessageBoxImage.Warning);

            if (submission.OpenPayslipAfterSave && paymentId.HasValue)
            {
                var historyItem = _report.TeacherPaymentHistories.FirstOrDefault(x => x.Id == paymentId.Value);
                if (historyItem is not null)
                {
                    var sessions = _report.TeacherSessionDetails
                        .Where(x => x.EmployeeId == teacher.EmployeeId || (teacher.TeacherLmsId.HasValue && x.TeacherLmsId == teacher.TeacherLmsId.Value))
                        .ToList();
                    var html = FinanceReportExporter.BuildTeacherPayoutVoucherHtml(historyItem, sessions);
                    await FinanceReportExporter.SaveAndOpenHtmlReportAsync($"phieu-chi-luong-{historyItem.ReceiptCode}", html);
                }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Không thể chuyển lương", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _saving = false;
            PayTeacherButton.IsEnabled = _canWrite;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (HasUnsavedChanges)
        {
            var confirm = MessageBox.Show(
                this,
                "Bạn đang có chỉnh sửa bảng lương chưa lưu. Bạn có chắc chắn muốn đóng mà không lưu?",
                "Chưa lưu thay đổi",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;
        }
        Close();
    }

    private static string FormatMoney(decimal value) => string.Format(Vi, "{0:N0}", Math.Round(value, 0));

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(name.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim();
    }
}
