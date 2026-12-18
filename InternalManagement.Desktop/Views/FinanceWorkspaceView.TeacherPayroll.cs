using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public partial class FinanceWorkspaceView
{
    private bool _initializingPeriod;
    private Guid? _selectedTeacherEmployeeId;
    private long? _selectedTeacherLmsId;
    private string? _selectedTeacherName;
    private DispatcherTimer? _autoLmsSyncTimer;
    private DateTime _lastAutoLmsSyncUtc = DateTime.MinValue;
    private bool _autoLmsSyncRunning;
    private static readonly TimeSpan AutoLmsSyncInterval = TimeSpan.FromMinutes(3);

    private void InitializeAutoLmsSyncTimer()
    {
        _autoLmsSyncTimer = new DispatcherTimer { Interval = AutoLmsSyncInterval };
        _autoLmsSyncTimer.Tick += async (_, _) => await TryAutoSyncLmsInBackgroundAsync(force: false);
        Loaded += (_, _) => _autoLmsSyncTimer?.Start();
        Unloaded += (_, _) => _autoLmsSyncTimer?.Stop();
    }

    private void TriggerAutoLmsSyncIfStale(ApiClient.FinanceWorkspaceReportItem report)
    {
        if (!_canManage || _apiClient is null || _autoLmsSyncRunning)
            return;

        var newestSyncedAt = report.TeacherSessionDetails is { Count: > 0 }
            ? report.TeacherSessionDetails.Max(x => x.SyncedAt)
            : (DateTime?)null;
        var isStale = !newestSyncedAt.HasValue || (DateTime.UtcNow - newestSyncedAt.Value) >= TimeSpan.FromMinutes(2);
        if (!isStale)
            return;

        if ((DateTime.UtcNow - _lastAutoLmsSyncUtc) < TimeSpan.FromMinutes(2))
            return;

        _ = TryAutoSyncLmsInBackgroundAsync(force: true);
    }

    private async Task TryAutoSyncLmsInBackgroundAsync(bool force)
    {
        if (!_canManage || _apiClient is null || _working || _autoLmsSyncRunning || !IsLoaded)
            return;
        if (!force && (!IsVisible || Window.GetWindow(this) is not MainWindow { CanPollWorkspace: true }))
            return;
        if (!force && (DateTime.UtcNow - _lastAutoLmsSyncUtc) < AutoLmsSyncInterval)
            return;

        _autoLmsSyncRunning = true;
        _lastAutoLmsSyncUtc = DateTime.UtcNow;
        var previousFreshness = FreshnessText?.Text;
        try
        {
            if (FreshnessText is not null)
                FreshnessText.Text = "↻ Tự động đồng bộ LMS...";

            await _apiClient.SyncCscaTeacherCostsForFinanceAsync();
            if (!IsLoaded || _apiClient is null || _working)
                return;

            var collection = Number(CollectionPercentBox.Text, "Tỷ lệ thu", 0, 100);
            var factor = Number(CostFactorBox.Text, "Hệ số chi phí", 0, 10);
            var opening = Number(OpeningCashBox.Text, "Tiền đầu kỳ", decimal.MinValue, decimal.MaxValue);
            var freshReport = await _apiClient.GetFinanceWorkspaceAsync(FromMonth, CurrentHorizonMonths, collection, factor, opening);
            if (freshReport is not null)
            {
                SetReport(freshReport, triggerAutoSync: false);
                if (FreshnessText is not null)
                    FreshnessText.Text = $"✓ Tự động đồng bộ {DateTime.Now:HH:mm}";
            }
        }
        catch
        {
            if (FreshnessText is not null && !string.IsNullOrWhiteSpace(previousFreshness))
                FreshnessText.Text = previousFreshness;
        }
        finally
        {
            _autoLmsSyncRunning = false;
        }
    }

    private void InitializePeriodPreferences()
    {
        _initializingPeriod = true;
        try
        {
            var prefs = FinanceWorkspacePreferencesStore.Shared.Load();
            var savedFrom = FinanceWorkspacePreferencesStore.Shared.TryGetSavedFromMonth();
            ForecastFromMonthPicker.SelectedDate = savedFrom ?? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);

            var horizons = new[] { 1, 3, 6, 9, 12, 24 };
            ForecastHorizonCombo.ItemsSource = horizons;
            var horizon = prefs.HorizonMonths is { } savedHorizon && horizons.Contains(savedHorizon)
                ? savedHorizon
                : 6;
            ForecastHorizonCombo.SelectedItem = horizon;

            var savedScope = prefs.DetailScope ?? "SelectedMonth";
            if (MolyDetailScopeCombo is not null)
            {
                foreach (ComboBoxItem item in MolyDetailScopeCombo.Items)
                {
                    if (string.Equals(item.Tag?.ToString(), savedScope, StringComparison.Ordinal))
                    {
                        MolyDetailScopeCombo.SelectedItem = item;
                        break;
                    }
                }
            }

            UpdateSavedPeriodBadge();
        }
        finally
        {
            _initializingPeriod = false;
        }
    }

    private int CurrentHorizonMonths => ForecastHorizonCombo?.SelectedItem is int h ? h : 6;

    private string CurrentDetailScope =>
        (MolyDetailScopeCombo?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "SelectedMonth";

    private void PersistCurrentPeriod()
    {
        if (!ForecastFromMonthPicker.SelectedDate.HasValue)
            return;

        FinanceWorkspacePreferencesStore.Shared.Save(FromMonth, CurrentHorizonMonths, CurrentDetailScope);
        UpdateSavedPeriodBadge();
    }

    private void UpdateSavedPeriodBadge()
    {
        if (SavedPeriodText is null || !ForecastFromMonthPicker.SelectedDate.HasValue)
            return;

        SavedPeriodText.Text = $"Đã lưu: T{FromMonth:MM/yyyy}";
    }

    private async void PrevMonth_Click(object sender, RoutedEventArgs e) => await ShiftMonthAsync(-1);

    private async void NextMonth_Click(object sender, RoutedEventArgs e) => await ShiftMonthAsync(1);

    private async Task ShiftMonthAsync(int deltaMonths)
    {
        var current = ForecastFromMonthPicker.SelectedDate ?? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var next = new DateTime(current.Year, current.Month, 1).AddMonths(deltaMonths);
        if (next.Year is < 2000 or > 2100)
            return;

        _initializingPeriod = true;
        try
        {
            ForecastFromMonthPicker.SelectedDate = next;
        }
        finally
        {
            _initializingPeriod = false;
        }

        PersistCurrentPeriod();
        await ReloadAfterPeriodChangeAsync();
    }

    private async void ForecastFromMonthPicker_SelectedDateChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_initializingPeriod || !ForecastFromMonthPicker.SelectedDate.HasValue)
            return;

        var picked = ForecastFromMonthPicker.SelectedDate.Value;
        var normalized = new DateTime(picked.Year, picked.Month, 1);
        if (picked != normalized)
        {
            _initializingPeriod = true;
            try
            {
                ForecastFromMonthPicker.SelectedDate = normalized;
            }
            finally
            {
                _initializingPeriod = false;
            }
        }

        PersistCurrentPeriod();
        await ReloadAfterPeriodChangeAsync();
    }

    private async void ForecastHorizonCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializingPeriod || ForecastHorizonCombo.SelectedItem is not int)
            return;

        PersistCurrentPeriod();
        await ReloadAfterPeriodChangeAsync();
    }

    private async Task ReloadAfterPeriodChangeAsync()
    {
        if (_working || _apiClient is null || !IsLoaded)
            return;

        try
        {
            _working = true;
            WorkspaceTabs.IsEnabled = false;
            await LoadAsync(_apiClient);
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            _working = false;
            WorkspaceTabs.IsEnabled = true;
        }
    }

    private void ApplyTeacherFilter()
    {
        if (_report is null || TeacherCostsGrid is null)
            return;

        var q = TeacherSearchBox?.Text?.Trim() ?? string.Empty;
        if (TeacherSearchPlaceholder is not null)
            TeacherSearchPlaceholder.Visibility = string.IsNullOrEmpty(q) ? Visibility.Visible : Visibility.Collapsed;

        IEnumerable<ApiClient.FinanceTeacherCostItem> items = _report.TeacherCosts;
        if (!string.IsNullOrWhiteSpace(q))
            items = items.Where(x => x.TeacherName.Contains(q, StringComparison.OrdinalIgnoreCase));

        var ordered = items.OrderByDescending(x => x.UnpaidEarned).ThenBy(x => x.TeacherName).ToList();
        TeacherCostsGrid.ItemsSource = ordered;

        if (_selectedTeacherEmployeeId.HasValue)
        {
            var match = ordered.FirstOrDefault(x => x.EmployeeId == _selectedTeacherEmployeeId.Value);
            if (match is not null)
                TeacherCostsGrid.SelectedItem = match;
            else
                ClearTeacherSelectionState();
        }
    }

    private void TeacherCostsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TeacherCostsGrid.SelectedItem is ApiClient.FinanceTeacherCostItem selected)
        {
            _selectedTeacherEmployeeId = selected.EmployeeId;
            _selectedTeacherLmsId = selected.TeacherLmsId;
            _selectedTeacherName = selected.TeacherName;
            if (SelectedTeacherFilterChip is not null && SelectedTeacherFilterText is not null)
            {
                SelectedTeacherFilterText.Text = $"Chi tiết: {selected.TeacherName}";
                SelectedTeacherFilterChip.Visibility = Visibility.Visible;
            }
        }
        ApplyMolyDetailFilter();
    }

    private void ClearSelectedTeacherFilter_Click(object sender, RoutedEventArgs e)
    {
        ClearTeacherSelectionState();
        if (TeacherCostsGrid is not null)
            TeacherCostsGrid.SelectedItem = null;
        ApplyMolyDetailFilter();
    }

    private void ClearTeacherSelectionState()
    {
        _selectedTeacherEmployeeId = null;
        _selectedTeacherLmsId = null;
        _selectedTeacherName = null;
        if (SelectedTeacherFilterChip is not null)
            SelectedTeacherFilterChip.Visibility = Visibility.Collapsed;
    }

    private void MolyDetailScopeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializingPeriod)
            return;
        FinanceWorkspacePreferencesStore.Shared.SaveDetailScope(CurrentDetailScope);
        ApplyMolyDetailFilter();
    }

    private void MolyDetailSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyMolyDetailFilter();

    private void ApplyMolyDetailFilter()
    {
        if (_report is null || TeacherMolyDetailsGrid is null)
            return;

        var q = MolyDetailSearchBox?.Text?.Trim() ?? string.Empty;
        if (MolyDetailSearchPlaceholder is not null)
            MolyDetailSearchPlaceholder.Visibility = string.IsNullOrEmpty(q) ? Visibility.Visible : Visibility.Collapsed;

        var filtered = GetFilteredMolySessions(q);
        TeacherMolyDetailsGrid.ItemsSource = filtered;
        if (TeacherMolyDetailsEmptyText is not null)
            TeacherMolyDetailsEmptyText.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (MolyDetailsSummaryText is not null)
        {
            var completedCount = filtered.Count(x => x.IsCompleted);
            var totalHours = filtered.Sum(x => x.DurationHours);
            var totalAmount = filtered.Sum(x => x.EffectiveAmount);
            var scopeLabel = CurrentDetailScope switch
            {
                "SelectedMonth" => $"Tháng {FromMonth:MM/yyyy}",
                "Horizon" => $"T{FromMonth:MM/yyyy} – T{_report.To.AddHours(7).AddTicks(-1):MM/yyyy}",
                _ => "Tất cả buổi đã đồng bộ"
            };
            var teacherScope = string.IsNullOrWhiteSpace(_selectedTeacherName) ? "Tất cả giáo viên" : _selectedTeacherName;
            MolyDetailsSummaryText.Text = string.Format(
                Vi,
                "{0} · {1} · {2} buổi ({3} đã dạy) · {4:0.##} giờ · Tổng thành tiền: {5:N0} đ",
                teacherScope, scopeLabel, filtered.Count, completedCount, totalHours, totalAmount);
        }
    }

    private List<ApiClient.FinanceMolyTeacherSessionItem> GetFilteredMolySessions(string? searchText = null)
    {
        if (_report?.TeacherSessionDetails is not { Count: > 0 } details)
            return [];

        IEnumerable<ApiClient.FinanceMolyTeacherSessionItem> query = details;

        if (_selectedTeacherEmployeeId.HasValue)
        {
            var empId = _selectedTeacherEmployeeId.Value;
            var lmsId = _selectedTeacherLmsId;
            query = query.Where(x => x.EmployeeId == empId || (lmsId.HasValue && x.TeacherLmsId == lmsId.Value));
        }

        var scope = CurrentDetailScope;
        if (scope == "SelectedMonth")
        {
            var monthStartUtc = new DateTime(FromMonth.Year, FromMonth.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-7);
            var monthEndUtc = monthStartUtc.AddMonths(1);
            query = query.Where(x => x.StartTime >= monthStartUtc && x.StartTime < monthEndUtc);
        }
        else if (scope == "Horizon")
        {
            query = query.Where(x => x.StartTime >= _report.From && x.StartTime < _report.To);
        }

        if (!string.IsNullOrWhiteSpace(searchText))
        {
            query = query.Where(x =>
                x.TeacherName.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
                x.ClassTitle.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(x.CourseTitle) && x.CourseTitle.Contains(searchText, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(x.SessionTitle) && x.SessionTitle.Contains(searchText, StringComparison.OrdinalIgnoreCase)));
        }

        return query.OrderByDescending(x => x.StartTime).ThenBy(x => x.TeacherName).ToList();
    }

    private List<ApiClient.FinanceMolyTeacherSessionItem> GetTeacherAllSessions(ApiClient.FinanceTeacherCostItem teacher)
    {
        if (_report?.TeacherSessionDetails is not { Count: > 0 } details)
            return [];

        return details
            .Where(x => x.EmployeeId == teacher.EmployeeId ||
                        (teacher.TeacherLmsId.HasValue && x.TeacherLmsId == teacher.TeacherLmsId.Value))
            .OrderBy(x => x.StartTime)
            .ToList();
    }

    private (DateTime PeriodStart, DateTime PeriodEnd) GetStatementPeriodRange()
    {
        if (CurrentDetailScope == "SelectedMonth")
        {
            var monthStart = new DateTime(FromMonth.Year, FromMonth.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-7);
            return (monthStart, monthStart.AddMonths(1));
        }

        if (_report is not null)
            return (_report.From, _report.To);

        var fallbackStart = new DateTime(FromMonth.Year, FromMonth.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-7);
        return (fallbackStart, fallbackStart.AddMonths(1));
    }

    private void SendTeacherPayrollGmail_Click(object sender, RoutedEventArgs e)
    {
        if (_report is null)
        {
            ShowError("Chưa có dữ liệu bảng lương giáo viên.");
            return;
        }

        var teacher = SelectedTeacher();
        if (teacher is null)
        {
            ShowError("Vui lòng chọn 1 giáo viên trong bảng phía trên trước khi gửi Gmail bảng lương.");
            return;
        }

        var sessions = GetTeacherAllSessions(teacher);
        TeacherPayrollEmailDialog.Show(DialogOwner, teacher, sessions, FromMonth);
    }

    private async void ExportTeacherDetailsExcel_Click(object sender, RoutedEventArgs e)
    {
        if (_report is null)
        {
            ShowError("Chưa có dữ liệu bảng lương giáo viên để xuất.");
            return;
        }

        try
        {
            var selectedTeacher = SelectedTeacher();
            var q = MolyDetailSearchBox?.Text?.Trim();
            var sessions = GetFilteredMolySessions(q);
            IReadOnlyList<ApiClient.FinanceTeacherCostItem> teachers = selectedTeacher is not null
                ? new[] { selectedTeacher }
                : (TeacherCostsGrid.ItemsSource as IEnumerable<ApiClient.FinanceTeacherCostItem>)?.ToList()
                    ?? _report.TeacherCosts.ToList();

            var prefix = selectedTeacher is not null ? $"ChiTietLuong_{selectedTeacher.TeacherName}" : "ChiTietLuongGV_Moly";
            var dialog = new SaveFileDialog
            {
                Title = "Xuất bảng lương giáo viên & chi tiết Moly (Excel)",
                Filter = "Báo cáo Excel (*.xlsx)|*.xlsx",
                DefaultExt = ".xlsx",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = $"{prefix}_{FromMonth:yyyy-MM}.xlsx"
            };
            if (dialog.ShowDialog(DialogOwner) != true)
                return;

            var (periodStart, periodEnd) = GetStatementPeriodRange();
            var bytes = FinanceExcelExporter.BuildTeacherDetailedPayrollWorkbook(
                teachers, sessions, periodStart, periodEnd);
            await File.WriteAllBytesAsync(dialog.FileName, bytes);

            if (MessageBox.Show(DialogOwner,
                    $"Đã xuất bảng lương chi tiết thành công:\n{dialog.FileName}\n\nBạn có muốn mở tệp Excel ngay không?",
                    "Xuất Excel thành công", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }
}
