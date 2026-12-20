using System.IO;
using System.Net.Http;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InternalManagement.Desktop.Services;
using InternalManagement.Desktop.ViewModels;

namespace InternalManagement.Desktop;

public partial class MainWindow
{
    // ── Navigation Switching ──

    private static bool HasPermission(ApiClient.UserInfo? user, string permission)
        => user?.Permissions?.Any(p => string.Equals(p, permission, StringComparison.OrdinalIgnoreCase)) == true;

    private bool IsModuleEnabled(string moduleCode)
    {
        var enabled = _currentUser?.EnabledModules;
        if (enabled is null || enabled.Count == 0)
            return true;

        return enabled.Any(m => string.Equals(m, moduleCode, StringComparison.OrdinalIgnoreCase));
    }

    private void ApplyTenantModuleVisibility()
    {
        var edTechEnabled = IsModuleEnabled("EDTECH_CSCA");
        var fashionEnabled = IsModuleEnabled("FASHION_RETAIL");
        var hrEnabled = IsModuleEnabled("HR_PAYROLL");
        var financeEnabled = IsModuleEnabled("FINANCE_PRO");

        if (!financeEnabled)
        {
            NavFinance.Visibility = Visibility.Collapsed;
            NavFinance.IsEnabled = false;
        }

        if (!hrEnabled)
        {
            foreach (var item in new[]
            {
                NavTechEmployees, NavFashionEmployees,
                NavTechAttendance, NavFashionAttendance,
                NavTechPayroll, NavFashionPayroll
            })
            {
                item.Visibility = Visibility.Collapsed;
                item.IsEnabled = false;
            }
        }

        SegmentTechnologyButton.Visibility = edTechEnabled ? Visibility.Visible : Visibility.Collapsed;
        SegmentFashionButton.Visibility = fashionEnabled ? Visibility.Visible : Visibility.Collapsed;

        var showSwitcher = !_isSidebarCollapsed && (edTechEnabled || fashionEnabled);
        SegmentSwitcher.Visibility = showSwitcher ? Visibility.Visible : Visibility.Collapsed;

        if (!edTechEnabled && _activeSegment == TechnologySegment)
        {
            TechnologyNavigationGroup.Visibility = Visibility.Collapsed;
            if (fashionEnabled)
            {
                _activeSegment = FashionSegment;
                FashionNavigationGroup.Visibility = Visibility.Visible;
                SegmentFashionButton.IsChecked = true;
            }
        }
        else if (!fashionEnabled && _activeSegment == FashionSegment)
        {
            FashionNavigationGroup.Visibility = Visibility.Collapsed;
            if (edTechEnabled)
            {
                _activeSegment = TechnologySegment;
                TechnologyNavigationGroup.Visibility = Visibility.Visible;
                SegmentTechnologyButton.IsChecked = true;
            }
        }
    }

    public void ApplyUpdatedTenantSettings(IReadOnlyList<string> enabledModules, string? brandName)
    {
        if (_currentUser is not null)
        {
            _currentUser = _currentUser with { EnabledModules = enabledModules };
        }

        ApplyNavigationPermissions(keepCurrentView: true);
        if (!string.IsNullOrWhiteSpace(brandName))
        {
            Title = $"{brandName.Trim()} — Không gian điều hành nội bộ";
        }
        ShowToast("Đã cập nhật cấu hình công ty & phân hệ hoạt động.");
    }

