using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace InternalManagement.Desktop.Services;

public sealed record CscaCourseDialogResult(
    string Title,
    decimal Price,
    string Description,
    string Status,
    string? Slug);

public static class CscaCourseDialog
{
    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");
    private const string NoBatchValue = "";

    public static bool TryShowCreate(
        Window owner,
        IReadOnlyList<ApiClient.CourseItem> existingCourses,
        out CscaCourseDialogResult? result)
    {
        return TryShowCore(
            owner,
            isEdit: false,
            title: "Tạo khóa học mới",
            subtitle: "Chọn loại khóa, môn học và đợt (tháng/năm) — hệ thống tự tạo tên khóa, mô tả và gợi ý học phí.",
            existingCourses: existingCourses,
            existing: null,
            out result);
    }

    public static bool TryShowEdit(
        Window owner,
        IReadOnlyList<ApiClient.CourseItem> existingCourses,
        ApiClient.CourseItem existing,
        out CscaCourseDialogResult? result)
    {
        return TryShowCore(
            owner,
            isEdit: true,
            title: $"Sửa khóa học — {existing.Title}",
            subtitle: "Có thể dùng bộ chọn nhanh để chuẩn hóa tên khóa học hoặc chỉnh sửa trực tiếp.",
            existingCourses: existingCourses,
            existing: existing,
            out result);
    }

    private static bool TryShowCore(
        Window owner,
        bool isEdit,
        string title,
        string subtitle,
        IReadOnlyList<ApiClient.CourseItem> existingCourses,
        ApiClient.CourseItem? existing,
        out CscaCourseDialogResult? result)
    {
        result = null;
        CscaCourseDialogResult? submitted = null;

        var dialog = new Window
        {
            Owner = owner,
            Title = title,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 680,
            MinWidth = 580,
            Height = Math.Min(isEdit ? 660 : 590, Math.Max(480, SystemParameters.WorkArea.Height - 40)),
            MaxHeight = Math.Max(520, SystemParameters.WorkArea.Height - 32),
            ResizeMode = ResizeMode.CanResizeWithGrip,
            ShowInTaskbar = false
        };

        var root = new StackPanel();

        // ── Quick Builder Row (Kind + Subject + Batch) ──
        var builderGrid = new Grid();
        builderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        builderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        builderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        builderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        builderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var initialKind = isEdit ? CscaCatalogHelper.InferCourseKind(existing!.Title) : "LIVE";
        var kindCombo = CreateCombo(new[]
        {
            new PromptOption("LIVE", "Khóa Live CSCA"),
            new PromptOption("RECORD", "Khóa Record CSCA"),
            new PromptOption("TRIAL", "Khóa Học thử (0 đ)"),
            new PromptOption("COMBO", "Combo / Tổng hợp")
        }, initialKind);
        Grid.SetColumn(kindCombo, 0);

        var subjectOptions = new[] { new PromptOption(CscaCatalogHelper.SubjectAll, "Tổng hợp nhiều môn") }
            .Concat(CscaCatalogHelper.CanonicalSubjects.Select(s => new PromptOption(s.Code, s.Label)))
            .ToArray();
        var initialSubject = isEdit
            ? CscaCatalogHelper.InferSubjectCode(existing!.Title) ?? CscaCatalogHelper.SubjectAll
            : CscaCatalogHelper.SubjectMath;
        var subjectCombo = CreateCombo(subjectOptions, initialSubject);

        var initialBatch = isEdit
            ? (CscaCatalogHelper.TryParseBatchMonth(existing!.Title, out var ey, out var em)
                ? CscaCatalogHelper.FormatBatch(ey, em)
                : NoBatchValue)
            : CscaCatalogHelper.GetDefaultBatch();
        var batchOptions = new[] { new PromptOption(NoBatchValue, "Không gắn đợt (dùng chung)") }
            .Concat(CscaCatalogHelper.BuildBatchOptions(currentBatch: string.IsNullOrWhiteSpace(initialBatch) ? null : initialBatch)
                .Select(b => new PromptOption(b, b)))
            .ToArray();
        var batchCombo = CreateCombo(batchOptions, initialBatch);

        var kindCell = BuildLabeled("Loại khóa học", kindCombo);
        var subjectCell = BuildLabeled("Môn học", subjectCombo);
        var batchCell = BuildLabeled("Đợt (Tháng / Năm)", batchCombo);
        Grid.SetColumn(kindCell, 0);
        Grid.SetColumn(subjectCell, 2);
        Grid.SetColumn(batchCell, 4);
        builderGrid.Children.Add(kindCell);
        builderGrid.Children.Add(subjectCell);
        builderGrid.Children.Add(batchCell);
        root.Children.Add(builderGrid);

        // ── Auto-generated Course Title + Reset Button ──
        var titleBox = CreateTextBox(existing?.Title ?? string.Empty);
        var autoTitleBtn = new Button
        {
            Content = "↻ Tự tạo tên",
            Height = 34,
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(8, 0, 0, 10),
            ToolTip = "Tự động đặt tên & mô tả theo Loại khóa + Môn học + Đợt"
        };
        if (Application.Current.TryFindResource("OutlineButton") is Style outlineStyle)
            autoTitleBtn.Style = outlineStyle;

        var titleRow = new Grid();
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(titleBox, 0);
        Grid.SetColumn(autoTitleBtn, 1);
        titleRow.Children.Add(titleBox);
        titleRow.Children.Add(autoTitleBtn);
        root.Children.Add(BuildLabeled("Tên khóa học (tự động sinh — có thể sửa lại) *", titleRow));

        // ── Price + Quick Price Presets ──
        var initialPrice = isEdit ? existing!.Price : SuggestCoursePrice(existingCourses, initialKind, initialSubject);
        var priceBox = CreateMoneyTextBox(initialPrice);
        root.Children.Add(BuildLabeled("Học phí tham chiếu (VND) *", priceBox));

        var presetWrap = new WrapPanel { Margin = new Thickness(0, -4, 0, 12) };
        var presetLabel = new TextBlock
        {
            Text = "Chọn nhanh:",
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 4)
        };
        presetLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        presetWrap.Children.Add(presetLabel);

