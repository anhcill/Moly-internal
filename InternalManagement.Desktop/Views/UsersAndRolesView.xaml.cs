using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public partial class UsersAndRolesView : UserControl
{
    private ApiClient? _apiClient;
    private ApiClient.UserInfo? _currentUser;
    private Action<string, bool>? _statusCallback;

    private List<ApiClient.UserManagementItem> _allUsers = [];
    private List<ApiClient.RoleItem> _roles = [];
    private List<ApiClient.PermissionItem> _permissions = [];
    private List<ApiClient.PasswordResetRequestItem> _resetRequests = [];
    private List<ApiClient.EmployeeItem> _employees = [];

    private readonly HashSet<Guid> _workingPermissionIds = [];
    private bool _isLoaded;
    private bool _isUpdatingUi;
    private bool _canManageUsers;
    private bool _canManageRoles;

    public UsersAndRolesView()
    {
        InitializeComponent();
    }

    public void Configure(
        ApiClient apiClient,
        ApiClient.UserInfo? currentUser,
        Action<string, bool>? statusCallback = null)
    {
        _apiClient = apiClient;
        _currentUser = currentUser;
        _statusCallback = statusCallback;

        var perms = currentUser?.Permissions ?? [];
        _canManageUsers = perms.Any(p => string.Equals(p, "Permissions.Users.Manage", StringComparison.OrdinalIgnoreCase));
        _canManageRoles = perms.Any(p => string.Equals(p, "Permissions.Roles.Manage", StringComparison.OrdinalIgnoreCase));

        CreateUserButton.Visibility = _canManageUsers ? Visibility.Visible : Visibility.Collapsed;
        EditUserButton.Visibility = _canManageUsers ? Visibility.Visible : Visibility.Collapsed;
        ToggleActiveButton.Visibility = _canManageUsers ? Visibility.Visible : Visibility.Collapsed;
        UnlockUserButton.Visibility = _canManageUsers ? Visibility.Visible : Visibility.Collapsed;
        ResetPasswordButton.Visibility = _canManageUsers ? Visibility.Visible : Visibility.Collapsed;
        DeleteUserButton.Visibility = _canManageUsers ? Visibility.Visible : Visibility.Collapsed;
        ResetFromRequestButton.Visibility = _canManageUsers ? Visibility.Visible : Visibility.Collapsed;

        CreateRoleButton.Visibility = _canManageRoles ? Visibility.Visible : Visibility.Collapsed;
        EditRoleButton.Visibility = _canManageRoles ? Visibility.Visible : Visibility.Collapsed;
        DeleteRoleButton.Visibility = _canManageRoles ? Visibility.Visible : Visibility.Collapsed;
        SavePermissionsButton.Visibility = _canManageRoles ? Visibility.Visible : Visibility.Collapsed;
    }

    public async Task EnsureLoadedAsync(bool force = false)
    {
        if (_apiClient is null) return;
        if (_isLoaded && !force) return;
        await LoadAllAsync();
    }

    public void SelectPasswordResetsTab()
    {
        if (IamTabControl is not null && TabPasswordResets is not null)
        {
            IamTabControl.SelectedItem = TabPasswordResets;
        }
    }

    private async Task LoadAllAsync()
    {
        if (_apiClient is null) return;

        BackendNoticeBanner.Visibility = Visibility.Collapsed;
        SetStatus("Đang tải danh sách tài khoản, vai trò & ma trận phân quyền...");

        var usersTask = _apiClient.GetUsersAsync(pageIndex: 1, pageSize: 200);
        var rolesTask = _apiClient.GetRolesAsync();
        var permsTask = _apiClient.GetPermissionsAsync();
        var resetsTask = _apiClient.GetPasswordResetRequestsAsync();
        var employeesTask = _apiClient.GetEmployeesAsync(pageIndex: 1, pageSize: 200);

        await Task.WhenAll(usersTask, rolesTask, permsTask, resetsTask, employeesTask);

        var usersPage = usersTask.Result;
        var roles = rolesTask.Result;
        var perms = permsTask.Result;
        var resets = resetsTask.Result;
        var employeesPage = employeesTask.Result;

        if (usersPage is null && roles is null)
        {
            var err = _apiClient.LastManagementOperationError ?? _apiClient.TakeLastApiError();
            var isNotDeployed = !string.IsNullOrWhiteSpace(err)
                && err.Contains("404", StringComparison.OrdinalIgnoreCase);

            BackendNoticeText.Text = isNotDeployed
                ? "API quản trị tài khoản (/api/v1/users, /api/v1/roles) chưa được deploy lên máy chủ hiện tại. Hãy deploy bản Backend Ngày 1 + migration lên Railway để dùng trực tiếp."
                : (string.IsNullOrWhiteSpace(err) ? "Không thể tải dữ liệu Tài khoản & Phân quyền từ máy chủ." : err);
            BackendNoticeBanner.Visibility = Visibility.Visible;
            SetStatus("Chưa tải được dữ liệu Tài khoản & Phân quyền", isError: true);
            return;
        }

        _allUsers = usersPage?.Items?.ToList() ?? [];
        _roles = roles ?? [];
        _permissions = perms ?? [];
        _resetRequests = resets ?? [];
        _employees = employeesPage?.Items?.ToList() ?? [];
        _isLoaded = true;

        UpdateKpis();
        PopulateRoleFilter();
        ApplyUserFilters();
        BindRolesList();
        PasswordResetRequestsGrid.ItemsSource = _resetRequests;

        SetStatus($"Đã tải {_allUsers.Count.ToString(CultureInfo.InvariantCulture)} tài khoản · {_roles.Count.ToString(CultureInfo.InvariantCulture)} vai trò · {_permissions.Count.ToString(CultureInfo.InvariantCulture)} quyền");
    }

    private void UpdateKpis()
    {
        var activeCount = _allUsers.Count(u => u.IsActive && !u.IsLockedOut);
        var lockedCount = _allUsers.Count(u => !u.IsActive || u.IsLockedOut);
        var pendingResetCount = _resetRequests.Count(r => r.IsPending);

        KpiTotalUsersText.Text = _allUsers.Count.ToString(CultureInfo.InvariantCulture);
        KpiActiveUsersText.Text = activeCount.ToString(CultureInfo.InvariantCulture);
        KpiLockedUsersText.Text = lockedCount.ToString(CultureInfo.InvariantCulture);
        KpiRolesCountText.Text = _roles.Count.ToString(CultureInfo.InvariantCulture);
        KpiPermissionsCountText.Text = $"{_permissions.Count.ToString(CultureInfo.InvariantCulture)} quyền hệ thống";
        KpiPendingResetsText.Text = pendingResetCount.ToString(CultureInfo.InvariantCulture);
        TabPasswordResets.Header = pendingResetCount > 0
            ? $"Yêu cầu cấp lại mật khẩu ({pendingResetCount.ToString(CultureInfo.InvariantCulture)})"
            : "Yêu cầu cấp lại mật khẩu";
    }

    private void PopulateRoleFilter()
    {
        _isUpdatingUi = true;
        try
        {
            var prev = UserRoleFilterCombo.SelectedValue as string ?? string.Empty;
            var options = new List<PromptOption> { new(string.Empty, "Tất cả vai trò") };
            options.AddRange(_roles.Select(r => new PromptOption(r.Id.ToString("D"), $"{r.Name} ({r.UserCount})")));
            UserRoleFilterCombo.ItemsSource = options;
            UserRoleFilterCombo.DisplayMemberPath = nameof(PromptOption.Label);
            UserRoleFilterCombo.SelectedValuePath = nameof(PromptOption.Value);
            UserRoleFilterCombo.SelectedValue = options.Any(o => o.Value == prev) ? prev : string.Empty;
        }
        finally
        {
            _isUpdatingUi = false;
        }
    }

    private void ApplyUserFilters()
    {
        var query = UserSearchBox.Text?.Trim() ?? string.Empty;
        UserSearchPlaceholder.Visibility = string.IsNullOrEmpty(query) ? Visibility.Visible : Visibility.Collapsed;

        var selectedRoleId = UserRoleFilterCombo.SelectedValue as string;
        var statusTag = (UserStatusFilterCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "ALL";

        IEnumerable<ApiClient.UserManagementItem> filtered = _allUsers;

        if (!string.IsNullOrWhiteSpace(query))
        {
            filtered = filtered.Where(u =>
                u.Username.Contains(query, StringComparison.OrdinalIgnoreCase)
                || u.FullName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || u.Email.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(u.LinkedEmployeeName) && u.LinkedEmployeeName.Contains(query, StringComparison.OrdinalIgnoreCase)));
        }

        if (Guid.TryParse(selectedRoleId, out var roleGuid) && roleGuid != Guid.Empty)
        {
            filtered = filtered.Where(u => u.Roles.Any(r => r.Id == roleGuid));
        }

        if (string.Equals(statusTag, "ACTIVE", StringComparison.Ordinal))
        {
            filtered = filtered.Where(u => u.IsActive && !u.IsLockedOut);
        }
        else if (string.Equals(statusTag, "LOCKED", StringComparison.Ordinal))
        {
            filtered = filtered.Where(u => !u.IsActive || u.IsLockedOut);
        }

        UsersDataGrid.ItemsSource = filtered.ToList();
    }

    private void BindRolesList(Guid? selectRoleId = null)
    {
        _isUpdatingUi = true;
        try
        {
            var targetId = selectRoleId ?? (RolesListBox.SelectedItem as ApiClient.RoleItem)?.Id;
            RolesListBox.ItemsSource = null;
            RolesListBox.ItemsSource = _roles;

            var match = targetId.HasValue
                ? _roles.FirstOrDefault(r => r.Id == targetId.Value)
                : _roles.FirstOrDefault();

            if (match is not null)
                RolesListBox.SelectedItem = match;
        }
        finally
        {
            _isUpdatingUi = false;
        }

        LoadSelectedRoleIntoMatrix();
    }

    private void LoadSelectedRoleIntoMatrix()
    {
        var selected = RolesListBox.SelectedItem as ApiClient.RoleItem;
        _workingPermissionIds.Clear();

        if (selected is null)
        {
            SelectedRoleTitleText.Text = "Chọn một vai trò bên trái";
            SelectedRoleCodeBadge.Visibility = Visibility.Collapsed;
            SelectedRoleSubtitleText.Text = "Tích chọn các quyền theo nhóm nghiệp vụ rồi nhấn Lưu ma trận quyền.";
            SuperAdminNoticeBanner.Visibility = Visibility.Collapsed;
            PermissionMatrixHost.Children.Clear();
            SelectedPermissionCountText.Text = "Đã chọn 0 / 0 quyền";
            EditRoleButton.IsEnabled = false;
            DeleteRoleButton.IsEnabled = false;
            SavePermissionsButton.IsEnabled = false;
            return;
        }

        foreach (var pid in selected.PermissionIds)
            _workingPermissionIds.Add(pid);

        var isSuperAdmin = string.Equals(selected.Code, "SuperAdmin", StringComparison.OrdinalIgnoreCase);

        SelectedRoleTitleText.Text = selected.Name;
        SelectedRoleCodeText.Text = selected.Code;
        SelectedRoleCodeBadge.Visibility = Visibility.Visible;
        SelectedRoleSubtitleText.Text = string.IsNullOrWhiteSpace(selected.Description)
            ? $"{selected.UserCount} tài khoản đang dùng vai trò này."
            : $"{selected.Description} · {selected.UserCount} tài khoản";
        SuperAdminNoticeBanner.Visibility = isSuperAdmin ? Visibility.Visible : Visibility.Collapsed;

        EditRoleButton.IsEnabled = _canManageRoles;
        DeleteRoleButton.IsEnabled = _canManageRoles && !selected.IsSystem;
        SavePermissionsButton.IsEnabled = _canManageRoles && !isSuperAdmin;
        SelectAllPermissionsButton.IsEnabled = _canManageRoles && !isSuperAdmin;
        ClearAllPermissionsButton.IsEnabled = _canManageRoles && !isSuperAdmin;

        RenderPermissionMatrix(isReadOnly: !_canManageRoles || isSuperAdmin);
    }

    private void RenderPermissionMatrix(bool isReadOnly)
    {
        PermissionMatrixHost.Children.Clear();
        var filter = PermissionSearchBox.Text?.Trim() ?? string.Empty;
        PermissionSearchPlaceholder.Visibility = string.IsNullOrEmpty(filter) ? Visibility.Visible : Visibility.Collapsed;

        var visiblePermissions = string.IsNullOrWhiteSpace(filter)
            ? _permissions
            : _permissions.Where(p =>
                p.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || p.Code.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || p.Category.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();

        var groups = visiblePermissions
            .GroupBy(p => TranslatePermissionGroup(p.Category, p.Code))
            .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase);

        foreach (var group in groups)
        {
            var groupItems = group.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 10)
            };
            card.SetResourceReference(Border.BackgroundProperty, "CardAltBgBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");

            var stack = new StackPanel();

            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var allCheckedInGroup = groupItems.All(p => _workingPermissionIds.Contains(p.Id));
            var groupCheck = new CheckBox
            {
                Content = "Chọn cả nhóm",
                IsChecked = allCheckedInGroup,
                IsEnabled = !isReadOnly,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            groupCheck.SetResourceReference(CheckBox.ForegroundProperty, "TextMutedBrush");
            DockPanel.SetDock(groupCheck, Dock.Right);
            header.Children.Add(groupCheck);

            var title = new TextBlock
            {
                Text = $"{group.Key} ({groupItems.Count})",
                FontSize = 12.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextDarkBrush");
            header.Children.Add(title);
            stack.Children.Add(header);

            var grid = new UniformGrid { Columns = 2 };
            var itemCheckBoxes = new List<CheckBox>();
            foreach (var perm in groupItems)
            {
                var cb = new CheckBox
                {
                    Content = perm.Name,
                    ToolTip = perm.Code,
                    Tag = perm.Id,
                    IsChecked = _workingPermissionIds.Contains(perm.Id),
                    IsEnabled = !isReadOnly,
                    FontSize = 11.5,
                    Margin = new Thickness(0, 0, 10, 6)
                };
                cb.SetResourceReference(CheckBox.ForegroundProperty, "TextDarkBrush");
                cb.Checked += (_, _) =>
                {
                    _workingPermissionIds.Add(perm.Id);
                    UpdateSelectedPermissionCounter();
                };
                cb.Unchecked += (_, _) =>
                {
                    _workingPermissionIds.Remove(perm.Id);
                    UpdateSelectedPermissionCounter();
                };
                itemCheckBoxes.Add(cb);
                grid.Children.Add(cb);
            }

            groupCheck.Click += (_, _) =>
            {
                var check = groupCheck.IsChecked == true;
                foreach (var cb in itemCheckBoxes)
                {
                    cb.IsChecked = check;
                }
            };

            stack.Children.Add(grid);
            card.Child = stack;
            PermissionMatrixHost.Children.Add(card);
        }

        UpdateSelectedPermissionCounter();
    }

    private void UpdateSelectedPermissionCounter()
    {
        SelectedPermissionCountText.Text = $"Đã chọn {_workingPermissionIds.Count.ToString(CultureInfo.InvariantCulture)} / {_permissions.Count.ToString(CultureInfo.InvariantCulture)} quyền";
    }

    private static string TranslatePermissionGroup(string? category, string code)
    {
        var key = (category ?? string.Empty).Trim();
        if (code.StartsWith("Permissions.Users", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("Permissions.Roles", StringComparison.OrdinalIgnoreCase))
            return "1. Tài khoản & Phân quyền (IAM)";
        if (code.StartsWith("Permissions.Finance", StringComparison.OrdinalIgnoreCase))
            return "2. Tài chính & Quỹ";
        if (code.StartsWith("Permissions.Courses", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("Permissions.Csca", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("Permissions.EdTech", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("Permissions.Questions", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("Permissions.Interview", StringComparison.OrdinalIgnoreCase))
            return "3. Công nghệ - Giáo dục & CSCA";
        if (code.StartsWith("Permissions.Employees", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("Permissions.Attendance", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("Permissions.Payroll", StringComparison.OrdinalIgnoreCase))
            return "4. Nhân sự, Chấm công & Tiền lương";
        if (code.StartsWith("Permissions.Products", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("Permissions.Inventory", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("Permissions.Orders", StringComparison.OrdinalIgnoreCase))
            return "5. Thời trang, Kho & Đơn hàng";
        if (code.StartsWith("Permissions.Internal", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("Permissions.System", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("Permissions.Audit", StringComparison.OrdinalIgnoreCase))
            return "6. Dữ liệu nội bộ & Hệ thống";

        return string.IsNullOrWhiteSpace(key) ? "7. Nhóm quyền khác" : $"7. {key}";
    }

    // ── KPI Click Shortcuts ──

    private void KpiAllUsers_Click(object sender, MouseButtonEventArgs e)
    {
        IamTabControl.SelectedItem = TabUsers;
        UserStatusFilterCombo.SelectedIndex = 0;
        UserRoleFilterCombo.SelectedValue = string.Empty;
        UserSearchBox.Text = string.Empty;
        ApplyUserFilters();
    }

    private void KpiActiveUsers_Click(object sender, MouseButtonEventArgs e)
    {
        IamTabControl.SelectedItem = TabUsers;
        UserStatusFilterCombo.SelectedIndex = 1;
        ApplyUserFilters();
    }

    private void KpiLockedUsers_Click(object sender, MouseButtonEventArgs e)
    {
        IamTabControl.SelectedItem = TabUsers;
        UserStatusFilterCombo.SelectedIndex = 2;
        ApplyUserFilters();
    }

    private void KpiRoles_Click(object sender, MouseButtonEventArgs e)
        => IamTabControl.SelectedItem = TabRoles;

    private void KpiResets_Click(object sender, MouseButtonEventArgs e)
        => IamTabControl.SelectedItem = TabPasswordResets;

    // ── Filter Events ──

    private void UserSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingUi) return;
        ApplyUserFilters();
    }

    private void UserFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingUi || !IsLoaded) return;
        ApplyUserFilters();
    }

    private void RolesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingUi) return;
        LoadSelectedRoleIntoMatrix();
    }

    private void PermissionSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingUi) return;
        var selected = RolesListBox.SelectedItem as ApiClient.RoleItem;
        var isSuperAdmin = selected is not null && string.Equals(selected.Code, "SuperAdmin", StringComparison.OrdinalIgnoreCase);
        RenderPermissionMatrix(isReadOnly: !_canManageRoles || isSuperAdmin);
    }

    private void SelectAllPermissions_Click(object sender, RoutedEventArgs e)
    {
        foreach (var p in _permissions)
            _workingPermissionIds.Add(p.Id);
        RenderPermissionMatrix(isReadOnly: false);
    }

    private void ClearAllPermissions_Click(object sender, RoutedEventArgs e)
    {
        _workingPermissionIds.Clear();
        RenderPermissionMatrix(isReadOnly: false);
    }

    // ── User CRUD Actions ──

    private async void RefreshAll_Click(object sender, RoutedEventArgs e)
        => await LoadAllAsync();

    private async void CreateUser_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || !_canManageUsers) return;
        var owner = Window.GetWindow(this);
        if (owner is null) return;

        var businessUnits = _currentUser?.AccessibleBusinessUnits ?? [];
        if (!UserAccountDialog.TryShow(owner, _roles, businessUnits, _employees, out var input) || input is null)
            return;

        var created = await _apiClient.CreateUserAsync(
            input.Username,
            input.Email,
            input.FullName,
            input.PhoneNumber,
            input.Password,
            input.DefaultBusinessUnitId,
            input.RoleIds,
            input.EmployeeId,
            input.MustChangePassword);

        if (created is null)
        {
            ShowOperationError("Tạo tài khoản thất bại");
            return;
        }

        if (!string.IsNullOrWhiteSpace(created.TemporaryPassword))
        {
            UserAccountDialog.ShowCredentialsDialog(
                owner,
                "Tạo tài khoản thành công",
                created.User.Username,
                created.TemporaryPassword,
                created.User.MustChangePassword);
        }

        await LoadAllAsync();
        SetStatus($"Đã tạo tài khoản {created.User.Username}");
    }

    private async void EditUser_Click(object sender, RoutedEventArgs e)
        => await EditSelectedUserAsync();

    private async void UsersDataGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        => await EditSelectedUserAsync();

    private async Task EditSelectedUserAsync()
    {
        if (_apiClient is null || !_canManageUsers) return;
        if (UsersDataGrid.SelectedItem is not ApiClient.UserManagementItem selected)
        {
            MessageBox.Show("Vui lòng chọn một tài khoản trong danh sách để chỉnh sửa.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var owner = Window.GetWindow(this);
        if (owner is null) return;

        var businessUnits = _currentUser?.AccessibleBusinessUnits ?? [];
        if (!UserAccountDialog.TryShow(owner, _roles, businessUnits, _employees, out var input, selected) || input is null)
            return;

        var updated = await _apiClient.UpdateUserAsync(
            selected.Id,
            input.Email,
            input.FullName,
            input.PhoneNumber,
            input.DefaultBusinessUnitId,
            input.RoleIds,
            input.EmployeeId);

        if (updated is null)
        {
            ShowOperationError("Cập nhật tài khoản thất bại");
            return;
        }

        await LoadAllAsync();
        SetStatus($"Đã cập nhật tài khoản {updated.Username}");
    }

    private async void ToggleUserActive_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || !_canManageUsers) return;
        if (UsersDataGrid.SelectedItem is not ApiClient.UserManagementItem selected)
        {
            MessageBox.Show("Vui lòng chọn một tài khoản.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var targetActive = !selected.IsActive;
        var actionLabel = targetActive ? "mở khóa" : "khóa";
        var confirm = MessageBox.Show(
            $"Bạn có chắc chắn muốn {actionLabel} tài khoản '{selected.Username}' ({selected.FullName})?" +
            (targetActive ? string.Empty : "\n\nToàn bộ phiên đăng nhập hiện tại của tài khoản này sẽ bị thu hồi ngay lập tức."),
            "Xác nhận thay đổi trạng thái",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        var updated = await _apiClient.ToggleUserActiveAsync(selected.Id, targetActive);
        if (updated is null)
        {
            ShowOperationError("Cập nhật trạng thái tài khoản thất bại");
            return;
        }

        await LoadAllAsync();
        SetStatus(targetActive ? $"Đã mở khóa tài khoản {updated.Username}" : $"Đã khóa tài khoản {updated.Username}");
    }

    private async void UnlockUser_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || !_canManageUsers) return;
        if (UsersDataGrid.SelectedItem is not ApiClient.UserManagementItem selected)
        {
            MessageBox.Show("Vui lòng chọn một tài khoản.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var updated = await _apiClient.UnlockUserAsync(selected.Id);
        if (updated is null)
        {
            ShowOperationError("Gỡ khóa đăng nhập thất bại");
            return;
        }

        await LoadAllAsync();
        SetStatus($"Đã gỡ khóa đăng nhập cho tài khoản {updated.Username}");
    }

    private async void AdminResetPassword_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || !_canManageUsers) return;
        if (UsersDataGrid.SelectedItem is not ApiClient.UserManagementItem selected)
        {
            MessageBox.Show("Vui lòng chọn một tài khoản để đặt lại mật khẩu.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        await ResetPasswordForUserAsync(selected.Id, selected.Username, selected.FullName, selected.Email);
    }

    private async void DeleteUser_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || !_canManageUsers) return;
        if (UsersDataGrid.SelectedItem is not ApiClient.UserManagementItem selected)
        {
            MessageBox.Show("Vui lòng chọn một tài khoản cần xóa.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_currentUser is not null && selected.Id == _currentUser.Id)
        {
            MessageBox.Show("Bạn không thể tự xóa tài khoản đang đăng nhập.", "Không được phép", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(
            $"Bạn có chắc chắn muốn xóa tài khoản '{selected.Username}' ({selected.FullName})?\n\n" +
            "• Toàn bộ phiên đăng nhập của tài khoản này sẽ bị thu hồi ngay lập tức.\n" +
            "• Hồ sơ nhân sự liên kết (nếu có) sẽ được gỡ liên kết, dữ liệu lịch sử hệ thống vẫn được giữ nguyên.\n" +
            "• Tài khoản sau khi xóa không thể đăng nhập lại.",
            "Xác nhận xóa tài khoản",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes) return;

        var ok = await _apiClient.DeleteUserAsync(selected.Id);
        if (!ok)
        {
            ShowOperationError("Xóa tài khoản thất bại");
            return;
        }

        await LoadAllAsync();
        SetStatus($"Đã xóa tài khoản {selected.Username}");
    }

    private async Task ResetPasswordForUserAsync(Guid userId, string username, string? fullName, string? email = null)
    {
        if (_apiClient is null) return;
        var owner = Window.GetWindow(this);
        if (owner is null) return;

        var resolvedEmail = email ?? _allUsers.FirstOrDefault(u => u.Id == userId)?.Email;
        if (!AdminResetPasswordDialog.TryShow(owner, username, fullName, resolvedEmail, out var input) || input is null)
            return;

        var result = await _apiClient.AdminResetPasswordAsync(
            userId,
            newPassword: input.CustomPassword,
            mustChangePassword: input.MustChangePassword,
            sendEmail: input.SendEmail);
        if (result is null)
        {
            ShowOperationError("Đặt lại mật khẩu thất bại");
            return;
        }

        UserAccountDialog.ShowCredentialsDialog(
            owner,
            input.CustomPassword is null ? "Đã cấp mật khẩu ngẫu nhiên mới" : "Đã đặt lại mật khẩu thành công",
            result.Username,
            result.TemporaryPassword,
            result.MustChangePassword,
            result.EmailDeliveryNote,
            result.EmailSent);

        await LoadAllAsync();
        var statusMsg = result.EmailSent
            ? $"Đã đặt lại mật khẩu và gửi email cho {result.Username}"
            : $"Đã đặt lại mật khẩu cho {result.Username}";
        SetStatus(statusMsg);
    }

    // ── Role & Permission Matrix Actions ──

    private async void CreateRole_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || !_canManageRoles) return;
        var owner = Window.GetWindow(this);
        if (owner is null) return;

        var fields = new PromptField[]
        {
            new("code", "Mã vai trò (ví dụ: FinanceReviewer) *", "", IsRequired: true),
            new("name", "Tên hiển thị vai trò *", "", IsRequired: true),
            new("description", "Mô tả trách nhiệm", "", IsRequired: false)
        };

        if (!PromptDialog.TryShow(owner, "Tạo vai trò mới", fields, out var values))
            return;

        var created = await _apiClient.CreateRoleAsync(values["code"], values["name"], values["description"]);
        if (created is null)
        {
            ShowOperationError("Tạo vai trò thất bại");
            return;
        }

        await LoadAllAsync();
        BindRolesList(created.Id);
        SetStatus($"Đã tạo vai trò {created.Name}");
    }

    private async void EditRole_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || !_canManageRoles) return;
        if (RolesListBox.SelectedItem is not ApiClient.RoleItem selected) return;
        var owner = Window.GetWindow(this);
        if (owner is null) return;

        var fields = new PromptField[]
        {
            new("name", "Tên hiển thị vai trò *", selected.Name, IsRequired: true),
            new("description", "Mô tả trách nhiệm", selected.Description ?? string.Empty, IsRequired: false)
        };

        if (!PromptDialog.TryShow(owner, $"Sửa vai trò · {selected.Code}", fields, out var values))
            return;

        var updated = await _apiClient.UpdateRoleAsync(selected.Id, values["name"], values["description"]);
        if (updated is null)
        {
            ShowOperationError("Cập nhật vai trò thất bại");
            return;
        }

        await LoadAllAsync();
        BindRolesList(updated.Id);
        SetStatus($"Đã cập nhật vai trò {updated.Name}");
    }

    private async void DeleteRole_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || !_canManageRoles) return;
        if (RolesListBox.SelectedItem is not ApiClient.RoleItem selected) return;

        if (selected.IsSystem)
        {
            MessageBox.Show("Không thể xóa vai trò hệ thống mặc định.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var confirm = MessageBox.Show(
            $"Bạn có chắc muốn xóa vai trò '{selected.Name}' ({selected.Code})?",
            "Xác nhận xóa vai trò",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        var deleted = await _apiClient.DeleteRoleAsync(selected.Id);
        if (!deleted)
        {
            ShowOperationError("Xóa vai trò thất bại");
            return;
        }

        await LoadAllAsync();
        SetStatus($"Đã xóa vai trò {selected.Name}");
    }

    private async void SaveRolePermissions_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || !_canManageRoles) return;
        if (RolesListBox.SelectedItem is not ApiClient.RoleItem selected) return;

        var updated = await _apiClient.UpdateRolePermissionsAsync(selected.Id, _workingPermissionIds.ToList());
        if (updated is null)
        {
            ShowOperationError("Lưu ma trận phân quyền thất bại");
            return;
        }

        await LoadAllAsync();
        BindRolesList(updated.Id);
        SetStatus($"Đã lưu {_workingPermissionIds.Count.ToString(CultureInfo.InvariantCulture)} quyền cho vai trò {updated.Name}");
    }

    // ── Password Reset Queue Actions ──

    private async void ResetFromSelectedRequest_Click(object sender, RoutedEventArgs e)
    {
        if (PasswordResetRequestsGrid.SelectedItem is not ApiClient.PasswordResetRequestItem item)
        {
            MessageBox.Show("Vui lòng chọn một yêu cầu trong danh sách.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        await HandlePasswordResetRequestItemAsync(item);
    }

    private async void ResetSingleRequestRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ApiClient.PasswordResetRequestItem item })
        {
            await HandlePasswordResetRequestItemAsync(item);
        }
    }

    private async Task HandlePasswordResetRequestItemAsync(ApiClient.PasswordResetRequestItem item)
    {
        if (!item.MatchedUserId.HasValue)
        {
            MessageBox.Show(
                $"Không tìm thấy tài khoản nào khớp với '{item.UsernameOrEmail}'. Vui lòng kiểm tra lại trong tab Tài khoản người dùng.",
                "Không khớp tài khoản",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        await ResetPasswordForUserAsync(item.MatchedUserId.Value, item.MatchedUsername ?? item.UsernameOrEmail, item.FullName);
    }

    private void SetStatus(string message, bool isError = false)
        => _statusCallback?.Invoke(message, isError);

    private void ShowOperationError(string title)
    {
        var detail = _apiClient?.LastManagementOperationError ?? _apiClient?.TakeLastApiError() ?? "Đã xảy ra lỗi khi gọi máy chủ.";
        SetStatus($"{title}: {detail}", isError: true);
        MessageBox.Show(detail, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
