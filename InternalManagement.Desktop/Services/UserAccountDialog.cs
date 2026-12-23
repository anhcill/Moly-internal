using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace InternalManagement.Desktop.Services;

public sealed record UserAccountDialogResult(
    string Username,
    string Email,
    string FullName,
    string? PhoneNumber,
    string? Password,
    Guid? DefaultBusinessUnitId,
    IReadOnlyList<Guid> RoleIds,
    Guid? EmployeeId,
    bool MustChangePassword);

public static class UserAccountDialog
{
    public static bool TryShow(
        Window owner,
        IReadOnlyList<ApiClient.RoleItem> roles,
        IReadOnlyList<ApiClient.BusinessUnitItem> businessUnits,
        IReadOnlyList<ApiClient.EmployeeItem> employees,
        out UserAccountDialogResult? result,
        ApiClient.UserManagementItem? existing = null)
    {
        result = null;
        UserAccountDialogResult? submitted = null;
        var editing = existing is not null;

        var dialog = new Window
        {
            Owner = owner,
            Title = editing ? $"Sửa tài khoản · {existing!.Username}" : "Tạo tài khoản người dùng mới",
            Width = 820,
            MinWidth = 680,
            Height = Math.Min(700, Math.Max(520, SystemParameters.WorkArea.Height - 36)),
            MaxHeight = Math.Max(540, SystemParameters.WorkArea.Height - 28),
            ResizeMode = ResizeMode.CanResizeWithGrip,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };

        var root = new StackPanel();

        // ── Account status summary card (Edit mode) ──
        if (editing && existing is not null)
        {
            var summaryCard = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 0, 0, 12)
            };
            summaryCard.SetResourceReference(Border.BackgroundProperty, "CardAltBgBrush");
            summaryCard.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");

            var infoGrid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
            void AddMetaItem(string title, string val)
            {
                var cell = new StackPanel { Margin = new Thickness(0, 2, 10, 2) };
                var t = new TextBlock { Text = title, FontSize = 10.5, FontWeight = FontWeights.SemiBold };
                t.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                var v = new TextBlock { Text = val, FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
                v.SetResourceReference(TextBlock.ForegroundProperty, "TextDarkBrush");
                cell.Children.Add(t);
                cell.Children.Add(v);
                infoGrid.Children.Add(cell);
            }

            AddMetaItem("TRẠNG THÁI", existing.StatusDisplay);
            AddMetaItem("ĐĂNG NHẬP GẦN NHẤT", existing.LastLoginDisplay);
            AddMetaItem("CHÍNH SÁCH MẬT KHẨU", existing.MustChangePassword ? "Cần đổi khi đăng nhập" : "Bình thường");
            summaryCard.Child = infoGrid;
            root.Children.Add(summaryCard);
        }

        // ── Section 1: Linked Employee & Identity ──
        var identitySection = DialogChrome.CreateSectionCard(
            root,
            "1. Thông tin tài khoản & liên kết nhân sự",
            editing
                ? "Cập nhật thông tin liên hệ, đơn vị mặc định và liên kết hồ sơ nhân sự."
                : "Chọn hồ sơ nhân sự (tùy chọn) để tự động điền Họ tên, Email, SĐT và gợi ý Tên đăng nhập.");

        var employeeChoices = new List<PromptOption> { new(string.Empty, "-- Không liên kết hồ sơ nhân sự --") };
        employeeChoices.AddRange(employees
            .Where(e => !e.UserId.HasValue || (editing && e.UserId == existing!.Id))
            .OrderBy(e => e.EmployeeCode)
            .Select(e => new PromptOption(e.Id.ToString(), $"{e.EmployeeCode} — {e.FullName} ({e.Email})")));

        var employeeCombo = CreateCombo(employeeChoices, existing?.LinkedEmployeeId?.ToString() ?? string.Empty);
        identitySection.Children.Add(BuildLabeled("Liên kết hồ sơ nhân sự (tự động điền thông tin)", employeeCombo));

        var row1 = TwoColumns(identitySection);
        var usernameBox = CreateTextBox(existing?.Username ?? string.Empty);
        if (editing)
        {
            usernameBox.IsReadOnly = true;
            usernameBox.Opacity = 0.72;
        }
        row1.Left.Children.Add(BuildLabeled(editing ? "Tên đăng nhập" : "Tên đăng nhập (tự gợi ý, có thể sửa) *", usernameBox));
        var fullNameBox = CreateTextBox(existing?.FullName ?? string.Empty);
        row1.Right.Children.Add(BuildLabeled("Họ và tên *", fullNameBox));

        var row2 = TwoColumns(identitySection);
        var emailBox = CreateTextBox(existing?.Email ?? string.Empty);
        row2.Left.Children.Add(BuildLabeled("Email *", emailBox));
        var phoneBox = CreateTextBox(existing?.PhoneNumber ?? string.Empty);
        row2.Right.Children.Add(BuildLabeled("Số điện thoại", phoneBox));