        var presetValues = new decimal[] { 0m, 1_500_000m, 2_000_000m, 2_500_000m, 3_000_000m, 5_000_000m }
            .Concat(existingCourses.Select(c => c.Price).Where(p => p > 0))
            .Distinct()
            .OrderBy(p => p)
            .Take(7)
            .ToArray();

        var userEditedTitle = isEdit;
        var userEditedDesc = isEdit;
        var userEditedPrice = isEdit;
        var suppressEvents = false;

        foreach (var preset in presetValues)
        {
            var chip = new Button
            {
                Content = preset == 0 ? "0 đ (Miễn phí)" : $"{preset:N0} đ",
                Height = 26,
                Padding = new Thickness(9, 0, 9, 0),
                Margin = new Thickness(0, 0, 6, 4),
                FontSize = 11
            };
            if (Application.Current.TryFindResource("OutlineButton") is Style chipStyle)
                chip.Style = chipStyle;
            var captured = preset;
            chip.Click += (_, _) =>
            {
                userEditedPrice = true;
                suppressEvents = true;
                try { priceBox.Text = captured > 0 ? captured.ToString("N0", ViCulture) : "0"; }
                finally { suppressEvents = false; }
            };
            presetWrap.Children.Add(chip);
        }
        root.Children.Add(presetWrap);

        // ── Description (auto-filled) ──
        var descBox = new TextBox
        {
            Text = existing?.Description ?? string.Empty,
            Height = 76,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(0, 0, 0, 10)
        };
        if (Application.Current.TryFindResource("ModernTextBox") is Style tbStyle) descBox.Style = tbStyle;
        root.Children.Add(BuildLabeled("Mô tả khóa học (tự động điền sẵn — tùy chọn)", descBox));

