using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace InternalManagement.Desktop.Services;

public sealed record CscaClassDialogResult(
    Guid CourseId,
    string SubjectCode,
    string Batch,
    string Code,
    string Name,
    bool IsTrial,
    string LearningMode,
    Guid? SourceClassId,
    decimal TuitionFee,
    DateTime? StartDate,
    DateTime? EndDate,
    string Status);

public static class CscaClassDialog
{
    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");

    public static bool TryShowCreate(
        Window owner,
        IReadOnlyList<ApiClient.CourseItem> courses,
        IReadOnlyList<ApiClient.CscaClassItem> allClasses,
        Guid? defaultCourseId,
        string? defaultSubjectCode,
        string defaultBillingType,
        string defaultLearningMode,
        string nextClassCode,
        out CscaClassDialogResult? result)
    {
        return TryShowCore(
            owner,
            isEdit: false,
            title: "Tạo lớp học mới",
            subtitle: "Chọn môn học, đợt tháng/năm và hình thức — hệ thống tự sinh tên lớp, mã lớp và học phí.",
            courses: courses,
            allClasses: allClasses,
            existing: null,
            defaultCourseId: defaultCourseId,
            defaultSubjectCode: defaultSubjectCode,
            defaultBillingType: defaultBillingType,
            defaultLearningMode: defaultLearningMode,
            nextClassCode: nextClassCode,
            out result);
    }

    public static bool TryShowEdit(
        Window owner,
        IReadOnlyList<ApiClient.CourseItem> courses,
        IReadOnlyList<ApiClient.CscaClassItem> allClasses,
        ApiClient.CscaClassItem existing,
        out CscaClassDialogResult? result)
    {
        var defaultBilling = existing.IsTrialEffective ? "trial" : "paid";
        var defaultMode = string.Equals(existing.ClassType, "RECORDING", StringComparison.OrdinalIgnoreCase)
            ? string.Equals(existing.RecordingContentMode, "INDEPENDENT", StringComparison.OrdinalIgnoreCase)
                ? "RECORDING_INDEPENDENT"
                : "RECORDING_MIRROR"
            : "LIVE";

        return TryShowCore(
            owner,
            isEdit: true,
            title: $"Sửa lớp {existing.Code}",
            subtitle: "Cập nhật môn học, đợt tuyển sinh (tháng/năm), hình thức và học phí.",
            courses: courses,
            allClasses: allClasses,
            existing: existing,
            defaultCourseId: existing.CourseId,
            defaultSubjectCode: existing.EffectiveSubjectCode,
            defaultBillingType: defaultBilling,
            defaultLearningMode: defaultMode,
            nextClassCode: existing.Code,
            out result);
    }

