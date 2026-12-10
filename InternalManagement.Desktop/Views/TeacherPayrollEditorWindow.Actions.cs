using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public partial class TeacherPayrollEditorWindow
{
    private void ToggleAddSessionStrip_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite || _currentTeacher is null) return;
        var opening = AddSessionInlineStrip.Visibility != Visibility.Visible;
        AddSessionInlineStrip.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
        if (!opening) return;

        PopulateAddSessionClassCombo();
        AddSessionDateBox.Text = DateTime.Today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        AddSessionTimeBox.Text = "20:00–22:00";
        AddSessionHoursBox.Text = "2";
        var defaultRate = _activeClassLmsId.HasValue
            ? (_editedClassRates.TryGetValue(_activeClassLmsId.Value, out var ed) && ed.HasValue
                ? ed.Value
                : _classOptions.FirstOrDefault(x => x.ClassLmsId == _activeClassLmsId.Value)?.CurrentRate ?? ReadNonNegativeMoney(BaseHourlyRateBox))
            : ReadNonNegativeMoney(BaseHourlyRateBox);
        AddSessionRateBox.Text = FormatMoney(defaultRate);
        AddSessionTitleBox.Text = "Buổi dạy bổ sung / Dạy bù";
        AddSessionTitleBox.Focus();
        AddSessionTitleBox.SelectAll();
    }

    private void PopulateAddSessionClassCombo()
    {
        var items = new List<EditableTeacherClassOption>();
        items.AddRange(_classOptions);
        items.Add(new EditableTeacherClassOption(0, "Buổi bổ sung / Ngoài lịch", ReadNonNegativeMoney(BaseHourlyRateBox)));
        AddSessionClassCombo.ItemsSource = items;
        var selected = _activeClassLmsId.HasValue
            ? items.FirstOrDefault(x => x.ClassLmsId == _activeClassLmsId.Value)
            : items.FirstOrDefault();
        AddSessionClassCombo.SelectedItem = selected ?? items.Last();
    }

    private void ConfirmAddSessionInline_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite || _currentTeacher is null) return;
        if (!EditableTeacherSessionRow.TryParseLocalDate(AddSessionDateBox.Text, out var parsedDate))
        {
            FooterStatusText.Text = "⚠ Ngày dạy không hợp lệ (dùng định dạng dd/MM/yyyy, VD: 10/12/2026).";
            return;
        }
        if (!EditableTeacherSessionRow.TryParseTimeRange(AddSessionTimeBox.Text, out var startTod, out var endTod))
        {
            FooterStatusText.Text = "⚠ Khung giờ không hợp lệ (VD: 20:00-22:00 hoặc 19h30-21h).";
            return;
        }

        var localStart = parsedDate.Date.Add(startTod);
        var localEnd = parsedDate.Date.Add(endTod);
        if (localEnd <= localStart) localEnd = localEnd.AddDays(1);
        var computedHours = Math.Clamp(Math.Round((decimal)(localEnd - localStart).TotalHours, 2), 0.25m, 16m);
        var rawHours = (AddSessionHoursBox.Text ?? string.Empty).Trim().Replace(',', '.');
        var hours = decimal.TryParse(rawHours, NumberStyles.Number, CultureInfo.InvariantCulture, out var manualH) && manualH > 0m
            ? Math.Clamp(Math.Round(manualH, 2), 0.25m, 16m)
            : computedHours;
        if (!PromptDialog.TryParseVnd(AddSessionRateBox.Text, 0m, 100_000_000m, out var rate))
        {
            FooterStatusText.Text = "⚠ Đơn giá giờ buổi thêm mới không hợp lệ.";
            return;
        }

        var chosenClass = AddSessionClassCombo.SelectedItem as EditableTeacherClassOption;
        var classLmsId = chosenClass?.ClassLmsId ?? 0;
        var classTitle = chosenClass?.ClassTitle ?? "Buổi bổ sung / Ngoài lịch";
        var courseTitle = _allSessionRows.FirstOrDefault(x => x.ClassLmsId == classLmsId && classLmsId > 0)?.Source.CourseTitle;
        var roleTag = (AddSessionRoleCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "lead";
        var title = string.IsNullOrWhiteSpace(AddSessionTitleBox.Text) ? "Buổi dạy bổ sung" : AddSessionTitleBox.Text.Trim();

        var newRow = EditableTeacherSessionRow.CreateManual(
            _currentTeacher,
            classLmsId,
            classTitle,
            courseTitle,
            title,
            roleTag,
            localStart,
            hours,
            rate,
            customAmount: null,
            note: "Thêm buổi thủ công");
        newRow.RowEdited += OnSessionRowEdited;
        _allSessionRows.Insert(0, newRow);

        if (classLmsId > 0 && !_classOptions.Any(x => x.ClassLmsId == classLmsId))
        {
            _classOptions.Add(new EditableTeacherClassOption(classLmsId, classTitle, rate));
            ClassRateCombo.ItemsSource = _classOptions.ToList();
        }

        AddSessionInlineStrip.Visibility = Visibility.Collapsed;
        ApplySessionFilter();
        SessionsEditorGrid.SelectedItem = newRow;
        RecalculateLiveKpis();
        RebuildClassScopeCards();
        UpdateSelectedSessionQuickBar();
        FooterStatusText.Text = $"● Đã thêm 1 buổi mới ({newRow.TeachingDateDisplay} · {newRow.ScheduleTimeDisplay}) — bấm 'Lưu & Đồng bộ Course' để chốt.";
    }

    private void CancelAddSessionInline_Click(object sender, RoutedEventArgs e)
        => AddSessionInlineStrip.Visibility = Visibility.Collapsed;

    private void DuplicateSelectedSession_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite || _currentTeacher is null) return;
        var sourceRow = ResolveTargetSessionRow();
        if (sourceRow is null)
        {
            ToggleAddSessionStrip_Click(sender, e);
            return;
        }

        var cloned = EditableTeacherSessionRow.CreateManual(
            _currentTeacher,
            sourceRow.ClassLmsId,
            sourceRow.ClassTitle,
            sourceRow.Source.CourseTitle,
            string.IsNullOrWhiteSpace(sourceRow.Source.SessionTitle)
                ? "Buổi dạy bổ sung"
                : $"{sourceRow.Source.SessionTitle} (Bổ sung)",
            sourceRow.Source.TeachingRole,
            sourceRow.LocalStartTime.AddDays(1),
            sourceRow.ParsedDurationHours,
            sourceRow.ParsedHourlyRate,
            sourceRow.ParsedCustomAmount,
            "Nhân bản thêm buổi");
        cloned.RowEdited += OnSessionRowEdited;
        _allSessionRows.Insert(0, cloned);

        ApplySessionFilter();
        SessionsEditorGrid.SelectedItem = cloned;
        RecalculateLiveKpis();
        RebuildClassScopeCards();
        UpdateSelectedSessionQuickBar();
        FooterStatusText.Text = $"● Đã nhân bản +1 buổi ({cloned.TeachingDateDisplay} · {cloned.ClassTitle}) — sửa trực tiếp ngày/giờ rồi bấm 'Lưu & Đồng bộ Course'.";
    }

    private void InlineDeleteRow_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite || sender is not FrameworkElement { DataContext: EditableTeacherSessionRow row }) return;
        if (row.IsNewManual)
        {
            _allSessionRows.Remove(row);
        }
        else
        {
            row.MarkDeleted(true);
        }
        ApplySessionFilter();
        RecalculateLiveKpis();
        RebuildClassScopeCards();
        UpdateDeletedUndoChip();
    }

    private void UndoDeletedSessions_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _allSessionRows.Where(x => x.IsDeleted).ToList())
            row.MarkDeleted(false);
        ApplySessionFilter();
        RecalculateLiveKpis();
        RebuildClassScopeCards();
        UpdateDeletedUndoChip();
    }

    private void UpdateDeletedUndoChip()
    {
        if (UndoDeleteSessionsButton is null) return;
        var deletedCount = _allSessionRows.Count(x => x.IsDeleted);
        UndoDeleteSessionsButton.Visibility = deletedCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        UndoDeleteSessionsButton.Content = $"↺ Hoàn tác xóa ({deletedCount})";
    }

    private void BulkEnableVisibleSessions_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite || SessionsEditorGrid.ItemsSource is not IEnumerable<EditableTeacherSessionRow> visible) return;
        foreach (var row in visible.ToList())
            row.CountForPay = true;
        RecalculateLiveKpis();
        RebuildClassScopeCards();
    }

    private void BulkDisableFutureSessions_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite || SessionsEditorGrid.ItemsSource is not IEnumerable<EditableTeacherSessionRow> visible) return;
        var nowUtc = DateTime.UtcNow;
        foreach (var row in visible.ToList())
        {
            if (!row.Source.IsCompleted && row.StartTime > nowUtc && !row.IsNewManual)
                row.CountForPay = false;
        }
        RecalculateLiveKpis();
        RebuildClassScopeCards();
    }

    private void ClearDateRangeFilter_Click(object sender, RoutedEventArgs e)
    {
        if (FilterFromDateBox is not null) FilterFromDateBox.Text = string.Empty;
        if (FilterToDateBox is not null) FilterToDateBox.Text = string.Empty;
        ApplySessionFilter();
    }

    private (ApiClient.FinanceTeacherCostItem Teacher, List<ApiClient.FinanceMolyTeacherSessionItem> Sessions, string ScopeSuffix) BuildLiveExportSnapshot()
    {
        System.Windows.Input.Keyboard.ClearFocus();
        var teacher = _currentTeacher!;
        IEnumerable<EditableTeacherSessionRow> query = _allSessionRows.Where(x => !x.IsDeleted);
        if (_activeClassLmsId.HasValue)
            query = query.Where(x => x.ClassLmsId == _activeClassLmsId.Value);

        DateTime filterFrom = default;
        DateTime filterTo = default;
        var hasFrom = FilterFromDateBox is not null && EditableTeacherSessionRow.TryParseLocalDate(FilterFromDateBox.Text, out filterFrom);
        var hasTo = FilterToDateBox is not null && EditableTeacherSessionRow.TryParseLocalDate(FilterToDateBox.Text, out filterTo);
        if (hasFrom)
            query = query.Where(x => x.LocalStartTime.Date >= filterFrom.Date);
        if (hasTo)
            query = query.Where(x => x.LocalStartTime.Date <= filterTo.Date);

        var scopedRows = query.OrderBy(x => x.StartTime).ToList();
        var isSubScoped = _activeClassLmsId.HasValue || hasFrom || hasTo;

        var liveSessions = scopedRows.Select(row => row.Source with
        {
            StartTime = row.StartTime,
            EndTime = row.EndTime,
            DurationHours = row.ParsedDurationHours,
            EffectiveHourlyRate = row.ParsedHourlyRate,
            IsCompleted = row.CountForPay,
            IsPayable = row.CountForPay,
            CustomAmount = row.ParsedCustomAmount,
            AccruedAmount = row.EffectiveEarnedAmount,
            ProjectedAmount = row.CountForPay ? row.ComputedBaseAmount : 0m,
            SessionOverrideNote = string.IsNullOrWhiteSpace(row.Note) ? null : row.Note.Trim()
        }).ToList();

        var payableRows = scopedRows.Where(x => x.CountForPay).ToList();
        var gross = payableRows.Sum(x => x.EffectiveEarnedAmount);
        var completedHours = payableRows.Sum(x => x.ParsedDurationHours);
        var bonus = isSubScoped
            ? 0m
            : (PromptDialog.TryParseVnd(BonusBox.Text, 0m, 500_000_000m, out var parsedBonus) ? parsedBonus : 0m);
        var deduction = isSubScoped
            ? 0m
            : (PromptDialog.TryParseVnd(DeductionBox.Text, 0m, 500_000_000m, out var parsedDed) ? parsedDed : 0m);
        var net = Math.Max(0m, gross + bonus - deduction);
        var settled = isSubScoped
            ? payableRows.Sum(x => x.EffectiveSettledAmount)
            : Math.Min(net, teacher.SettledAmount);
        var unpaid = Math.Max(0m, net - settled);

        var scopeParts = new List<string>();
        var scopeClassTitle = _activeClassLmsId.HasValue
            ? _classOptions.FirstOrDefault(x => x.ClassLmsId == _activeClassLmsId.Value)?.ClassTitle
            : null;
        if (!string.IsNullOrWhiteSpace(scopeClassTitle))
            scopeParts.Add(scopeClassTitle);
        if (hasFrom || hasTo)
        {
            var fromStr = hasFrom ? filterFrom.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : "...";
            var toStr = hasTo ? filterTo.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : "...";
            scopeParts.Add($"{fromStr}–{toStr}");
        }

        var scopeLabel = string.Join(" · ", scopeParts);
        var displayName = !string.IsNullOrWhiteSpace(scopeLabel)
            ? $"{teacher.TeacherName} · {scopeLabel}"
            : teacher.TeacherName;

        var liveTeacher = teacher with
        {
            TeacherName = displayName,
            EarnedAmount = net,
            GrossEarnedAmount = gross,
            BonusAmount = bonus,
            DeductionAmount = deduction,
            SettledAmount = settled,
            UnpaidEarned = unpaid,
            PeriodEarnedAmount = gross,
            CompletedSessionCount = payableRows.Count,
            TotalSessionCount = scopedRows.Count,
            CompletedHours = completedHours,
            SettlementNotes = SettlementNotesBox.Text?.Trim() ?? string.Empty
        };

        return (liveTeacher, liveSessions, scopeLabel);
    }

    private void SendPayrollGmail_Click(object sender, RoutedEventArgs e)
    {
        if (_currentTeacher is null) return;
        var (liveTeacher, liveSessions, scopeSuffix) = BuildLiveExportSnapshot();
        TeacherPayrollEmailDialog.Show(this, liveTeacher, liveSessions, _selectedMonth, scopeSuffix);
    }
}
