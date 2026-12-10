using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace InternalManagement.Desktop.Services;

public static class TeacherPayrollEmailDialog
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public static void Show(
        Window? owner,
        ApiClient.FinanceTeacherCostItem teacher,
        IReadOnlyList<ApiClient.FinanceMolyTeacherSessionItem> sessions,
        DateTime periodMonth,
        string? scopeClassTitle = null)
    {
        var existingConfig = TeacherPayrollEmailService.LoadConfig();
        var counted = sessions.Where(x => x.IsPayable && x.IsCompleted).ToList();
        var safeName = string.Concat(teacher.TeacherName.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();
        var excelFileName = $"BangLuong_{safeName}_{periodMonth:yyyyMM}.xlsx";

        var dialog = new Window
        {
            Title = $"Gửi Bảng Lương qua Gmail · {teacher.TeacherName}",
            Width = 650,
            MinWidth = 580,
            MaxHeight = Math.Max(640, SystemParameters.WorkArea.Height - 40),
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Owner = owner,
            ShowInTaskbar = false,
            Background = ThemeService.GetBrush("CardBgBrush", "#FFFFFF"),
            Foreground = ThemeService.GetBrush("TextDarkBrush", "#1E293B")
        };

        var root = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };

        // Summary Banner
        var summaryCard = new Border
        {
            Background = ThemeService.GetBrush("CardAltBgBrush", "#F8FAFC"),
            BorderBrush = ThemeService.GetBrush("BorderLightBrush", "#E2E8F0"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var summaryStack = new StackPanel();
        summaryStack.Children.Add(new TextBlock
        {
            Text = $"{teacher.TeacherName} · {counted.Count} buổi tính công ({counted.Sum(x => x.DurationHours):0.##} giờ)",
            FontSize = 13.5,
            FontWeight = FontWeights.Bold,
            Foreground = ThemeService.GetBrush("TextDarkBrush", "#0F172A")
        });
        summaryStack.Children.Add(new TextBlock
        {
            Text = string.Format(
                Vi,
                "Thực nhận: {0:N0} đ  ·  Đã trả/cấn: {1:N0} đ  ·  Còn phải chuyển: {2:N0} đ",
                teacher.EarnedAmount, teacher.SettledAmount, teacher.UnpaidEarned),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeService.GetBrush("PrimaryBrush", "#2563EB"),
            Margin = new Thickness(0, 3, 0, 0)
        });
        summaryCard.Child = summaryStack;
        root.Children.Add(summaryCard);

        // Recipient + CC + Subject + Message
        var toBox = MakeTextBox(teacher.Email ?? string.Empty, "VD: giangvien@gmail.com (nhiều email ngăn cách bằng dấu phẩy)");
        var ccBox = MakeTextBox(existingConfig?.DefaultCcEmail ?? string.Empty, "Tùy chọn: email kế toán / quản lý nhận bản sao");
        var subjectBox = MakeTextBox(
            TeacherPayrollEmailService.BuildDefaultSubject(teacher, periodMonth, scopeClassTitle),
            "Tiêu đề email");
        var messageBox = new TextBox
        {
            Text = "Kính gửi thầy/cô bảng lương chi tiết kỳ này. Thầy/cô kiểm tra và phản hồi nếu cần đối soát thêm nhé!",
            Height = 62,
            Padding = new Thickness(8, 5, 8, 5),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Style = Application.Current.TryFindResource("ModernTextBox") as Style,
            Margin = new Thickness(0, 0, 0, 10)
        };

        var formGrid = new Grid();
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        AddField(formGrid, 0, 0, "Gmail giảng viên nhận *", toBox);
        AddField(formGrid, 0, 2, "CC (Kế toán / Quản lý)", ccBox);
        root.Children.Add(formGrid);

        root.Children.Add(MakeLabel("Tiêu đề email *"));
        root.Children.Add(subjectBox);
        root.Children.Add(MakeLabel("Lời nhắn gửi giảng viên"));
        root.Children.Add(messageBox);

        var attachExcelCheck = new CheckBox
        {
            Content = $"Đính kèm bảng lương Excel chuẩn ({excelFileName})",
            IsChecked = true,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeService.GetBrush("TextDarkBrush", "#1E293B"),
            Margin = new Thickness(0, 0, 0, 10)
        };
        root.Children.Add(attachExcelCheck);

        // Collapsible Gmail SMTP Setup Card
        var smtpCard = new Border
        {
            Background = ThemeService.GetBrush("CardAltBgBrush", "#F8FAFC"),
            BorderBrush = ThemeService.GetBrush("BorderLightBrush", "#E2E8F0"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 8, 12, 9),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var smtpStack = new StackPanel();
        var smtpHeader = new DockPanel();
        var smtpStatusText = new TextBlock
        {
            Text = existingConfig is not null
                ? $"✓ Đang dùng Gmail gửi trực tiếp: {existingConfig.SenderEmail}"
                : "Cấu hình Gmail gửi trực tiếp (dùng App Password 16 ký tự của Google)",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = existingConfig is not null
                ? new SolidColorBrush(Color.FromRgb(16, 185, 129))
                : ThemeService.GetBrush("TextMutedBrush", "#64748B"),
            VerticalAlignment = VerticalAlignment.Center
        };
        var toggleSetupBtn = new Button
        {
            Content = existingConfig is not null ? "Đổi cấu hình" : "Ẩn / Hiện cấu hình",
            Height = 24,
            Padding = new Thickness(8, 0, 8, 0),
            FontSize = 10.5,
            Style = Application.Current.TryFindResource("OutlineButton") as Style
        };
        DockPanel.SetDock(toggleSetupBtn, Dock.Right);
        smtpHeader.Children.Add(toggleSetupBtn);
        smtpHeader.Children.Add(smtpStatusText);
        smtpStack.Children.Add(smtpHeader);

        var smtpFieldsPanel = new StackPanel
        {
            Margin = new Thickness(0, 8, 0, 0),
            Visibility = existingConfig is null ? Visibility.Visible : Visibility.Collapsed
        };
        var senderEmailBox = MakeTextBox(existingConfig?.SenderEmail ?? string.Empty, "VD: ketoan.moly@gmail.com");
        var senderNameBox = MakeTextBox(existingConfig?.SenderName ?? "Kế toán MOLY", "Tên người gửi hiển thị");
        var appPasswordBox = new PasswordBox
        {
            Password = existingConfig?.AppPassword ?? string.Empty,
            Height = 32,
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 0, 0, 6),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        var saveConfigCheck = new CheckBox
        {
            Content = "Lưu mã hóa (Windows DPAPI) cấu hình Gmail này để lần sau gửi 1 click",
            IsChecked = true,
            FontSize = 10.5,
            Foreground = ThemeService.GetBrush("TextMutedBrush", "#64748B")
        };

        var smtpGrid = new Grid();
        smtpGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        smtpGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        smtpGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        AddField(smtpGrid, 0, 0, "Gmail gửi đi", senderEmailBox);
        AddField(smtpGrid, 0, 2, "Tên hiển thị", senderNameBox);
        smtpFieldsPanel.Children.Add(smtpGrid);
        smtpFieldsPanel.Children.Add(MakeLabel("Mật khẩu ứng dụng Google (App Password 16 ký tự — myaccount.google.com/apppasswords)"));
        smtpFieldsPanel.Children.Add(appPasswordBox);
        smtpFieldsPanel.Children.Add(saveConfigCheck);
        smtpStack.Children.Add(smtpFieldsPanel);

        toggleSetupBtn.Click += (_, _) =>
        {
            smtpFieldsPanel.Visibility = smtpFieldsPanel.Visibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;
        };
        smtpCard.Child = smtpStack;
        root.Children.Add(smtpCard);

        // Status Feedback
        var progressText = new TextBlock
        {
            Text = string.Empty,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeService.GetBrush("PrimaryBrush", "#2563EB"),
            Margin = new Thickness(0, 0, 0, 8),
            Visibility = Visibility.Collapsed,
            TextWrapping = TextWrapping.Wrap
        };
        root.Children.Add(progressText);

        // Action Buttons
        var btnDock = new DockPanel { LastChildFill = false };
        var previewBtn = new Button
        {
            Content = "Xem trước Email",
            Height = 34,
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(0, 0, 6, 0),
            Style = Application.Current.TryFindResource("OutlineButton") as Style
        };
        var openGmailWebBtn = new Button
        {
            Content = "Mở Gmail Web + File Excel",
            Height = 34,
            Padding = new Thickness(12, 0, 12, 0),
            Style = Application.Current.TryFindResource("OutlineButton") as Style,
            ToolTip = "Không cần App Password: mở thẳng trang soạn thư Gmail kèm thư mục chứa file Excel để kéo thả"
        };
        var leftBtns = new WrapPanel();
        leftBtns.Children.Add(previewBtn);
        leftBtns.Children.Add(openGmailWebBtn);
        DockPanel.SetDock(leftBtns, Dock.Left);
        btnDock.Children.Add(leftBtns);

        var cancelBtn = new Button
        {
            Content = "Đóng",
            Width = 84,
            Height = 34,
            Margin = new Thickness(0, 0, 6, 0),
            IsCancel = true,
            Style = Application.Current.TryFindResource("OutlineButton") as Style
        };
        var sendSmtpBtn = new Button
        {
            Content = "Gửi thẳng qua Gmail",
            Height = 34,
            Padding = new Thickness(15, 0, 15, 0),
            IsDefault = true,
            Style = Application.Current.TryFindResource("PrimaryGradientButton") as Style
        };
        var rightBtns = new WrapPanel();
        rightBtns.Children.Add(cancelBtn);
        rightBtns.Children.Add(sendSmtpBtn);
        DockPanel.SetDock(rightBtns, Dock.Right);
        btnDock.Children.Add(rightBtns);
        root.Children.Add(btnDock);

        byte[] BuildExcelBytes()
        {
            var monthStart = new DateTime(periodMonth.Year, periodMonth.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-7);
            return FinanceExcelExporter.BuildTeacherDetailedPayrollWorkbook([teacher], sessions, monthStart, monthStart.AddMonths(1));
        }

        previewBtn.Click += async (_, _) =>
        {
            try
            {
                var html = TeacherPayrollEmailService.BuildPayslipEmailHtml(teacher, sessions, periodMonth, messageBox.Text);
                await FinanceReportExporter.SaveAndOpenHtmlReportAsync($"preview-email-{safeName}", html);
            }
            catch (Exception ex)
            {
                MessageBox.Show(dialog, ex.Message, "Lỗi xem trước", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };

        openGmailWebBtn.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(toBox.Text) || !toBox.Text.Contains('@'))
            {
                MessageBox.Show(dialog, "Vui lòng nhập địa chỉ Gmail hợp lệ của giảng viên.", "Thiếu Gmail nhận", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try
            {
                var plain = TeacherPayrollEmailService.BuildPlainTextSummary(teacher, sessions, periodMonth, messageBox.Text);
                var excel = BuildExcelBytes();
                var savedPath = await TeacherPayrollEmailService.OpenGmailWebWithExcelAttachmentFolderAsync(
                    toBox.Text, ccBox.Text, subjectBox.Text, plain, excel, excelFileName);
                progressText.Text = $"✓ Đã mở Gmail Web và định vị sẵn tệp Excel: {Path.GetFileName(savedPath)} (chỉ cần kéo thả file vào thư rồi bấm Gửi).";
                progressText.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                MessageBox.Show(dialog, ex.Message, "Không thể mở Gmail Web", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };

        sendSmtpBtn.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(toBox.Text) || !toBox.Text.Contains('@'))
            {
                MessageBox.Show(dialog, "Vui lòng nhập địa chỉ Gmail hợp lệ của giảng viên.", "Thiếu Gmail nhận", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var senderEmail = senderEmailBox.Text.Trim();
            var appPassword = appPasswordBox.Password.Trim();
            if (string.IsNullOrWhiteSpace(senderEmail) || string.IsNullOrWhiteSpace(appPassword))
            {
                smtpFieldsPanel.Visibility = Visibility.Visible;
                MessageBox.Show(
                    dialog,
                    "Để gửi thẳng tự động, hãy nhập Gmail gửi và Mật khẩu ứng dụng (App Password 16 ký tự).\n\nHoặc bấm nút 'Mở Gmail Web + File Excel' để gửi ngay không cần App Password.",
                    "Cần cấu hình Gmail gửi",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var cfg = new GmailPayrollConfig(
                senderEmail,
                string.IsNullOrWhiteSpace(senderNameBox.Text) ? "Kế toán MOLY" : senderNameBox.Text.Trim(),
                appPassword,
                string.IsNullOrWhiteSpace(ccBox.Text) ? null : ccBox.Text.Trim());

            try
            {
                sendSmtpBtn.IsEnabled = false;
                openGmailWebBtn.IsEnabled = false;
                progressText.Text = "Đang gửi bảng lương kèm file Excel qua Gmail...";
                progressText.Visibility = Visibility.Visible;

                if (saveConfigCheck.IsChecked == true)
                    TeacherPayrollEmailService.SaveConfig(cfg);

                var html = TeacherPayrollEmailService.BuildPayslipEmailHtml(teacher, sessions, periodMonth, messageBox.Text);
                byte[]? excelBytes = attachExcelCheck.IsChecked == true ? BuildExcelBytes() : null;
                await TeacherPayrollEmailService.SendViaGmailSmtpAsync(
                    cfg, toBox.Text, ccBox.Text, subjectBox.Text, html, excelBytes, excelFileName);

                MessageBox.Show(
                    dialog,
                    $"Đã gửi bảng lương thành công tới {toBox.Text.Trim()}!" +
                    (excelBytes is not null ? $"\n(Đã đính kèm tệp {excelFileName})" : string.Empty),
                    "Gửi Gmail thành công",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                dialog.DialogResult = true;
            }
            catch (Exception ex)
            {
                progressText.Text = $"⚠ Gửi thất bại: {ex.Message}";
                MessageBox.Show(
                    dialog,
                    $"Không thể gửi qua Gmail SMTP:\n{ex.Message}\n\nMẹo: Kiểm tra đúng Gmail + App Password 16 ký tự (đã bật xác minh 2 bước), hoặc dùng nút 'Mở Gmail Web + File Excel'.",
                    "Lỗi gửi Gmail",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                sendSmtpBtn.IsEnabled = true;
                openGmailWebBtn.IsEnabled = true;
            }
        };

        dialog.Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = root
        };
        dialog.ShowDialog();
    }

    private static TextBlock MakeLabel(string text) => new()
    {
        Text = text,
        FontSize = 11,
        FontWeight = FontWeights.SemiBold,
        Foreground = ThemeService.GetBrush("TextMutedBrush", "#475569"),
        Margin = new Thickness(0, 0, 0, 3)
    };

    private static TextBox MakeTextBox(string initial, string tooltip) => new()
    {
        Text = initial,
        Height = 32,
        Padding = new Thickness(8, 4, 8, 4),
        Margin = new Thickness(0, 0, 0, 8),
        VerticalContentAlignment = VerticalAlignment.Center,
        ToolTip = tooltip,
        Style = Application.Current.TryFindResource("ModernTextBox") as Style
    };

    private static void AddField(Grid grid, int row, int col, string label, UIElement control)
    {
        while (grid.RowDefinitions.Count <= row)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var panel = new StackPanel();
        panel.Children.Add(MakeLabel(label));
        panel.Children.Add(control);
        Grid.SetRow(panel, row);
        Grid.SetColumn(panel, col);
        grid.Children.Add(panel);
    }
}