        var buChoices = new List<PromptOption> { new(string.Empty, "Toàn công ty (mặc định)") };
        buChoices.AddRange(businessUnits.Select(b => new PromptOption(b.Id.ToString(), $"{b.Code} — {b.Name}")));
        var buCombo = CreateCombo(buChoices, existing?.DefaultBusinessUnitId?.ToString() ?? string.Empty);
        identitySection.Children.Add(BuildLabeled("Đơn vị kinh doanh mặc định", buCombo));

        // ── Section 2: Password Policy (Create mode) ──
        CheckBox? autoPasswordCheck = null;
        PasswordInputControl? manualPasswordInput = null;
        CheckBox? mustChangeCheck = null;
        if (!editing)
        {
            var pwdSection = DialogChrome.CreateSectionCard(
                root,
                "2. Mật khẩu khởi tạo",
                "Chọn tự động tạo mật khẩu ngẫu nhiên 14 ký tự hoặc tự nhập mật khẩu cố định (≥12 ký tự).");

            autoPasswordCheck = new CheckBox
            {
                Content = "Tự động tạo mật khẩu mạnh 14 ký tự (hiển thị 1 lần để sao chép gửi nhân sự)",
                IsChecked = true,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8)
            };
            autoPasswordCheck.SetResourceReference(CheckBox.ForegroundProperty, "TextDarkBrush");
            pwdSection.Children.Add(autoPasswordCheck);

            var manualHost = new StackPanel { Visibility = Visibility.Collapsed };
            manualPasswordInput = ChangePasswordDialog.AddPasswordField(
                manualHost,
                "Nhập mật khẩu khởi tạo (≥12 ký tự: HOA, thường, số, ký tự đặc biệt) *",
                "Ví dụ: Anh11223344@");
            var (checklistCard, updateChecklist) = ChangePasswordDialog.CreateStrengthChecklist(includeMatchRule: false);
            manualHost.Children.Add(checklistCard);
            manualPasswordInput.PasswordChanged += (_, _) => updateChecklist(manualPasswordInput.Password, null);
            pwdSection.Children.Add(manualHost);

            mustChangeCheck = new CheckBox
            {
                Content = "Bắt buộc đổi mật khẩu ở lần đăng nhập đầu tiên",
                IsChecked = true,
                FontSize = 12
            };
            mustChangeCheck.SetResourceReference(CheckBox.ForegroundProperty, "TextMutedBrush");
            pwdSection.Children.Add(mustChangeCheck);