    private void ApplyNavigationPermissions(bool keepCurrentView = false)
    {
        SetNavigationAccess(NavCourses, "Permissions.Courses.View", "Permissions.CscaClasses.View");
        SetNavigationAccess(NavCscaMoly, "Permissions.Courses.View", "Permissions.CscaClasses.View");
        SetPayrollSubNavigationAccess(
            new[] { NavCourseClasses, NavCourseFinance, NavCourseMaterials, NavCourseVocabulary, NavCourseCommunity, NavCourseMolyVip },
            "Permissions.Courses.View", "Permissions.CscaClasses.View");
        SetNavigationAccess(NavQuestions, "Permissions.Questions.View");
        SetNavigationAccess(NavInterview, "Permissions.InterviewCustomers.View");
        SetNavigationAccess(NavTechEmployees, "Permissions.Employees.View");
        SetNavigationAccess(NavFashionEmployees, "Permissions.Employees.View");
        SetPayrollSubNavigationAccess(
            new[] { NavTechEmployeesWorking, NavTechEmployeesProfiles, NavTechEmployeesMissingCv, NavTechEmployeesResigned, NavTechEmployeesBlacklist },
            "Permissions.Employees.View");
        SetPayrollSubNavigationAccess(
            new[] { NavFashionEmployeesWorking, NavFashionEmployeesProfiles, NavFashionEmployeesMissingCv, NavFashionEmployeesResigned, NavFashionEmployeesBlacklist },
            "Permissions.Employees.View");
        SetNavigationAccess(NavTechAttendance, "Permissions.Employees.View", "Permissions.Attendance.Import");
        SetNavigationAccess(NavFashionAttendance, "Permissions.Employees.View", "Permissions.Attendance.Import");
        SetNavigationAccess(NavTechCrm, "Permissions.EdTechCustomers.View", "Permissions.CscaClasses.View", "Permissions.InternalCustomers.View");
        SetNavigationAccess(NavFashionCrm, "Permissions.Orders.View", "Permissions.InternalCustomers.View", "Permissions.Products.View");
        SetNavigationAccess(NavCustomers, "Permissions.EdTechCustomers.View");
        SetNavigationAccess(NavSync, "Permissions.SystemSync.View");
        var canInspectServers = _currentUser?.Roles?.Any(role =>
            role.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase) ||
            role.Equals("SystemAdmin", StringComparison.OrdinalIgnoreCase)) == true;
        NavServers.IsEnabled = canInspectServers;
        ViewServers.SetBackupAccess(_currentUser?.Roles?.Contains("SuperAdmin", StringComparer.OrdinalIgnoreCase) == true,
            _currentUser?.Id ?? Guid.Empty);
        NavServers.Visibility = canInspectServers ? Visibility.Visible : Visibility.Collapsed;
        if (!canInspectServers && NavServers.IsChecked == true) NavDashboard.IsChecked = true;
        SetNavigationAccess(NavUsersRoles, "Permissions.Users.View", "Permissions.Roles.View");
        SetNavigationAccess(NavCompanySettings, "Permissions.Users.View", "Permissions.Users.Manage", "Permissions.Roles.View");
        SetNavigationAccess(NavLms, "Permissions.SystemSync.View");
        SetNavigationAccess(NavTechPayroll, "Permissions.Payroll.ViewAll", "Permissions.Payroll.ViewPersonal");
        SetNavigationAccess(NavFashionPayroll, "Permissions.Payroll.ViewAll", "Permissions.Payroll.ViewPersonal");
        SetPayrollSubNavigationAccess(
            new[] { NavTechPayrollTable, NavTechPayrollMonthly },
            "Permissions.Payroll.ViewAll", "Permissions.Payroll.ViewPersonal");
        SetPayrollSubNavigationAccess(
            new[] { NavFashionPayrollTable, NavFashionPayrollMonthly },
            "Permissions.Payroll.ViewAll", "Permissions.Payroll.ViewPersonal");
        SetPayrollSubNavigationAccess(
            new[] { NavTechPayrollAdjustments, NavTechPayrollCreate, NavTechPayrollReview },
            "Permissions.Payroll.Calculate");
        SetPayrollSubNavigationAccess(
            new[] { NavFashionPayrollAdjustments, NavFashionPayrollCreate, NavFashionPayrollReview },
            "Permissions.Payroll.Calculate");
        SetNavigationAccess(NavTechPayrollWorkflow, "Permissions.Payroll.ViewAll", "Permissions.Payroll.Approve", "Permissions.Payroll.Publish");
        SetNavigationAccess(NavFashionPayrollWorkflow, "Permissions.Payroll.ViewAll", "Permissions.Payroll.Approve", "Permissions.Payroll.Publish");
        SetNavigationAccess(NavTechInternalCustomers, "Permissions.InternalCustomers.View");
        SetNavigationAccess(NavFashionInternalCustomers, "Permissions.InternalCustomers.View");
        SetNavigationAccess(NavTechResources, "Permissions.InternalResources.View");
        SetNavigationAccess(NavFashionResources, "Permissions.InternalResources.View");
        SetNavigationAccess(NavFinance, "Permissions.FinanceReports.View");
        var canManageFinance = HasPermission(_currentUser, "Permissions.FinanceTransactions.Manage");
        ViewFinanceWorkspaceContainer.SetCanManage(canManageFinance);
        ViewCashAccountsAuditContainer.SetCanManage(canManageFinance);
        SetNavigationAccess(NavFashion, "Permissions.Products.View", "Permissions.Inventory.View");
        SetPayrollSubNavigationAccess(
            new[] { NavFashionProducts, NavFashionVariants },
            "Permissions.Products.View");
        SetPayrollSubNavigationAccess(
            new[] { NavFashionSuppliers, NavFashionReceipts, NavFashionBalances, NavFashionMovements, NavFashionManufacturing, NavFashionWarehouses },
            "Permissions.Inventory.View", "Permissions.Products.View");
        SetNavigationAccess(NavFashionOrders, "Permissions.Orders.View");