    private static bool TryShowCore(
        Window owner,
        bool isEdit,
        string title,
        string subtitle,
        IReadOnlyList<ApiClient.CourseItem> courses,
        IReadOnlyList<ApiClient.CscaClassItem> allClasses,
        ApiClient.CscaClassItem? existing,
        Guid? defaultCourseId,
        string? defaultSubjectCode,
        string defaultBillingType,
        string defaultLearningMode,
        string nextClassCode,
        out CscaClassDialogResult? result)
    {
        result = null;
        CscaClassDialogResult? submitted = null;

        var dialog = new Window
        {
            Owner = owner,
            Title = title,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 820,
            MinWidth = 700,
            Height = Math.Min(isEdit ? 690 : 650, Math.Max(520, SystemParameters.WorkArea.Height - 40)),
            MaxHeight = Math.Max(560, SystemParameters.WorkArea.Height - 32),
            ResizeMode = ResizeMode.CanResizeWithGrip,
            ShowInTaskbar = false
        };

        var root = new StackPanel();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (var r = 0; r < 7; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // 1. Course ComboBox
        var courseOptions = courses
            .Select(c => new PromptOption(c.Id.ToString(), c.Price > 0 ? $"{c.Title} ({c.Price:N0} đ)" : c.Title))
            .ToArray();
        var courseCombo = CreateCombo(courseOptions, (defaultCourseId ?? courses.FirstOrDefault()?.Id)?.ToString());
        AddCell(grid, 0, 0, BuildLabeled("Khóa học *", courseCombo));

        // 2. Subject ComboBox (5 canonical subjects + general)
        var subjectOptions = CscaCatalogHelper.ClassSubjectOptions
            .Select(s => new PromptOption(s.Code, s.Label))
            .ToArray();
        var selectedCourse = courses.FirstOrDefault(c => c.Id == (defaultCourseId ?? courses.FirstOrDefault()?.Id));
        var initialSubject = CscaCatalogHelper.NormalizeSubjectCode(defaultSubjectCode)
            ?? CscaCatalogHelper.InferSubjectCode(existing?.Name, selectedCourse?.Title, existing?.Code)
            ?? CscaCatalogHelper.SubjectMath;
        var subjectCombo = CreateCombo(subjectOptions, initialSubject);
        AddCell(grid, 0, 2, BuildLabeled("Môn học *", subjectCombo));

        // 3. Cohort / Batch ComboBox (Tháng MM/yyyy — automatic, no manual typing)
        var initialBatch = !string.IsNullOrWhiteSpace(existing?.Batch)
            ? CscaCatalogHelper.NormalizeBatchLabel(existing.Batch)
            : (selectedCourse is not null && CscaCatalogHelper.TryParseBatchMonth(selectedCourse.Title, out var cy, out var cm))
                ? CscaCatalogHelper.FormatBatch(cy, cm)
                : existing?.StartDate.HasValue == true
                    ? CscaCatalogHelper.FormatBatch(existing.StartDate.Value)
                    : CscaCatalogHelper.GetDefaultBatch();
        var batchOptions = CscaCatalogHelper.BuildBatchOptions(allClasses.Select(c => c.Batch), initialBatch)
            .Select(b => new PromptOption(b, b))
            .ToArray();
        var batchCombo = CreateCombo(batchOptions, initialBatch);
        AddCell(grid, 1, 0, BuildLabeled("Đợt tuyển sinh (Tháng / Năm) *", batchCombo));

        // 4. Billing Type ComboBox
        var billingCombo = CreateCombo(new[]
        {
            new PromptOption("paid", "Lớp chính thức (có học phí)"),
            new PromptOption("trial", "Lớp học thử (miễn phí 0 đ)")
        }, defaultBillingType);
        AddCell(grid, 1, 2, BuildLabeled("Hình thức học phí *", billingCombo));

        // 5. Learning Mode ComboBox
        var modeCombo = CreateCombo(new[]
        {
            new PromptOption("LIVE", "Live — học trực tiếp theo lịch"),
            new PromptOption("RECORDING_MIRROR", "Record kế thừa — xem nội dung lớp Live"),
            new PromptOption("RECORDING_INDEPENDENT", "Khóa video độc lập — tự quản lý nội dung")
        }, defaultLearningMode);
        AddCell(grid, 2, 0, BuildLabeled("Hình thức học *", modeCombo));

        // 6. Source Live Class ComboBox (only required/enabled for RECORDING_MIRROR)
        var sourceCombo = new ComboBox
        {
            Height = 34,
            Margin = new Thickness(0, 0, 0, 10),
            DisplayMemberPath = nameof(PromptOption.Label),
            SelectedValuePath = nameof(PromptOption.Value),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        var sourcePanel = BuildLabeled("Lớp Live nguồn (chỉ dùng cho Record kế thừa)", sourceCombo);
        AddCell(grid, 2, 2, sourcePanel);

        // 7. Auto-generated Class Name (full width + Reset Auto Name button)
        var nameBox = CreateTextBox(existing?.Name ?? string.Empty);
        var autoNameBtn = new Button
        {
            Content = "↻ Tự đặt tên",
            Height = 34,
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(8, 0, 0, 10),
            ToolTip = "Tự động đặt tên theo Môn học + Đợt + Hình thức + Số lớp tiếp theo"
        };
        if (Application.Current.TryFindResource("OutlineButton") is Style outlineStyle)
            autoNameBtn.Style = outlineStyle;

        var nameRow = new Grid();
        nameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        nameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(nameBox, 0);
        Grid.SetColumn(autoNameBtn, 1);
        nameRow.Children.Add(nameBox);
        nameRow.Children.Add(autoNameBtn);
        var namePanel = BuildLabeled("Tên lớp học (tự động sinh theo Môn + Đợt — có thể chỉnh sửa) *", nameRow);
        Grid.SetRow(namePanel, 3);
        Grid.SetColumn(namePanel, 0);
        Grid.SetColumnSpan(namePanel, 3);
        grid.Children.Add(namePanel);

        // 8. Code + Tuition Fee
        var codeBox = CreateTextBox(nextClassCode);
        if (isEdit)
        {
            codeBox.IsReadOnly = true;
            codeBox.Opacity = 0.72;
        }
        AddCell(grid, 4, 0, BuildLabeled(isEdit ? "Mã lớp" : "Mã lớp (tự động tăng)", codeBox));

        var initialFee = isEdit
            ? existing!.TuitionFee
            : string.Equals(defaultBillingType, "trial", StringComparison.OrdinalIgnoreCase)
                ? 0m
                : (selectedCourse?.Price ?? 0m);
        var feeBox = CreateMoneyTextBox(initialFee);
        AddCell(grid, 4, 2, BuildLabeled("Học phí (VND) — tự động lấy theo khóa học *", feeBox));

        // 9. Start Date + End Date
        var startPicker = CreateDatePicker(existing?.StartDate);
        var endPicker = CreateDatePicker(existing?.EndDate);
        AddCell(grid, 5, 0, BuildLabeled("Ngày bắt đầu (tùy chọn — tự đồng bộ với Đợt)", startPicker));
        AddCell(grid, 5, 2, BuildLabeled("Ngày kết thúc (tùy chọn)", endPicker));

        // 10. Status (Edit only)
        ComboBox? statusCombo = null;
        if (isEdit)
        {
            statusCombo = CreateCombo(new[]
            {
                new PromptOption("Active", "Active (Đang hoạt động)"),
                new PromptOption("Completed", "Completed (Đã kết thúc)"),
                new PromptOption("Cancelled", "Cancelled (Đã hủy)")
            }, existing!.Status);
            AddCell(grid, 6, 0, BuildLabeled("Trạng thái lớp *", statusCombo));
        }

        root.Children.Add(grid);

        var hintText = new TextBlock
        {
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        };
        hintText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        root.Children.Add(hintText);

        // ── Smart auto-fill state ──
        var userEditedName = isEdit;
        var userEditedFee = isEdit;
        var suppressEvents = false;

        string SelectedCourseIdStr() => (courseCombo.SelectedValue as string) ?? string.Empty;
        string SelectedSubject() => (subjectCombo.SelectedValue as string) ?? CscaCatalogHelper.SubjectMath;
        string SelectedBatch() => (batchCombo.SelectedValue as string) ?? CscaCatalogHelper.GetDefaultBatch();
        bool IsTrialSelected() => string.Equals(billingCombo.SelectedValue as string, "trial", StringComparison.OrdinalIgnoreCase);
        string SelectedMode() => (modeCombo.SelectedValue as string) ?? "LIVE";

        void RefreshSourceLiveOptions(string? preserveSourceId = null)
        {
            var subject = SelectedSubject();
            var currentVal = preserveSourceId ?? (sourceCombo.SelectedValue as string) ?? string.Empty;
            var liveClasses = allClasses
                .Where(c => (!isEdit || c.Id != existing!.Id)
                    && string.Equals(c.ClassType, "LIVE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(c.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(c => string.Equals(c.EffectiveSubjectCode, subject, StringComparison.OrdinalIgnoreCase))
                .ThenBy(c => c.CourseTitle)
                .ThenBy(c => c.Code)
                .Select(c => new PromptOption(c.Id.ToString(), $"[{c.SubjectDisplay}] {c.Code} — {c.Name}"))
                .ToArray();

            var options = new[]
            {
                new PromptOption(string.Empty, liveClasses.Length == 0
                    ? "-- Chưa có lớp Live nguồn --"
                    : "-- Chọn lớp Live nguồn (ưu tiên cùng môn) --")
            }.Concat(liveClasses).ToArray();

            sourceCombo.ItemsSource = options;
            sourceCombo.SelectedValue = options.Any(o => o.Value == currentVal) ? currentVal : string.Empty;

            var isMirror = !IsTrialSelected() && SelectedMode() == "RECORDING_MIRROR";
            sourceCombo.IsEnabled = isMirror;
            sourcePanel.Opacity = isMirror ? 1.0 : 0.48;
        }

        void UpdateAutoName(bool force = false)
        {
            if (!force && userEditedName) return;
            suppressEvents = true;
            try
            {
                nameBox.Text = CscaCatalogHelper.GenerateClassName(
                    SelectedSubject(),
                    SelectedBatch(),
                    IsTrialSelected(),
                    SelectedMode(),
                    allClasses,
                    existing?.Id);
            }
            finally
            {
                suppressEvents = false;
            }
        }

        void UpdateFeeAndHint()
        {
            var isTrial = IsTrialSelected();
            var mode = SelectedMode();
            if (isTrial)
            {
                suppressEvents = true;
                try
                {
                    feeBox.Text = "0";
                    feeBox.IsEnabled = false;
                    if (mode != "LIVE") modeCombo.SelectedValue = "LIVE";
                    modeCombo.IsEnabled = false;
                }
                finally
                {
                    suppressEvents = false;
                }
                hintText.Text = "Mẹo: Lớp học thử tự động đặt học phí 0 đ và chạy theo chế độ Live.";
            }
            else
            {
                feeBox.IsEnabled = true;
                modeCombo.IsEnabled = true;
                if (!userEditedFee && Guid.TryParse(SelectedCourseIdStr(), out var cid))
                {
                    var c = courses.FirstOrDefault(x => x.Id == cid);
                    if (c is not null && c.Price > 0)
                    {
                        suppressEvents = true;
                        try { feeBox.Text = c.Price.ToString("N0", ViCulture); }
                        finally { suppressEvents = false; }
                    }
                }
                hintText.Text = mode == "RECORDING_MIRROR"
                    ? "Record kế thừa sẽ tự đồng bộ toàn bộ buổi học và video từ lớp Live nguồn đã chọn."
                    : mode == "RECORDING_INDEPENDENT"
                        ? "Khóa video độc lập tự quản lý nội dung riêng trên MolyCourse."
                        : "Mẹo: Đổi Môn học hoặc Đợt tháng/năm sẽ tự cập nhật tên lớp (trừ khi bạn đã tự gõ tên riêng).";
            }
            RefreshSourceLiveOptions();
        }

        courseCombo.SelectionChanged += (_, _) =>
        {
            if (suppressEvents || isEdit) return;
            if (!Guid.TryParse(SelectedCourseIdStr(), out var cid)) return;
            var course = courses.FirstOrDefault(x => x.Id == cid);
            if (course is null) return;

            suppressEvents = true;
            try
            {
                var inferredSubject = CscaCatalogHelper.InferSubjectCode(course.Title);
                if (!string.IsNullOrWhiteSpace(inferredSubject))
                    subjectCombo.SelectedValue = inferredSubject;

                if (CscaCatalogHelper.TryParseBatchMonth(course.Title, out var y, out var m))
                {
                    var batchLabel = CscaCatalogHelper.FormatBatch(y, m);
                    if (batchOptions.Any(b => b.Value == batchLabel))
                        batchCombo.SelectedValue = batchLabel;
                }

                var inferredKind = CscaCatalogHelper.InferCourseKind(course.Title);
                if (inferredKind == "TRIAL")
                {
                    billingCombo.SelectedValue = "trial";
                    modeCombo.SelectedValue = "LIVE";
                }
                else if (inferredKind == "RECORD")
                {
                    billingCombo.SelectedValue = "paid";
                    if (SelectedMode() == "LIVE")
                        modeCombo.SelectedValue = "RECORDING_INDEPENDENT";
                }

                if (!userEditedFee && !IsTrialSelected() && course.Price > 0)
                {
                    feeBox.Text = course.Price.ToString("N0", ViCulture);
                }
            }
            finally
            {
                suppressEvents = false;
            }

            UpdateFeeAndHint();
            UpdateAutoName();
        };

        subjectCombo.SelectionChanged += (_, _) =>
        {
            if (suppressEvents) return;
            RefreshSourceLiveOptions();
            UpdateAutoName();
        };

        batchCombo.SelectionChanged += (_, _) =>
        {
            if (suppressEvents) return;
            UpdateAutoName();
        };

        billingCombo.SelectionChanged += (_, _) =>
        {
            if (suppressEvents) return;
            UpdateFeeAndHint();
            UpdateAutoName();
        };

        modeCombo.SelectionChanged += (_, _) =>
        {
            if (suppressEvents) return;
            UpdateFeeAndHint();
            UpdateAutoName();
        };

        startPicker.SelectedDateChanged += (_, _) =>
        {
            if (suppressEvents || !startPicker.SelectedDate.HasValue) return;
            var batchFromDate = CscaCatalogHelper.FormatBatch(startPicker.SelectedDate.Value);
            if (batchOptions.Any(b => b.Value == batchFromDate))
            {
                suppressEvents = true;
                try { batchCombo.SelectedValue = batchFromDate; }
                finally { suppressEvents = false; }
                UpdateAutoName();
            }
        };

        nameBox.TextChanged += (_, _) =>
        {
            if (suppressEvents) return;
            userEditedName = !string.IsNullOrWhiteSpace(nameBox.Text);
        };

        feeBox.TextChanged += (_, _) =>
        {
            if (suppressEvents) return;
            userEditedFee = true;
        };

        autoNameBtn.Click += (_, _) =>
        {
            userEditedName = false;
            UpdateAutoName(force: true);
        };

        // Initialize state
        RefreshSourceLiveOptions(existing?.SourceClassId?.ToString());
        UpdateFeeAndHint();
        if (!isEdit) UpdateAutoName(force: true);

        // Footer buttons
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var cancelBtn = new Button { Content = "Hủy", Width = 92, Height = 36, IsCancel = true, Margin = new Thickness(0, 0, 10, 0) };
        var okBtn = new Button { Content = isEdit ? "Lưu thay đổi" : "Tạo lớp học", MinWidth = 132, Padding = new Thickness(16, 0, 16, 0), Height = 36, IsDefault = true };
        if (Application.Current.TryFindResource("OutlineButton") is Style cancelStyle) cancelBtn.Style = cancelStyle;
        if (Application.Current.TryFindResource("PrimaryGradientButton") is Style okStyle) okBtn.Style = okStyle;

        okBtn.Click += (_, _) =>
        {
            if (!Guid.TryParse(SelectedCourseIdStr(), out var courseId))
            {
                MessageBox.Show(dialog, "Vui lòng chọn khóa học.", "Thiếu thông tin", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var className = nameBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(className))
            {
                MessageBox.Show(dialog, "Tên lớp học là bắt buộc.", "Thiếu thông tin", MessageBoxButton.OK, MessageBoxImage.Warning);
                nameBox.Focus();
                return;
            }

            var isTrial = IsTrialSelected();
            var mode = isTrial ? "LIVE" : SelectedMode();
            decimal fee = 0;
            if (!isTrial)
            {
                if (!PromptDialog.TryParseVnd(feeBox.Text, 0, 1_000_000_000m, out fee))
                {
                    MessageBox.Show(dialog, "Học phí phải là số không âm hợp lệ.", "Dữ liệu không hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    feeBox.Focus();
                    return;
                }
            }

            Guid? sourceId = Guid.TryParse(sourceCombo.SelectedValue as string, out var parsedSrc) ? parsedSrc : null;
            if (mode != "LIVE")
            {
                if (isTrial || fee <= 0)
                {
                    MessageBox.Show(dialog, "Lớp Record phải là lớp có học phí lớn hơn 0 đ.", "Dữ liệu không hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    feeBox.Focus();
                    return;
                }
                if (mode == "RECORDING_MIRROR" && !sourceId.HasValue)
                {
                    MessageBox.Show(dialog, "Lớp Record kế thừa cần chọn một lớp Live nguồn.", "Thiếu thông tin", MessageBoxButton.OK, MessageBoxImage.Warning);
                    sourceCombo.Focus();
                    return;
                }
                if (mode == "RECORDING_INDEPENDENT") sourceId = null;
            }
            else
            {
                sourceId = null;
            }

            var sDate = startPicker.SelectedDate;
            var eDate = endPicker.SelectedDate;
            if (sDate.HasValue && eDate.HasValue && eDate.Value < sDate.Value)
            {
                MessageBox.Show(dialog, "Ngày kết thúc không được trước ngày bắt đầu.", "Dữ liệu không hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            submitted = new CscaClassDialogResult(
                CourseId: courseId,
                SubjectCode: SelectedSubject(),
                Batch: SelectedBatch(),
                Code: codeBox.Text.Trim(),
                Name: className,
                IsTrial: isTrial,
                LearningMode: mode,
                SourceClassId: sourceId,
                TuitionFee: fee,
                StartDate: sDate,
                EndDate: eDate,
                Status: (statusCombo?.SelectedValue as string) ?? "Active");

            dialog.DialogResult = true;
        };

        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(okBtn);

        dialog.Content = DialogChrome.BuildModalShell(dialog, title, subtitle, "\uE7BE", root, buttons);
        var accepted = dialog.ShowDialog() == true;
        result = submitted;
        return accepted && result is not null;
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

    private static void AddCell(Grid grid, int row, int col, UIElement element)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, col);
        grid.Children.Add(element);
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
        if (!string.IsNullOrWhiteSpace(selectedValue) && options.Any(o => o.Value == selectedValue))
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

    private static DatePicker CreateDatePicker(DateTime? initialDate)
    {
        var dp = new DatePicker
        {
            Height = 34,
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(0, 0, 0, 10),
            SelectedDate = initialDate,
            SelectedDateFormat = DatePickerFormat.Short,
            Language = System.Windows.Markup.XmlLanguage.GetLanguage("vi-VN"),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        return dp;
    }
}