            autoPasswordCheck.Checked += (_, _) =>
            {
                manualHost.Visibility = Visibility.Collapsed;
                mustChangeCheck.IsChecked = true;
            };
            autoPasswordCheck.Unchecked += (_, _) =>
            {
                manualHost.Visibility = Visibility.Visible;
                mustChangeCheck.IsChecked = false;
                manualPasswordInput.Focus();
            };
        }

        // ── Section 3: Roles Assignment ──
        var roleSection = DialogChrome.CreateSectionCard(
            root,
            editing ? "2. Vai trò & Phạm vi quyền (RBAC)" : "3. Vai trò & Phạm vi quyền (RBAC)",
            "Chọn một hoặc nhiều vai trò. Có thể tinh chỉnh chi tiết quyền từng vai trò tại tab Ma trận phân quyền.");

        var selectedRoleIds = existing?.Roles.Select(r => r.Id).ToHashSet() ?? new HashSet<Guid>();
        var roleCheckboxes = new List<(Guid RoleId, CheckBox Box)>();
        var roleGrid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };

        foreach (var role in roles)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 8, 8)
            };
            card.SetResourceReference(Border.BackgroundProperty, "CardAltBgBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");

            var cb = new CheckBox
            {
                IsChecked = selectedRoleIds.Contains(role.Id),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            var contentStack = new StackPanel { Margin = new Thickness(4, 0, 0, 0) };
            var titleLine = new TextBlock
            {
                Text = $"{role.Name} ({role.Code})",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            };
            titleLine.SetResourceReference(TextBlock.ForegroundProperty, "TextDarkBrush");
            var descLine = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(role.Description) ? $"{role.PermissionIds.Count} quyền" : $"{role.Description} · {role.PermissionIds.Count} quyền",
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 1, 0, 0)
            };
            descLine.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            contentStack.Children.Add(titleLine);
            contentStack.Children.Add(descLine);
            cb.Content = contentStack;

            card.Child = cb;
            roleGrid.Children.Add(card);
            roleCheckboxes.Add((role.Id, cb));
        }
        roleSection.Children.Add(roleGrid);

        // ── Smart auto-fill wiring ──
        var usernameEditedManually = editing;
        var suppressAuto = false;

        employeeCombo.SelectionChanged += (_, _) =>
        {
            if (suppressAuto || !Guid.TryParse(employeeCombo.SelectedValue as string, out var empId)) return;
            var emp = employees.FirstOrDefault(e => e.Id == empId);
            if (emp is null) return;

            suppressAuto = true;
            try
            {
                if (string.IsNullOrWhiteSpace(fullNameBox.Text) || !editing) fullNameBox.Text = emp.FullName;
                if (string.IsNullOrWhiteSpace(emailBox.Text) || !editing) emailBox.Text = emp.Email;
                if (string.IsNullOrWhiteSpace(phoneBox.Text) || !editing) phoneBox.Text = emp.Phone ?? string.Empty;
                if (emp.BusinessUnitId.HasValue && buChoices.Any(b => b.Value == emp.BusinessUnitId.Value.ToString()))
                    buCombo.SelectedValue = emp.BusinessUnitId.Value.ToString();
                if (!editing && !usernameEditedManually)
                    usernameBox.Text = SuggestUsername(emp.FullName, emp.Email);
            }
            finally
            {
                suppressAuto = false;
            }
        };

        fullNameBox.TextChanged += (_, _) =>
        {
            if (suppressAuto || editing || usernameEditedManually) return;
            suppressAuto = true;
            try { usernameBox.Text = SuggestUsername(fullNameBox.Text, emailBox.Text); }
            finally { suppressAuto = false; }
        };

        usernameBox.TextChanged += (_, _) =>
        {
            if (!suppressAuto && !editing)
                usernameEditedManually = !string.IsNullOrWhiteSpace(usernameBox.Text);
        };

        // ── Footer ──
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = new Button { Content = "Hủy", Width = 92, Height = 36, IsCancel = true, Margin = new Thickness(0, 0, 10, 0) };
        var okBtn = new Button { Content = editing ? "Lưu thay đổi" : "Tạo tài khoản", MinWidth = 136, Padding = new Thickness(16, 0, 16, 0), Height = 36, IsDefault = true };
        if (Application.Current.TryFindResource("OutlineButton") is Style cancelStyle) cancelBtn.Style = cancelStyle;
        if (Application.Current.TryFindResource("PrimaryGradientButton") is Style okStyle) okBtn.Style = okStyle;

        okBtn.Click += (_, _) =>
        {
            var username = usernameBox.Text.Trim();
            var fullName = fullNameBox.Text.Trim();
            var email = emailBox.Text.Trim();
            var chosenRoles = roleCheckboxes.Where(x => x.Box.IsChecked == true).Select(x => x.RoleId).ToArray();

            if (!editing && username.Length < 3)
            {
                MessageBox.Show(dialog, "Tên đăng nhập phải có ít nhất 3 ký tự.", "Thiếu thông tin", MessageBoxButton.OK, MessageBoxImage.Warning);
                usernameBox.Focus();
                return;
            }
            if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            {
                MessageBox.Show(dialog, "Vui lòng nhập đầy đủ Họ và tên cùng Email hợp lệ.", "Thiếu thông tin", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (chosenRoles.Length == 0)
            {
                MessageBox.Show(dialog, "Vui lòng chọn ít nhất một vai trò cho tài khoản.", "Thiếu phân quyền", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string? manualPwd = null;
            if (!editing && autoPasswordCheck?.IsChecked != true)
            {
                manualPwd = manualPasswordInput?.Password;
                var pwdError = ChangePasswordDialog.ValidateStrongPassword(manualPwd);
                if (pwdError is not null)
                {
                    MessageBox.Show(dialog, pwdError, "Mật khẩu chưa đạt chuẩn", MessageBoxButton.OK, MessageBoxImage.Warning);
                    manualPasswordInput?.Focus();
                    return;
                }
            }

            Guid? buId = Guid.TryParse(buCombo.SelectedValue as string, out var parsedBu) ? parsedBu : null;
            Guid? empId = Guid.TryParse(employeeCombo.SelectedValue as string, out var parsedEmp) ? parsedEmp : null;

            submitted = new UserAccountDialogResult(
                username,
                email,
                fullName,
                string.IsNullOrWhiteSpace(phoneBox.Text) ? null : phoneBox.Text.Trim(),
                manualPwd,
                buId,
                chosenRoles,
                empId,
                mustChangeCheck?.IsChecked ?? true);
            dialog.DialogResult = true;
        };

        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(okBtn);

        DialogChrome.BuildModalShell(
            dialog,
            editing ? $"Sửa tài khoản · {existing!.Username}" : "Tạo tài khoản người dùng mới",
            "Quản trị định danh, đơn vị mặc định và gán vai trò RBAC.",
            "\uE72E",
            root,
            buttons);

        var accepted = dialog.ShowDialog() == true && submitted is not null;
        result = submitted;
        return accepted;
    }

    public static void ShowCredentialsDialog(
        Window owner,
        string title,
        string username,
        string temporaryPassword,
        bool mustChangePassword,
        string? emailDeliveryNote = null,
        bool emailSent = false)
    {
        var dialog = new Window
        {
            Owner = owner,
            Title = title,
            Width = 500,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };

        var pwdLabel = mustChangePassword ? "Mật khẩu tạm" : "Mật khẩu mới";
        var root = new StackPanel();
        if (!string.IsNullOrWhiteSpace(emailDeliveryNote))
        {
            var deliveryBanner = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 8, 11, 8),
                Margin = new Thickness(0, 0, 0, 10),
                Background = new SolidColorBrush(emailSent ? Color.FromArgb(30, 16, 185, 129) : Color.FromArgb(30, 245, 158, 11)),
                BorderBrush = new SolidColorBrush(emailSent ? Color.FromRgb(16, 185, 129) : Color.FromRgb(245, 158, 11))
            };
            deliveryBanner.Child = new TextBlock
            {
                Text = (emailSent ? "✓ " : "⚠ ") + emailDeliveryNote,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(emailSent ? Color.FromRgb(16, 185, 129) : Color.FromRgb(217, 119, 6)),
                TextWrapping = TextWrapping.Wrap
            };
            root.Children.Add(deliveryBanner);
        }

        var note = new TextBlock
        {
            Text = mustChangePassword
                ? "Mật khẩu tạm chỉ hiển thị duy nhất một lần này. Hãy sao chép và gửi an toàn cho nhân sự. Nhân sự sẽ được yêu cầu đổi mật khẩu ngay khi đăng nhập."
                : "Mật khẩu mới đã được áp dụng ngay. Bạn có thể sao chép thông tin đăng nhập bên dưới nếu cần gửi cho người dùng.",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        };
        note.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        root.Children.Add(note);

        var credBox = new TextBox
        {
            Text = $"Tên đăng nhập: {username}\n{pwdLabel}: {temporaryPassword}",
            IsReadOnly = true,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 10),
            TextWrapping = TextWrapping.Wrap
        };
        if (Application.Current.TryFindResource("ModernTextBox") is Style tbStyle) credBox.Style = tbStyle;
        root.Children.Add(credBox);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var copyBtn = new Button { Content = "Sao chép thông tin", Padding = new Thickness(14, 0, 14, 0), Height = 34, Margin = new Thickness(0, 0, 8, 0) };
        var closeBtn = new Button { Content = "Đã lưu & Đóng", Padding = new Thickness(14, 0, 14, 0), Height = 34, IsDefault = true, IsCancel = true };
        if (Application.Current.TryFindResource("OutlineButton") is Style copyStyle) copyBtn.Style = copyStyle;
        if (Application.Current.TryFindResource("PrimaryGradientButton") is Style closeStyle) closeBtn.Style = closeStyle;

        copyBtn.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText($"Tài khoản MOLY Internal:\nTên đăng nhập: {username}\n{pwdLabel}: {temporaryPassword}");
                copyBtn.Content = "✓ Đã sao chép";
            }
            catch { }
        };

        buttons.Children.Add(copyBtn);
        buttons.Children.Add(closeBtn);

        DialogChrome.BuildModalShell(dialog, title, "Thông tin đăng nhập khởi tạo", "\uE8D7", root, buttons);
        dialog.ShowDialog();
    }

    private static string SuggestUsername(string? fullName, string? email)
    {
        if (!string.IsNullOrWhiteSpace(email) && email.Contains('@'))
        {
            var local = Regex.Replace(email.Split('@')[0].ToLowerInvariant(), @"[^a-z0-9._-]", string.Empty);
            if (local.Length >= 3) return local;
        }
        if (string.IsNullOrWhiteSpace(fullName)) return string.Empty;
        var ascii = SePayVietQrHelper.RemoveDiacritics(fullName).ToLowerInvariant();
        var parts = Regex.Split(ascii, @"[^a-z0-9]+").Where(p => !string.IsNullOrWhiteSpace(p)).ToArray();
        if (parts.Length == 0) return string.Empty;
        if (parts.Length == 1) return parts[0];
        var last = parts[^1];
        var initials = string.Concat(parts[..^1].Select(p => p[0]));
        return $"{last}.{initials}";
    }

    private static (StackPanel Left, StackPanel Right) TwoColumns(Panel parent)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var left = new StackPanel();
        var right = new StackPanel();
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(right);
        parent.Children.Add(grid);
        return (left, right);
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

    private static ComboBox CreateCombo(IReadOnlyList<PromptOption> options, string selectedValue)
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
        if (options.Any(o => o.Value == selectedValue))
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
}
