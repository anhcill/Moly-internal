using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public partial class TeacherPayrollEditorWindow
{
    private string? _activeClassScopeKey;
    private readonly HashSet<long> _checkedClassLmsIds = [];
    private List<EditableTeacherClassOption> _classOptions = [];

    private EditableTeacherClassOption? ActiveClassOption =>
        !string.IsNullOrWhiteSpace(_activeClassScopeKey)
            ? _classOptions.FirstOrDefault(x => string.Equals(x.ScopeKey, _activeClassScopeKey, StringComparison.Ordinal))
            : null;

    private void RebuildClassScopeCards()
    {
        if (ClassScopeCardsPanel is null) return;
        ClassScopeCardsPanel.Children.Clear();

        var activeRows = _allSessionRows.Where(x => !x.IsDeleted).ToList();
        var unpaidClassOptions = _classOptions.Where(opt => !IsClassFullyPaidOut(opt.ScopeKey)).ToList();
        if (!string.IsNullOrWhiteSpace(_activeClassScopeKey) && unpaidClassOptions.All(x => !string.Equals(x.ScopeKey, _activeClassScopeKey, StringComparison.Ordinal)))
        {
            _activeClassScopeKey = null;
        }

        var totalEarned = activeRows.Where(x => x.CountForPay).Sum(x => x.EffectiveEarnedAmount);
        var totalSettled = _currentTeacher is null ? 0m : Math.Min(totalEarned + ReadNonNegativeMoney(BonusBox) - ReadNonNegativeMoney(DeductionBox), _currentTeacher.SettledAmount);
        var totalUnpaid = Math.Max(0m, totalEarned + ReadNonNegativeMoney(BonusBox) - ReadNonNegativeMoney(DeductionBox) - totalSettled);

        // Card 0: All unpaid / in-progress classes overview
        ClassScopeCardsPanel.Children.Add(BuildAllClassesCard(unpaidClassOptions.Count, totalEarned, totalUnpaid));

        foreach (var opt in unpaidClassOptions)
        {
            var rows = activeRows.Where(x => string.Equals(x.ClassScopeKey, opt.ScopeKey, StringComparison.Ordinal) && !x.IsPaidOut).ToList();
            var allClassRows = activeRows.Where(x => string.Equals(x.ClassScopeKey, opt.ScopeKey, StringComparison.Ordinal)).ToList();
            var completedCount = rows.Count(x => x.CountForPay);
            var hours = rows.Where(x => x.CountForPay).Sum(x => x.ParsedDurationHours);
            var earned = allClassRows.Where(x => x.CountForPay).Sum(x => x.EffectiveEarnedAmount);
            var settled = allClassRows.Sum(x => x.EffectiveSettledAmount);
            var unpaid = Math.Max(0m, earned - settled);
            var courseTitle = allClassRows.Select(x => x.Source.CourseTitle).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c));

            ClassScopeCardsPanel.Children.Add(BuildSingleClassCard(
                opt, courseTitle, completedCount, rows.Count, hours, earned, settled, unpaid));
        }

        UpdateBatchSelectionActions();
    }

    private Border BuildAllClassesCard(int classCount, decimal totalEarned, decimal totalUnpaid)
    {
        var isActive = string.IsNullOrWhiteSpace(_activeClassScopeKey);
        var unpaidRows = _allSessionRows.Where(x => !x.IsDeleted && !x.IsPaidOut).ToList();
        var card = new Border
        {
            MinWidth = 178,
            Padding = new Thickness(11, 7, 11, 7),
            Margin = new Thickness(0, 0, 8, 0),
            CornerRadius = new CornerRadius(9),
            Cursor = Cursors.Hand,
            BorderThickness = new Thickness(isActive ? 1.8 : 1),
            Background = isActive
                ? ThemeService.GetBrush("SurfaceInfoBgBrush", "#EFF6FF")
                : ThemeService.GetBrush("CardAltBgBrush", "#F8FAFC"),
            BorderBrush = isActive
                ? ThemeService.GetBrush("PrimaryBrush", "#2563EB")
                : ThemeService.GetBrush("BorderLightBrush", "#E2E8F0")
        };

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = $"Lớp chưa trả ({classCount})",
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Foreground = isActive
                ? ThemeService.GetBrush("PrimaryBrush", "#2563EB")
                : ThemeService.GetBrush("TextDarkBrush", "#0F172A")
        });
        stack.Children.Add(new TextBlock
        {
            Text = $"{unpaidRows.Count(x => x.CountForPay)}/{unpaidRows.Count} buổi chưa trả",
            FontSize = 10,
            Foreground = ThemeService.GetBrush("TextMutedBrush", "#64748B"),
            Margin = new Thickness(0, 2, 0, 3)
        });
        stack.Children.Add(new TextBlock
        {
            Text = totalUnpaid > 0m ? $"Tổng còn: {FormatMoney(totalUnpaid)} đ" : $"Tổng dạy: {FormatMoney(totalEarned)} đ",
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = totalUnpaid > 0m
                ? new SolidColorBrush(Color.FromRgb(239, 68, 68))
                : new SolidColorBrush(Color.FromRgb(16, 185, 129))
        });

        card.Child = stack;
        card.MouseLeftButtonUp += (_, _) => SetActiveClassScope(null, syncRateCombo: false);
        return card;
    }

    private Border BuildSingleClassCard(
        EditableTeacherClassOption opt,
        string? courseTitle,
        int completedCount,
        int totalCount,
        decimal hours,
        decimal earned,
        decimal settled,
        decimal unpaid)
    {
        var isActive = string.Equals(_activeClassScopeKey, opt.ScopeKey, StringComparison.Ordinal);
        var isChecked = !opt.IsManualClass && _checkedClassLmsIds.Contains(opt.ClassLmsId);

        var card = new Border
        {
            MinWidth = 235,
            MaxWidth = 305,
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 8, 0),
            CornerRadius = new CornerRadius(9),
            Cursor = Cursors.Hand,
            BorderThickness = new Thickness(isActive ? 1.8 : 1),
            Background = isActive
                ? ThemeService.GetBrush("SurfaceInfoBgBrush", "#EFF6FF")
                : isChecked
                    ? ThemeService.GetBrush("SurfaceAccentBgBrush", "#F5F3FF")
                    : ThemeService.GetBrush("CardAltBgBrush", "#F8FAFC"),
            BorderBrush = isActive
                ? ThemeService.GetBrush("PrimaryBrush", "#2563EB")
                : isChecked
                    ? ThemeService.GetBrush("SurfaceAccentBorderBrush", "#8B5CF6")
                    : ThemeService.GetBrush("BorderLightBrush", "#E2E8F0"),
            ToolTip = "Bấm vào thẻ để xem & chỉnh bảng lương riêng khóa/lớp này · Tích ô vuông để gộp nhiều khóa vào 1 đợt chuyển lương"
        };

        var stack = new StackPanel();
        var topGrid = new Grid();
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var cb = new CheckBox
        {
            IsChecked = isChecked,
            IsEnabled = _canWrite && !opt.IsManualClass && (unpaid > 0m || isChecked),
            Visibility = opt.IsManualClass ? Visibility.Collapsed : Visibility.Visible,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = "Tích chọn khóa/lớp này vào đợt thanh toán gộp"
        };
        cb.PreviewMouseLeftButtonUp += (_, e) => e.Handled = false;
        cb.Click += (_, e) =>
        {
            e.Handled = true;
            if (cb.IsChecked == true) _checkedClassLmsIds.Add(opt.ClassLmsId);
            else _checkedClassLmsIds.Remove(opt.ClassLmsId);
            RebuildClassScopeCards();
        };
        Grid.SetColumn(cb, 0);
        topGrid.Children.Add(cb);

        var titleText = new TextBlock
        {
            Text = opt.ClassTitle,
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = isActive
                ? ThemeService.GetBrush("PrimaryBrush", "#2563EB")
                : ThemeService.GetBrush("TextDarkBrush", "#0F172A")
        };
        Grid.SetColumn(titleText, 1);
        topGrid.Children.Add(titleText);

        var statusLabel = unpaid > 0m
            ? (settled > 0m ? "1 phần" : "Chờ trả")
            : earned > 0m ? "✓ Đủ" : "Dự kiến";
        var statusFg = unpaid > 0m
            ? (settled > 0m ? Color.FromRgb(99, 102, 241) : Color.FromRgb(245, 158, 11))
            : earned > 0m ? Color.FromRgb(16, 185, 129) : Color.FromRgb(148, 163, 184);
        var badge = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 1, 6, 1),
            Margin = new Thickness(6, 0, 0, 0),
            Background = new SolidColorBrush(Color.FromArgb(28, statusFg.R, statusFg.G, statusFg.B)),
            Child = new TextBlock
            {
                Text = statusLabel,
                FontSize = 9.5,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(statusFg)
            }
        };
        Grid.SetColumn(badge, 2);
        topGrid.Children.Add(badge);
        stack.Children.Add(topGrid);

        var subParts = new List<string> { $"{completedCount}/{totalCount} buổi · {hours:0.##}h" };
        if (!string.IsNullOrWhiteSpace(courseTitle) && !string.Equals(courseTitle, opt.ClassTitle, StringComparison.OrdinalIgnoreCase))
            subParts.Insert(0, courseTitle);
        stack.Children.Add(new TextBlock
        {
            Text = string.Join(" · ", subParts),
            FontSize = 10,
            Foreground = ThemeService.GetBrush("TextMutedBrush", "#64748B"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(20, 2, 0, 3)
        });

        var bottomDock = new DockPanel { Margin = new Thickness(20, 0, 0, 0) };
        bottomDock.Children.Add(new TextBlock
        {
            Text = $"Dạy: {FormatMoney(earned)}đ · Trả: {FormatMoney(settled)}đ",
            FontSize = 10,
            Foreground = ThemeService.GetBrush("TextSubtleBrush", "#94A3B8"),
            VerticalAlignment = VerticalAlignment.Center
        });
        var unpaidText = new TextBlock
        {
            Text = unpaid > 0m ? $"Còn: {FormatMoney(unpaid)}đ" : "0 đ",
            FontSize = 10.5,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Right,
            Foreground = unpaid > 0m
                ? new SolidColorBrush(Color.FromRgb(239, 68, 68))
                : new SolidColorBrush(Color.FromRgb(16, 185, 129))
        };
        DockPanel.SetDock(unpaidText, Dock.Right);
        bottomDock.Children.Add(unpaidText);
        stack.Children.Add(bottomDock);

        card.Child = stack;
        card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject dep && IsInsideCheckBox(dep))
                return;
            SetActiveClassScope(opt.ScopeKey, syncRateCombo: true);
        };
        return card;
    }

    private static bool IsInsideCheckBox(DependencyObject? source)
    {
        var current = source;
        while (current is not null)
        {
            if (current is CheckBox) return true;
            current = VisualTreeHelper.GetParent(current);
        }
        return false;
    }

    private void SetActiveClassScope(string? classScopeKey, bool syncRateCombo)
    {
        _activeClassScopeKey = classScopeKey;
        if (syncRateCombo && !string.IsNullOrWhiteSpace(classScopeKey))
        {
            var match = _classOptions.FirstOrDefault(x => string.Equals(x.ScopeKey, classScopeKey, StringComparison.Ordinal));
            if (match is not null && !ReferenceEquals(ClassRateCombo.SelectedItem, match))
            {
                var prevLoading = _loadingTeacher;
                _loadingTeacher = true;
                try
                {
                    ClassRateCombo.SelectedItem = match;
                    var rate = match.ClassLmsId > 0 && _editedClassRates.TryGetValue(match.ClassLmsId, out var edited) && edited.HasValue
                        ? edited.Value
                        : match.CurrentRate;
                    ClassRateOverrideBox.Text = FormatMoney(rate);
                }
                finally
                {
                    _loadingTeacher = prevLoading;
                }
            }
        }

        UpdateActiveScopeBadge();
        ApplySessionFilter();
        RecalculateLiveKpis();
        RebuildClassScopeCards();
    }

    private void UpdateActiveScopeBadge()
    {
        if (ActiveClassScopeBadgeText is null) return;
        if (ActiveClassOption is { } opt)
        {
            ActiveClassScopeBadgeText.Text = $"Đang xem: {opt.ClassTitle}";
        }
        else
        {
            ActiveClassScopeBadgeText.Text = $"Đang xem: Tất cả ({_classOptions.Count} khóa/lớp)";
        }
    }

    private void UpdateBatchSelectionActions()
    {
        var activeNonDeleted = _allSessionRows.Where(x => !x.IsDeleted).ToList();
        var checkedList = _classOptions.Where(c => !c.IsManualClass && _checkedClassLmsIds.Contains(c.ClassLmsId)).ToList();
        var checkedUnpaid = checkedList.Sum(c =>
            activeNonDeleted.Where(r => r.ClassLmsId == c.ClassLmsId && r.CountForPay).Sum(r => r.EffectiveUnpaidAmount));

        var hasChecked = checkedList.Count > 0;
        if (ClearCheckedClassesButton is not null)
            ClearCheckedClassesButton.Visibility = hasChecked ? Visibility.Visible : Visibility.Collapsed;
        if (PaySelectedClassesButton is not null)
        {
            PaySelectedClassesButton.Visibility = hasChecked && _canWrite ? Visibility.Visible : Visibility.Collapsed;
            PaySelectedClassesButton.Content = $"Chuyển lương đã chọn ({checkedList.Count} lớp · {FormatMoney(checkedUnpaid)} đ)";
        }
        if (SelectAllUnpaidClassesButton is not null)
        {
            var unpaidClassesCount = _classOptions.Count(c =>
                !c.IsManualClass && activeNonDeleted.Where(r => r.ClassLmsId == c.ClassLmsId && r.CountForPay).Sum(r => r.EffectiveUnpaidAmount) > 0m);
            SelectAllUnpaidClassesButton.Visibility = _canWrite && unpaidClassesCount > 1 ? Visibility.Visible : Visibility.Collapsed;
        }
        if (PayTeacherButton is not null)
        {
            PayTeacherButton.Content = hasChecked
                ? $"Chuyển lương ({checkedList.Count} lớp)"
                : ActiveClassOption is { IsManualClass: false }
                    ? "Chuyển lương lớp này"
                    : "Chuyển lương";
        }
    }

    private void SelectAllUnpaidClasses_Click(object sender, RoutedEventArgs e)
    {
        _checkedClassLmsIds.Clear();
        foreach (var opt in _classOptions.Where(x => !x.IsManualClass))
        {
            var unpaid = _allSessionRows
                .Where(r => r.ClassLmsId == opt.ClassLmsId && r.CountForPay)
                .Sum(r => r.EffectiveUnpaidAmount);
            if (unpaid > 0m)
                _checkedClassLmsIds.Add(opt.ClassLmsId);
        }
        RebuildClassScopeCards();
    }

    private void ClearCheckedClasses_Click(object sender, RoutedEventArgs e)
    {
        _checkedClassLmsIds.Clear();
        RebuildClassScopeCards();
    }

    private async void PaySelectedClasses_Click(object sender, RoutedEventArgs e)
    {
        if (_checkedClassLmsIds.Count == 0) return;
        await OpenPayTeacherFlowAsync(_checkedClassLmsIds.ToList());
    }

    private static decimal ReadNonNegativeMoney(TextBox box) =>
        PromptDialog.TryParseVnd(box.Text, 0m, 500_000_000m, out var v) ? v : 0m;
}
