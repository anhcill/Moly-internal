using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace InternalManagement.Desktop.Services;

public sealed record SecurityCenterResult(bool? TwoFactorEnabled, bool PasswordChanged);

public static class SecurityCenterDialog
{
    public static bool PromptTwoFactorOtp(Window owner, string username, out string otpCode)
    {
        otpCode = string.Empty;
        string? entered = null;

        var dialog = new Window
        {
            Owner = owner,
            Title = "Xác thực 2 lớp (2FA)",
            Width = 440,
            MinWidth = 400,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };

        var root = new StackPanel();
        var hint = new TextBlock
        {
            Text = $"Tài khoản '{username}' đã bật bảo mật 2 lớp (2FA). Nhập mã OTP 6 số từ Google Authenticator hoặc 1 mã khôi phục 8 ký tự.",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        root.Children.Add(hint);

        var codeBox = new TextBox
        {
            Height = 40,
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            MaxLength = 16,
            Margin = new Thickness(0, 0, 0, 8)
        };
        if (Application.Current.TryFindResource("ModernTextBox") is Style tbStyle) codeBox.Style = tbStyle;
        root.Children.Add(codeBox);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = new Button { Content = "Hủy", Width = 90, Height = 34, IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        var verifyBtn = new Button { Content = "Xác nhận OTP", Width = 136, Height = 34, IsDefault = true };
        if (Application.Current.TryFindResource("OutlineButton") is Style cancelStyle) cancelBtn.Style = cancelStyle;
        if (Application.Current.TryFindResource("PrimaryGradientButton") is Style saveStyle) verifyBtn.Style = saveStyle;

        verifyBtn.Click += (_, _) =>
        {
            var raw = codeBox.Text?.Trim() ?? string.Empty;
            if (raw.Length < 6)
            {
                MessageBox.Show("Vui lòng nhập đủ 6 chữ số OTP hoặc mã khôi phục.", "Thiếu mã OTP", MessageBoxButton.OK, MessageBoxImage.Warning);
                codeBox.Focus();
                return;
            }
            entered = raw;
            dialog.DialogResult = true;
            dialog.Close();
        };

        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(verifyBtn);

        DialogChrome.BuildModalShell(dialog, "Xác thực 2 lớp (2FA)", "Bảo vệ đăng nhập MOLY ERP", "\uE72E", root, buttons);
        dialog.Loaded += (_, _) => codeBox.Focus();
        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(entered))
        {
            otpCode = entered;
            return true;
        }
        return false;
    }

    public static SecurityCenterResult Show(Window owner, ApiClient apiClient, ApiClient.UserInfo? currentUser)
    {
        bool? updatedTwoFactorState = null;
        var passwordChanged = false;
        var is2FaEnabled = currentUser?.TwoFactorEnabled == true;

        var dialog = new Window
        {
            Owner = owner,
            Title = "Tài khoản & Bảo mật cá nhân",
            Width = 800,
            MinWidth = 680,
            Height = Math.Min(700, Math.Max(560, SystemParameters.WorkArea.Height - 40)),
            ResizeMode = ResizeMode.CanResizeWithGrip,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };

        var tabControl = new TabControl { Background = Brushes.Transparent, BorderThickness = new Thickness(0) };

        // Placeholder reload delegate filled when sessions tab is created
        Func<Task>? reloadSessionsAsync = null;

        // ── TAB 1: TÀI KHOẢN & ĐỔI MẬT KHẨU (MỞ MẶC ĐỊNH) ──
        var accountScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(0, 10, 0, 0)
        };
        var accountRoot = new StackPanel();

        // Profile summary card
        var profileCard = new Border
        {
            CornerRadius = new CornerRadius(11),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 0, 0, 12)
        };
        profileCard.SetResourceReference(Border.BackgroundProperty, "CardAltBgBrush");
        profileCard.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");

