using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace InternalManagement.Desktop.Services;

public sealed class PasswordInputControl
{
    private readonly PasswordBox _passwordBox;
    private readonly TextBox _plainBox;
    private readonly Button _toggleButton;
    private bool _isRevealed;
    private bool _syncing;

    public FrameworkElement Root { get; }

    public event EventHandler? PasswordChanged;

    public string Password
    {
        get => _isRevealed ? _plainBox.Text : _passwordBox.Password;
        set
        {
            var safe = value ?? string.Empty;
            _syncing = true;
            try
            {
                _passwordBox.Password = safe;
                _plainBox.Text = safe;
            }
            finally
            {
                _syncing = false;
            }
            PasswordChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public PasswordInputControl(string placeholderHint = "", Thickness? margin = null)
    {
        var grid = new Grid
        {
            Height = 36,
            Margin = margin ?? new Thickness(0, 0, 0, 10)
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _passwordBox = new PasswordBox
        {
            Height = 36,
            Padding = new Thickness(10, 5, 42, 5),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        if (Application.Current.TryFindResource("ModernPasswordBox") is Style pwdStyle)
            _passwordBox.Style = pwdStyle;

        _plainBox = new TextBox
        {
            Height = 36,
            Padding = new Thickness(10, 5, 42, 5),
            VerticalContentAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed
        };
        if (Application.Current.TryFindResource("ModernTextBox") is Style txtStyle)
            _plainBox.Style = txtStyle;

        var hintBlock = string.IsNullOrWhiteSpace(placeholderHint)
            ? null
            : new TextBlock
            {
                Text = placeholderHint,
                FontSize = 11.5,
                Margin = new Thickness(12, 0, 44, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Opacity = 0.55
            };
        hintBlock?.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

        _toggleButton = new Button
        {
            Content = new TextBlock
            {
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                Text = "\uE7B3",
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            },
            ToolTip = "Hiện / Ẩn mật khẩu",
            Width = 34,
            Height = 30,
            Margin = new Thickness(0, 0, 3, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = System.Windows.Input.Cursors.Hand,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Focusable = false
        };
        _toggleButton.SetResourceReference(Button.ForegroundProperty, "TextMutedBrush");

        void SyncVisibilityHint()
        {
            if (hintBlock is not null)
                hintBlock.Visibility = string.IsNullOrEmpty(Password) ? Visibility.Visible : Visibility.Collapsed;
        }

        _passwordBox.PasswordChanged += (_, _) =>
        {
            if (_syncing) return;
            _syncing = true;
            try { _plainBox.Text = _passwordBox.Password; }
            finally { _syncing = false; }
            SyncVisibilityHint();
            PasswordChanged?.Invoke(this, EventArgs.Empty);
        };

        _plainBox.TextChanged += (_, _) =>
        {
            if (_syncing) return;
            _syncing = true;
            try { _passwordBox.Password = _plainBox.Text; }
            finally { _syncing = false; }
            SyncVisibilityHint();
            PasswordChanged?.Invoke(this, EventArgs.Empty);
        };

        _toggleButton.Click += (_, _) =>
        {
            _isRevealed = !_isRevealed;
            _syncing = true;
            try
            {
                if (_isRevealed)
                {
                    _plainBox.Text = _passwordBox.Password;
                    _passwordBox.Visibility = Visibility.Collapsed;
                    _plainBox.Visibility = Visibility.Visible;
                    _plainBox.CaretIndex = _plainBox.Text.Length;
                    _plainBox.Focus();
                }
                else
                {
                    _passwordBox.Password = _plainBox.Text;
                    _plainBox.Visibility = Visibility.Collapsed;
                    _passwordBox.Visibility = Visibility.Visible;
                    _passwordBox.Focus();
                }
            }
            finally
            {
                _syncing = false;
            }

            if (_toggleButton.Content is TextBlock icon)
                icon.Text = _isRevealed ? "\uED1A" : "\uE7B3";
            _toggleButton.ToolTip = _isRevealed ? "Ẩn mật khẩu" : "Hiện mật khẩu";
        };

        Grid.SetColumnSpan(_passwordBox, 2);
        Grid.SetColumnSpan(_plainBox, 2);
        grid.Children.Add(_passwordBox);
        grid.Children.Add(_plainBox);
        if (hintBlock is not null)
        {
            Grid.SetColumnSpan(hintBlock, 2);
            grid.Children.Add(hintBlock);
        }
        Grid.SetColumn(_toggleButton, 1);
        grid.Children.Add(_toggleButton);

        Root = grid;
    }

    public void Focus()
    {
        if (_isRevealed) _plainBox.Focus();
        else _passwordBox.Focus();
    }

    public void Clear() => Password = string.Empty;
}

public static class ChangePasswordDialog
{
    public static string? ValidateStrongPassword(string? password, string? currentPassword = null)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 12)
            return "Mật khẩu mới phải có ít nhất 12 ký tự.";
        if (password.Length > 256)
            return "Mật khẩu mới không được vượt quá 256 ký tự.";
        if (password != password.Trim())
            return "Mật khẩu mới không được chứa khoảng trắng ở đầu hoặc cuối.";
        if (!password.Any(char.IsUpper))
            return "Mật khẩu mới phải có ít nhất 1 chữ HOA (A–Z).";
        if (!password.Any(char.IsLower))
            return "Mật khẩu mới phải có ít nhất 1 chữ thường (a–z).";
        if (!password.Any(char.IsDigit))
            return "Mật khẩu mới phải có ít nhất 1 chữ số (0–9).";
        if (!password.Any(ch => !char.IsLetterOrDigit(ch)))
            return "Mật khẩu mới phải có ít nhất 1 ký tự đặc biệt (@#$%!...).";
        if (!string.IsNullOrEmpty(currentPassword) && string.Equals(password, currentPassword, StringComparison.Ordinal))
            return "Mật khẩu mới phải khác mật khẩu hiện tại.";
        return null;
    }

    public static (Border Card, Action<string, string?> Update) CreateStrengthChecklist(bool includeMatchRule)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 2, 0, 10)
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardAltBgBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");

        var stack = new StackPanel();

        var strengthHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
        var strengthBadge = new TextBlock
        {
            Text = "Chưa nhập",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold
        };
        strengthBadge.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        DockPanel.SetDock(strengthBadge, Dock.Right);
        strengthHeader.Children.Add(strengthBadge);

        var strengthTitle = new TextBlock
        {
            Text = "Độ mạnh mật khẩu",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold
        };
        strengthTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        strengthHeader.Children.Add(strengthTitle);
        stack.Children.Add(strengthHeader);

        var barTrack = new Border
        {
            Height = 5,
            CornerRadius = new CornerRadius(3),
            Margin = new Thickness(0, 0, 0, 8)
        };
        barTrack.SetResourceReference(Border.BackgroundProperty, "BorderLightBrush");
        var barFill = new Border
        {
            Height = 5,
            CornerRadius = new CornerRadius(3),
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = 0,
            Background = new SolidColorBrush(Color.FromRgb(239, 68, 68))
        };
        barTrack.Child = barFill;
        stack.Children.Add(barTrack);

        var rulesGrid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        var ruleLength = CreateRuleText("○ Tối thiểu 12 ký tự");
        var ruleUpper = CreateRuleText("○ Có chữ HOA (A–Z)");
        var ruleLower = CreateRuleText("○ Có chữ thường (a–z)");
        var ruleDigit = CreateRuleText("○ Có chữ số (0–9)");
        var ruleSpecial = CreateRuleText("○ Có ký tự đặc biệt (@#$%...)");
        var ruleNoSpace = CreateRuleText("○ Không có khoảng trắng đầu/cuối");
        TextBlock? ruleMatch = includeMatchRule ? CreateRuleText("○ Khớp ô xác nhận mật khẩu") : null;

        rulesGrid.Children.Add(ruleLength);
        rulesGrid.Children.Add(ruleUpper);
        rulesGrid.Children.Add(ruleLower);
        rulesGrid.Children.Add(ruleDigit);
        rulesGrid.Children.Add(ruleSpecial);
        rulesGrid.Children.Add(ruleNoSpace);
        if (ruleMatch is not null) rulesGrid.Children.Add(ruleMatch);

        stack.Children.Add(rulesGrid);
        card.Child = stack;

        void Update(string password, string? confirmPassword)
        {
            var pwd = password ?? string.Empty;
            var okLen = pwd.Length >= 12;
            var okUpper = pwd.Any(char.IsUpper);
            var okLower = pwd.Any(char.IsLower);
            var okDigit = pwd.Any(char.IsDigit);
            var okSpecial = pwd.Any(ch => !char.IsLetterOrDigit(ch));
            var okSpace = !string.IsNullOrEmpty(pwd) && pwd == pwd.Trim();

            SetRule(ruleLength, okLen, $"Tối thiểu 12 ký tự ({pwd.Length}/12)");
            SetRule(ruleUpper, okUpper, "Có chữ HOA (A–Z)");
            SetRule(ruleLower, okLower, "Có chữ thường (a–z)");
            SetRule(ruleDigit, okDigit, "Có chữ số (0–9)");
            SetRule(ruleSpecial, okSpecial, "Có ký tự đặc biệt (@#$%...)");
            SetRule(ruleNoSpace, okSpace, "Không có khoảng trắng đầu/cuối");
            if (ruleMatch is not null)
                SetRule(ruleMatch, !string.IsNullOrEmpty(pwd) && pwd == (confirmPassword ?? string.Empty), "Khớp ô xác nhận mật khẩu");

            var score = (okLen ? 1 : 0) + (okUpper ? 1 : 0) + (okLower ? 1 : 0) + (okDigit ? 1 : 0) + (okSpecial ? 1 : 0);
            var maxWidth = barTrack.ActualWidth > 40 ? barTrack.ActualWidth : 380;
            if (string.IsNullOrEmpty(pwd))
            {
                barFill.Width = 0;
                strengthBadge.Text = "Chưa nhập";
                strengthBadge.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            }
            else if (score <= 2)
            {
                barFill.Width = maxWidth * 0.30;
                barFill.Background = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                strengthBadge.Text = "Yếu — chưa đạt chuẩn";
                strengthBadge.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            }
            else if (score <= 4)
            {
                barFill.Width = maxWidth * 0.68;
                barFill.Background = new SolidColorBrush(Color.FromRgb(245, 158, 11));
                strengthBadge.Text = "Trung bình — còn thiếu điều kiện";
                strengthBadge.Foreground = new SolidColorBrush(Color.FromRgb(245, 158, 11));
            }
            else
            {
                barFill.Width = maxWidth;
                barFill.Background = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                strengthBadge.Text = "Mạnh — đạt chuẩn MOLY ERP ✓";
                strengthBadge.Foreground = new SolidColorBrush(Color.FromRgb(16, 185, 129));
            }
        }

        return (card, Update);
    }

    public static PasswordInputControl AddPasswordField(Panel parent, string label, string placeholder = "")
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

        var input = new PasswordInputControl(placeholder);
        parent.Children.Add(input.Root);
        return input;
    }

    public static UIElement BuildChangePasswordPanel(
        ApiClient apiClient,
        bool forcedByPolicy,
        Action<string>? onSuccess = null,
        Button? externalSubmitButton = null)
    {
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

        var currentBox = AddPasswordField(root, "Mật khẩu hiện tại *", "Nhập mật khẩu đang sử dụng");
        var newBox = AddPasswordField(root, "Mật khẩu mới (tối thiểu 12 ký tự) *", "Ví dụ: Anh11223344@");
        var confirmBox = AddPasswordField(root, "Xác nhận mật khẩu mới *", "Nhập lại mật khẩu mới để xác nhận");

        var (checklistCard, updateChecklist) = CreateStrengthChecklist(includeMatchRule: true);
        root.Children.Add(checklistCard);

        var statusBanner = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(11, 8, 11, 8),
            Margin = new Thickness(0, 0, 0, 8),
            Visibility = Visibility.Collapsed
        };
        var statusText = new TextBlock
        {
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeights.SemiBold
        };
        statusBanner.Child = statusText;
        root.Children.Add(statusBanner);

        newBox.PasswordChanged += (_, _) => updateChecklist(newBox.Password, confirmBox.Password);
        confirmBox.PasswordChanged += (_, _) => updateChecklist(newBox.Password, confirmBox.Password);

        var submitBtn = externalSubmitButton;
        if (submitBtn is null)
        {
            var actionRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 0, 0) };
            submitBtn = new Button
            {
                Content = "Cập nhật mật khẩu",
                MinWidth = 152,
                Height = 35,
                Padding = new Thickness(16, 0, 16, 0)
            };
            if (Application.Current.TryFindResource("PrimaryGradientButton") is Style saveStyle)
                submitBtn.Style = saveStyle;
            actionRow.Children.Add(submitBtn);
            root.Children.Add(actionRow);
        }

        void ShowBanner(string message, bool isError)
        {
            statusText.Text = isError ? $"⚠ {message}" : $"✓ {message}";
            if (isError)
            {
                statusBanner.Background = new SolidColorBrush(Color.FromArgb(35, 239, 68, 68));
                statusBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(220, 38, 38));
                statusText.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
            }
            else
            {
                statusBanner.Background = new SolidColorBrush(Color.FromArgb(35, 16, 185, 129));
                statusBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(5, 150, 105));
                statusText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            }
            statusBanner.Visibility = Visibility.Visible;
        }

        var defaultLabel = submitBtn.Content;
        submitBtn.Click += async (_, _) =>
        {
            statusBanner.Visibility = Visibility.Collapsed;
            var cur = currentBox.Password;
            var next = newBox.Password;
            var confirm = confirmBox.Password;

            if (string.IsNullOrWhiteSpace(cur))
            {
                ShowBanner("Vui lòng nhập mật khẩu hiện tại.", isError: true);
                currentBox.Focus();
                return;
            }

            var policyError = ValidateStrongPassword(next, cur);
            if (policyError is not null)
            {
                ShowBanner(policyError, isError: true);
                newBox.Focus();
                return;
            }

            if (next != confirm)
            {
                ShowBanner("Xác nhận mật khẩu mới chưa khớp.", isError: true);
                confirmBox.Focus();
                return;
            }

            submitBtn.IsEnabled = false;
            submitBtn.Content = "Đang cập nhật...";
            try
            {
                var (ok, message) = await apiClient.ChangePasswordAsync(cur, next);
                if (!ok)
                {
                    ShowBanner(message, isError: true);
                    return;
                }

                currentBox.Clear();
                newBox.Clear();
                confirmBox.Clear();
                updateChecklist(string.Empty, string.Empty);
                ShowBanner(message, isError: false);
                onSuccess?.Invoke(message);
            }
            catch (Exception ex)
            {
                ShowBanner($"Không thể đổi mật khẩu: {ex.Message}", isError: true);
            }
            finally
            {
                submitBtn.IsEnabled = true;
                submitBtn.Content = defaultLabel;
            }
        };

        return root;
    }

    public static bool TryShow(Window owner, ApiClient apiClient, bool forcedByPolicy = false)
    {
        var changed = false;
        var dialog = new Window
        {
            Owner = owner,
            Title = forcedByPolicy ? "Bắt buộc đổi mật khẩu mới" : "Đổi mật khẩu tài khoản",
            Width = 540,
            MinWidth = 480,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = new Button { Content = forcedByPolicy ? "Để sau" : "Hủy", Width = 92, Height = 35, IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        var saveBtn = new Button { Content = "Đổi mật khẩu", MinWidth = 136, Padding = new Thickness(14, 0, 14, 0), Height = 35, IsDefault = true };
        if (Application.Current.TryFindResource("OutlineButton") is Style cancelStyle) cancelBtn.Style = cancelStyle;
        if (Application.Current.TryFindResource("PrimaryGradientButton") is Style saveStyle) saveBtn.Style = saveStyle;
        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(saveBtn);

        var body = BuildChangePasswordPanel(
            apiClient,
            forcedByPolicy,
            onSuccess: msg =>
            {
                changed = true;
                MessageBox.Show(dialog, msg, "Đổi mật khẩu thành công", MessageBoxButton.OK, MessageBoxImage.Information);
                dialog.DialogResult = true;
            },
            externalSubmitButton: saveBtn);

        DialogChrome.BuildModalShell(
            dialog,
            forcedByPolicy ? "Bắt buộc đổi mật khẩu" : "Đổi mật khẩu tài khoản",
            "Phiên hiện tại được tự động làm mới sau khi đổi; toàn bộ thiết bị cũ khác sẽ bị đăng xuất.",
            "\uE8D7",
            body,
            buttons);

        dialog.ShowDialog();
        return changed;
    }

    private static TextBlock CreateRuleText(string text)
    {
        var tb = new TextBlock { Text = text, FontSize = 11, Margin = new Thickness(0, 1.5, 6, 1.5) };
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
