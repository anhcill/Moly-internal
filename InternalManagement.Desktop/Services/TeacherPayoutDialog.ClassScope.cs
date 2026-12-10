using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace InternalManagement.Desktop.Services;

public sealed record TeacherClassPayoutOption(
    long ClassLmsId,
    string ClassTitle,
    string? CourseTitle,
    int CompletedSessions,
    int TotalSessions,
    decimal CompletedHours,
    decimal HourlyRate,
    decimal EarnedAmount,
    decimal SettledAmount,
    decimal UnpaidAmount,
    decimal ProjectedAmount)
{
    public bool HasUnpaid => UnpaidAmount > 0m;
    public bool IsFullyPaid => EarnedAmount > 0m && UnpaidAmount <= 0m;
    public bool IsPartial => SettledAmount > 0m && UnpaidAmount > 0m;
}

public static partial class TeacherPayoutDialog
{
    public static IReadOnlyList<TeacherClassPayoutOption> BuildClassPayoutOptions(
        IEnumerable<ApiClient.FinanceMolyTeacherSessionItem>? sessions)
    {
        if (sessions is null)
            return [];

        return sessions
            .Where(s => s.ClassLmsId > 0)
            .GroupBy(s => s.ClassLmsId)
            .Select(g =>
            {
                var first = g.First();
                var completed = g.Where(x => x.IsCompleted && x.IsPayable).ToList();
                var earned = g.Sum(x => x.AccruedAmount);
                var settled = g.Sum(x => x.EffectiveSettledAmount);
                var unpaid = Math.Max(0m, earned - settled);
                var projected = g.Sum(x => Math.Max(0m, (x.ProjectedAmount ?? x.AccruedAmount) - x.AccruedAmount));
                var rate = g.Select(x => x.EffectiveHourlyRate).FirstOrDefault(r => r > 0m);
                var courseTitle = g.Select(x => x.CourseTitle).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c));
                return new TeacherClassPayoutOption(
                    ClassLmsId: g.Key,
                    ClassTitle: string.IsNullOrWhiteSpace(first.ClassTitle) ? $"Lớp #{g.Key}" : first.ClassTitle,
                    CourseTitle: courseTitle,
                    CompletedSessions: completed.Count,
                    TotalSessions: g.Count(),
                    CompletedHours: completed.Sum(x => x.DurationHours),
                    HourlyRate: rate,
                    EarnedAmount: earned,
                    SettledAmount: settled,
                    UnpaidAmount: unpaid,
                    ProjectedAmount: projected);
            })
            .OrderByDescending(x => x.UnpaidAmount)
            .ThenByDescending(x => x.EarnedAmount)
            .ThenBy(x => x.ClassTitle, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static string BuildDefaultPayoutNotes(
        string teacherName,
        DateTime fromMonth,
        IReadOnlyList<TeacherClassPayoutOption> selectedClasses)
    {
        if (selectedClasses.Count == 0)
            return $"Thanh toán lương T{fromMonth:MM/yyyy} - {teacherName}";
        if (selectedClasses.Count == 1)
            return $"Thanh toán lương khóa/lớp [{selectedClasses[0].ClassTitle}] - {teacherName}";

        var names = string.Join(", ", selectedClasses.Take(3).Select(x => x.ClassTitle));
        var suffix = selectedClasses.Count > 3 ? $" (+{selectedClasses.Count - 3} lớp khác)" : string.Empty;
        return $"Thanh toán gộp {selectedClasses.Count} khóa/lớp ({names}{suffix}) - {teacherName}";
    }

    private sealed class ClassScopePickerState
    {
        public bool IsClassSpecificMode { get; set; }
        public List<TeacherClassPayoutOption> AllClasses { get; } = [];
        public Dictionary<long, CheckBox> CheckBoxes { get; } = new();
        public TextBlock? SummaryText { get; set; }
        public Border? ChecklistContainer { get; set; }
        public RadioButton? AllModeRadio { get; set; }
        public RadioButton? ClassModeRadio { get; set; }

        public List<TeacherClassPayoutOption> GetSelectedClasses()
        {
            if (!IsClassSpecificMode) return [];
            return AllClasses
                .Where(c => CheckBoxes.TryGetValue(c.ClassLmsId, out var cb) && cb.IsChecked == true)
                .ToList();
        }

        public decimal SelectedUnpaidSum => GetSelectedClasses().Sum(c => c.UnpaidAmount);
        public IReadOnlyList<long>? TargetClassIds => IsClassSpecificMode
            ? GetSelectedClasses().Select(c => c.ClassLmsId).ToList()
            : null;
    }

    private static (Border? Card, ClassScopePickerState State) BuildClassScopePicker(
        IReadOnlyList<ApiClient.FinanceMolyTeacherSessionItem>? sessions,
        IReadOnlyCollection<long>? preselectedClassLmsIds,
        Action<bool> onScopeChanged)
    {
        var state = new ClassScopePickerState();
        var classOptions = BuildClassPayoutOptions(sessions);
        state.AllClasses.AddRange(classOptions);
        if (classOptions.Count == 0)
            return (null, state);

        var preselectSet = preselectedClassLmsIds?
            .Where(id => id > 0)
            .ToHashSet() ?? [];
        var startInClassMode = preselectSet.Count > 0;
        state.IsClassSpecificMode = startInClassMode;

        var card = new Border
        {
            Background = ThemeService.GetBrush("CardAltBgBrush", "#F8FAFC"),
            BorderBrush = ThemeService.GetBrush("BorderLightBrush", "#E2E8F0"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 10)
        };

        var stack = new StackPanel();
        var topDock = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        topDock.Children.Add(new TextBlock
        {
            Text = $"PHẠM VI KHÓA / LỚP THANH TOÁN ({classOptions.Count} lớp)",
            FontSize = 10.5,
            FontWeight = FontWeights.Bold,
            Foreground = ThemeService.GetBrush("TextDarkBrush", "#1E293B"),
            VerticalAlignment = VerticalAlignment.Center
        });

        var quickWrap = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(quickWrap, Dock.Right);
        var selectUnpaidBtn = CreateQuickButton("Chọn tất cả còn nợ");
        selectUnpaidBtn.Height = 24;
        selectUnpaidBtn.Margin = new Thickness(0, 0, 4, 0);
        selectUnpaidBtn.FontSize = 10.5;
        var clearAllBtn = CreateQuickButton("Bỏ chọn");
        clearAllBtn.Height = 24;
        clearAllBtn.Margin = new Thickness(0);
        clearAllBtn.FontSize = 10.5;
        quickWrap.Children.Add(selectUnpaidBtn);
        quickWrap.Children.Add(clearAllBtn);
        topDock.Children.Add(quickWrap);
        stack.Children.Add(topDock);

        var modePanel = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        var allModeRadio = new RadioButton
        {
            Content = "Toàn bộ công nợ giáo viên",
            GroupName = "TeacherPayoutScopeMode",
            IsChecked = !startInClassMode,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeService.GetBrush("TextDarkBrush", "#1E293B"),
            Margin = new Thickness(0, 0, 16, 0),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        var classModeRadio = new RadioButton
        {
            Content = "Thanh toán theo khóa / lớp (chọn 1 lớp lẻ hoặc gộp nhiều lớp)",
            GroupName = "TeacherPayoutScopeMode",
            IsChecked = startInClassMode,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeService.GetBrush("PrimaryBrush", "#2563EB"),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        state.AllModeRadio = allModeRadio;
        state.ClassModeRadio = classModeRadio;
        modePanel.Children.Add(allModeRadio);
        modePanel.Children.Add(classModeRadio);
        stack.Children.Add(modePanel);

        var listStack = new StackPanel();
        var listScroller = new ScrollViewer
        {
            MaxHeight = 148,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = listStack
        };
        var checklistBorder = new Border
        {
            Child = listScroller,
            Visibility = startInClassMode ? Visibility.Visible : Visibility.Collapsed
        };
        state.ChecklistContainer = checklistBorder;

        var summaryText = new TextBlock
        {
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeService.GetBrush("TextMutedBrush", "#475569"),
            Margin = new Thickness(0, 4, 0, 0)
        };
        state.SummaryText = summaryText;

        void UpdateSummary()
        {
            var selected = state.GetSelectedClasses();
            quickWrap.Visibility = state.IsClassSpecificMode ? Visibility.Visible : Visibility.Collapsed;
            checklistBorder.Visibility = state.IsClassSpecificMode ? Visibility.Visible : Visibility.Collapsed;
            if (!state.IsClassSpecificMode)
            {
                var unpaidCount = classOptions.Count(c => c.HasUnpaid);
                summaryText.Text = $"Đang thanh toán gộp toàn bộ {unpaidCount} khóa/lớp còn công nợ (tự động phân bổ theo thứ tự ngày dạy).";
            }
            else if (selected.Count == 0)
            {
                summaryText.Text = "⚠ Chưa tích chọn khóa/lớp nào — hãy tích ít nhất 1 khóa/lớp để thanh toán.";
            }
            else
            {
                summaryText.Text = $"✓ Đã chọn {selected.Count}/{classOptions.Count} khóa/lớp · Tổng công nợ phạm vi chọn: {Money(selected.Sum(x => x.UnpaidAmount))}";
            }
        }

        var suppressing = false;
        foreach (var opt in classOptions)
        {
            var isChecked = startInClassMode
                ? preselectSet.Contains(opt.ClassLmsId)
                : opt.HasUnpaid;
            var rowBorder = new Border
            {
                Background = ThemeService.GetBrush("CardBgBrush", "#FFFFFF"),
                BorderBrush = ThemeService.GetBrush("BorderLightBrush", "#E2E8F0"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(9, 5, 10, 5),
                Margin = new Thickness(0, 0, 0, 4)
            };
            var rowGrid = new Grid();
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var cb = new CheckBox
            {
                IsChecked = isChecked,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                IsEnabled = opt.HasUnpaid || isChecked
            };
            state.CheckBoxes[opt.ClassLmsId] = cb;
            Grid.SetColumn(cb, 0);
            rowGrid.Children.Add(cb);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock
            {
                Text = opt.ClassTitle,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeService.GetBrush("TextDarkBrush", "#0F172A"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            info.Children.Add(new TextBlock
            {
                Text = $"{opt.CompletedSessions}/{opt.TotalSessions} buổi · {opt.CompletedHours:0.##}h · Đã dạy: {Money(opt.EarnedAmount)} · Đã trả: {Money(opt.SettledAmount)}",
                FontSize = 10,
                Foreground = ThemeService.GetBrush("TextMutedBrush", "#64748B")
            });
            Grid.SetColumn(info, 1);
            rowGrid.Children.Add(info);

            var amountText = new TextBlock
            {
                Text = opt.HasUnpaid
                    ? $"Còn: {Money(opt.UnpaidAmount)}"
                    : opt.IsFullyPaid
                        ? "✓ Đã trả đủ"
                        : "Chưa phát sinh",
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0),
                Foreground = opt.HasUnpaid
                    ? new SolidColorBrush(Color.FromRgb(239, 68, 68))
                    : opt.IsFullyPaid
                        ? new SolidColorBrush(Color.FromRgb(16, 185, 129))
                        : ThemeService.GetBrush("TextSubtleBrush", "#94A3B8")
            };
            Grid.SetColumn(amountText, 2);
            rowGrid.Children.Add(amountText);

            rowBorder.Child = rowGrid;
            listStack.Children.Add(rowBorder);

            cb.Checked += (_, _) =>
            {
                if (suppressing) return;
                if (!state.IsClassSpecificMode)
                {
                    suppressing = true;
                    state.IsClassSpecificMode = true;
                    classModeRadio.IsChecked = true;
                    suppressing = false;
                }
                UpdateSummary();
                onScopeChanged(true);
            };
            cb.Unchecked += (_, _) =>
            {
                if (suppressing) return;
                UpdateSummary();
                onScopeChanged(true);
            };
        }

        stack.Children.Add(checklistBorder);
        stack.Children.Add(summaryText);

        allModeRadio.Checked += (_, _) =>
        {
            if (suppressing) return;
            state.IsClassSpecificMode = false;
            UpdateSummary();
            onScopeChanged(true);
        };
        classModeRadio.Checked += (_, _) =>
        {
            if (suppressing) return;
            state.IsClassSpecificMode = true;
            if (state.GetSelectedClasses().Count == 0)
            {
                suppressing = true;
                foreach (var opt in classOptions.Where(x => x.HasUnpaid))
                    state.CheckBoxes[opt.ClassLmsId].IsChecked = true;
                suppressing = false;
            }
            UpdateSummary();
            onScopeChanged(true);
        };
        selectUnpaidBtn.Click += (_, _) =>
        {
            suppressing = true;
            state.IsClassSpecificMode = true;
            classModeRadio.IsChecked = true;
            foreach (var opt in classOptions)
                state.CheckBoxes[opt.ClassLmsId].IsChecked = opt.HasUnpaid;
            suppressing = false;
            UpdateSummary();
            onScopeChanged(true);
        };
        clearAllBtn.Click += (_, _) =>
        {
            suppressing = true;
            foreach (var opt in classOptions)
                state.CheckBoxes[opt.ClassLmsId].IsChecked = false;
            suppressing = false;
            UpdateSummary();
            onScopeChanged(true);
        };

        UpdateSummary();
        card.Child = stack;
        return (card, state);
    }
}
