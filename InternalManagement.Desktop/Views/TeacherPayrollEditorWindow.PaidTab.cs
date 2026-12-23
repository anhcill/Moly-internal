using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public partial class TeacherPayrollEditorWindow
{
    private string? _activePaidClassScopeKey;

    private bool IsClassFullyPaidOut(string classScopeKey)
    {
        var rows = _allSessionRows.Where(x => !x.IsDeleted && string.Equals(x.ClassScopeKey, classScopeKey, StringComparison.Ordinal)).ToList();
        if (rows.Count == 0) return false;
        var hasPaid = rows.Any(x => x.IsPaidOut);
        var hasUnpaidOrRemaining = rows.Any(x => !x.IsPaidOut);
        return hasPaid && !hasUnpaidOrRemaining;
    }

    private void RefreshPaidTab()
    {
        if (_currentTeacher is null)
        {
            if (PaidSessionsGrid is not null) PaidSessionsGrid.ItemsSource = null;
            if (PaidHistoryGrid is not null) PaidHistoryGrid.ItemsSource = null;
            PaidClassScopeCardsPanel?.Children.Clear();
            return;
        }

        var activeRows = _allSessionRows.Where(x => !x.IsDeleted).ToList();
        var paidRows = activeRows.Where(x => x.IsPaidOut).ToList();
        var unpaidRows = activeRows.Where(x => !x.IsPaidOut).ToList();

        var teacherHistories = _report.TeacherPaymentHistories
            .Where(x => x.EmployeeId == _currentTeacher.EmployeeId)
            .OrderByDescending(x => x.PaidAt)
            .ToList();

        if (UnpaidTabHeaderText is not null)
        {
            var unpaidClassCount = _classOptions.Count(c => !IsClassFullyPaidOut(c.ScopeKey));
            UnpaidTabHeaderText.Text = $"Chưa thanh toán ({unpaidRows.Count} buổi · {unpaidClassCount} lớp)";
        }

        if (PaidTabHeaderText is not null)
        {
            PaidTabHeaderText.Text = $"Đã thanh toán ({paidRows.Count} buổi · {teacherHistories.Count} phiếu chi)";
        }

        if (UnpaidEmptyBanner is not null)
        {
            UnpaidEmptyBanner.Visibility = unpaidRows.Count == 0 && paidRows.Count > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        if (!string.IsNullOrWhiteSpace(_activePaidClassScopeKey) && paidRows.All(x => !string.Equals(x.ClassScopeKey, _activePaidClassScopeKey, StringComparison.Ordinal)))
        {
            _activePaidClassScopeKey = null;
        }

        RebuildPaidClassScopeChips(paidRows);
        ApplyPaidSessionsFilter(paidRows);

        if (PaidHistoryGrid is not null)
            PaidHistoryGrid.ItemsSource = teacherHistories;

        if (PaidHistorySummaryText is not null)
        {
            var totalPaidCash = teacherHistories
                .Where(x => !string.Equals(x.PaymentMethod, "Advance", StringComparison.OrdinalIgnoreCase))
                .Sum(x => x.CashAmount);
            PaidHistorySummaryText.Text = teacherHistories.Count > 0
                ? $"{teacherHistories.Count} giao dịch · Tổng tiền đã chuyển: {FormatMoney(totalPaidCash)} đ"
                : "Chưa có phiếu chi chuyển lương nào cho giáo viên này.";
        }
    }

    private void RebuildPaidClassScopeChips(List<EditableTeacherSessionRow> paidRows)
    {
        if (PaidClassScopeCardsPanel is null) return;
        PaidClassScopeCardsPanel.Children.Clear();

        var allSelected = string.IsNullOrWhiteSpace(_activePaidClassScopeKey);
        PaidClassScopeCardsPanel.Children.Add(BuildPaidFilterChip(
            title: $"Tất cả đã trả ({paidRows.Count} buổi)",
            subtitle: $"{FormatMoney(paidRows.Sum(x => x.EffectiveSettledAmount))} đ",
            isActive: allSelected,
            isFullyPaidClass: false,
            onClick: () =>
            {
                _activePaidClassScopeKey = null;
                RefreshPaidTab();
            }));

        var groups = paidRows
            .GroupBy(x => x.ClassScopeKey)
            .OrderBy(g => g.First().ClassTitle)
            .ToList();

        foreach (var group in groups)
        {
            var scopeKey = group.Key;
            var title = group.First().ClassTitle;
            var fullyPaid = IsClassFullyPaidOut(scopeKey);
            var sumSettled = group.Sum(x => x.EffectiveSettledAmount);
            PaidClassScopeCardsPanel.Children.Add(BuildPaidFilterChip(
                title: fullyPaid ? $"{title} · ✓ Đủ" : $"{title} ({group.Count()} buổi đã trả)",
                subtitle: $"{FormatMoney(sumSettled)} đ",
                isActive: string.Equals(_activePaidClassScopeKey, scopeKey, StringComparison.Ordinal),
                isFullyPaidClass: fullyPaid,
                onClick: () =>
                {
                    _activePaidClassScopeKey = scopeKey;
                    RefreshPaidTab();
                }));
        }
    }

    private static Border BuildPaidFilterChip(
        string title,
        string subtitle,
        bool isActive,
        bool isFullyPaidClass,
        Action onClick)
    {
        var border = new Border
        {
            Padding = new Thickness(11, 6, 11, 6),
            Margin = new Thickness(0, 0, 8, 0),
            CornerRadius = new CornerRadius(9),
            Cursor = Cursors.Hand,
            BorderThickness = new Thickness(isActive ? 1.8 : 1),
            Background = isActive
                ? ThemeService.GetBrush("SurfaceSuccessBgBrush", "#ECFDF5")
                : ThemeService.GetBrush("CardAltBgBrush", "#F8FAFC"),
            BorderBrush = isActive
                ? new SolidColorBrush(Color.FromRgb(16, 185, 129))
                : isFullyPaidClass
                    ? ThemeService.GetBrush("SurfaceSuccessBorderBrush", "#A7F3D0")
                    : ThemeService.GetBrush("BorderLightBrush", "#E2E8F0")
        };

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = isActive
                ? new SolidColorBrush(Color.FromRgb(5, 150, 105))
                : ThemeService.GetBrush("TextDarkBrush", "#0F172A")
        });
        stack.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(16, 185, 129)),
            Margin = new Thickness(0, 1, 0, 0)
        });

        border.Child = stack;
        border.MouseLeftButtonUp += (_, _) => onClick();
        return border;
    }

    private void ApplyPaidSessionsFilter(List<EditableTeacherSessionRow>? sourceRows = null)
    {
        if (PaidSessionsGrid is null) return;
        var rows = sourceRows ?? _allSessionRows.Where(x => !x.IsDeleted && x.IsPaidOut).ToList();
        IEnumerable<EditableTeacherSessionRow> query = rows;

        if (!string.IsNullOrWhiteSpace(_activePaidClassScopeKey))
            query = query.Where(x => string.Equals(x.ClassScopeKey, _activePaidClassScopeKey, StringComparison.Ordinal));

        var q = PaidSearchBox?.Text?.Trim() ?? string.Empty;
        if (PaidSearchPlaceholder is not null)
            PaidSearchPlaceholder.Visibility = string.IsNullOrEmpty(q) ? Visibility.Visible : Visibility.Collapsed;

        if (!string.IsNullOrWhiteSpace(q))
        {
            query = query.Where(x =>
                x.ClassAndSessionDisplay.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.TeachingDateDisplay.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Note.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        var filtered = query.OrderByDescending(x => x.StartTime).ToList();
        PaidSessionsGrid.ItemsSource = filtered;
        if (PaidSessionsCountText is not null)
        {
            PaidSessionsCountText.Text = $"{filtered.Count} buổi đã thanh toán · {FormatMoney(filtered.Sum(x => x.EffectiveSettledAmount))} đ";
        }
    }

    private void PaidSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingTeacher) return;
        ApplyPaidSessionsFilter();
    }

    private void SwitchToPaidTab_Click(object sender, RoutedEventArgs e)
    {
        if (PayrollEditorTabs is not null && TabPaidPayroll is not null)
            PayrollEditorTabs.SelectedItem = TabPaidPayroll;
    }

    private async void PaidHistoryPrintVoucher_Click(object sender, RoutedEventArgs e)
    {
        if (_currentTeacher is null) return;
        if (sender is not FrameworkElement { DataContext: ApiClient.FinanceTeacherPayoutHistoryItem item }) return;
        try
        {
            var sessions = _report.TeacherSessionDetails
                .Where(x => x.EmployeeId == _currentTeacher.EmployeeId || (_currentTeacher.TeacherLmsId.HasValue && x.TeacherLmsId == _currentTeacher.TeacherLmsId.Value))
                .ToList();
            var html = FinanceReportExporter.BuildTeacherPayoutVoucherHtml(item, sessions);
            await FinanceReportExporter.SaveAndOpenHtmlReportAsync($"phieu-chi-luong-{item.ReceiptCode}", html);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không thể mở phiếu chi: {ex.Message}", "Lỗi mở phiếu", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void PaidHistoryOpenProof_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ApiClient.FinanceTeacherPayoutHistoryItem item }) return;
        if (!item.HasProof)
        {
            MessageBox.Show(this, "Đợt chuyển lương này chưa đính kèm ảnh chứng từ.", "Chưa có chứng từ", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        TeacherPayoutDialog.ShowProofViewer(this, item);
    }
}