        var canOperateLms = HasPermission(_currentUser, "Permissions.SystemSync.Trigger");
        SaveLmsMappingButton.Visibility = canOperateLms ? Visibility.Visible : Visibility.Collapsed;
        RetryLmsOutboxButton.Visibility = canOperateLms ? Visibility.Visible : Visibility.Collapsed;
        DispatchLmsOutboxButton.Visibility = canOperateLms ? Visibility.Visible : Visibility.Collapsed;

        ApplyTenantModuleVisibility();

        NavDashboard.Visibility = Visibility.Visible;
        if (!keepCurrentView)
        {
            ViewDashboardContainer.SelectScope(DashboardViewModel.CompanyScope);
            NavDashboard.IsChecked = true;
            SetActiveArea(null);
            SetViewStatus("Đã tải quyền truy cập theo tài khoản hiện tại");
        }
    }

    private void SetNavigationAccess(RadioButton navigationItem, params string[] permissions)
    {
        var allowed = permissions.Any(permission => HasPermission(_currentUser, permission));
        navigationItem.Visibility = allowed ? Visibility.Visible : Visibility.Collapsed;
        navigationItem.IsEnabled = allowed;
    }

    private void SetPayrollSubNavigationAccess(IEnumerable<RadioButton> navigationItems, params string[] permissions)
    {
        var allowed = permissions.Any(permission => HasPermission(_currentUser, permission));
        foreach (var navigationItem in navigationItems)
        {
            navigationItem.Visibility = allowed ? Visibility.Visible : Visibility.Collapsed;
            navigationItem.IsEnabled = allowed;
        }
    }

    private async Task<bool> RunWithBusyAsync(string message, Func<Task> operation, string? subMessage = null)
    {
        _apiClient.ClearLastApiError();
        SetBusy(true, message, subMessage);
        try
        {
            await operation();
            if (HandleExpiredAuthentication()) return false;

            var apiError = _apiClient.TakeLastApiError();
            if (!string.IsNullOrWhiteSpace(apiError))
            {
                SetViewStatus($"Lỗi khi {message}: {apiError}", isError: true);
                ShowToast($"BƯỚC LỖI: {message}\nCHI TIẾT API: {apiError}", isError: true);
                return false;
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            if (HandleExpiredAuthentication()) return false;

            var detail = ToFriendlyError(ex);
            var apiError = _apiClient.TakeLastApiError();
            if (!string.IsNullOrWhiteSpace(apiError) && !detail.Contains(apiError, StringComparison.Ordinal))
                detail += $"\nChi tiết API: {apiError}";
            SetViewStatus($"Lỗi khi {message}: {detail}", isError: true);
            ShowToast($"BƯỚC LỖI: {message}\nCHI TIẾT: {detail}", isError: true);
            return false;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool isBusy, string? message = null, string? subMessage = null)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => SetBusy(isBusy, message, subMessage));
            return;
        }

        if (isBusy)
        {
            Interlocked.Increment(ref _busyOperationCount);
            if (GlobalBusyText != null)
            {
                GlobalBusyText.Text = message ?? "Đang tải dữ liệu...";
            }
            if (GlobalBusySubText != null)
            {
                GlobalBusySubText.Text = subMessage ?? "Hệ thống đang đồng bộ dữ liệu, vui lòng đợi trong giây lát...";
            }
        }
        else
        {
            var remaining = Interlocked.Decrement(ref _busyOperationCount);
            if (remaining > 0) return;
            Interlocked.Exchange(ref _busyOperationCount, 0);
        }

        var busy = Volatile.Read(ref _busyOperationCount) > 0;
        if (GlobalBusyOverlay != null)
        {
            GlobalBusyOverlay.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        }
        if (TopContentProgressBar != null)
        {
            TopContentProgressBar.Visibility = Visibility.Collapsed;
        }
        Mouse.OverrideCursor = busy ? Cursors.Wait : null;
    }

    private async Task LoadViewOnceAsync(string key, string message, Func<Task> loader, string? subMessage = null)
    {
        if (_loadedViews.Contains(key)) return;

        if (_viewLoadTasks.TryGetValue(key, out var existingTask))
        {
            await existingTask;
            return;
        }

        var task = RunWithBusyAsync(message, loader, subMessage);
        _viewLoadTasks[key] = task;
        try
        {
            var succeeded = await task;
            // Never cache a failed view as loaded so returning to the tab retries cleanly.
            if (succeeded)
            {
                _loadedViews.Add(key);
            }
        }
        finally
        {
            _viewLoadTasks.Remove(key);
        }
    }

    private void InvalidateLoadedView(params string[] keys)
    {
        foreach (var key in keys)
            _loadedViews.Remove(key);
    }

    private string SegmentViewKey(string name) => $"{name}:{_activeSegment}";

    private async Task DebounceSearchAsync(string key, string message, Func<Task> loader)
    {
        if (!_isUiReady || _currentUser is null || AppShellContainer.Visibility != Visibility.Visible)
        {
            return;
        }

        if (_searchDebouncers.TryGetValue(key, out var previous))
        {
            previous.Cancel();
            previous.Dispose();
        }

        var cts = new CancellationTokenSource();
        _searchDebouncers[key] = cts;
        try
        {
            await Task.Delay(280, cts.Token);
            if (_currentUser is null || AppShellContainer.Visibility != Visibility.Visible)
            {
                return;
            }
            await RunWithBusyAsync(message, loader);
        }
        catch (TaskCanceledException)
        {
            // A newer keystroke superseded this search.
        }
        finally
        {
            if (_searchDebouncers.TryGetValue(key, out var current) && ReferenceEquals(current, cts))
            {
                _searchDebouncers.Remove(key);
                cts.Dispose();
            }
        }
    }

    private void SetViewStatus(string message, bool isError = false)
    {
        ViewHeaderStatusText.Text = message;
        ViewHeaderStatusText.ToolTip = message;
        ViewHeaderStatusText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(isError ? "#DC2626" : "#64748B"));
    }

    private void SetLoadedStatus(string label, int count)
    {
        SetViewStatus(count == 0 ? $"{label}: chưa có dữ liệu" : $"{label}: {count:N0} bản ghi");
    }

    private static string ToFriendlyError(Exception exception)
    {
        if (exception is TaskCanceledException)
        {
            return "Yêu cầu quá thời gian hoặc đã bị hủy. Vui lòng thử lại.";
        }

        if (exception is HttpRequestException)
        {
            return "Không kết nối được máy chủ API. Kiểm tra máy chủ và mạng nội bộ.";
        }

        return string.IsNullOrWhiteSpace(exception.Message) ? "Đã xảy ra lỗi không xác định." : exception.Message;
    }

    private async void ShowToast(string message, bool isError = false)
    {
        var sequence = Interlocked.Increment(ref _toastSequence);
        GlobalToastText.Text = message;
        GlobalToastBanner.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(isError ? "#991B1B" : "#0F172A"));
        GlobalToastBanner.Visibility = Visibility.Visible;
        GlobalToastCloseButton.Visibility = isError ? Visibility.Visible : Visibility.Collapsed;

        // Keep failures visible until dismissed so the full server detail can
        // be read; success notifications may disappear after a short delay.
        if (isError) return;

        await Task.Delay(TimeSpan.FromSeconds(4));
        if (sequence == _toastSequence)
        {
            GlobalToastBanner.Visibility = Visibility.Collapsed;
        }
    }

    private void DismissToast()
    {
        Interlocked.Increment(ref _toastSequence);
        if (GlobalToastBanner != null)
        {
            GlobalToastBanner.Visibility = Visibility.Collapsed;
        }
    }

    private void GlobalToastClose_Click(object sender, RoutedEventArgs e)
        => DismissToast();

    private void SegmentSelector_Checked(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _isDashboardScopeSelectionSyncing || sender is not RadioButton selector) return;

        var selectedSegment = selector == SegmentFashionButton ? FashionSegment : TechnologySegment;
        _activeSegment = selectedSegment;
        TechnologyNavigationGroup.Visibility = selectedSegment == TechnologySegment ? Visibility.Visible : Visibility.Collapsed;
        FashionNavigationGroup.Visibility = selectedSegment == FashionSegment ? Visibility.Visible : Visibility.Collapsed;
        SetActiveArea(selectedSegment);

        var dashboardScope = selectedSegment == FashionSegment
            ? DashboardViewModel.FashionScope
            : DashboardViewModel.EducationScope;
        ViewDashboardContainer.SelectScope(dashboardScope);
        if (NavDashboard.IsChecked == true)
        {
            ApplyDashboardHeader(dashboardScope);
            InvalidateLoadedView("dashboard");
            _ = RunWithBusyAsync("Đang tải tổng quan phân hệ...", LoadDashboardMetricsAsync, "Tổng hợp báo cáo theo phân hệ vừa chọn");
        }
        else
        {
            NavDashboard.IsChecked = true;
        }
    }

    private void SidebarToggleButton_Click(object sender, RoutedEventArgs e)
        => SetSidebarCollapsed(!_isSidebarCollapsed);

    private void SetSidebarCollapsed(bool isCollapsed)
    {
        _isSidebarCollapsed = isCollapsed;
        SidebarColumn.Width = new GridLength(isCollapsed ? 86 : 270);
        SidebarPanel.Padding = isCollapsed ? new Thickness(9, 16, 9, 14) : new Thickness(13, 16, 12, 14);
        SidebarBrandHeader.Margin = isCollapsed ? new Thickness(0, 0, 0, 10) : new Thickness(2, 0, 0, 10);

        if (isCollapsed)
        {
            SidebarBrandDetails.Visibility = Visibility.Collapsed;
            SidebarBrandContainer.HorizontalAlignment = HorizontalAlignment.Center;
            SidebarBrandLogo.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetRow(SidebarToggleButton, 1);
            Grid.SetColumn(SidebarToggleButton, 0);
            Grid.SetColumnSpan(SidebarToggleButton, 2);
            SidebarToggleButton.HorizontalAlignment = HorizontalAlignment.Center;
            SidebarToggleButton.Margin = new Thickness(0, 8, 0, 0);
            SidebarToggleButton.Content = "›";
            SidebarToggleButton.ToolTip = "Mở rộng thanh chức năng";

            UserProfileDetails.Visibility = Visibility.Collapsed;
            UserProfileCard.Padding = new Thickness(8, 10, 8, 10);
            UserAvatarBadge.HorizontalAlignment = HorizontalAlignment.Center;
            UserAvatarBadge.Margin = new Thickness(0);
            ChangePasswordButton.Visibility = Visibility.Collapsed;
            Grid.SetRow(UserProfileActions, 1);
            Grid.SetColumn(UserProfileActions, 0);
            Grid.SetColumnSpan(UserProfileActions, 3);
            UserProfileActions.HorizontalAlignment = HorizontalAlignment.Center;
            UserProfileActions.Margin = new Thickness(0, 8, 0, 0);
            LogoutButton.Width = 32;
            LogoutButton.Height = 32;
            LogoutButton.Padding = new Thickness(0);
        }
        else
        {
            SidebarBrandDetails.Visibility = Visibility.Visible;
            SidebarBrandContainer.HorizontalAlignment = HorizontalAlignment.Left;
            SidebarBrandLogo.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetRow(SidebarToggleButton, 0);
            Grid.SetColumn(SidebarToggleButton, 1);
            Grid.SetColumnSpan(SidebarToggleButton, 1);
            SidebarToggleButton.HorizontalAlignment = HorizontalAlignment.Right;
            SidebarToggleButton.Margin = new Thickness(8, 0, 0, 0);
            SidebarToggleButton.Content = "‹";
            SidebarToggleButton.ToolTip = "Thu gọn thanh chức năng";

            UserProfileDetails.Visibility = Visibility.Visible;
            UserProfileCard.Padding = new Thickness(12);
            UserAvatarBadge.HorizontalAlignment = HorizontalAlignment.Left;
            UserAvatarBadge.Margin = new Thickness(0, 0, 10, 0);
            ChangePasswordButton.Visibility = Visibility.Visible;
            Grid.SetRow(UserProfileActions, 0);
            Grid.SetColumn(UserProfileActions, 2);
            Grid.SetColumnSpan(UserProfileActions, 1);
            UserProfileActions.HorizontalAlignment = HorizontalAlignment.Right;
            UserProfileActions.Margin = new Thickness(0);
            LogoutButton.Width = double.NaN;
            LogoutButton.Height = double.NaN;
            LogoutButton.Padding = new Thickness(6);
        }

        ActiveSegmentCard.Visibility = isCollapsed ? Visibility.Collapsed : Visibility.Visible;
        SegmentSwitcher.Visibility = isCollapsed ? Visibility.Collapsed : Visibility.Visible;

        CompanyNavigationLabel.Visibility = isCollapsed ? Visibility.Collapsed : Visibility.Visible;
        TechnologyNavigationLabel.Visibility = isCollapsed ? Visibility.Collapsed : Visibility.Visible;
        FashionNavigationLabel.Visibility = isCollapsed ? Visibility.Collapsed : Visibility.Visible;

        ApplySidebarNavigationContent(isCollapsed);
        if (isCollapsed)
        {
            SetCoursesSubmenuVisibility(false);
            SetCscaMolySubmenuVisibility(false);
            SetEmployeesSubmenuVisibility(false, false);
            SetPayrollSubmenuVisibility(false, false);
            SetFashionSubmenuVisibility(false);
        }
        else if (NavCourses.IsChecked == true || NavCourseClasses.IsChecked == true || NavCourseFinance.IsChecked == true)
        {
            SetCoursesSubmenuVisibility(true);
            SetCscaMolySubmenuVisibility(false);
            SetEmployeesSubmenuVisibility(false, false);
            SetPayrollSubmenuVisibility(false, false);
            SetFashionSubmenuVisibility(false);
        }
        else if (NavCscaMoly.IsChecked == true || NavCourseMaterials.IsChecked == true || NavCourseVocabulary.IsChecked == true || NavCourseCommunity.IsChecked == true || NavCourseMolyVip.IsChecked == true)
        {
            SetCoursesSubmenuVisibility(false);
            SetCscaMolySubmenuVisibility(true);
            SetEmployeesSubmenuVisibility(false, false);
            SetPayrollSubmenuVisibility(false, false);
            SetFashionSubmenuVisibility(false);
        }
        else if (NavFashionPayroll.IsChecked == true)
        {
            SetCoursesSubmenuVisibility(false);
            SetCscaMolySubmenuVisibility(false);
            SetPayrollSubmenuVisibility(true, true);
            SetFashionSubmenuVisibility(false);
            SetEmployeesSubmenuVisibility(false, false);
        }
        else if (NavTechPayroll.IsChecked == true)
        {
            SetCoursesSubmenuVisibility(false);
            SetCscaMolySubmenuVisibility(false);
            SetPayrollSubmenuVisibility(false, true);
            SetFashionSubmenuVisibility(false);
            SetEmployeesSubmenuVisibility(false, false);
        }
        else if (NavFashionEmployees.IsChecked == true || NavFashionEmployeesWorking.IsChecked == true || NavFashionEmployeesProfiles.IsChecked == true || NavFashionEmployeesMissingCv.IsChecked == true || NavFashionEmployeesResigned.IsChecked == true || NavFashionEmployeesBlacklist.IsChecked == true)
        {
            SetCoursesSubmenuVisibility(false);
            SetCscaMolySubmenuVisibility(false);
            SetEmployeesSubmenuVisibility(true, true);
            SetPayrollSubmenuVisibility(false, false);
            SetFashionSubmenuVisibility(false);
        }
        else if (NavTechEmployees.IsChecked == true || NavTechEmployeesWorking.IsChecked == true || NavTechEmployeesProfiles.IsChecked == true || NavTechEmployeesMissingCv.IsChecked == true || NavTechEmployeesResigned.IsChecked == true || NavTechEmployeesBlacklist.IsChecked == true)
        {
            SetCoursesSubmenuVisibility(false);
            SetCscaMolySubmenuVisibility(false);
            SetEmployeesSubmenuVisibility(false, true);
            SetPayrollSubmenuVisibility(false, false);
            SetFashionSubmenuVisibility(false);
        }
        else if (NavFashion.IsChecked == true || NavFashionProducts.IsChecked == true || NavFashionVariants.IsChecked == true || NavFashionSuppliers.IsChecked == true || NavFashionReceipts.IsChecked == true || NavFashionBalances.IsChecked == true || NavFashionMovements.IsChecked == true || NavFashionManufacturing.IsChecked == true || NavFashionWarehouses.IsChecked == true || NavFashionOrders.IsChecked == true)
        {
            SetCoursesSubmenuVisibility(false);
            SetCscaMolySubmenuVisibility(false);
            SetEmployeesSubmenuVisibility(false, false);
            SetPayrollSubmenuVisibility(false, false);
            SetFashionSubmenuVisibility(true);
        }
        else
        {
            SetCoursesSubmenuVisibility(false);
            SetCscaMolySubmenuVisibility(false);
        }
    }

    private void ApplySidebarNavigationContent(bool isCollapsed)
    {
        var navigationItems = new[]
        {
            (Item: NavDashboard, Label: "Tổng quan"),
            (Item: NavFinance, Label: "Tài chính"),
            (Item: NavSync, Label: "Nhật ký hệ thống"),
            (Item: NavServers, Label: "Trung tâm máy chủ"),
            (Item: NavUsersRoles, Label: "Tài khoản & Phân quyền"),
            (Item: NavCompanySettings, Label: "Cài đặt công ty"),
            (Item: NavTechCrm, Label: "CRM · Khách tiềm năng"),
            (Item: NavCustomers, Label: "Học viên & khách hàng"),
            (Item: NavCourses, Label: "Khóa học ▾"),
            (Item: NavCourseClasses, Label: "Lớp học"),
            (Item: NavCourseFinance, Label: "Tài chính"),
            (Item: NavCscaMoly, Label: "CSCA Moly ▾"),
            (Item: NavCourseMaterials, Label: "Tài liệu"),
            (Item: NavCourseVocabulary, Label: "Từ vựng"),
            (Item: NavCourseCommunity, Label: "Cộng đồng"),
            (Item: NavCourseMolyVip, Label: "Cấp VIP Moly"),
            (Item: NavLms, Label: "Đồng bộ Web CSCA"),
            (Item: NavInterview, Label: "Mock Interview"),
            (Item: NavQuestions, Label: "Ngân hàng đề & câu hỏi"),
            (Item: NavTechResources, Label: "Kho đề & tài liệu"),
            (Item: NavTechInternalCustomers, Label: "Đối tác & khách hàng nội bộ"),
            (Item: NavTechEmployees, Label: "Nhân sự & CV"),
            (Item: NavTechEmployeesWorking, Label: "Đang làm việc"),
            (Item: NavTechEmployeesProfiles, Label: "Hồ sơ & CV"),
            (Item: NavTechEmployeesMissingCv, Label: "Thiếu CV"),
            (Item: NavTechEmployeesResigned, Label: "Đã nghỉ việc"),
            (Item: NavTechEmployeesBlacklist, Label: "Blacklist"),
            (Item: NavTechAttendance, Label: "Chấm công"),
            (Item: NavTechPayroll, Label: "Bảng lương"),
            (Item: NavTechPayrollCreate, Label: "Tạo kỳ lương"),
            (Item: NavTechPayrollTable, Label: "Tính & phiếu lương"),
            (Item: NavTechPayrollAdjustments, Label: "Chỉnh lương · thưởng/phạt"),
            (Item: NavTechPayrollReview, Label: "Xem xét & gửi duyệt"),
            (Item: NavTechPayrollWorkflow, Label: "Duyệt · chi · phát hành"),
            (Item: NavTechPayrollMonthly, Label: "Tổng hợp theo tháng"),
            (Item: NavFashionCrm, Label: "CRM · Khách tiềm năng"),
            (Item: NavFashionResources, Label: "Kế hoạch & mẫu thiết kế"),
            (Item: NavFashion, Label: "Sản phẩm · kho · đơn hàng"),
            (Item: NavFashionProducts, Label: "Sản phẩm"),
            (Item: NavFashionVariants, Label: "Biến thể & SKU"),
            (Item: NavFashionSuppliers, Label: "Nhà cung cấp"),
            (Item: NavFashionReceipts, Label: "Phiếu nhập kho"),
            (Item: NavFashionManufacturing, Label: "Sản xuất & giá thành"),
            (Item: NavFashionBalances, Label: "Tồn kho"),
            (Item: NavFashionMovements, Label: "Nhật ký kho"),
            (Item: NavFashionWarehouses, Label: "Danh mục kho"),
            (Item: NavFashionOrders, Label: "Đơn hàng"),
            (Item: NavFashionInternalCustomers, Label: "Khách hàng & đối tác nội bộ"),
            (Item: NavFashionEmployees, Label: "Nhân sự & CV"),
            (Item: NavFashionEmployeesWorking, Label: "Đang làm việc"),
            (Item: NavFashionEmployeesProfiles, Label: "Hồ sơ & CV"),
            (Item: NavFashionEmployeesMissingCv, Label: "Thiếu CV"),
            (Item: NavFashionEmployeesResigned, Label: "Đã nghỉ việc"),
            (Item: NavFashionEmployeesBlacklist, Label: "Blacklist"),
            (Item: NavFashionAttendance, Label: "Chấm công"),
            (Item: NavFashionPayroll, Label: "Bảng lương"),
            (Item: NavFashionPayrollCreate, Label: "Tạo kỳ lương"),
            (Item: NavFashionPayrollTable, Label: "Tính & phiếu lương"),
            (Item: NavFashionPayrollAdjustments, Label: "Chỉnh lương · thưởng/phạt"),
            (Item: NavFashionPayrollReview, Label: "Xem xét & gửi duyệt"),
            (Item: NavFashionPayrollWorkflow, Label: "Duyệt · chi · phát hành"),
            (Item: NavFashionPayrollMonthly, Label: "Tổng hợp theo tháng")
        };

        foreach (var navigationItem in navigationItems)
        {
            var expandedLabel = navigationItem.Label;
            navigationItem.Item.Tag = NavigationIconGlyph(navigationItem.Item.Name);
            navigationItem.Item.Content = isCollapsed ? string.Empty : expandedLabel;
            navigationItem.Item.ToolTip = isCollapsed ? expandedLabel : null;
            navigationItem.Item.HorizontalContentAlignment = isCollapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            navigationItem.Item.Padding = isCollapsed ? new Thickness(0) : new Thickness(11, 0, 11, 0);
            navigationItem.Item.FontSize = isCollapsed ? 14 : 12;
        }
    }

    private static string NavigationIconGlyph(string name) => name switch
    {
        "NavDashboard" => "\uE80F",
        "NavFinance" => "\uE9F9",
        "NavSync" => "\uE895",
        "NavServers" => "\uE968",
        "NavUsersRoles" => "\uE72E",
        "NavCompanySettings" => "\uE713",
        "NavTechCrm" or "NavFashionCrm" => "\uE71C",
        "NavCustomers" => "\uE716",
        "NavCourses" => "\uE7BE",
        "NavCourseClasses" => "\uE787",
        "NavCourseFinance" => "\uE8C7",
        "NavCscaMoly" => "\uE774",
        "NavCourseMaterials" => "\uE82D",
        "NavCourseVocabulary" => "\uE8D2",
        "NavCourseCommunity" => "\uE8F2",
        "NavCourseMolyVip" => "\uE734",
        "NavLms" => "\uE71B",
        "NavInterview" => "\uE720",
        "NavQuestions" => "\uE8FD",
        "NavTechResources" => "\uE8B7",
        "NavTechInternalCustomers" or "NavFashionInternalCustomers" => "\uE821",
        "NavTechEmployees" or "NavFashionEmployees" => "\uE77B",
        "NavTechEmployeesWorking" or "NavFashionEmployeesWorking" => "\uE8FA",
        "NavTechEmployeesProfiles" or "NavFashionEmployeesProfiles" => "\uE8A5",
        "NavTechEmployeesMissingCv" or "NavFashionEmployeesMissingCv" => "\uE7BA",
        "NavTechEmployeesResigned" or "NavFashionEmployeesResigned" => "\uE7E8",
        "NavTechEmployeesBlacklist" or "NavFashionEmployeesBlacklist" => "\uE711",
        "NavTechAttendance" or "NavFashionAttendance" => "\uE823",
        "NavTechPayroll" or "NavFashionPayroll" => "\uE8EF",
        "NavTechPayrollCreate" or "NavFashionPayrollCreate" => "\uE710",
        "NavTechPayrollTable" or "NavFashionPayrollTable" => "\uE809",
        "NavTechPayrollAdjustments" or "NavFashionPayrollAdjustments" => "\uE70F",
        "NavTechPayrollReview" or "NavFashionPayrollReview" => "\uE7C3",
        "NavTechPayrollWorkflow" or "NavFashionPayrollWorkflow" => "\uE8FB",
        "NavTechPayrollMonthly" or "NavFashionPayrollMonthly" => "\uE9D9",
        "NavFashionResources" => "\uE790",
        "NavFashion" => "\uE7B8",
        "NavFashionProducts" => "\uE8EC",
        "NavFashionVariants" => "\uE7C5",
        "NavFashionSuppliers" => "\uE804",
        "NavFashionReceipts" => "\uE896",
        "NavFashionManufacturing" => "\uE90F",
        "NavFashionBalances" => "\uE9D5",
        "NavFashionMovements" => "\uE81C",
        "NavFashionWarehouses" => "\uE8F1",
        "NavFashionOrders" => "\uE7BF",
        _ when name.Contains("Employees") => "\uE77B",
        _ when name.Contains("Payroll") => "\uE8EF",
        _ when name.Contains("Fashion") => "\uE7B8",
        _ => "\uE8A5"
    };

    private bool _isCourseFunctionSelectionSyncing;

    private bool IsCourseNavigationItem(object sender)
        => sender == NavCourses || sender == NavCourseClasses || sender == NavCourseFinance;

    private bool IsCscaMolyNavigationItem(object sender)
        => sender == NavCscaMoly || sender == NavCourseMaterials || sender == NavCourseVocabulary || sender == NavCourseCommunity || sender == NavCourseMolyVip;

    private bool IsEducationNavigationItem(object sender)
        => IsCourseNavigationItem(sender) || IsCscaMolyNavigationItem(sender);
}
