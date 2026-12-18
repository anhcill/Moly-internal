using System.Windows;
using System.Windows.Controls;

namespace InternalManagement.Desktop;

public partial class MainWindow
{
    private void SetCoursesSubmenuVisibility(bool show)
    {
        var visible = show && !_isSidebarCollapsed ? Visibility.Visible : Visibility.Collapsed;
        TechnologyCoursesSubmenu.Visibility = visible;
    }

    private void SetCscaMolySubmenuVisibility(bool show)
    {
        var visible = show && !_isSidebarCollapsed ? Visibility.Visible : Visibility.Collapsed;
        TechnologyCscaMolySubmenu.Visibility = visible;
    }

    private void SelectCourseFunction(object sender)
    {
        if (_isCourseFunctionSelectionSyncing)
        {
            return;
        }

        _isCourseFunctionSelectionSyncing = true;
        try
        {
            var index = sender == NavCourseClasses ? 1
                : sender == NavCourseFinance ? 2
                : sender == NavCourseMaterials || sender == NavCourseVocabulary || sender == NavCourseCommunity || sender == NavCourseMolyVip || sender == NavCscaMoly ? 3
                : 0;

            var children = new[] { NavCourseClasses, NavCourseFinance, NavCourseMaterials, NavCourseVocabulary, NavCourseCommunity, NavCourseMolyVip };
            foreach (var child in children) child.IsChecked = false;

            if (sender == NavCourseClasses) NavCourseClasses.IsChecked = true;
            else if (sender == NavCourseFinance) NavCourseFinance.IsChecked = true;
            else if (sender == NavCourseMaterials) NavCourseMaterials.IsChecked = true;
            else if (sender == NavCourseVocabulary) NavCourseVocabulary.IsChecked = true;
            else if (sender == NavCourseCommunity) NavCourseCommunity.IsChecked = true;
            else if (sender == NavCourseMolyVip) NavCourseMolyVip.IsChecked = true;

            if (sender != NavCscaMoly && IsCscaMolyNavigationItem(sender))
            {
                NavCscaMoly.IsChecked = true;
            }

            if (IsCourseNavigationItem(sender) && sender != NavCourses && NavCourses.IsChecked != true)
            {
                NavCourses.IsChecked = true;
            }
            else if (IsCscaMolyNavigationItem(sender) && sender != NavCscaMoly && NavCscaMoly.IsChecked != true)
            {
                NavCscaMoly.IsChecked = true;
            }

            if (CourseModuleTabControl != null)
            {
                CourseModuleTabControl.SelectedIndex = index;
                if (index == 3 && CscaMolyTabControl != null)
                {
                    CscaMolyTabControl.SelectedIndex = sender == NavCourseVocabulary ? 1
                        : sender == NavCourseCommunity ? 2
                        : sender == NavCourseMolyVip ? 3
                        : 0;
                }
            }
        }
        finally
        {
            _isCourseFunctionSelectionSyncing = false;
        }
    }

    private void SyncCourseNavigationSelection(int index)
    {
        if (_isCourseFunctionSelectionSyncing) return;
        _isCourseFunctionSelectionSyncing = true;
        try
        {
            NavCourseClasses.IsChecked = false;
            NavCourseFinance.IsChecked = false;
            NavCourseMaterials.IsChecked = false;
            NavCourseVocabulary.IsChecked = false;
            NavCourseCommunity.IsChecked = false;
            NavCourseMolyVip.IsChecked = false;

            if (index == 1)
            {
                SetCoursesSubmenuVisibility(true);
                SetCscaMolySubmenuVisibility(false);
                NavCourses.IsChecked = true;
                NavCourseClasses.IsChecked = true;
            }
            else if (index == 2)
            {
                SetCoursesSubmenuVisibility(true);
                SetCscaMolySubmenuVisibility(false);
                NavCourses.IsChecked = true;
                NavCourseFinance.IsChecked = true;
            }
            else if (index == 3)
            {
                SetCoursesSubmenuVisibility(false);
                SetCscaMolySubmenuVisibility(true);
                NavCscaMoly.IsChecked = true;
                var molyIndex = CscaMolyTabControl?.SelectedIndex ?? 0;
                NavCourseMaterials.IsChecked = molyIndex == 0;
                NavCourseVocabulary.IsChecked = molyIndex == 1;
                NavCourseCommunity.IsChecked = molyIndex == 2;
                NavCourseMolyVip.IsChecked = molyIndex == 3;
            }
            else
            {
                SetCoursesSubmenuVisibility(true);
                SetCscaMolySubmenuVisibility(false);
                NavCourses.IsChecked = true;
            }
        }
        finally
        {
            _isCourseFunctionSelectionSyncing = false;
        }
    }

