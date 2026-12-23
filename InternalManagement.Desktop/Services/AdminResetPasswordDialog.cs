using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace InternalManagement.Desktop.Services;

public sealed record AdminResetPasswordDialogResult(
    string? CustomPassword,
    bool MustChangePassword,
    bool SendEmail = false);

public static class AdminResetPasswordDialog
{
    public static bool TryShow(
        Window owner,
        string username,
        string? fullName,
        string? email,
        out AdminResetPasswordDialogResult? result)
    {
        result = null;
        AdminResetPasswordDialogResult? submitted = null;

        var dialog = new Window
        {
            Owner = owner,
            Title = $"Đặt lại mật khẩu · {username}",
            Width = 560,
            MinWidth = 480,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };

        var root = new StackPanel();

        // Target user summary card
        var userCard = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 12)
        };
        userCard.SetResourceReference(Border.BackgroundProperty, "CardAltBgBrush");
        userCard.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");

        var userStack = new StackPanel();
        var titleLine = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(fullName) ? $"@{username}" : $"{fullName} (@{username})",
            FontSize = 13.5,
            FontWeight = FontWeights.Bold
        };
        titleLine.SetResourceReference(TextBlock.ForegroundProperty, "TextDarkBrush");
        userStack.Children.Add(titleLine);

        var subLine = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(email)
                ? "Tất cả phiên đăng nhập đang mở của tài khoản này sẽ bị thu hồi sau khi đặt lại mật khẩu."
                : $"{email} · Tất cả phiên đăng nhập cũ sẽ bị thu hồi sau khi đặt lại mật khẩu.",
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0)
        };
        subLine.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        userStack.Children.Add(subLine);
        userCard.Child = userStack;
        root.Children.Add(userCard);

        // Mode selection
        var modeCustomRadio = new RadioButton
        {
            Content = "Tự nhập mật khẩu mới (chọn mật khẩu theo ý muốn)",
            IsChecked = true,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 6)
        };
        modeCustomRadio.SetResourceReference(RadioButton.ForegroundProperty, "TextDarkBrush");

        var modeAutoRadio = new RadioButton
        {
            Content = "Tự động tạo mật khẩu mạnh ngẫu nhiên 14 ký tự",
            IsChecked = false,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 10)
        };
        modeAutoRadio.SetResourceReference(RadioButton.ForegroundProperty, "TextDarkBrush");

        root.Children.Add(modeCustomRadio);
        root.Children.Add(modeAutoRadio);

        // Custom password inputs panel
        var customPanel = new StackPanel();
        var newPwdInput = ChangePasswordDialog.AddPasswordField(customPanel, "Mật khẩu mới (tối thiểu 12 ký tự) *", "Nhập mật khẩu mới cho tài khoản");
        var confirmPwdInput = ChangePasswordDialog.AddPasswordField(customPanel, "Xác nhận mật khẩu mới *", "Nhập lại mật khẩu mới");
        var (checklistCard, updateChecklist) = ChangePasswordDialog.CreateStrengthChecklist(includeMatchRule: true);
        customPanel.Children.Add(checklistCard);
        root.Children.Add(customPanel);

        newPwdInput.PasswordChanged += (_, _) => updateChecklist(newPwdInput.Password, confirmPwdInput.Password);
        confirmPwdInput.PasswordChanged += (_, _) => updateChecklist(newPwdInput.Password, confirmPwdInput.Password);

        // Auto mode note
        var autoNote = new Border
        {
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 10),
            Visibility = Visibility.Collapsed
        };
        autoNote.SetResourceReference(Border.BackgroundProperty, "CardAltBgBrush");
        autoNote.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");
        var autoNoteText = new TextBlock
        {
            Text = "Hệ thống sẽ sinh một mật khẩu mạnh 14 ký tự (gồm chữ hoa, chữ thường, số và ký tự đặc biệt) và hiển thị 1 lần để bạn sao chép gửi cho nhân sự.",
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap
        };
        autoNoteText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        autoNote.Child = autoNoteText;
        root.Children.Add(autoNote);

        // MustChangePassword checkbox
        var mustChangeCheck = new CheckBox
        {
            Content = "Bắt buộc người dùng đổi mật khẩu ở lần đăng nhập kế tiếp",
            IsChecked = false,
            FontSize = 12,
            Margin = new Thickness(0, 2, 0, 6)
        };
        mustChangeCheck.SetResourceReference(CheckBox.ForegroundProperty, "TextDarkBrush");
        root.Children.Add(mustChangeCheck);

        // Optional Brevo email delivery checkbox
        var hasDeliverableEmail = IsDeliverableExternalEmail(email);
        var sendEmailCheck = new CheckBox
        {
            Content = hasDeliverableEmail
                ? $"Gửi email mật khẩu mới tự động tới {email} (qua Brevo)"
                : "Không thể gửi email tự động (tài khoản dùng email nội bộ hoặc chưa có email)",
            IsChecked = hasDeliverableEmail,
            IsEnabled = hasDeliverableEmail,
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8)
        };
        sendEmailCheck.SetResourceReference(CheckBox.ForegroundProperty, hasDeliverableEmail ? "TextDarkBrush" : "TextMutedBrush");
        root.Children.Add(sendEmailCheck);

        var errorText = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113)),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 6)
        };
        root.Children.Add(errorText);

        modeCustomRadio.Checked += (_, _) =>
        {
            customPanel.Visibility = Visibility.Visible;
            autoNote.Visibility = Visibility.Collapsed;
            mustChangeCheck.IsChecked = false;
            errorText.Visibility = Visibility.Collapsed;
        };

        modeAutoRadio.Checked += (_, _) =>
        {
            customPanel.Visibility = Visibility.Collapsed;
            autoNote.Visibility = Visibility.Visible;
            mustChangeCheck.IsChecked = true;
            errorText.Visibility = Visibility.Collapsed;
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = new Button { Content = "Hủy", Width = 92, Height = 35, IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        var okBtn = new Button { Content = "Đặt lại mật khẩu", MinWidth = 148, Padding = new Thickness(14, 0, 14, 0), Height = 35, IsDefault = true };
        if (Application.Current.TryFindResource("OutlineButton") is Style cancelStyle) cancelBtn.Style = cancelStyle;
        if (Application.Current.TryFindResource("PrimaryGradientButton") is Style okStyle) okBtn.Style = okStyle;

        okBtn.Click += (_, _) =>
        {
            errorText.Visibility = Visibility.Collapsed;
            if (modeCustomRadio.IsChecked == true)
            {
                var pwd = newPwdInput.Password;
                var confirm = confirmPwdInput.Password;
                var policyError = ChangePasswordDialog.ValidateStrongPassword(pwd);
                if (policyError is not null)
                {
                    errorText.Text = $"⚠ {policyError}";
                    errorText.Visibility = Visibility.Visible;
                    newPwdInput.Focus();
                    return;
                }
                if (pwd != confirm)
                {
                    errorText.Text = "⚠ Xác nhận mật khẩu mới chưa khớp.";
                    errorText.Visibility = Visibility.Visible;
                    confirmPwdInput.Focus();
                    return;
                }
                submitted = new AdminResetPasswordDialogResult(pwd, mustChangeCheck.IsChecked == true, sendEmailCheck.IsChecked == true);
            }
            else
            {
                submitted = new AdminResetPasswordDialogResult(null, mustChangeCheck.IsChecked == true, sendEmailCheck.IsChecked == true);
            }

            dialog.DialogResult = true;
        };

        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(okBtn);

        DialogChrome.BuildModalShell(
            dialog,
            $"Đặt lại mật khẩu · {username}",
            "Chọn đặt mật khẩu trực tiếp hoặc tạo mật khẩu ngẫu nhiên 14 ký tự.",
            "\uE8D7",
            root,
            buttons);

        dialog.Loaded += (_, _) => newPwdInput.Focus();
        var accepted = dialog.ShowDialog() == true && submitted is not null;
        result = submitted;
        return accepted;
    }

    private static bool IsDeliverableExternalEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return false;
        var trimmed = email.Trim();
        var at = trimmed.IndexOf('@');
        if (at <= 0 || at != trimmed.LastIndexOf('@') || at == trimmed.Length - 1) return false;
        var domain = trimmed[(at + 1)..].ToLowerInvariant();
        var dot = domain.LastIndexOf('.');
        if (dot <= 0 || dot >= domain.Length - 2) return false;
        return !domain.EndsWith(".internal", StringComparison.Ordinal)
            && !domain.EndsWith(".local", StringComparison.Ordinal)
            && !domain.EndsWith(".localhost", StringComparison.Ordinal)
            && !domain.EndsWith(".test", StringComparison.Ordinal);
    }
}
