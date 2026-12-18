using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace InternalManagement.Desktop.Services;

public static class ChangePasswordDialog
{
    public static bool TryShow(Window owner, ApiClient apiClient, bool forcedByPolicy = false)
    {
        var changed = false;
        var dialog = new Window
        {
            Owner = owner,
            Title = forcedByPolicy ? "Bắt buộc đổi mật khẩu mới" : "Đổi mật khẩu tài khoản",
            Width = 500,
            MinWidth = 440,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };

        var root = new StackPanel();

        if (forcedByPolicy)
        {
            var banner = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 12),
                BorderThickness = new Thickness(1)
            };
            banner.SetResourceReference(Border.BackgroundProperty, "SurfaceWarningBgBrush");
            banner.SetResourceReference(Border.BorderBrushProperty, "SurfaceWarningBorderBrush");
            var bannerText = new TextBlock
            {
                Text = "Tài khoản của bạn đang dùng mật khẩu tạm do quản trị viên cấp. Vui lòng đổi sang mật khẩu cá nhân mới để bảo mật.",
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap
            };
            bannerText.SetResourceReference(TextBlock.ForegroundProperty, "SurfaceWarningTextBrush");
            banner.Child = bannerText;
            root.Children.Add(banner);
        }

        var currentBox = AddPasswordField(root, "Mật khẩu hiện tại *");
        var newBox = AddPasswordField(root, "Mật khẩu mới (tối thiểu 12 ký tự) *");
        var confirmBox = AddPasswordField(root, "Xác nhận mật khẩu mới *");

        // Live strength checklist
        var checklistCard = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 2, 0, 10)
        };
        checklistCard.SetResourceReference(Border.BackgroundProperty, "CardAltBgBrush");
        checklistCard.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");

        var checkStack = new StackPanel();
        var ruleLength = CreateRuleText("○ Tối thiểu 12 ký tự");
        var ruleUpper = CreateRuleText("○ Có ít nhất 1 chữ HOA (A–Z)");
        var ruleLower = CreateRuleText("○ Có ít nhất 1 chữ thường (a–z)");
        var ruleDigit = CreateRuleText("○ Có ít nhất 1 chữ số (0–9)");
        var ruleSpecial = CreateRuleText("○ Có ít nhất 1 ký tự đặc biệt (@#$%!...)");
        var ruleMatch = CreateRuleText("○ Khớp với ô xác nhận mật khẩu");
        checkStack.Children.Add(ruleLength);
        checkStack.Children.Add(ruleUpper);
        checkStack.Children.Add(ruleLower);
        checkStack.Children.Add(ruleDigit);
        checkStack.Children.Add(ruleSpecial);
        checkStack.Children.Add(ruleMatch);
        checklistCard.Child = checkStack;
        root.Children.Add(checklistCard);

        var errorText = new TextBlock
        {
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68)),
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 6)
        };
        root.Children.Add(errorText);

        void UpdateChecklist()
        {
            var pwd = newBox.Password ?? string.Empty;
            var confirm = confirmBox.Password ?? string.Empty;
            SetRule(ruleLength, pwd.Length >= 12, "Tối thiểu 12 ký tự");
            SetRule(ruleUpper, pwd.Any(char.IsUpper), "Có ít nhất 1 chữ HOA (A–Z)");
            SetRule(ruleLower, pwd.Any(char.IsLower), "Có ít nhất 1 chữ thường (a–z)");
            SetRule(ruleDigit, pwd.Any(char.IsDigit), "Có ít nhất 1 chữ số (0–9)");
            SetRule(ruleSpecial, pwd.Any(ch => !char.IsLetterOrDigit(ch)), "Có ít nhất 1 ký tự đặc biệt (@#$%!...)");
            SetRule(ruleMatch, !string.IsNullOrEmpty(pwd) && pwd == confirm, "Khớp với ô xác nhận mật khẩu");
        }

        newBox.PasswordChanged += (_, _) => UpdateChecklist();
        confirmBox.PasswordChanged += (_, _) => UpdateChecklist();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = new Button { Content = forcedByPolicy ? "Để sau" : "Hủy", Width = 92, Height = 34, IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        var saveBtn = new Button { Content = "Đổi mật khẩu", Width = 132, Height = 34, IsDefault = true };
        if (Application.Current.TryFindResource("OutlineButton") is Style cancelStyle) cancelBtn.Style = cancelStyle;
        if (Application.Current.TryFindResource("PrimaryGradientButton") is Style saveStyle) saveBtn.Style = saveStyle;

        saveBtn.Click += async (_, _) =>
        {
            errorText.Visibility = Visibility.Collapsed;
            var cur = currentBox.Password;
            var next = newBox.Password;
            var confirm = confirmBox.Password;

            if (string.IsNullOrWhiteSpace(cur))
            {
                ShowError("Vui lòng nhập mật khẩu hiện tại.");
                currentBox.Focus();
                return;
            }
            if (next != confirm)
            {
                ShowError("Xác nhận mật khẩu mới chưa khớp.");
                confirmBox.Focus();
                return;
            }

            saveBtn.IsEnabled = false;
            saveBtn.Content = "Đang lưu...";
            try
            {
                var (ok, message) = await apiClient.ChangePasswordAsync(cur, next);
                if (!ok)
                {
                    ShowError(message);
                    return;
                }
                changed = true;
                MessageBox.Show(dialog, "Đổi mật khẩu thành công! Các phiên đăng nhập cũ đã được thu hồi.", "Thành công", MessageBoxButton.OK, MessageBoxImage.Information);
                dialog.DialogResult = true;
            }
            catch (Exception ex)
            {
                ShowError($"Không thể đổi mật khẩu: {ex.Message}");
            }
            finally
            {
                saveBtn.IsEnabled = true;
                saveBtn.Content = "Đổi mật khẩu";
            }
        };

        void ShowError(string msg)
        {
            errorText.Text = $"⚠ {msg}";
            errorText.Visibility = Visibility.Visible;
        }

        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(saveBtn);

        DialogChrome.BuildModalShell(
            dialog,
            forcedByPolicy ? "Bắt buộc đổi mật khẩu" : "Đổi mật khẩu tài khoản",
            "Áp dụng chính sách mật khẩu mạnh chuẩn SaaS ERP (≥12 ký tự).",
            "\uE8D7",
            root,
            buttons);

        dialog.ShowDialog();
        return changed;
    }

    private static PasswordBox AddPasswordField(Panel parent, string label)
    {
        var lbl = new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4)
        };
        lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        parent.Children.Add(lbl);

        var box = new PasswordBox
        {
            Height = 34,
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 0, 10),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        if (Application.Current.TryFindResource("ModernPasswordBox") is Style pwdStyle)
            box.Style = pwdStyle;
        parent.Children.Add(box);
        return box;
    }

    private static TextBlock CreateRuleText(string text)
    {
        var tb = new TextBlock { Text = text, FontSize = 11, Margin = new Thickness(0, 1.5, 0, 1.5) };
        tb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        return tb;
    }

    private static void SetRule(TextBlock tb, bool ok, string label)
    {
        tb.Text = ok ? $"✓ {label}" : $"○ {label}";
        if (ok) tb.Foreground = new SolidColorBrush(Color.FromRgb(16, 185, 129));
        else tb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
    }
}