        // ── Edit-only Slug & Status ──
        TextBox? slugBox = null;
        ComboBox? statusCombo = null;
        if (isEdit)
        {
            var editGrid = new Grid();
            editGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            editGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            editGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            slugBox = CreateTextBox(existing!.Slug ?? string.Empty);
            statusCombo = CreateCombo(new[]
            {
                new PromptOption("Published", "Published (Đã xuất bản)"),
                new PromptOption("Draft", "Draft (Bản nháp)"),
                new PromptOption("Archived", "Archived (Lưu trữ)")
            }, existing.Status);

            var slugCell = BuildLabeled("Slug URL", slugBox);
            var statusCell = BuildLabeled("Trạng thái *", statusCombo);
            Grid.SetColumn(slugCell, 0);
            Grid.SetColumn(statusCell, 2);
            editGrid.Children.Add(slugCell);
            editGrid.Children.Add(statusCell);
            root.Children.Add(editGrid);
        }

        string SelectedKind() => (kindCombo.SelectedValue as string) ?? "LIVE";
        string SelectedSubject() => (subjectCombo.SelectedValue as string) ?? CscaCatalogHelper.SubjectAll;
        string SelectedBatch() => (batchCombo.SelectedValue as string) ?? NoBatchValue;

        void RefreshAutoFields(bool force = false)
        {
            var kind = SelectedKind();
            var subject = SelectedSubject();
            var batch = SelectedBatch();

            suppressEvents = true;
            try
            {
                if (force || !userEditedTitle)
                    titleBox.Text = CscaCatalogHelper.GenerateCourseTitle(kind, subject, batch);

                if (force || !userEditedDesc)
                    descBox.Text = CscaCatalogHelper.GenerateCourseDescription(kind, subject, batch);

                if (kind == "TRIAL")
                {
                    priceBox.Text = "0";
                    priceBox.IsEnabled = false;
                }
                else
                {
                    priceBox.IsEnabled = true;
                    if (force || !userEditedPrice)
                    {
                        var suggested = SuggestCoursePrice(existingCourses, kind, subject);
                        priceBox.Text = suggested > 0 ? suggested.ToString("N0", ViCulture) : "0";
                    }
                }
            }
            finally
            {
                suppressEvents = false;
            }
        }

        kindCombo.SelectionChanged += (_, _) =>
        {
            if (suppressEvents) return;
            if (!isEdit && SelectedKind() == "RECORD")
            {
                suppressEvents = true;
                try { batchCombo.SelectedValue = NoBatchValue; }
                finally { suppressEvents = false; }
            }
            else if (!isEdit && SelectedKind() != "RECORD" && string.IsNullOrEmpty(SelectedBatch()))
            {
                suppressEvents = true;
                try { batchCombo.SelectedValue = CscaCatalogHelper.GetDefaultBatch(); }
                finally { suppressEvents = false; }
            }
            RefreshAutoFields();
        };

        subjectCombo.SelectionChanged += (_, _) =>
        {
            if (!suppressEvents) RefreshAutoFields();
        };

        batchCombo.SelectionChanged += (_, _) =>
        {
            if (!suppressEvents) RefreshAutoFields();
        };

        titleBox.TextChanged += (_, _) =>
        {
            if (!suppressEvents) userEditedTitle = !string.IsNullOrWhiteSpace(titleBox.Text);
        };

        descBox.TextChanged += (_, _) =>
        {
            if (!suppressEvents) userEditedDesc = !string.IsNullOrWhiteSpace(descBox.Text);
        };

        priceBox.TextChanged += (_, _) =>
        {
            if (!suppressEvents) userEditedPrice = true;
        };

        autoTitleBtn.Click += (_, _) =>
        {
            userEditedTitle = false;
            userEditedDesc = false;
            RefreshAutoFields(force: true);
        };

        if (!isEdit) RefreshAutoFields(force: true);

        // Footer
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var cancelBtn = new Button { Content = "Hủy", Width = 92, Height = 36, IsCancel = true, Margin = new Thickness(0, 0, 10, 0) };
        var okBtn = new Button { Content = isEdit ? "Lưu thay đổi" : "Tạo khóa học", MinWidth = 132, Padding = new Thickness(16, 0, 16, 0), Height = 36, IsDefault = true };
        if (Application.Current.TryFindResource("OutlineButton") is Style cancelStyle) cancelBtn.Style = cancelStyle;
        if (Application.Current.TryFindResource("PrimaryGradientButton") is Style okStyle) okBtn.Style = okStyle;

