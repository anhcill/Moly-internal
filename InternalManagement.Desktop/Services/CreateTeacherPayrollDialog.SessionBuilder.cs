using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using InternalManagement.Desktop.Views;

namespace InternalManagement.Desktop.Services;

public static partial class CreateTeacherPayrollDialog
{
    private sealed class SessionBuilderController
    {
        public event Action? Changed;
        public required Func<IReadOnlyList<GeneratedTeacherSession>> GeneratePreview { get; init; }
        public required Action RefreshModeVisibility { get; init; }
        public required TryBuildDelegate TryValidateAndBuild { get; init; }
        public void RaiseChanged() => Changed?.Invoke();
    }

    private delegate bool TryBuildDelegate(out IReadOnlyList<GeneratedTeacherSession> sessions, out string error);

    private static SessionBuilderController BuildSessionBuilderPanel(
        Panel host,
        IReadOnlyList<ClassSuggestionOption> classSuggestions,
        DateTime selectedMonth,
        int initialStartIndex,
        Func<decimal> getRate,
        Func<bool> isSingleMode,
        Func<bool> isEmptyMode)
    {
        SessionBuilderController? controller = null;
        void NotifyChanged() => controller?.RaiseChanged();

        var monthFirst = new DateTime(selectedMonth.Year, selectedMonth.Month, 1);
        var monthLast = monthFirst.AddMonths(1).AddDays(-1);

        // Row 1: Class (Editable ComboBox) + Teaching Role + Session Prefix
        var row1 = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(125) });

        var allClassOptions = new List<ClassSuggestionOption>(classSuggestions);
        if (allClassOptions.Count == 0)
            allClassOptions.Add(new ClassSuggestionOption(0, "Lớp dạy bổ sung"));

        var classCombo = new ComboBox
        {
            Height = 32,
            IsEditable = true,
            VerticalContentAlignment = VerticalAlignment.Center,
            ItemsSource = allClassOptions,
            Text = allClassOptions[0].Title,
            ToolTip = "Chọn lớp có sẵn từ hệ thống hoặc gõ trực tiếp tên lớp mới"
        };
        classCombo.SelectedItem = allClassOptions[0];

        var roleCombo = new ComboBox { Height = 32, VerticalContentAlignment = VerticalAlignment.Center };
        roleCombo.Items.Add(new ComboBoxItem { Content = "Giảng viên", Tag = "lead", IsSelected = true });
        roleCombo.Items.Add(new ComboBoxItem { Content = "Dạy thay", Tag = "substitute" });
        roleCombo.Items.Add(new ComboBoxItem { Content = "Trợ giảng", Tag = "assistant" });

        var prefixBox = new TextBox { Height = 32, Text = "Buổi", VerticalContentAlignment = VerticalAlignment.Center };
        if (Application.Current.TryFindResource("ModernTextBox") is Style tbStyle) prefixBox.Style = tbStyle;

        var c1 = BuildLabeled("Lớp / Khóa học (chọn hoặc gõ tên)", classCombo);
        Grid.SetColumn(c1, 0);
        row1.Children.Add(c1);
        var c2 = BuildLabeled("Vai trò", roleCombo);
        Grid.SetColumn(c2, 2);
        row1.Children.Add(c2);
        var c3 = BuildLabeled("Tên buổi / Tiền tố", prefixBox);
        Grid.SetColumn(c3, 4);
        row1.Children.Add(c3);
        host.Children.Add(row1);

        // Row 2: Time range + Duration + 1-click Presets
        var timeGrid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        timeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
        timeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        timeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });
        timeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        timeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var timeBox = new TextBox { Height = 32, Text = "19:00–21:00", HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        var hoursBox = new TextBox { Height = 32, Text = "2", HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        if (Application.Current.TryFindResource("ModernTextBox") is Style tbStyle2)
        {
            timeBox.Style = tbStyle2;
            hoursBox.Style = tbStyle2;
        }

        var syncingTime = false;
        void ApplyTimePreset(string range, string hours)
        {
            syncingTime = true;
            try
            {
                timeBox.Text = range;
                hoursBox.Text = hours;
            }
            finally { syncingTime = false; }
            NotifyChanged();
        }

        timeBox.TextChanged += (_, _) =>
        {
            if (syncingTime) return;
            if (EditableTeacherSessionRow.TryParseTimeRange(timeBox.Text, out var s, out var e))
            {
                var end = e <= s ? e.Add(TimeSpan.FromDays(1)) : e;
                var h = Math.Clamp(Math.Round((decimal)(end - s).TotalHours, 2), 0.25m, 16m);
                syncingTime = true;
                try { hoursBox.Text = h.ToString("0.##", CultureInfo.InvariantCulture); }
                finally { syncingTime = false; }
            }
            NotifyChanged();
        };

        hoursBox.TextChanged += (_, _) =>
        {
            if (syncingTime) return;
            var raw = (hoursBox.Text ?? string.Empty).Trim().Replace(',', '.');
            if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var h) && h > 0m && h <= 16m
                && EditableTeacherSessionRow.TryParseTimeRange(timeBox.Text, out var s, out _))
            {
                var nextEnd = s.Add(TimeSpan.FromHours((double)h));
                var wrappedEnd = TimeSpan.FromMinutes(nextEnd.TotalMinutes % (24 * 60));
                syncingTime = true;
                try { timeBox.Text = $"{s:hh\\:mm}–{wrappedEnd:hh\\:mm}"; }
                finally { syncingTime = false; }
            }
            NotifyChanged();
        };

        var t1 = BuildLabeled("Khung giờ", timeBox);
        Grid.SetColumn(t1, 0);
        timeGrid.Children.Add(t1);
        var t2 = BuildLabeled("Số giờ", hoursBox);
        Grid.SetColumn(t2, 2);
        timeGrid.Children.Add(t2);

        var presetsWrap = new WrapPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 2) };
        foreach (var (lbl, range, h) in new[]
        {
            ("08:30–10:30", "08:30–10:30", "2"),
            ("14:00–16:00", "14:00–16:00", "2"),
            ("18:00–20:00", "18:00–20:00", "2"),
            ("19:00–21:00", "19:00–21:00", "2"),
            ("20:00–22:00", "20:00–22:00", "2"),
            ("1.5h", "", "1.5"),
            ("2.5h", "", "2.5"),
            ("3h", "", "3")
        })
        {
            var chip = CreateChipButton(lbl);
            var rVal = range;
            var hVal = h;
            chip.Click += (_, _) =>
            {
                if (!string.IsNullOrEmpty(rVal))
                    ApplyTimePreset(rVal, hVal);
                else
                    hoursBox.Text = hVal;
            };
            presetsWrap.Children.Add(chip);
        }
        var t3 = BuildLabeled("Chọn nhanh khung giờ / thời lượng", presetsWrap);
        Grid.SetColumn(t3, 4);
        timeGrid.Children.Add(t3);
        host.Children.Add(timeGrid);

        // Row 3A: Batch schedule panel (weekdays + month/count range)
        var batchPanel = new StackPanel { Margin = new Thickness(0, 2, 0, 6) };

        var daysDock = new DockPanel { Margin = new Thickness(0, 0, 0, 8), LastChildFill = false };
        var dayToggles = new Dictionary<DayOfWeek, ToggleButton>();
        var daysLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var dayLbl = new TextBlock
        {
            Text = "Thứ dạy:",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        dayLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        daysLeft.Children.Add(dayLbl);

        var dayOrder = new[]
        {
            DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
            DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday
        };
        foreach (var dow in dayOrder)
        {
            var defaultOn = dow is DayOfWeek.Monday or DayOfWeek.Wednesday or DayOfWeek.Friday;
            var tb = CreateWeekdayToggle(TeacherSessionGenerator.ShortDayLabel(dow), defaultOn);
            tb.Checked += (_, _) => NotifyChanged();
            tb.Unchecked += (_, _) => NotifyChanged();
            dayToggles[dow] = tb;
            daysLeft.Children.Add(tb);
        }
        daysDock.Children.Add(daysLeft);

        var dayPresetWrap = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(dayPresetWrap, Dock.Right);
        void SetDays(params DayOfWeek[] active)
        {
            var set = active.ToHashSet();
            foreach (var kv in dayToggles) kv.Value.IsChecked = set.Contains(kv.Key);
            NotifyChanged();
        }
        var p246 = CreateChipButton("2-4-6"); p246.Click += (_, _) => SetDays(DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday);
        var p357 = CreateChipButton("3-5-7"); p357.Click += (_, _) => SetDays(DayOfWeek.Tuesday, DayOfWeek.Thursday, DayOfWeek.Saturday);
        var pWknd = CreateChipButton("T7-CN"); pWknd.Click += (_, _) => SetDays(DayOfWeek.Saturday, DayOfWeek.Sunday);
        var pAll = CreateChipButton("Cả tuần"); pAll.Click += (_, _) => SetDays(dayOrder);
        dayPresetWrap.Children.Add(p246);
        dayPresetWrap.Children.Add(p357);
        dayPresetWrap.Children.Add(pWknd);
        dayPresetWrap.Children.Add(pAll);
        daysDock.Children.Add(dayPresetWrap);
        batchPanel.Children.Add(daysDock);

        // Range mode: Whole month vs N sessions
        var rangeRow = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        rangeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rangeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        rangeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(128) });
        rangeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        rangeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var scopeStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var byCountRadio = CreateModeRadio("Theo số buổi", true, "BatchScope");
        var byMonthRadio = CreateModeRadio($"Cả tháng T{selectedMonth:MM/yyyy}", false, "BatchScope");
        scopeStack.Children.Add(byCountRadio);
        scopeStack.Children.Add(byMonthRadio);
        Grid.SetColumn(scopeStack, 0);
        rangeRow.Children.Add(scopeStack);

        var startDatePicker = new DatePicker
        {
            SelectedDate = monthFirst,
            Height = 32,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Ngày bắt đầu sinh lịch"
        };
        var sdCol = BuildLabeled("Từ ngày", startDatePicker);
        Grid.SetColumn(sdCol, 2);
        rangeRow.Children.Add(sdCol);

        var countHost = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
        var countBox = new TextBox { Width = 48, Height = 32, Text = "8", HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        if (Application.Current.TryFindResource("ModernTextBox") is Style tbStyle3) countBox.Style = tbStyle3;
        countHost.Children.Add(countBox);
        foreach (var n in new[] { 4, 6, 8, 10, 12, 16 })
        {
            var chip = CreateChipButton($"{n}b");
            var num = n;
            chip.Click += (_, _) =>
            {
                byCountRadio.IsChecked = true;
                countBox.Text = num.ToString(CultureInfo.InvariantCulture);
            };
            countHost.Children.Add(chip);
        }
        var countCol = BuildLabeled("Số buổi sinh", countHost);
        Grid.SetColumn(countCol, 4);
        rangeRow.Children.Add(countCol);

        var endDatePicker = new DatePicker
        {
            SelectedDate = monthLast,
            Height = 32,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Ngày kết thúc sinh lịch"
        };
        var endDateCol = BuildLabeled("Đến ngày", endDatePicker);
        endDateCol.Visibility = Visibility.Collapsed;
        Grid.SetColumn(endDateCol, 4);
        rangeRow.Children.Add(endDateCol);

        batchPanel.Children.Add(rangeRow);
        host.Children.Add(batchPanel);

        // Row 3B: Single session date panel
        var singlePanel = new Grid { Margin = new Thickness(0, 2, 0, 6), Visibility = Visibility.Collapsed };
        singlePanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        singlePanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        singlePanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var singleDatePicker = new DatePicker
        {
            SelectedDate = DateTime.Today.Year == selectedMonth.Year && DateTime.Today.Month == selectedMonth.Month
                ? DateTime.Today
                : monthFirst,
            Height = 32,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        var singleNoteInput = CreateTextBox("Thêm thủ công trên bảng lương", "Ghi chú buổi dạy...");
        var sp1 = BuildLabeled("Ngày dạy", singleDatePicker);
        Grid.SetColumn(sp1, 0);
        singlePanel.Children.Add(sp1);
        var sp2 = BuildLabeled("Ghi chú buổi", singleNoteInput.Container);
        Grid.SetColumn(sp2, 2);
        singlePanel.Children.Add(sp2);
        host.Children.Add(singlePanel);

        // Row 4: Payable mode
        var payableWrap = new WrapPanel { Margin = new Thickness(0, 2, 0, 8) };
        var payAllRadio = CreateModeRadio("Tính công ngay tất cả buổi", true, "PayMode");
        var payPastOnlyRadio = CreateModeRadio("Chỉ tính buổi ≤ hôm nay (buổi tương lai để Dự kiến)", false, "PayMode");
        payableWrap.Children.Add(payAllRadio);
        payableWrap.Children.Add(payPastOnlyRadio);
        host.Children.Add(payableWrap);

        // Row 5: Live Preview Card
        var previewBorder = new Border
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(11, 8, 11, 8),
            BorderThickness = new Thickness(1)
        };
        previewBorder.SetResourceReference(Border.BackgroundProperty, "SurfaceInfoBgBrush");
        previewBorder.SetResourceReference(Border.BorderBrushProperty, "SurfaceInfoBorderBrush");
        var previewStack = new StackPanel();
        var previewHeadline = new TextBlock { FontSize = 12, FontWeight = FontWeights.Bold };
        previewHeadline.SetResourceReference(TextBlock.ForegroundProperty, "SurfaceInfoTextBrush");
        var previewDates = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
        previewDates.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        previewStack.Children.Add(previewHeadline);
        previewStack.Children.Add(previewDates);
        previewBorder.Child = previewStack;
        host.Children.Add(previewBorder);

        bool TryBuildSpec(out TeacherSessionBatchSpec? spec, out string error)
        {
            spec = null;
            error = string.Empty;

            if (!EditableTeacherSessionRow.TryParseTimeRange(timeBox.Text, out var startTod, out _))
            {
                error = "Khung giờ không hợp lệ (ví dụ: 19:00–21:00).";
                return false;
            }
            var rawH = (hoursBox.Text ?? string.Empty).Trim().Replace(',', '.');
            if (!decimal.TryParse(rawH, NumberStyles.Number, CultureInfo.InvariantCulture, out var hours) || hours is <= 0m or > 16m)
            {
                error = "Số giờ mỗi buổi phải từ 0,25 đến 16 giờ.";
                return false;
            }

            var classText = (classCombo.Text ?? string.Empty).Trim();
            var matchedClass = allClassOptions.FirstOrDefault(x =>
                string.Equals(x.Title, classText, StringComparison.OrdinalIgnoreCase));
            var classLmsId = matchedClass?.ClassLmsId ?? 0;
            var classTitle = string.IsNullOrWhiteSpace(classText) ? "Lớp dạy bổ sung" : classText;
            var courseTitle = matchedClass?.CourseTitle;
            var roleTag = (roleCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "lead";
            var prefix = string.IsNullOrWhiteSpace(prefixBox.Text) ? "Buổi" : prefixBox.Text.Trim();
            var payMode = payAllRadio.IsChecked == true
                ? GeneratedSessionPayableMode.AllPayable
                : GeneratedSessionPayableMode.PastAndTodayOnly;

            if (isSingleMode())
            {
                var date = singleDatePicker.SelectedDate ?? DateTime.Today;
                spec = new TeacherSessionBatchSpec(
                    ClassLmsId: classLmsId,
                    ClassTitle: classTitle,
                    CourseTitle: courseTitle,
                    SessionTitlePrefix: prefix,
                    StartIndex: initialStartIndex,
                    TeachingRole: roleTag,
                    StartDate: date,
                    EndDate: date,
                    SessionCount: 1,
                    UseDateRange: false,
                    Weekdays: [date.DayOfWeek],
                    StartTimeOfDay: startTod,
                    DurationHours: hours,
                    HourlyRate: getRate(),
                    PayableMode: payMode,
                    Note: singleNoteInput.TextBox.Text);
                return true;
            }

            var activeDays = dayToggles.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();
            if (activeDays.Count == 0)
            {
                error = "Vui lòng chọn ít nhất 1 thứ trong tuần (T2–CN).";
                return false;
            }

            var start = startDatePicker.SelectedDate ?? monthFirst;
            if (byMonthRadio.IsChecked == true)
            {
                var end = endDatePicker.SelectedDate ?? monthLast;
                if (end < start)
                {
                    error = "Ngày kết thúc phải lớn hơn hoặc bằng ngày bắt đầu.";
                    return false;
                }
                spec = new TeacherSessionBatchSpec(
                    ClassLmsId: classLmsId,
                    ClassTitle: classTitle,
                    CourseTitle: courseTitle,
                    SessionTitlePrefix: prefix,
                    StartIndex: initialStartIndex,
                    TeachingRole: roleTag,
                    StartDate: start,
                    EndDate: end,
                    SessionCount: 0,
                    UseDateRange: true,
                    Weekdays: activeDays,
                    StartTimeOfDay: startTod,
                    DurationHours: hours,
                    HourlyRate: getRate(),
                    PayableMode: payMode,
                    Note: "Sinh lịch nhanh trên bảng lương");
                return true;
            }

            if (!int.TryParse(countBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
                || count < 1 || count > TeacherSessionGenerator.MaxSessionsPerBatch)
            {
                error = $"Số buổi sinh phải từ 1 đến {TeacherSessionGenerator.MaxSessionsPerBatch}.";
                return false;
            }

            spec = new TeacherSessionBatchSpec(
                ClassLmsId: classLmsId,
                ClassTitle: classTitle,
                CourseTitle: courseTitle,
                SessionTitlePrefix: prefix,
                StartIndex: initialStartIndex,
                TeachingRole: roleTag,
                StartDate: start,
                EndDate: null,
                SessionCount: count,
                UseDateRange: false,
                Weekdays: activeDays,
                StartTimeOfDay: startTod,
                DurationHours: hours,
                HourlyRate: getRate(),
                PayableMode: payMode,
                Note: "Sinh lịch nhanh trên bảng lương");
            return true;
        }

        IReadOnlyList<GeneratedTeacherSession> BuildPreview()
        {
            if (isEmptyMode()) return [];
            if (!TryBuildSpec(out var spec, out var err) || spec is null)
            {
                previewHeadline.Text = $"⚠ {err}";
                previewDates.Text = string.Empty;
                return [];
            }

            var list = TeacherSessionGenerator.Generate(spec);
            if (list.Count == 0)
            {
                previewHeadline.Text = "⚠ Không có ngày nào khớp thứ đã chọn trong khoảng ngày này.";
                previewDates.Text = "Hãy mở rộng khoảng ngày hoặc chọn thêm thứ trong tuần.";
                return list;
            }

            var payableCount = list.Count(x => x.IsPayable);
            var totalHours = list.Sum(x => x.DurationHours);
            var totalEarned = list.Sum(x => x.EstimatedAmount);
            var totalProjected = list.Sum(x => x.ProjectedAmount);

            previewHeadline.Text = payableCount == list.Count
                ? $"✓ Sẽ tạo {list.Count} buổi · {totalHours:0.##} giờ · Tạm tính: {FormatMoney(totalEarned)} đ"
                : $"✓ Sẽ tạo {list.Count} buổi ({payableCount} tính công · {list.Count - payableCount} dự kiến) · Tính ngay: {FormatMoney(totalEarned)} đ / Tổng: {FormatMoney(totalProjected)} đ";

            var samples = list.Take(8).Select(s =>
                $"{TeacherSessionGenerator.ShortDayLabel(s.LocalStart.DayOfWeek)} {s.LocalStart:dd/MM} ({s.LocalStart:HH:mm}–{s.LocalEnd:HH:mm})");
            var more = list.Count > 8 ? $" … (+{list.Count - 8} buổi)" : string.Empty;
            previewDates.Text = string.Join("  ·  ", samples) + more;
            return list;
        }

        void RefreshMode()
        {
            var single = isSingleMode();
            batchPanel.Visibility = single ? Visibility.Collapsed : Visibility.Visible;
            singlePanel.Visibility = single ? Visibility.Visible : Visibility.Collapsed;
            var useRange = byMonthRadio.IsChecked == true;
            countCol.Visibility = useRange ? Visibility.Collapsed : Visibility.Visible;
            endDateCol.Visibility = useRange ? Visibility.Visible : Visibility.Collapsed;
            if (useRange)
            {
                startDatePicker.SelectedDate = monthFirst;
                endDatePicker.SelectedDate = monthLast;
            }
        }

        byCountRadio.Checked += (_, _) => { RefreshMode(); NotifyChanged(); };
        byMonthRadio.Checked += (_, _) => { RefreshMode(); NotifyChanged(); };
        startDatePicker.SelectedDateChanged += (_, _) => NotifyChanged();
        endDatePicker.SelectedDateChanged += (_, _) => NotifyChanged();
        singleDatePicker.SelectedDateChanged += (_, _) => NotifyChanged();
        countBox.TextChanged += (_, _) => NotifyChanged();
        prefixBox.TextChanged += (_, _) => NotifyChanged();
        classCombo.SelectionChanged += (_, _) => NotifyChanged();
        classCombo.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => NotifyChanged()));
        payAllRadio.Checked += (_, _) => NotifyChanged();
        payPastOnlyRadio.Checked += (_, _) => NotifyChanged();

        controller = new SessionBuilderController
        {
            GeneratePreview = BuildPreview,
            RefreshModeVisibility = RefreshMode,
            TryValidateAndBuild = (out IReadOnlyList<GeneratedTeacherSession> sessions, out string error) =>
            {
                sessions = [];
                if (!TryBuildSpec(out var spec, out error) || spec is null)
                    return false;
                sessions = TeacherSessionGenerator.Generate(spec);
                if (sessions.Count == 0)
                {
                    error = "Không có buổi dạy nào khớp với thứ và khoảng ngày đã chọn.";
                    return false;
                }
                return true;
            }
        };

        RefreshMode();
        BuildPreview();
        return controller;
    }
}
