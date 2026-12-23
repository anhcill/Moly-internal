using System.Windows;
using System.Windows.Controls;
using InternalManagement.Desktop.ViewModels;
using InternalManagement.Desktop.Views;

namespace InternalManagement.Desktop;

public partial class MainWindow
{
    private void OpenDashboardTarget(string target)
    {
        if (target == "Queue")
        {
            if (!HasPermission(_currentUser, "Permissions.DeadLetters.Manage"))
            {
                ShowToast("Bạn chưa có quyền xem bản ghi lỗi đồng bộ.", isError: true);
                return;
            }
            using var dialog = new DashboardQueueWindow(_dashboardViewModel, NavSync.IsEnabled) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            target = "Sync";
        }

        var scope = ViewDashboardContainer.SelectedScope;
        if (scope == DashboardViewModel.CompanyScope && target is "People" or "Attendance")
        {
            var menu = new ContextMenu { PlacementTarget = ViewDashboardContainer };
            foreach (var fashion in new[] { false, true })
            {
                var option = new MenuItem { Header = fashion ? "Thời trang" : "Công nghệ - Giáo dục" };
                option.Click += (_, _) => NavigateDashboard(target, fashion);
                menu.Items.Add(option);
            }
            menu.IsOpen = true;
            return;
        }
        NavigateDashboard(target, scope == DashboardViewModel.FashionScope);
    }

    private void NavigateDashboard(string target, bool fashion)
    {
        var item = target switch
        {
            "Finance" => NavFinance,
            "Sync" => NavSync,
            "PasswordResets" or "Users" or "Security" => NavUsersRoles,
            "Classes" => NavCourseClasses,
            "Debt" => NavCourseFinance,
            "Products" => NavFashionProducts,
            "Stock" => NavFashionBalances,
            "Orders" => NavFashionOrders,
            "Payroll" => fashion ? NavFashionPayrollWorkflow : NavTechPayrollWorkflow,
            "People" => fashion ? NavFashionEmployees : NavTechEmployees,
            "Attendance" => fashion ? NavFashionAttendance : NavTechAttendance,
            _ => null
        };
        if (item is null || !item.IsEnabled || item.Visibility != Visibility.Visible)
        {
            ShowToast("Bạn chưa có quyền mở chức năng này.", isError: true);
            return;
        }
        if (target == "Sync") InvalidateLoadedView("sync");
        if (target is "PasswordResets" or "Users" or "Security") InvalidateLoadedView("users-roles");
        if (target is not ("Finance" or "Sync" or "PasswordResets" or "Users" or "Security"))
        {
            var useFashion = target is "Products" or "Orders" or "Stock" ||
                             (target is "People" or "Attendance" or "Payroll" && fashion);
            _isDashboardScopeSelectionSyncing = true;
            try
            {
                SegmentFashionButton.IsChecked = useFashion;
                SegmentTechnologyButton.IsChecked = !useFashion;
                TechnologyNavigationGroup.Visibility = useFashion ? Visibility.Collapsed : Visibility.Visible;
                FashionNavigationGroup.Visibility = useFashion ? Visibility.Visible : Visibility.Collapsed;
            }
            finally { _isDashboardScopeSelectionSyncing = false; }
        }
        if (item.IsChecked == true) Nav_Checked(item, new RoutedEventArgs());
        else item.IsChecked = true;
        if (item.GroupName != NavDashboard.GroupName) NavDashboard.IsChecked = false;
        if (target is "PasswordResets" or "Security")
        {
            ViewUsersRolesContainer.SelectPasswordResetsTab();
        }
    }
}