        okBtn.Click += (_, _) =>
        {
            var courseTitle = titleBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(courseTitle))
            {
                MessageBox.Show(dialog, "Tên khóa học là bắt buộc.", "Thiếu thông tin", MessageBoxButton.OK, MessageBoxImage.Warning);
                titleBox.Focus();
                return;
            }

            if (!PromptDialog.TryParseVnd(priceBox.Text, 0, 1_000_000_000m, out var parsedPrice))
            {
                MessageBox.Show(dialog, "Học phí phải là số không âm hợp lệ.", "Dữ liệu không hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
                priceBox.Focus();
                return;
            }

            submitted = new CscaCourseDialogResult(
                Title: courseTitle,
                Price: SelectedKind() == "TRIAL" ? 0m : parsedPrice,
                Description: descBox.Text.Trim(),
                Status: (statusCombo?.SelectedValue as string) ?? "Published",
                Slug: slugBox?.Text.Trim());

            dialog.DialogResult = true;
        };

        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(okBtn);

        dialog.Content = DialogChrome.BuildModalShell(dialog, title, subtitle, "\uE82D", root, buttons);
        var accepted = dialog.ShowDialog() == true;
        result = submitted;
        return accepted && result is not null;
    }

    private static decimal SuggestCoursePrice(
        IReadOnlyList<ApiClient.CourseItem> existingCourses,
        string kind,
        string subjectCode)
    {
        if (kind == "TRIAL") return 0m;
        var sameKindAndSubject = existingCourses.FirstOrDefault(c =>
            c.Price > 0
            && CscaCatalogHelper.InferCourseKind(c.Title) == kind
            && string.Equals(CscaCatalogHelper.InferSubjectCode(c.Title), subjectCode, StringComparison.OrdinalIgnoreCase));
        if (sameKindAndSubject is not null) return sameKindAndSubject.Price;

        var sameKind = existingCourses.FirstOrDefault(c =>
            c.Price > 0 && CscaCatalogHelper.InferCourseKind(c.Title) == kind);
        if (sameKind is not null) return sameKind.Price;

        return existingCourses.FirstOrDefault(c => c.Price > 0)?.Price ?? 0m;
    }

    private static StackPanel BuildLabeled(string label, UIElement control)
    {
        var panel = new StackPanel();
        var lbl = new TextBlock
        {
            Text = label,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4)
        };
        lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        panel.Children.Add(lbl);
        panel.Children.Add(control);
        return panel;
    }

    private static ComboBox CreateCombo(IReadOnlyList<PromptOption> options, string? selectedValue)
    {
        var combo = new ComboBox
        {
            Height = 34,
            Margin = new Thickness(0, 0, 0, 10),
            ItemsSource = options,
            DisplayMemberPath = nameof(PromptOption.Label),
            SelectedValuePath = nameof(PromptOption.Value),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        if (selectedValue is not null && options.Any(o => o.Value == selectedValue))
            combo.SelectedValue = selectedValue;
        else if (options.Count > 0)
            combo.SelectedIndex = 0;
        return combo;
    }

    private static TextBox CreateTextBox(string initial)
    {
        var tb = new TextBox
        {
            Text = initial,
            Height = 34,
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(0, 0, 0, 10),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        if (Application.Current.TryFindResource("ModernTextBox") is Style style) tb.Style = style;
        return tb;
    }

    private static TextBox CreateMoneyTextBox(decimal initial)
    {
        var tb = CreateTextBox(initial > 0 ? initial.ToString("N0", ViCulture) : "0");
        tb.HorizontalContentAlignment = HorizontalAlignment.Right;
        tb.LostFocus += (_, _) =>
        {
            if (PromptDialog.TryParseVnd(tb.Text, 0, 1_000_000_000m, out var val))
                tb.Text = val > 0 ? val.ToString("N0", ViCulture) : "0";
        };
        tb.PreviewTextInput += (_, e) =>
        {
            e.Handled = e.Text.Any(ch => !char.IsDigit(ch) && ch != '.' && ch != ',');
        };
        return tb;
    }
}
