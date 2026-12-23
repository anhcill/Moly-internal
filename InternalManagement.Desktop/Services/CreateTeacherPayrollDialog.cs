using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using InternalManagement.Desktop.Views;

namespace InternalManagement.Desktop.Services;

public sealed record CreateTeacherPayrollDialogResult(
    Guid EmployeeId,
    string TeacherName,
    decimal HourlyRate,
    decimal BonusAmount,
    decimal DeductionAmount,
    string? SettlementNotes,
    IReadOnlyList<GeneratedTeacherSession> GeneratedSessions,
    bool OpenFullEditorAfterCreate);

public sealed record ClassSuggestionOption(long ClassLmsId, string Title, string? CourseTitle = null)
{
    public override string ToString() => Title;
}

public static partial class CreateTeacherPayrollDialog
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public static bool TryShowCreatePayroll(
        Window owner,
        IReadOnlyList<TeacherPayrollCandidate> candidates,
        IReadOnlyList<ClassSuggestionOption> classSuggestions,
        DateTime selectedMonth,
        out CreateTeacherPayrollDialogResult? result,
        Guid? preselectedEmployeeId = null)
    {
        result = null;
        if (candidates.Count == 0)
        {
            MessageBox.Show(owner, "Chưa có hồ sơ giáo viên/nhân sự nào đang hoạt động trong hệ thống.", "Chưa có nhân sự", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        CreateTeacherPayrollDialogResult? submitted = null;

        var dialog = new Window
        {
            Owner = owner,
            Title = "Tạo Bảng Lương Giáo Viên Thủ Công",
            Width = 760,
            MinWidth = 680,
            Height = Math.Min(760, Math.Max(580, SystemParameters.WorkArea.Height - 40)),
            ResizeMode = ResizeMode.CanResizeWithGrip,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };

        var root = new StackPanel();

        // ── SECTION 1: TEACHER PICKER & BASE RATE ──
        var teacherCard = DialogChrome.CreateSectionCard(
            root,
            "1. Chọn giáo viên từ hệ thống & đơn giá chuẩn",
            "Ưu tiên hiển thị giáo viên chưa có bảng lương ở đầu danh sách. Tự động lấy sẵn đơn giá & thông tin hồ sơ.");

        var searchAndPick = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        searchAndPick.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(195) });
        searchAndPick.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        searchAndPick.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var searchBox = CreateTextBox(string.Empty, "Tìm tên, mã NV, chức vụ...");
        Grid.SetColumn(searchBox.Container, 0);
        searchAndPick.Children.Add(searchBox.Container);

        var teacherCombo = new ComboBox
        {
            Height = 34,
            VerticalContentAlignment = VerticalAlignment.Center,
            DisplayMemberPath = nameof(TeacherPayrollCandidate.DisplayLabel),
            ItemsSource = candidates
        };
        var initialTeacher = preselectedEmployeeId.HasValue
            ? candidates.FirstOrDefault(c => c.EmployeeId == preselectedEmployeeId.Value) ?? candidates[0]
            : candidates[0];
        teacherCombo.SelectedItem = initialTeacher;
        Grid.SetColumn(teacherCombo, 2);
        searchAndPick.Children.Add(teacherCombo);
        teacherCard.Children.Add(searchAndPick);

        var teacherMetaBanner = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(0, 0, 0, 10),
            BorderThickness = new Thickness(1)
        };
        teacherMetaBanner.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        teacherMetaBanner.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");
        var teacherMetaText = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
        teacherMetaText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        teacherMetaBanner.Child = teacherMetaText;
        teacherCard.Children.Add(teacherMetaBanner);

        // Hourly rate + 1-click chips
        var rateRow = new DockPanel { LastChildFill = false };
        var rateLabel = new TextBlock
        {
            Text = "Đơn giá / giờ (VNĐ):",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        rateLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextDarkBrush");
        rateRow.Children.Add(rateLabel);

        var rateBox = new TextBox
        {
            Width = 128,
            Height = 32,
            HorizontalContentAlignment = HorizontalAlignment.Right,
            FontWeight = FontWeights.Bold,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        if (Application.Current.TryFindResource("ModernTextBox") is Style tbStyle) rateBox.Style = tbStyle;
        PromptDialog.AttachCurrencyFormatting(rateBox);
        rateRow.Children.Add(rateBox);

        var rateChips = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var preset in new[] { 150_000m, 200_000m, 250_000m, 300_000m, 350_000m, 400_000m })
        {
            var chip = CreateChipButton($"{preset / 1000m:0}k");
            var val = preset;
            chip.Click += (_, _) => rateBox.Text = FormatMoney(val);
            rateChips.Children.Add(chip);
        }
        rateRow.Children.Add(rateChips);
        teacherCard.Children.Add(rateRow);

        // ── SECTION 2: SMART SESSION BUILDER ──
        var sessionSection = DialogChrome.CreateSectionCard(
            root,
            "2. Khởi tạo buổi dạy thông minh (ít nhập nhất)",
            "Chọn sinh hàng loạt theo lịch tuần, tạo nhanh 1 buổi, hoặc tạo bảng trống để tự nhập bên trong Bảng lương Full.");

        var modePanel = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        var modeBatchRadio = CreateModeRadio("Sinh nhanh nhiều buổi theo lịch tuần", true);
        var modeSingleRadio = CreateModeRadio("Tạo 1 buổi lẻ", false);
        var modeEmptyRadio = CreateModeRadio("Tạo bảng trống (0 buổi)", false);
        modePanel.Children.Add(modeBatchRadio);
        modePanel.Children.Add(modeSingleRadio);
        modePanel.Children.Add(modeEmptyRadio);
        sessionSection.Children.Add(modePanel);

        var sessionBuilderHost = new StackPanel();
        var builder = BuildSessionBuilderPanel(
            sessionBuilderHost,
            classSuggestions,
            selectedMonth,
            initialStartIndex: 1,
            getRate: () => ParseMoneyOrZero(rateBox.Text),
            isSingleMode: () => modeSingleRadio.IsChecked == true,
            isEmptyMode: () => modeEmptyRadio.IsChecked == true);
        sessionSection.Children.Add(sessionBuilderHost);

        // ── SECTION 3: OPTIONAL ADJUSTMENTS & OPEN FULL EDITOR ──
        var extraCard = DialogChrome.CreateSectionCard(
            root,
            "3. Thưởng / Khấu trừ & Ghi chú (tùy chọn)",
            null);

        var extraGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        extraGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        extraGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        extraGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        extraGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        extraGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var bonusBox = CreateMoneyInput("0");
        var deductionBox = CreateMoneyInput("0");
        var notesInput = CreateTextBox(string.Empty, "VD: Quên nhập lịch trên LMS, dạy kèm ngoài giờ...");

        var bCol = BuildLabeled("Thưởng (+)", bonusBox);
        Grid.SetColumn(bCol, 0);
        extraGrid.Children.Add(bCol);
        var dCol = BuildLabeled("Khấu trừ (−)", deductionBox);
        Grid.SetColumn(dCol, 2);
        extraGrid.Children.Add(dCol);
        var nCol = BuildLabeled("Ghi chú bảng lương", notesInput.Container);
        Grid.SetColumn(nCol, 4);
        extraGrid.Children.Add(nCol);
        extraCard.Children.Add(extraGrid);

        var openEditorCheck = new CheckBox
        {
            Content = "Mở ngay cửa sổ 'Bảng lương Full' sau khi tạo để chỉnh chi tiết, in phiếu A4 hoặc chuyển lương",
            IsChecked = true,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold
        };
        openEditorCheck.SetResourceReference(CheckBox.ForegroundProperty, "TextDarkBrush");
        extraCard.Children.Add(openEditorCheck);

        // ── FOOTER ──
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = new Button { Content = "Hủy", Width = 92, Height = 36, IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        var okBtn = new Button { Content = "✓ Tạo bảng lương", MinWidth = 190, Padding = new Thickness(16, 0, 16, 0), Height = 36, IsDefault = true };
        if (Application.Current.TryFindResource("OutlineButton") is Style outlineStyle) cancelBtn.Style = outlineStyle;
        if (Application.Current.TryFindResource("PrimaryGradientButton") is Style primaryStyle) okBtn.Style = primaryStyle;
        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(okBtn);

        void RefreshPreviewAndButton()
        {
            var emptyMode = modeEmptyRadio.IsChecked == true;
            sessionBuilderHost.Visibility = emptyMode ? Visibility.Collapsed : Visibility.Visible;
            var sessions = emptyMode ? Array.Empty<GeneratedTeacherSession>() : builder.GeneratePreview();
            var bonus = ParseMoneyOrZero(bonusBox.Text);
            var deduction = ParseMoneyOrZero(deductionBox.Text);
            var total = Math.Max(0m, sessions.Sum(s => s.EstimatedAmount) + bonus - deduction);
            var sel = teacherCombo.SelectedItem as TeacherPayrollCandidate;
            var actionWord = sel?.HasExistingPayroll == true ? "Cập nhật & thêm buổi" : "Tạo bảng lương";
            okBtn.Content = sessions.Count > 0
                ? $"✓ {actionWord} ({sessions.Count}b · {FormatMoney(total)} đ)"
                : $"✓ {actionWord}";
        }

        void UpdateSelectedTeacherMeta()
        {
            if (teacherCombo.SelectedItem is not TeacherPayrollCandidate c) return;
            var parts = new List<string> { $"Mã NV: {(string.IsNullOrWhiteSpace(c.EmployeeCode) ? "—" : c.EmployeeCode)}" };
            if (!string.IsNullOrWhiteSpace(c.Position)) parts.Add($"Chức vụ: {c.Position}");
            if (!string.IsNullOrWhiteSpace(c.Email)) parts.Add($"Email: {c.Email}");
            if (!string.IsNullOrWhiteSpace(c.Phone)) parts.Add($"SĐT: {c.Phone}");
            if (!string.IsNullOrWhiteSpace(c.BankHint)) parts.Add($"TK: {c.BankHint}");
            var prefix = c.HasExistingPayroll
                ? "ℹ Giáo viên đã có bảng lương — các buổi tạo mới sẽ được cộng dồn vào bảng lương hiện tại.\n"
                : "✓ Giáo viên chưa có dữ liệu dạy — hệ thống sẽ khởi tạo bảng lương thủ công mới ngay.\n";
            teacherMetaText.Text = prefix + string.Join(" · ", parts);
            rateBox.Text = FormatMoney(c.SuggestedHourlyRate);
            RefreshPreviewAndButton();
        }

        searchBox.TextBox.TextChanged += (_, _) =>
        {
            var q = searchBox.TextBox.Text?.Trim() ?? string.Empty;
            var current = teacherCombo.SelectedItem as TeacherPayrollCandidate;
            var filtered = string.IsNullOrWhiteSpace(q)
                ? candidates
                : candidates.Where(c =>
                    c.FullName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    c.EmployeeCode.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    (c.Position?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    c.Email.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
            teacherCombo.ItemsSource = filtered;
            if (current is not null && filtered.Contains(current))
                teacherCombo.SelectedItem = current;
            else
                teacherCombo.SelectedItem = filtered.FirstOrDefault();
        };

        teacherCombo.SelectionChanged += (_, _) => UpdateSelectedTeacherMeta();
        rateBox.TextChanged += (_, _) => RefreshPreviewAndButton();
        bonusBox.TextChanged += (_, _) => RefreshPreviewAndButton();
        deductionBox.TextChanged += (_, _) => RefreshPreviewAndButton();
        builder.Changed += RefreshPreviewAndButton;
        modeBatchRadio.Checked += (_, _) => { builder.RefreshModeVisibility(); RefreshPreviewAndButton(); };
        modeSingleRadio.Checked += (_, _) => { builder.RefreshModeVisibility(); RefreshPreviewAndButton(); };
        modeEmptyRadio.Checked += (_, _) => RefreshPreviewAndButton();

        okBtn.Click += (_, _) =>
        {
            if (teacherCombo.SelectedItem is not TeacherPayrollCandidate selected)
            {
                MessageBox.Show(dialog, "Vui lòng chọn một giáo viên từ danh sách.", "Thiếu thông tin", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!PromptDialog.TryParseVnd(rateBox.Text, 0m, 100_000_000m, out var rate))
            {
                MessageBox.Show(dialog, "Đơn giá giờ không hợp lệ.", "Kiểm tra số liệu", MessageBoxButton.OK, MessageBoxImage.Warning);
                rateBox.Focus();
                return;
            }
            if (!PromptDialog.TryParseVnd(bonusBox.Text, 0m, 500_000_000m, out var bonus) ||
                !PromptDialog.TryParseVnd(deductionBox.Text, 0m, 500_000_000m, out var deduction))
            {
                MessageBox.Show(dialog, "Thưởng hoặc khấu trừ không hợp lệ.", "Kiểm tra số liệu", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            IReadOnlyList<GeneratedTeacherSession> sessions = [];
            if (modeEmptyRadio.IsChecked != true)
            {
                if (!builder.TryValidateAndBuild(out sessions, out var error))
                {
                    MessageBox.Show(dialog, error, "Kiểm tra lịch dạy", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }

            submitted = new CreateTeacherPayrollDialogResult(
                EmployeeId: selected.EmployeeId,
                TeacherName: selected.FullName,
                HourlyRate: rate,
                BonusAmount: bonus,
                DeductionAmount: deduction,
                SettlementNotes: string.IsNullOrWhiteSpace(notesInput.TextBox.Text) ? null : notesInput.TextBox.Text.Trim(),
                GeneratedSessions: sessions,
                OpenFullEditorAfterCreate: openEditorCheck.IsChecked == true);
            dialog.DialogResult = true;
        };

        UpdateSelectedTeacherMeta();

        DialogChrome.BuildModalShell(
            dialog,
            "Tạo Bảng Lương Giáo Viên",
            "Chọn giáo viên trong hệ thống và sinh nhanh các buổi dạy theo lịch tuần chỉ với vài cú bấm.",
            "\uE710",
            root,
            buttons);

        var accepted = dialog.ShowDialog() == true && submitted is not null;
        result = submitted;
        return accepted;
    }

    public static bool TryShowBatchSessionGenerator(
        Window owner,
        string teacherName,
        decimal defaultHourlyRate,
        IReadOnlyList<ClassSuggestionOption> classSuggestions,
        DateTime selectedMonth,
        int suggestedStartIndex,
        out IReadOnlyList<GeneratedTeacherSession> generatedSessions)
    {
        generatedSessions = [];
        IReadOnlyList<GeneratedTeacherSession>? submitted = null;

        var dialog = new Window
        {
            Owner = owner,
            Title = $"Sinh nhanh nhiều buổi dạy · {teacherName}",
            Width = 710,
            MinWidth = 640,
            SizeToContent = SizeToContent.Height,
            MaxHeight = Math.Max(560, SystemParameters.WorkArea.Height - 40),
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };

        var root = new StackPanel();

        var rateCard = new Border
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 10),
            BorderThickness = new Thickness(1)
        };
        rateCard.SetResourceReference(Border.BackgroundProperty, "CardAltBgBrush");
        rateCard.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");

        var rateDock = new DockPanel { LastChildFill = false };
        var rateLbl = new TextBlock
        {
            Text = "Đơn giá / giờ cho đợt sinh này:",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        rateLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextDarkBrush");
        rateDock.Children.Add(rateLbl);

        var rateBox = CreateMoneyInput(FormatMoney(defaultHourlyRate > 0m ? defaultHourlyRate : 200_000m));
        rateBox.Width = 126;
        rateBox.Margin = new Thickness(0, 0, 8, 0);
        rateDock.Children.Add(rateBox);

        var rateChips = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var preset in new[] { 150_000m, 200_000m, 250_000m, 300_000m, 400_000m })
        {
            var chip = CreateChipButton($"{preset / 1000m:0}k");
            var v = preset;
            chip.Click += (_, _) => rateBox.Text = FormatMoney(v);
            rateChips.Children.Add(chip);
        }
        rateDock.Children.Add(rateChips);
        rateCard.Child = rateDock;
        root.Children.Add(rateCard);

        var builderHost = new StackPanel();
        var builder = BuildSessionBuilderPanel(
            builderHost,
            classSuggestions,
            selectedMonth,
            initialStartIndex: Math.Max(1, suggestedStartIndex),
            getRate: () => ParseMoneyOrZero(rateBox.Text),
            isSingleMode: () => false,
            isEmptyMode: () => false);
        root.Children.Add(builderHost);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = new Button { Content = "Hủy", Width = 92, Height = 36, IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        var okBtn = new Button { Content = "✓ Thêm vào bảng lương", MinWidth = 195, Padding = new Thickness(16, 0, 16, 0), Height = 36, IsDefault = true };
        if (Application.Current.TryFindResource("OutlineButton") is Style outlineStyle) cancelBtn.Style = outlineStyle;
        if (Application.Current.TryFindResource("PrimaryGradientButton") is Style primaryStyle) okBtn.Style = primaryStyle;
        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(okBtn);

        void UpdateButtonLabel()
        {
            var preview = builder.GeneratePreview();
            var total = preview.Sum(x => x.EstimatedAmount);
            okBtn.Content = preview.Count > 0
                ? $"✓ Thêm {preview.Count} buổi ({FormatMoney(total)} đ)"
                : "✓ Thêm vào bảng lương";
        }

        rateBox.TextChanged += (_, _) => UpdateButtonLabel();
        builder.Changed += UpdateButtonLabel;
        UpdateButtonLabel();

        okBtn.Click += (_, _) =>
        {
            if (!PromptDialog.TryParseVnd(rateBox.Text, 0m, 100_000_000m, out _))
            {
                MessageBox.Show(dialog, "Đơn giá giờ không hợp lệ.", "Kiểm tra số liệu", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!builder.TryValidateAndBuild(out var sessions, out var error))
            {
                MessageBox.Show(dialog, error, "Kiểm tra lịch dạy", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            submitted = sessions;
            dialog.DialogResult = true;
        };

        DialogChrome.BuildModalShell(
            dialog,
            $"Sinh nhanh nhiều buổi · {teacherName}",
            "Chọn thứ trong tuần, khung giờ và số buổi (hoặc cả tháng) — các buổi sinh ra có thể sửa trực tiếp trước khi bấm Lưu.",
            "\uE787",
            root,
            buttons);

        var accepted = dialog.ShowDialog() == true && submitted is { Count: > 0 };
        generatedSessions = submitted ?? [];
        return accepted;
    }

    private static RadioButton CreateModeRadio(string text, bool isChecked, string group = "CreatePayrollMode")
    {
        var rb = new RadioButton
        {
            Content = text,
            GroupName = group,
            IsChecked = isChecked,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 14, 4),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        rb.SetResourceReference(RadioButton.ForegroundProperty, "TextDarkBrush");
        return rb;
    }

    private static ToggleButton CreateWeekdayToggle(string label, bool isChecked)
    {
        var tb = new ToggleButton
        {
            Content = label,
            IsChecked = isChecked,
            Width = 36,
            Height = 28,
            Margin = new Thickness(0, 0, 4, 0),
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Cursor = Cursors.Hand
        };
        void SyncVisual()
        {
            if (tb.IsChecked == true)
            {
                tb.Background = new SolidColorBrush(Color.FromRgb(37, 99, 235));
                tb.BorderBrush = new SolidColorBrush(Color.FromRgb(29, 78, 216));
                tb.Foreground = Brushes.White;
            }
            else
            {
                tb.SetResourceReference(Control.BackgroundProperty, "CardBgBrush");
                tb.SetResourceReference(Control.BorderBrushProperty, "BorderMediumBrush");
                tb.SetResourceReference(Control.ForegroundProperty, "TextMutedBrush");
            }
        }
        tb.Checked += (_, _) => SyncVisual();
        tb.Unchecked += (_, _) => SyncVisual();
        SyncVisual();
        return tb;
    }

    private static Button CreateChipButton(string label)
    {
        var btn = new Button
        {
            Content = label,
            Height = 26,
            Padding = new Thickness(8, 0, 8, 0),
            Margin = new Thickness(0, 0, 4, 2),
            FontSize = 10.5,
            Cursor = Cursors.Hand
        };
        if (Application.Current.TryFindResource("OutlineButton") is Style st) btn.Style = st;
        return btn;
    }

    private static TextBox CreateMoneyInput(string initial)
    {
        var tb = new TextBox
        {
            Text = initial,
            Height = 32,
            HorizontalContentAlignment = HorizontalAlignment.Right,
            FontWeight = FontWeights.SemiBold,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        if (Application.Current.TryFindResource("ModernTextBox") is Style st) tb.Style = st;
        PromptDialog.AttachCurrencyFormatting(tb);
        return tb;
    }

    private static (Grid Container, TextBox TextBox) CreateTextBox(string initial, string placeholder)
    {
        var grid = new Grid { Height = 34 };
        var tb = new TextBox
        {
            Text = initial,
            Height = 34,
            Padding = new Thickness(10, 0, 10, 0),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        if (Application.Current.TryFindResource("ModernTextBox") is Style st) tb.Style = st;
        var ph = new TextBlock
        {
            Text = placeholder,
            FontSize = 11.5,
            Margin = new Thickness(11, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Visibility = string.IsNullOrWhiteSpace(initial) ? Visibility.Visible : Visibility.Collapsed
        };
        ph.SetResourceReference(TextBlock.ForegroundProperty, "TextSubtleBrush");
        tb.TextChanged += (_, _) => ph.Visibility = string.IsNullOrWhiteSpace(tb.Text) ? Visibility.Visible : Visibility.Collapsed;
        grid.Children.Add(tb);
        grid.Children.Add(ph);
        return (grid, tb);
    }

    private static StackPanel BuildLabeled(string label, UIElement control)
    {
        var stack = new StackPanel();
        var tb = new TextBlock
        {
            Text = label,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 3)
        };
        tb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        stack.Children.Add(tb);
        stack.Children.Add(control);
        return stack;
    }

    private static decimal ParseMoneyOrZero(string? raw)
        => PromptDialog.TryParseVnd(raw, 0m, 500_000_000m, out var val) ? val : 0m;

    private static string FormatMoney(decimal value)
        => string.Format(Vi, "{0:N0}", Math.Round(value, 0));
}
