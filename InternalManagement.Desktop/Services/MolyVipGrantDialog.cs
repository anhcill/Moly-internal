using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace InternalManagement.Desktop.Services;

public sealed record MolyVipGrantDialogResult(
    string SubjectMode,
    string Tier,
    int DurationDays,
    bool UseClassEndDate,
    bool AllowPending,
    bool SendEmail,
    string Reason);

public static class MolyVipGrantDialog
{
    private static readonly string[] ReasonPresets =
    [
        "Học viên lớp Live",
        "Gia hạn VIP lớp Live",
        "Học viên khóa Record",
        "Bổ sung môn đăng ký mới",
        "Bù lỗi hệ thống",
        "Ưu đãi học viên"
    ];

    public static bool TryShow(
        Window? owner,
        string title,
        string subtitle,
        IReadOnlyList<(string Name, string Email, string SubjectsPreview, string DeliveryHint)> previewRows,
        string? warningBanner,
        string defaultReason,
        out MolyVipGrantDialogResult result)
    {
        result = new MolyVipGrantDialogResult("MissingOnly", "vip", 90, false, true, true, defaultReason);

        var dialog = new Window
        {
            Title = title,
            Width = 680,
            Height = 620,
            MinWidth = 600,
            MinHeight = 520,
            WindowStartupLocation = owner is not null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Owner = owner,
            ResizeMode = ResizeMode.CanResize,
            Background = ResolveBrush("PageBgBrush", Color.FromRgb(15, 23, 42)),
            Foreground = ResolveBrush("TextDarkBrush", Colors.White)
        };

        var root = new Grid { Margin = new Thickness(20) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Header
        var headerStack = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        headerStack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Foreground = ResolveBrush("TextDarkBrush", Colors.White)
        });
        headerStack.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 12,
            Margin = new Thickness(0, 4, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = ResolveBrush("TextMutedBrush", Color.FromRgb(148, 163, 184))
        });
        Grid.SetRow(headerStack, 0);
        root.Children.Add(headerStack);

        // Optional warning banner (e.g. ended or ending-soon class)
        if (!string.IsNullOrWhiteSpace(warningBanner))
        {
            var warnBorder = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(40, 245, 158, 11)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(245, 158, 11)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 12)
            };
            warnBorder.Child = new TextBlock
            {
                Text = warningBanner,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36))
            };
            Grid.SetRow(warnBorder, 1);
            root.Children.Add(warnBorder);
        }

        // Preview List
        var previewBorder = new Border
        {
            Background = ResolveBrush("CardBgBrush", Color.FromRgb(30, 41, 59)),
            BorderBrush = ResolveBrush("BorderLightBrush", Color.FromRgb(51, 65, 85)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var listBox = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = ResolveBrush("TextDarkBrush", Colors.White)
        };
        foreach (var row in previewRows)
        {
            var itemPanel = new DockPanel { Margin = new Thickness(4, 3, 4, 3), LastChildFill = true };
            var badge = new TextBlock
            {
                Text = row.DeliveryHint,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = row.DeliveryHint.Contains("Pending", StringComparison.OrdinalIgnoreCase)
                    ? new SolidColorBrush(Color.FromRgb(251, 191, 36))
                    : new SolidColorBrush(Color.FromRgb(52, 211, 153)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            DockPanel.SetDock(badge, Dock.Right);
            itemPanel.Children.Add(badge);

            var left = new StackPanel();
            left.Children.Add(new TextBlock
            {
                Text = $"{row.Name} ({row.Email})",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = ResolveBrush("TextDarkBrush", Colors.White)
            });
            left.Children.Add(new TextBlock
            {
                Text = $"Môn sẽ cấp: {row.SubjectsPreview}",
                FontSize = 11,
                Foreground = ResolveBrush("TextMutedBrush", Color.FromRgb(148, 163, 184))
            });
            itemPanel.Children.Add(left);
            listBox.Items.Add(itemPanel);
        }
        previewBorder.Child = listBox;
        Grid.SetRow(previewBorder, 2);
        root.Children.Add(previewBorder);

        // Form options
        var optionsPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };

        var row1 = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var modeCombo = new ComboBox { Height = 34, SelectedIndex = 0 };
        modeCombo.Items.Add(new ComboBoxItem { Content = "Thông minh — Chỉ cấp môn còn thiếu", Tag = "MissingOnly" });
        modeCombo.Items.Add(new ComboBoxItem { Content = "Cấp đủ tất cả môn học viên đang học", Tag = "AllEnrolledSubjects" });

        var tierCombo = new ComboBox { Height = 34, SelectedIndex = 0 };
        tierCombo.Items.Add(new ComboBoxItem { Content = "VIP theo đúng môn lớp học", Tag = "vip" });
        tierCombo.Items.Add(new ComboBoxItem { Content = "Premium (Mở toàn bộ môn)", Tag = "premium" });

        var modeBox = WrapLabeled("Chế độ lọc môn", modeCombo);
        var tierBox = WrapLabeled("Hạng gói", tierCombo);
        Grid.SetColumn(modeBox, 0);
        Grid.SetColumn(tierBox, 2);
        row1.Children.Add(modeBox);
        row1.Children.Add(tierBox);
        optionsPanel.Children.Add(row1);

        var row2 = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var daysBox = new TextBox { Text = "90", Height = 34, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 0, 8, 0) };
        ApplyStyleIfFound(daysBox, "ModernTextBox");
        var durationPresets = new WrapPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 18, 0, 0) };
        foreach (var d in new[] { 30, 60, 90, 180, 365 })
        {
            var btn = new Button
            {
                Content = $"{d} ngày",
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 0, 6, 0),
                FontSize = 11
            };
            ApplyStyleIfFound(btn, "OutlineButton");
            var captured = d;
            btn.Click += (_, _) => daysBox.Text = captured.ToString();
            durationPresets.Children.Add(btn);
        }

        var useClassEndCheck = new CheckBox
        {
            Content = "Dùng ngày kết thúc lớp làm hạn VIP (nếu có)",
            Margin = new Thickness(0, 6, 0, 0),
            Foreground = ResolveBrush("TextDarkBrush", Colors.White),
            FontSize = 12
        };

        var daysLabeled = WrapLabeled("Thời hạn (ngày)", daysBox);
        Grid.SetColumn(daysLabeled, 0);
        Grid.SetColumn(durationPresets, 2);
        row2.Children.Add(daysLabeled);
        row2.Children.Add(durationPresets);
        optionsPanel.Children.Add(row2);
        optionsPanel.Children.Add(useClassEndCheck);

        var reasonBox = new TextBox
        {
            Text = defaultReason,
            Height = 34,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(8, 0, 8, 0),
            Margin = new Thickness(0, 4, 0, 6)
        };
        ApplyStyleIfFound(reasonBox, "ModernTextBox");
        var reasonPanel = WrapLabeled("Lý do duyệt cấp", reasonBox);
        reasonPanel.Margin = new Thickness(0, 8, 0, 0);
        optionsPanel.Children.Add(reasonPanel);

        var presetWrap = new WrapPanel { Margin = new Thickness(0, 2, 0, 8) };
        foreach (var preset in ReasonPresets)
        {
            var chip = new Button
            {
                Content = preset,
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 6, 4),
                FontSize = 11
            };
            ApplyStyleIfFound(chip, "OutlineButton");
            var captured = preset;
            chip.Click += (_, _) => reasonBox.Text = captured;
            presetWrap.Children.Add(chip);
        }
        optionsPanel.Children.Add(presetWrap);

        var flagsRow = new WrapPanel();
        var allowPendingCheck = new CheckBox
        {
            Content = "Tự tạo Pending VIP nếu HV chưa có TK Moly",
            IsChecked = true,
            Margin = new Thickness(0, 0, 16, 0),
            Foreground = ResolveBrush("TextDarkBrush", Colors.White),
            FontSize = 12
        };
        var sendEmailCheck = new CheckBox
        {
            Content = "Gửi email kích hoạt / mời đăng ký nhận VIP",
            IsChecked = true,
            Foreground = ResolveBrush("TextDarkBrush", Colors.White),
            FontSize = 12
        };
        flagsRow.Children.Add(allowPendingCheck);
        flagsRow.Children.Add(sendEmailCheck);
        optionsPanel.Children.Add(flagsRow);

        Grid.SetRow(optionsPanel, 3);
        root.Children.Add(optionsPanel);

        // Action buttons
        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = new Button { Content = "Hủy", Width = 96, Height = 36, Margin = new Thickness(0, 0, 10, 0) };
        ApplyStyleIfFound(cancelBtn, "OutlineButton");
        var okBtn = new Button
        {
            Content = $"Xác nhận duyệt cấp ({previewRows.Count} HV)",
            MinWidth = 180,
            Height = 36,
            Padding = new Thickness(14, 0, 14, 0),
            FontWeight = FontWeights.Bold,
            Background = new SolidColorBrush(Color.FromRgb(234, 179, 8)),
            Foreground = new SolidColorBrush(Color.FromRgb(15, 23, 42))
        };

        MolyVipGrantDialogResult? accepted = null;
        cancelBtn.Click += (_, _) => { dialog.DialogResult = false; dialog.Close(); };
        okBtn.Click += (_, _) =>
        {
            if (!int.TryParse(daysBox.Text.Trim(), out var days) || days < 1 || days > 3650)
            {
                MessageBox.Show(dialog, "Số ngày VIP phải nằm trong khoảng 1 đến 3650.", "Dữ liệu không hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var mode = (modeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "MissingOnly";
            var tier = (tierCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "vip";
            accepted = new MolyVipGrantDialogResult(
                mode,
                tier,
                days,
                useClassEndCheck.IsChecked == true,
                allowPendingCheck.IsChecked == true,
                sendEmailCheck.IsChecked == true,
                reasonBox.Text.Trim());
            dialog.DialogResult = true;
            dialog.Close();
        };

        btnRow.Children.Add(cancelBtn);
        btnRow.Children.Add(okBtn);
        Grid.SetRow(btnRow, 4);
        root.Children.Add(btnRow);

        dialog.Content = root;
        if (dialog.ShowDialog() == true && accepted is not null)
        {
            result = accepted;
            return true;
        }
        return false;
    }

    private static StackPanel WrapLabeled(string label, UIElement control)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4),
            Foreground = ResolveBrush("TextMutedBrush", Color.FromRgb(148, 163, 184))
        });
        panel.Children.Add(control);
        return panel;
    }

    private static void ApplyStyleIfFound(FrameworkElement element, string key)
    {
        if (Application.Current?.TryFindResource(key) is Style style)
            element.Style = style;
    }

    private static Brush ResolveBrush(string key, Color fallback)
    {
        if (Application.Current?.TryFindResource(key) is Brush brush)
            return brush;
        return new SolidColorBrush(fallback);
    }
}
