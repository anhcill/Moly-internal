using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public partial class TeacherPayrollEditorWindow
{
    private List<ClassSuggestionOption>? _cachedSystemClasses;
    private bool _syncingInlineHours;

    private async Task<List<ClassSuggestionOption>> BuildClassSuggestionsAsync()
    {
        var results = new List<ClassSuggestionOption>();
        var seenTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (ActiveClassOption is { } activeOpt && seenTitles.Add(activeOpt.ClassTitle))
        {
            var course = _allSessionRows.FirstOrDefault(x => string.Equals(x.ClassScopeKey, activeOpt.ScopeKey, StringComparison.Ordinal))?.Source.CourseTitle;
            results.Add(new ClassSuggestionOption(activeOpt.ClassLmsId, activeOpt.ClassTitle, course));
        }

        foreach (var opt in _classOptions)
        {
            if (seenTitles.Add(opt.ClassTitle))
            {
                var course = _allSessionRows.FirstOrDefault(x => string.Equals(x.ClassScopeKey, opt.ScopeKey, StringComparison.Ordinal))?.Source.CourseTitle;
                results.Add(new ClassSuggestionOption(opt.ClassLmsId, opt.ClassTitle, course));
            }
        }

        if (_cachedSystemClasses is null)
        {
            var loaded = new List<ClassSuggestionOption>();
            try
            {
                var classes = await _apiClient.GetAllCscaClassesAsync();
                if (classes is { Count: > 0 })
                {
                    foreach (var cls in classes.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
                    {
                        var label = string.IsNullOrWhiteSpace(cls.Name) ? cls.Code : cls.Name.Trim();
                        if (!string.IsNullOrWhiteSpace(label))
                            loaded.Add(new ClassSuggestionOption(0, label, cls.CourseTitle));
                    }
                }
            }
            catch
            {
                // System class catalog is optional; keep working with existing/custom classes.
            }
            _cachedSystemClasses = loaded;
        }

        foreach (var cls in _cachedSystemClasses)
        {
            if (seenTitles.Add(cls.Title))
                results.Add(cls);
        }

        if (seenTitles.Add("Lớp dạy bổ sung"))
            results.Add(new ClassSuggestionOption(0, "Lớp dạy bổ sung"));

        return results;
    }

    private decimal ResolveSuggestedHourlyRateForActiveScope()
    {
        if (ActiveClassOption is { } active)
        {
            if (active.ClassLmsId > 0 && _editedClassRates.TryGetValue(active.ClassLmsId, out var edited) && edited.HasValue && edited.Value > 0m)
                return edited.Value;
            if (active.CurrentRate > 0m)
                return active.CurrentRate;
        }
        var baseRate = ReadNonNegativeMoney(BaseHourlyRateBox);
        return baseRate > 0m ? baseRate : (_currentTeacher?.HourlyRate ?? 200_000m);
    }

    private int ResolveSuggestedNextSessionIndex(string? classScopeKey = null)
    {
        var activeRows = _allSessionRows.Where(x => !x.IsDeleted);
        if (!string.IsNullOrWhiteSpace(classScopeKey))
        {
            var scopedCount = activeRows.Count(x => string.Equals(x.ClassScopeKey, classScopeKey, StringComparison.Ordinal));
            if (scopedCount > 0) return scopedCount + 1;
        }
        return activeRows.Count() + 1;
    }

    private async void ToggleAddSessionStrip_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite || _currentTeacher is null) return;
        var opening = AddSessionInlineStrip.Visibility != Visibility.Visible;
        AddSessionInlineStrip.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
        if (!opening) return;

        var suggestions = await BuildClassSuggestionsAsync();
        AddSessionClassCombo.ItemsSource = suggestions;
        var selectedOpt = ActiveClassOption is { } active
            ? suggestions.FirstOrDefault(x => string.Equals(x.Title, active.ClassTitle, StringComparison.OrdinalIgnoreCase)) ?? suggestions.FirstOrDefault()
            : suggestions.FirstOrDefault();
        AddSessionClassCombo.SelectedItem = selectedOpt;
        AddSessionClassCombo.Text = selectedOpt?.Title ?? "Lớp dạy bổ sung";

        var defaultDate = DateTime.Today.Year == _selectedMonth.Year && DateTime.Today.Month == _selectedMonth.Month
            ? DateTime.Today
            : _selectedMonth;
        AddSessionDateBox.Text = defaultDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        AddSessionTimeBox.Text = "20:00–22:00";
        AddSessionHoursBox.Text = "2";
        AddSessionRateBox.Text = FormatMoney(ResolveSuggestedHourlyRateForActiveScope());
        AddSessionTitleBox.Text = $"Buổi {ResolveSuggestedNextSessionIndex(_activeClassScopeKey)}";
        AddSessionTitleBox.Focus();
        AddSessionTitleBox.SelectAll();
    }

    private void AddSessionTimeBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingInlineHours || AddSessionHoursBox is null) return;
        if (!EditableTeacherSessionRow.TryParseTimeRange(AddSessionTimeBox.Text, out var startTod, out var endTod))
            return;

        var span = endTod > startTod ? endTod - startTod : endTod.Add(TimeSpan.FromDays(1)) - startTod;
        var computed = Math.Clamp(Math.Round((decimal)span.TotalHours, 2), 0.25m, 16m);
        _syncingInlineHours = true;
        try
        {
            AddSessionHoursBox.Text = computed.ToString("0.##", CultureInfo.InvariantCulture);
        }
        finally
        {
            _syncingInlineHours = false;
        }
    }

    private void AddSessionInlineInput_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;
        e.Handled = true;
        ConfirmAddSessionInline_Click(sender, e);
    }

    private async void OpenBatchGenerateSessions_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite || _currentTeacher is null) return;
        var suggestions = await BuildClassSuggestionsAsync();
        var defaultRate = ResolveSuggestedHourlyRateForActiveScope();
        var nextIndex = ResolveSuggestedNextSessionIndex(_activeClassScopeKey);

        if (!CreateTeacherPayrollDialog.TryShowBatchSessionGenerator(
                this,
                _currentTeacher.TeacherName,
                defaultRate,
                suggestions,
                _selectedMonth,
                nextIndex,
                out var generated) || generated.Count == 0)
        {
            return;
        }

        EditableTeacherSessionRow? firstInserted = null;
        foreach (var item in generated.OrderByDescending(x => x.LocalStart))
        {
            var row = EditableTeacherSessionRow.CreateManual(
                _currentTeacher,
                item.ClassLmsId,
                item.ClassTitle,
                item.CourseTitle,
                item.SessionTitle,
                item.TeachingRole,
                item.LocalStart,
                item.DurationHours,
                item.HourlyRate,
                customAmount: null,
                note: item.Note,
                isPayable: item.IsPayable);
            row.RowEdited += OnSessionRowEdited;
            _allSessionRows.Insert(0, row);
            firstInserted ??= row;
        }

        SyncClassOptionsFromRows();
        ApplySessionFilter();
        if (firstInserted is not null)
            SessionsEditorGrid.SelectedItem = firstInserted;
        RecalculateLiveKpis();
        RebuildClassScopeCards();
        RefreshPaidTab();
        UpdateSelectedSessionQuickBar();

        var saveLabel = _currentTeacher.IsManualOnly ? "Lưu bảng lương" : "Lưu & Đồng bộ Course";
        var totalEstimated = generated.Sum(x => x.EstimatedAmount);
        FooterStatusText.Text = $"● Đã sinh nhanh +{generated.Count} buổi ({FormatMoney(totalEstimated)} đ tính công) — chỉnh trực tiếp nếu cần rồi bấm '{saveLabel}'.";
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

        var typedClass = (AddSessionClassCombo.Text ?? string.Empty).Trim();
        var chosenClass = AddSessionClassCombo.SelectedItem as ClassSuggestionOption;
        if (chosenClass is not null && !string.IsNullOrWhiteSpace(typedClass) &&
            !string.Equals(chosenClass.Title, typedClass, StringComparison.OrdinalIgnoreCase))
        {
            chosenClass = (AddSessionClassCombo.ItemsSource as IEnumerable<ClassSuggestionOption>)
                ?.FirstOrDefault(x => string.Equals(x.Title, typedClass, StringComparison.OrdinalIgnoreCase));
        }

        var classLmsId = chosenClass?.ClassLmsId ?? 0;
        var classTitle = !string.IsNullOrWhiteSpace(typedClass)
            ? typedClass
            : chosenClass?.Title ?? "Lớp dạy bổ sung";
        var courseTitle = chosenClass?.CourseTitle
            ?? _allSessionRows.FirstOrDefault(x => classLmsId > 0 && x.ClassLmsId == classLmsId)?.Source.CourseTitle;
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

        SyncClassOptionsFromRows();
        AddSessionInlineStrip.Visibility = Visibility.Collapsed;
        ApplySessionFilter();
        SessionsEditorGrid.SelectedItem = newRow;
        RecalculateLiveKpis();
        RebuildClassScopeCards();
        RefreshPaidTab();
        UpdateSelectedSessionQuickBar();
        var saveLabel = _currentTeacher.IsManualOnly ? "Lưu bảng lương" : "Lưu & Đồng bộ Course";
        FooterStatusText.Text = $"● Đã thêm 1 buổi mới ({newRow.TeachingDateDisplay} · {newRow.ScheduleTimeDisplay}) — bấm '{saveLabel}' để chốt.";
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

        var nextTitle = TeacherSessionGenerator.SuggestNextDuplicateTitle(sourceRow.SessionTitle);
        var cloned = EditableTeacherSessionRow.CreateManual(
            _currentTeacher,
            sourceRow.ClassLmsId,
            sourceRow.ClassTitle,
            sourceRow.Source.CourseTitle,
            nextTitle,
            sourceRow.Source.TeachingRole,
            sourceRow.LocalStartTime.AddDays(1),
            sourceRow.ParsedDurationHours,
            sourceRow.ParsedHourlyRate,
            sourceRow.ParsedCustomAmount,
            "Nhân bản thêm buổi",
            isPayable: sourceRow.CountForPay);
        cloned.RowEdited += OnSessionRowEdited;
        _allSessionRows.Insert(0, cloned);

        SyncClassOptionsFromRows();
        ApplySessionFilter();
        SessionsEditorGrid.SelectedItem = cloned;
        RecalculateLiveKpis();
        RebuildClassScopeCards();
        RefreshPaidTab();
        UpdateSelectedSessionQuickBar();
        var saveLabel = _currentTeacher.IsManualOnly ? "Lưu bảng lương" : "Lưu & Đồng bộ Course";
        FooterStatusText.Text = $"● Đã nhân bản +1 buổi ({cloned.TeachingDateDisplay} · {cloned.ClassTitle} · {cloned.SessionTitle}) — bấm '{saveLabel}' để chốt.";
    }

    private async void DeleteCurrentPayroll_Click(object sender, RoutedEventArgs e)
    {
        if (!_canWrite || _saving || _currentTeacher is null) return;
        var teacher = _currentTeacher;
        var manualOnly = !teacher.IsManualOnly;
        var confirmText = manualOnly
            ? $"Xóa toàn bộ các buổi dạy thủ công chưa thanh toán của {teacher.TeacherName}?\n\nDữ liệu đồng bộ từ LMS và các buổi đã thanh toán sẽ được giữ nguyên."
            : $"Xóa toàn bộ bảng lương thủ công của {teacher.TeacherName}?\n\nHệ thống sẽ xóa các buổi thủ công chưa thanh toán và gỡ giáo viên khỏi danh sách bảng lương (có thể tạo lại bất cứ lúc nào).";

        if (MessageBox.Show(this, confirmText, manualOnly ? "Xóa buổi thủ công" : "Xóa bảng lương thủ công", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        try
        {
            _saving = true;
            DeletePayrollButton.IsEnabled = false;
            var res = await _apiClient.DeleteTeacherPayrollAsync(teacher.EmployeeId, manualOnly);
            DidMutateData = true;

            var reloaded = await _reloadWorkspaceAsync();
            if (reloaded is not null)
                _report = reloaded;

            MessageBox.Show(
                this,
                res?.Message ?? $"Đã xóa dữ liệu bảng lương thủ công của {teacher.TeacherName}.",
                "Xóa thành công",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            if (_report.TeacherCosts.Count == 0)
            {
                Close();
                return;
            }

            var stillExists = _report.TeacherCosts.Any(x => x.EmployeeId == teacher.EmployeeId);
            BindTeacherList(stillExists ? teacher.EmployeeId : null);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Không thể xóa bảng lương", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _saving = false;
            if (DeletePayrollButton is not null)
                DeletePayrollButton.IsEnabled = _canWrite;
        }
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
        SyncClassOptionsFromRows();
        ApplySessionFilter();
        RecalculateLiveKpis();
        RebuildClassScopeCards();
        RefreshPaidTab();
        UpdateDeletedUndoChip();
    }

    private void UndoDeletedSessions_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _allSessionRows.Where(x => x.IsDeleted).ToList())
            row.MarkDeleted(false);
        SyncClassOptionsFromRows();
        ApplySessionFilter();
        RecalculateLiveKpis();
        RebuildClassScopeCards();
        RefreshPaidTab();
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
        if (!string.IsNullOrWhiteSpace(_activeClassScopeKey))
            query = query.Where(x => string.Equals(x.ClassScopeKey, _activeClassScopeKey, StringComparison.Ordinal));

        DateTime filterFrom = default;
        DateTime filterTo = default;
        var hasFrom = FilterFromDateBox is not null && EditableTeacherSessionRow.TryParseLocalDate(FilterFromDateBox.Text, out filterFrom);
        var hasTo = FilterToDateBox is not null && EditableTeacherSessionRow.TryParseLocalDate(FilterToDateBox.Text, out filterTo);
        if (hasFrom)
            query = query.Where(x => x.LocalStartTime.Date >= filterFrom.Date);
        if (hasTo)
            query = query.Where(x => x.LocalStartTime.Date <= filterTo.Date);

        var scopedRows = query.OrderBy(x => x.StartTime).ToList();
        var isSubScoped = !string.IsNullOrWhiteSpace(_activeClassScopeKey) || hasFrom || hasTo;

        var liveSessions = scopedRows.Select(row => row.Source with
        {
            ClassTitle = row.ClassTitle,
            SessionTitle = row.SessionTitle,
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
        var scopeClassTitle = ActiveClassOption?.ClassTitle;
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