    private void CoursesNavigationParent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton) return;
        SetCoursesSubmenuVisibility(true);
        SelectCourseFunction(NavCourses);
    }

    private void CscaMolyNavigationParent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton) return;
        SetCoursesSubmenuVisibility(false);
        SetCscaMolySubmenuVisibility(true);
        SelectCourseFunction(NavCscaMoly);
    }

    private void SyncCscaMolyNavigationSelection(int index)
    {
        if (_isCourseFunctionSelectionSyncing) return;

        _isCourseFunctionSelectionSyncing = true;
        try
        {
            NavCourseMaterials.IsChecked = index == 0;
            NavCourseVocabulary.IsChecked = index == 1;
            NavCourseCommunity.IsChecked = index == 2;
            NavCourseMolyVip.IsChecked = index == 3;
            NavCscaMoly.IsChecked = true;
        }
        finally
        {
            _isCourseFunctionSelectionSyncing = false;
        }
    }

    private bool _isEmployeeFunctionSelectionSyncing;

    private bool IsEmployeeNavigationItem(object sender)
        => sender == NavTechEmployees || sender == NavTechEmployeesWorking || sender == NavTechEmployeesProfiles || sender == NavTechEmployeesMissingCv || sender == NavTechEmployeesResigned || sender == NavTechEmployeesBlacklist
            || sender == NavFashionEmployees || sender == NavFashionEmployeesWorking || sender == NavFashionEmployeesProfiles || sender == NavFashionEmployeesMissingCv || sender == NavFashionEmployeesResigned || sender == NavFashionEmployeesBlacklist;

    private bool IsFashionEmployeeNavigationItem(object sender)
        => sender == NavFashionEmployees || sender == NavFashionEmployeesWorking || sender == NavFashionEmployeesProfiles || sender == NavFashionEmployeesMissingCv || sender == NavFashionEmployeesResigned || sender == NavFashionEmployeesBlacklist;

    private void SetEmployeesSubmenuVisibility(bool isFashion, bool show)
    {
        var visible = show && !_isSidebarCollapsed ? Visibility.Visible : Visibility.Collapsed;
        TechnologyEmployeesSubmenu.Visibility = isFashion ? Visibility.Collapsed : visible;
        FashionEmployeesSubmenu.Visibility = isFashion ? visible : Visibility.Collapsed;
    }

    private void SelectEmployeesFunction(object sender)
    {
        if (_isEmployeeFunctionSelectionSyncing)
        {
            return;
        }

        _isEmployeeFunctionSelectionSyncing = true;
        try
        {
            var isFashion = IsFashionEmployeeNavigationItem(sender);
            var index = sender == NavTechEmployeesProfiles || sender == NavFashionEmployeesProfiles ? 1
                : sender == NavTechEmployeesMissingCv || sender == NavFashionEmployeesMissingCv ? 2
                : sender == NavTechEmployeesResigned || sender == NavFashionEmployeesResigned ? 3
                : sender == NavTechEmployeesBlacklist || sender == NavFashionEmployeesBlacklist ? 4
                : 0;

            var children = isFashion
                ? new[] { NavFashionEmployeesWorking, NavFashionEmployeesProfiles, NavFashionEmployeesMissingCv, NavFashionEmployeesResigned, NavFashionEmployeesBlacklist }
                : new[] { NavTechEmployeesWorking, NavTechEmployeesProfiles, NavTechEmployeesMissingCv, NavTechEmployeesResigned, NavTechEmployeesBlacklist };
            foreach (var child in children) child.IsChecked = false;
            (index switch
            {
                1 => isFashion ? NavFashionEmployeesProfiles : NavTechEmployeesProfiles,
                2 => isFashion ? NavFashionEmployeesMissingCv : NavTechEmployeesMissingCv,
                3 => isFashion ? NavFashionEmployeesResigned : NavTechEmployeesResigned,
                4 => isFashion ? NavFashionEmployeesBlacklist : NavTechEmployeesBlacklist,
                _ => isFashion ? NavFashionEmployeesWorking : NavTechEmployeesWorking
            }).IsChecked = true;
            ViewEmployeesContainer.SelectedTabIndex = index;
        }
        finally
        {
            _isEmployeeFunctionSelectionSyncing = false;
        }
    }

    private void EmployeesNavigationParent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton navigationItem) return;
        SetEmployeesSubmenuVisibility(navigationItem == NavFashionEmployees, true);
        ViewEmployeesContainer.SelectedTabIndex = 0;
    }

    private bool IsPayrollNavigationItem(object sender)
        => sender == NavTechPayroll || sender == NavTechPayrollTable || sender == NavTechPayrollAdjustments || sender == NavTechPayrollCreate || sender == NavTechPayrollMonthly || sender == NavTechPayrollReview || sender == NavTechPayrollWorkflow
            || sender == NavFashionPayroll || sender == NavFashionPayrollTable || sender == NavFashionPayrollAdjustments || sender == NavFashionPayrollCreate || sender == NavFashionPayrollMonthly || sender == NavFashionPayrollReview || sender == NavFashionPayrollWorkflow;

    private bool IsFashionPayrollNavigationItem(object sender)
        => sender == NavFashionPayroll || sender == NavFashionPayrollTable || sender == NavFashionPayrollAdjustments || sender == NavFashionPayrollCreate || sender == NavFashionPayrollMonthly || sender == NavFashionPayrollReview || sender == NavFashionPayrollWorkflow;

    private void SetPayrollSubmenuVisibility(bool isFashion, bool show)
    {
        var visible = show && !_isSidebarCollapsed ? Visibility.Visible : Visibility.Collapsed;
        TechnologyPayrollSubmenu.Visibility = isFashion ? Visibility.Collapsed : visible;
        FashionPayrollSubmenu.Visibility = isFashion ? visible : Visibility.Collapsed;
    }

    private void SelectPayrollFunction(object sender)
    {
        if (_isPayrollFunctionSelectionSyncing)
        {
            return;
        }

        _isPayrollFunctionSelectionSyncing = true;
        try
        {
            var isFashion = IsFashionPayrollNavigationItem(sender);
            var index = sender == NavTechPayrollAdjustments || sender == NavFashionPayrollAdjustments ? 1
                : sender == NavTechPayrollCreate || sender == NavFashionPayrollCreate ? 2
                : sender == NavTechPayrollMonthly || sender == NavFashionPayrollMonthly ? 3
                : sender == NavTechPayrollReview || sender == NavFashionPayrollReview ? 4
                : sender == NavTechPayrollWorkflow || sender == NavFashionPayrollWorkflow ? 5
                : 0;

            var children = isFashion
                ? new[] { NavFashionPayrollTable, NavFashionPayrollAdjustments, NavFashionPayrollCreate, NavFashionPayrollMonthly, NavFashionPayrollReview, NavFashionPayrollWorkflow }
                : new[] { NavTechPayrollTable, NavTechPayrollAdjustments, NavTechPayrollCreate, NavTechPayrollMonthly, NavTechPayrollReview, NavTechPayrollWorkflow };
            foreach (var child in children) child.IsChecked = false;
            (index switch
            {
                1 => isFashion ? NavFashionPayrollAdjustments : NavTechPayrollAdjustments,
                2 => isFashion ? NavFashionPayrollCreate : NavTechPayrollCreate,
                3 => isFashion ? NavFashionPayrollMonthly : NavTechPayrollMonthly,
                4 => isFashion ? NavFashionPayrollReview : NavTechPayrollReview,
                5 => isFashion ? NavFashionPayrollWorkflow : NavTechPayrollWorkflow,
                _ => isFashion ? NavFashionPayrollTable : NavTechPayrollTable
            }).IsChecked = true;
            PayrollFunctionTabs.SelectedIndex = index;
        }
        finally
        {
            _isPayrollFunctionSelectionSyncing = false;
        }
    }

    private void PayrollNavigationParent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton navigationItem) return;
        SetPayrollSubmenuVisibility(navigationItem == NavFashionPayroll, true);
        PayrollFunctionTabs.SelectedIndex = 0;
    }

    private bool IsFashionInventoryNavigationItem(object sender)
        => sender == NavFashion || sender == NavFashionProducts || sender == NavFashionVariants || sender == NavFashionSuppliers || sender == NavFashionReceipts || sender == NavFashionBalances || sender == NavFashionMovements || sender == NavFashionManufacturing || sender == NavFashionWarehouses || sender == NavFashionOrders;

    private void SetFashionSubmenuVisibility(bool show)
    {
        var visible = show && !_isSidebarCollapsed ? Visibility.Visible : Visibility.Collapsed;
        FashionInventorySubmenu.Visibility = visible;
    }

    private void SelectFashionFunction(object sender)
    {
        if (_isFashionFunctionSelectionSyncing)
        {
            return;
        }

        _isFashionFunctionSelectionSyncing = true;
        try
        {
            var index = sender == NavFashionVariants ? 1
                : sender == NavFashionSuppliers ? 2
                : sender == NavFashionReceipts ? 3
                : sender == NavFashionBalances ? 4
                : sender == NavFashionMovements ? 5
                : sender == NavFashionManufacturing ? 6
                : sender == NavFashionWarehouses ? 7
                : sender == NavFashionOrders ? 8
                : 0;

            var children = new[] { NavFashionProducts, NavFashionVariants, NavFashionSuppliers, NavFashionReceipts, NavFashionBalances, NavFashionMovements, NavFashionManufacturing, NavFashionWarehouses, NavFashionOrders };
            foreach (var child in children) child.IsChecked = false;

            (index switch
            {
                1 => NavFashionVariants,
                2 => NavFashionSuppliers,
                3 => NavFashionReceipts,
                4 => NavFashionBalances,
                5 => NavFashionMovements,
                6 => NavFashionManufacturing,
                7 => NavFashionWarehouses,
                8 => NavFashionOrders,
                _ => NavFashionProducts
            }).IsChecked = true;

            FashionTabs.SelectedIndex = index;
        }
        finally
        {
            _isFashionFunctionSelectionSyncing = false;
        }
    }

    private void FashionNavigationParent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton) return;
        SetFashionSubmenuVisibility(true);
        FashionTabs.SelectedIndex = 0;
    }
}