        var profileGrid = new Grid();
        profileGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        profileGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        profileGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var displayName = string.IsNullOrWhiteSpace(currentUser?.FullName) ? (currentUser?.Username ?? "Người dùng") : currentUser.FullName;
        var initials = string.Concat(displayName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w[0])).ToUpperInvariant();
        if (initials.Length > 2) initials = initials[..2];
        if (string.IsNullOrEmpty(initials)) initials = "ML";

        var avatar = new Border
        {
            Width = 48,
            Height = 48,
            CornerRadius = new CornerRadius(24),
            Margin = new Thickness(0, 0, 14, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        avatar.SetResourceReference(Border.BackgroundProperty, "PrimaryBrush");
        avatar.Child = new TextBlock
        {
            Text = initials,
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(avatar, 0);
        profileGrid.Children.Add(avatar);

        var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var nameRow = new StackPanel { Orientation = Orientation.Horizontal };
        var fullNameTb = new TextBlock
        {
            Text = displayName,
            FontSize = 15,
            FontWeight = FontWeights.Bold
        };
        fullNameTb.SetResourceReference(TextBlock.ForegroundProperty, "TextDarkBrush");
        nameRow.Children.Add(fullNameTb);

        var usernamePill = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        usernamePill.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        var usernameTb = new TextBlock
        {
            Text = $"@{currentUser?.Username ?? "—"}",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(129, 140, 248))
        };
        usernamePill.Child = usernameTb;
        nameRow.Children.Add(usernamePill);
        infoStack.Children.Add(nameRow);

        var metaParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(currentUser?.Email)) metaParts.Add(currentUser.Email);
        if (!string.IsNullOrWhiteSpace(currentUser?.DefaultBusinessUnitCode)) metaParts.Add($"Đơn vị: {currentUser.DefaultBusinessUnitCode}");
        var metaTb = new TextBlock
        {
            Text = metaParts.Count > 0 ? string.Join("  ·  ", metaParts) : "Tài khoản nội bộ MOLY ERP",
            FontSize = 11.5,
            Margin = new Thickness(0, 3, 0, 0),
            TextWrapping = TextWrapping.Wrap
        };
        metaTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        infoStack.Children.Add(metaTb);

        var rolesText = currentUser?.Roles is { Count: > 0 } ? string.Join(", ", currentUser.Roles) : "Chưa gán vai trò";
        var permCount = currentUser?.Permissions?.Count ?? 0;
        var rbacTb = new TextBlock
        {
            Text = $"Vai trò: {rolesText}  ·  {permCount} quyền truy cập",
            FontSize = 11.5,
            Margin = new Thickness(0, 2, 0, 0),
            TextWrapping = TextWrapping.Wrap
        };
        rbacTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        infoStack.Children.Add(rbacTb);

        Grid.SetColumn(infoStack, 1);
        profileGrid.Children.Add(infoStack);

        var twoFaBadge = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 5, 10, 5),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0)
        };
        var twoFaBadgeText = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold };
        twoFaBadge.Child = twoFaBadgeText;
        Grid.SetColumn(twoFaBadge, 2);
        profileGrid.Children.Add(twoFaBadge);

        void UpdateProfile2FaBadge()
        {
            if (is2FaEnabled)
            {
                twoFaBadge.Background = new SolidColorBrush(Color.FromArgb(35, 16, 185, 129));
                twoFaBadgeText.Text = "2FA: Đang bật ✓";
                twoFaBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(16, 185, 129));
            }
            else
            {
                twoFaBadge.Background = new SolidColorBrush(Color.FromArgb(35, 245, 158, 11));
                twoFaBadgeText.Text = "2FA: Chưa bật";
                twoFaBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(245, 158, 11));
            }
        }
        UpdateProfile2FaBadge();

        profileCard.Child = profileGrid;
        accountRoot.Children.Add(profileCard);

        // Inline Change Password Card
        var pwdCard = DialogChrome.CreateSectionCard(
            accountRoot,
            "Đổi mật khẩu đăng nhập",
            "Sau khi đổi thành công, phiên trên máy này được tự động cấp token mới (không bị văng ra) và tất cả thiết bị đăng nhập cũ khác sẽ bị đăng xuất.");

        var inlinePwdPanel = ChangePasswordDialog.BuildChangePasswordPanel(
            apiClient,
            forcedByPolicy: currentUser?.MustChangePassword == true,
            onSuccess: _msg =>
            {
                passwordChanged = true;
                if (reloadSessionsAsync is not null)
                    _ = reloadSessionsAsync();
            });
        pwdCard.Children.Add(inlinePwdPanel);

        accountScroll.Content = accountRoot;
        tabControl.Items.Add(new TabItem { Header = "Tài khoản & Đổi mật khẩu", FontWeight = FontWeights.SemiBold, Content = accountScroll });

        // ── TAB 2: XÁC THỰC 2 LỚP (2FA TOTP) ──
        var twoFaRoot = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var statusCard = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 0, 12)
        };
        statusCard.SetResourceReference(Border.BackgroundProperty, "CardAltBgBrush");
        statusCard.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");

        var statusStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var statusHeading = new TextBlock { FontSize = 14, FontWeight = FontWeights.Bold };
        statusHeading.SetResourceReference(TextBlock.ForegroundProperty, "TextDarkBrush");
        var statusDesc = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        statusDesc.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        statusStack.Children.Add(statusHeading);
        statusStack.Children.Add(statusDesc);
        statusCard.Child = statusStack;
        twoFaRoot.Children.Add(statusCard);

        // Setup panel (when 2FA is OFF)
        var setupHost = new StackPanel();
        var startSetupBtn = new Button { Content = "Khởi tạo mã QR Google Authenticator", Height = 34, Padding = new Thickness(14, 0, 14, 0), HorizontalAlignment = HorizontalAlignment.Left };
        if (Application.Current.TryFindResource("PrimaryGradientButton") is Style primaryStyle) startSetupBtn.Style = primaryStyle;
        setupHost.Children.Add(startSetupBtn);

        var qrSetupContainer = new Grid { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 0) };
        qrSetupContainer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        qrSetupContainer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        qrSetupContainer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var qrBorder = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(10), Padding = new Thickness(8), VerticalAlignment = VerticalAlignment.Top };
        var qrImg = new Image { Width = 190, Height = 190, Stretch = Stretch.Uniform };
        qrBorder.Child = qrImg;
        Grid.SetColumn(qrBorder, 0);
        qrSetupContainer.Children.Add(qrBorder);

        var setupRight = new StackPanel();
        var keyLbl = new TextBlock { Text = "Khóa bí mật (nhập tay nếu không quét QR):", FontSize = 11, FontWeight = FontWeights.SemiBold };
        keyLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        setupRight.Children.Add(keyLbl);

        var keyBox = new TextBox { IsReadOnly = true, Height = 34, FontWeight = FontWeights.Bold, FontSize = 13, Margin = new Thickness(0, 4, 0, 10), Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center };
        if (Application.Current.TryFindResource("ModernTextBox") is Style tbStyle) keyBox.Style = tbStyle;
        setupRight.Children.Add(keyBox);

        var otpLbl = new TextBlock { Text = "Nhập mã OTP 6 số hiển thị trên Authenticator để hoàn tất kích hoạt:", FontSize = 11, FontWeight = FontWeights.SemiBold };
        otpLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        setupRight.Children.Add(otpLbl);

        var verifyRow = new DockPanel { Margin = new Thickness(0, 4, 0, 8) };
        var enableBtn = new Button { Content = "Kích hoạt 2FA", Height = 34, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(8, 0, 0, 0) };
        if (Application.Current.TryFindResource("PrimaryGradientButton") is Style pStyle) enableBtn.Style = pStyle;
        DockPanel.SetDock(enableBtn, Dock.Right);
        verifyRow.Children.Add(enableBtn);

        var otpInput = new TextBox { Height = 34, FontSize = 15, FontWeight = FontWeights.Bold, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 8 };
        if (Application.Current.TryFindResource("ModernTextBox") is Style tbStyle2) otpInput.Style = tbStyle2;
        verifyRow.Children.Add(otpInput);
        setupRight.Children.Add(verifyRow);

        var recoveryBox = new TextBox
        {
            IsReadOnly = true,
            Visibility = Visibility.Collapsed,
            Height = 96,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(0, 6, 0, 0)
        };
        if (Application.Current.TryFindResource("ModernTextBox") is Style tbStyle3) recoveryBox.Style = tbStyle3;
        setupRight.Children.Add(recoveryBox);

        Grid.SetColumn(setupRight, 2);
        qrSetupContainer.Children.Add(setupRight);
        setupHost.Children.Add(qrSetupContainer);
        twoFaRoot.Children.Add(setupHost);

        // Disable panel (when 2FA is ON)
        var disableHost = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        var disInfo = new TextBlock { Text = "Để tắt xác thực 2 lớp (2FA), nhập mật khẩu hiện tại và 1 mã OTP hoặc mã khôi phục:", FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        disInfo.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        disableHost.Children.Add(disInfo);

        var disPwdInput = ChangePasswordDialog.AddPasswordField(disableHost, "Mật khẩu hiện tại", "Nhập mật khẩu để xác nhận");

        var disOtpLbl = new TextBlock { Text = "Mã OTP 6 số hoặc mã khôi phục", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        disOtpLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        disableHost.Children.Add(disOtpLbl);

        var disOtpBox = new TextBox { Height = 34, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) };
        if (Application.Current.TryFindResource("ModernTextBox") is Style tbStyle4) disOtpBox.Style = tbStyle4;
        disableHost.Children.Add(disOtpBox);

        var disableBtn = new Button { Content = "Tắt xác thực 2 lớp (2FA)", Height = 34, Padding = new Thickness(14, 0, 14, 0), HorizontalAlignment = HorizontalAlignment.Left };
        if (Application.Current.TryFindResource("DangerOutlineButton") is Style dangerStyle) disableBtn.Style = dangerStyle;
        disableHost.Children.Add(disableBtn);
        twoFaRoot.Children.Add(disableHost);

        void RefreshTwoFaVisualState()
        {
            statusHeading.Text = is2FaEnabled ? "Xác thực 2 lớp (2FA): ĐANG BẬT ✓" : "Xác thực 2 lớp (2FA): CHƯA BẬT";
            statusDesc.Text = is2FaEnabled
                ? "Tài khoản của bạn được bảo vệ bằng mã OTP 6 số TOTP mỗi lần đăng nhập."
                : "Khuyên bật 2FA bằng Google Authenticator / Microsoft Authenticator để bảo vệ tài khoản nội bộ MOLY.";
            setupHost.Visibility = is2FaEnabled ? Visibility.Collapsed : Visibility.Visible;
            disableHost.Visibility = is2FaEnabled ? Visibility.Visible : Visibility.Collapsed;
            UpdateProfile2FaBadge();
        }
        RefreshTwoFaVisualState();

        startSetupBtn.Click += async (_, _) =>
        {
            startSetupBtn.IsEnabled = false;
            var setup = await apiClient.SetupTwoFactorAsync();
            startSetupBtn.IsEnabled = true;
            if (setup is null)
            {
                MessageBox.Show(apiClient.LastManagementOperationError ?? "Không khởi tạo được khóa 2FA.", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            keyBox.Text = setup.FormattedKey;
            try
            {
                var qrUrl = $"https://api.qrserver.com/v1/create-qr-code/?size=190x190&data={Uri.EscapeDataString(setup.OtpAuthUri)}";
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(qrUrl, UriKind.Absolute);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                qrImg.Source = bmp;
            }
            catch { }
            qrSetupContainer.Visibility = Visibility.Visible;
            otpInput.Focus();
        };

        enableBtn.Click += async (_, _) =>
        {
            enableBtn.IsEnabled = false;
            var res = await apiClient.EnableTwoFactorAsync(otpInput.Text?.Trim() ?? string.Empty);
            enableBtn.IsEnabled = true;
            if (res is null)
            {
                MessageBox.Show(apiClient.LastManagementOperationError ?? "Mã OTP chưa chính xác.", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            is2FaEnabled = true;
            updatedTwoFactorState = true;
            recoveryBox.Text = "8 MÃ KHÔI PHỤC 1 LẦN (LƯU LẠI AN TOÀN):\n" + string.Join("   ", res.RecoveryCodes);
            recoveryBox.Visibility = Visibility.Visible;
            try { Clipboard.SetText(recoveryBox.Text); } catch { }
            MessageBox.Show("Đã bật 2FA thành công! 8 mã khôi phục đã được sao chép vào Clipboard — hãy lưu lại nơi an toàn.", "Bật 2FA thành công", MessageBoxButton.OK, MessageBoxImage.Information);
            RefreshTwoFaVisualState();
        };

        disableBtn.Click += async (_, _) =>
        {
            disableBtn.IsEnabled = false;
            var ok = await apiClient.DisableTwoFactorAsync(disPwdInput.Password, disOtpBox.Text?.Trim() ?? string.Empty);
            disableBtn.IsEnabled = true;
            if (!ok)
            {
                MessageBox.Show(apiClient.LastManagementOperationError ?? "Không thể tắt 2FA.", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            is2FaEnabled = false;
            updatedTwoFactorState = false;
            disPwdInput.Clear();
            disOtpBox.Text = string.Empty;
            RefreshTwoFaVisualState();
        };

        tabControl.Items.Add(new TabItem { Header = "Xác thực 2 lớp (2FA)", FontWeight = FontWeights.SemiBold, Content = twoFaRoot });

        // ── TAB 3: THIẾT BỊ ĐANG ĐĂNG NHẬP (ACTIVE SESSIONS) ──
        var sessionsGrid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        sessionsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sessionsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var sessToolbar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var revokeBtn = new Button { Content = "Đăng xuất thiết bị đã chọn", Height = 32, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(8, 0, 0, 0) };
        if (Application.Current.TryFindResource("DangerOutlineButton") is Style dStyle) revokeBtn.Style = dStyle;
        var reloadSessBtn = new Button { Content = "↻ Tải lại", Height = 32, Padding = new Thickness(10, 0, 10, 0) };
        if (Application.Current.TryFindResource("OutlineButton") is Style oStyle) reloadSessBtn.Style = oStyle;

        var sessBtns = new StackPanel { Orientation = Orientation.Horizontal };
        sessBtns.Children.Add(reloadSessBtn);
        sessBtns.Children.Add(revokeBtn);
        DockPanel.SetDock(sessBtns, Dock.Right);
        sessToolbar.Children.Add(sessBtns);

        var sessNote = new TextBlock { Text = "Danh sách các phiên đang đăng nhập bằng tài khoản của bạn. Bạn có thể đăng xuất từ xa bất kỳ thiết bị nào.", FontSize = 11.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        sessNote.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        sessToolbar.Children.Add(sessNote);
        Grid.SetRow(sessToolbar, 0);
        sessionsGrid.Children.Add(sessToolbar);

        var sessDataGrid = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            SelectionMode = DataGridSelectionMode.Single,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            MinRowHeight = 42,
            MinHeight = 300
        };
        sessDataGrid.Columns.Add(new DataGridTextColumn { Header = "THIẾT BỊ", Binding = new System.Windows.Data.Binding(nameof(ApiClient.ActiveSessionItem.DeviceName)), Width = new DataGridLength(1.4, DataGridLengthUnitType.Star) });
        sessDataGrid.Columns.Add(new DataGridTextColumn { Header = "ĐỊA CHỈ IP", Binding = new System.Windows.Data.Binding(nameof(ApiClient.ActiveSessionItem.IpAddress)), Width = 120 });
        sessDataGrid.Columns.Add(new DataGridTextColumn { Header = "ĐĂNG NHẬP LÚC", Binding = new System.Windows.Data.Binding(nameof(ApiClient.ActiveSessionItem.CreatedAtDisplay)), Width = 132 });
        sessDataGrid.Columns.Add(new DataGridTextColumn { Header = "DÙNG GẦN NHẤT", Binding = new System.Windows.Data.Binding(nameof(ApiClient.ActiveSessionItem.LastUsedDisplay)), Width = 132 });
        sessDataGrid.Columns.Add(new DataGridTextColumn { Header = "HẾT HẠN", Binding = new System.Windows.Data.Binding(nameof(ApiClient.ActiveSessionItem.ExpiresDisplay)), Width = 100 });
        Grid.SetRow(sessDataGrid, 1);
        sessionsGrid.Children.Add(sessDataGrid);

        var sessionsTab = new TabItem { Header = "Thiết bị đang đăng nhập", FontWeight = FontWeights.SemiBold, Content = sessionsGrid };
        reloadSessionsAsync = async () =>
        {
            var items = await apiClient.GetActiveSessionsAsync() ?? [];
            sessDataGrid.ItemsSource = items;
            sessionsTab.Header = $"Thiết bị đang đăng nhập ({items.Count})";
        };

        reloadSessBtn.Click += async (_, _) => await reloadSessionsAsync();
        revokeBtn.Click += async (_, _) =>
        {
            if (sessDataGrid.SelectedItem is not ApiClient.ActiveSessionItem selected)
            {
                MessageBox.Show("Vui lòng chọn 1 thiết bị để đăng xuất từ xa.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (await apiClient.RevokeSessionAsync(selected.Id))
                await reloadSessionsAsync();
        };

        tabControl.Items.Add(sessionsTab);
        tabControl.SelectedIndex = 0;

        var footerButtons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var closeBtn = new Button { Content = "Đóng", Width = 96, Height = 34, IsCancel = true };
        if (Application.Current.TryFindResource("OutlineButton") is Style clStyle) closeBtn.Style = clStyle;
        footerButtons.Children.Add(closeBtn);

        DialogChrome.BuildModalShell(dialog, "Tài khoản & Bảo mật cá nhân", "Xem hồ sơ tài khoản, đổi mật khẩu trực tiếp, bật 2FA và quản lý thiết bị đăng nhập", "\uE8D7", tabControl, footerButtons);
        dialog.Loaded += async (_, _) => await reloadSessionsAsync();
        dialog.ShowDialog();
        return new SecurityCenterResult(updatedTwoFactorState, passwordChanged);
    }
}
