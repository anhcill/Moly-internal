using System.Windows;
using System.Windows.Controls;
using InternalManagement.Desktop.Services;
using InternalManagement.Desktop.ViewModels;

namespace InternalManagement.Desktop;

public partial class MainWindow
{
    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (ViewDashboardContainer == null) return;

        if (sender is RadioButton navigationItem && navigationItem.Visibility != Visibility.Visible)
        {
            return;
        }

        if (_isCourseFunctionSelectionSyncing || _isEmployeeFunctionSelectionSyncing || _isPayrollFunctionSelectionSyncing || _isFashionFunctionSelectionSyncing)
        {
            return;
        }

        if (!IsCourseNavigationItem(sender))
        {
            SetCoursesSubmenuVisibility(false);
        }

        if (!IsCscaMolyNavigationItem(sender))
        {
            SetCscaMolySubmenuVisibility(false);
        }

        if (!IsEmployeeNavigationItem(sender))
        {
            SetEmployeesSubmenuVisibility(false, false);
        }

        if (!IsPayrollNavigationItem(sender))
        {
            SetPayrollSubmenuVisibility(false, false);
        }

        if (!IsFashionInventoryNavigationItem(sender))
        {
            SetFashionSubmenuVisibility(false);
        }

        HideAllViews();
        MainContentScrollViewer?.ScrollToTop();
        QuickSyncButton.Content = sender == NavLms
            ? "↻ Đồng bộ khóa"
            : "↻ Đồng bộ Web";

        if (sender == NavDashboard)
        {
            var dashboardScope = ViewDashboardContainer.SelectedScope;
            SetActiveArea(dashboardScope switch
            {
                DashboardViewModel.EducationScope => TechnologySegment,
                DashboardViewModel.FashionScope => FashionSegment,
                _ => null
            });
            ViewDashboardContainer.Visibility = Visibility.Visible;
            ApplyDashboardHeader(dashboardScope);
            SetViewStatus("Đã sẵn sàng");
            _ = LoadViewOnceAsync("dashboard", "Đang cập nhật chỉ số tổng quan...", async () =>
            {
                var businessUnitsTask = LoadBusinessUnitsSafeAsync();
                var metricsTask = LoadDashboardMetricsAsync();
                await Task.WhenAll(businessUnitsTask, metricsTask);
                _cachedBusinessUnits = await businessUnitsTask;
            }, "Tổng hợp doanh thu, học viên, nhân sự & tồn kho toàn hệ thống");
        }
        else if (IsEducationNavigationItem(sender))
        {
            SetActiveArea(TechnologySegment);
            SetCoursesSubmenuVisibility(IsCourseNavigationItem(sender));
            SetCscaMolySubmenuVisibility(IsCscaMolyNavigationItem(sender));
            ViewCoursesContainer.Visibility = Visibility.Visible;
            ViewHeaderTitle.Text = sender == NavCourseClasses ? "Danh Sách Lớp Học CSCA"
                : sender == NavCourseFinance ? "Tài Chính & Công Nợ Lớp Học"
                : sender == NavCscaMoly ? "CSCA Moly"
                : sender == NavCourseMaterials ? "Kho Tài Liệu & Giáo Trình Trực Tuyến"
                : sender == NavCourseVocabulary ? "Kho Từ Vựng Chuyên Ngành CSCA"
                : sender == NavCourseCommunity ? "Cộng Đồng Hỏi Đáp & Thảo Luận"
                : sender == NavCourseMolyVip ? "Duyệt & Cấp VIP CSCA Moly"
                : "Khóa Học & Lớp Học";
            ViewHeaderSubtitle.Text = sender == NavCourseClasses ? "Quản lý danh sách lớp học, sĩ số và giáo viên phụ trách"
                : sender == NavCourseFinance ? "Báo cáo doanh thu, công nợ học phí và thù lao giảng dạy"
                : sender == NavCscaMoly ? "Tài liệu, từ vựng, cộng đồng và cấp VIP dành cho CSCA Moly"
                : sender == NavCourseMaterials ? "Tài liệu bài giảng đồng bộ từ hệ thống CSCA Web"
                : sender == NavCourseVocabulary ? "Bộ từ điển HSK, thương mại và giao tiếp đa ngôn ngữ"
                : sender == NavCourseCommunity ? "Kiểm duyệt câu hỏi, bài viết và tương tác người học"
                : sender == NavCourseMolyVip ? "Duyệt tay cấp VIP theo từng học viên hoặc cả lớp Live, đồng bộ môn học với CSCA-MOLI.STUDIO"
                : "Quản lý khóa học, danh sách lớp học, tài chính & công nợ học phí";
            SelectCourseFunction(sender);
            CscaMolyVipTabView.Configure(_apiClient, (msg, isErr) => SetViewStatus(msg, isErr));
            if (sender == NavCourseMolyVip)
                _ = CscaMolyVipTabView.EnsureLoadedAsync();

            _ = LoadViewOnceAsync("courses_classes", "Đang tải dữ liệu Khóa học & Lớp học...", async () =>
            {
                await Task.WhenAll(
                    LoadCoursesAsync(),
                    LoadCscaClassesAsync(),
                    LoadCscaOnlineAsync());
            }, "Đồng bộ chương trình đào tạo, lớp học & công nợ");
        }
        else if (sender == NavInterview)
        {
            SetActiveArea(TechnologySegment);
            ViewInterviewContainer.Visibility = Visibility.Visible;
            ViewHeaderTitle.Text = "Mock Interview & Khách Hàng";
            ViewHeaderSubtitle.Text = "Quản lý ứng viên phỏng vấn thử, gói dịch vụ, số buổi & doanh thu";
            _ = LoadViewOnceAsync("interview", "Đang tải danh sách Mock Interview...", () => LoadInterviewCustomersAsync(), "Tải ứng viên phỏng vấn thử, số buổi & doanh thu dịch vụ");
        }
        else if (IsEmployeeNavigationItem(sender))
        {
            var isFashionEmployee = IsFashionEmployeeNavigationItem(sender);
            SetActiveArea(isFashionEmployee ? FashionSegment : TechnologySegment);
            SetEmployeesSubmenuVisibility(isFashionEmployee, true);
            ViewEmployeesContainer.Visibility = Visibility.Visible;
            ViewHeaderTitle.Text = "Nhân sự & CV";
            ViewHeaderSubtitle.Text = $"Hồ sơ, đơn từ nghỉ phép/OT, hợp đồng lao động và CV riêng của mảng {ActiveSegmentName}";
            ViewEmployeesContainer.ConfigureHrRequests(_apiClient, (msg, isErr) => SetViewStatus(msg, isErr));
            SelectEmployeesFunction(sender);
            _ = LoadViewOnceAsync(SegmentViewKey("employees"), "Đang tải danh sách nhân sự...", async () =>
            {
                await Task.WhenAll(
                    LoadDepartmentsFilterAsync(),
                    LoadEmployeesAsync());
            }, $"Tải phòng ban, hợp đồng và hồ sơ CV riêng của {ActiveSegmentName}");
        }
        else if (sender == NavTechAttendance || sender == NavFashionAttendance)
        {
            SetActiveArea(sender == NavFashionAttendance ? FashionSegment : TechnologySegment);
            ViewAttendanceContainer.Visibility = Visibility.Visible;
            ViewHeaderTitle.Text = "Chấm công";
            ViewHeaderSubtitle.Text = $"Nhật ký chấm công chỉ của nhân sự mảng {ActiveSegmentName}";
            _ = LoadViewOnceAsync(SegmentViewKey("attendance"), "Đang tải dữ liệu chấm công...", () => LoadAttendanceAsync(), $"Tổng hợp bảng chấm công thời gian thực của {ActiveSegmentName}");
        }
        else if (sender == NavTechCrm || sender == NavFashionCrm)
        {
            var isFashion = sender == NavFashionCrm;
            SetActiveArea(isFashion ? FashionSegment : TechnologySegment);
            ViewCrmContainer.Visibility = Visibility.Visible;
            ViewHeaderTitle.Text = "CRM · Khách Tiềm Năng & Phễu Bán Hàng";
            ViewHeaderSubtitle.Text = isFashion
                ? "Quản lý Lead Thời trang, lịch hẹn gọi lại, phễu Kanban & hoa hồng Sale"
                : "Quản lý Lead CSCA/Interview, học thử, chốt vào lớp 1-click & hoa hồng Sale";
            ViewCrmContainer.Configure(_apiClient, isFashion ? "FASHION" : "TECHNOLOGY_EDUCATION", (msg, isErr) => SetViewStatus(msg, isErr));
            _ = LoadViewOnceAsync(SegmentViewKey("crm"), "Đang tải phễu khách tiềm năng CRM...", () => ViewCrmContainer.LoadWorkspaceAsync(includeLookups: true), "Tải Lead, lịch sử chăm sóc và báo cáo chuyển đổi Sale");
        }
        else if (sender == NavCustomers)
        {
            SetActiveArea(TechnologySegment);
            ViewCustomersContainer.Visibility = Visibility.Visible;
            ViewHeaderTitle.Text = "Học Viên & Khách Hàng";
            ViewHeaderSubtitle.Text = "Tách riêng học viên từ lớp học và khách hàng đăng ký/đồng bộ";
            _ = LoadViewOnceAsync("customers", "Đang tải học viên và khách hàng...", () => LoadCustomersAsync(), "Tải đầy đủ liên hệ, khóa học, lớp học và công nợ");
        }
        else if (sender == NavServers && NavServers.IsEnabled)
        {
            SetActiveArea(null);
            ViewHeaderTitle.Text = "Trung tâm máy chủ";
            ViewHeaderSubtitle.Text = "Hiệu năng, triển khai và chi phí dịch vụ";
            ViewServers.Visibility = Visibility.Visible;
            SetViewStatus("Railway CLI trên máy này • Bản sao PostgreSQL lưu cục bộ");
        }
        else if (sender == NavSync)
        {
            SetActiveArea(null);
            ViewSyncContainer.Visibility = Visibility.Visible;
            ViewHeaderTitle.Text = "Đồng Bộ Dữ Liệu & Nhật Ký Kiểm Toán";
            ViewHeaderSubtitle.Text = "Theo dõi đồng bộ webhook, Dead-Letter Queue & đối chiếu Audit Trail (Trước → Sau)";
            ViewSyncContainer.ConfigureAuditLog(_apiClient, (msg, isErr) => SetViewStatus(msg, isErr));
            _ = LoadViewOnceAsync("sync", "Đang tải lịch sử đồng bộ...", () => LoadSyncRunsAsync(), "Kiểm tra tiến trình webhook, REST pull & Dead-Letter Queue");
        }
        else if (sender == NavUsersRoles)
        {
            SetActiveArea(null);
            ViewUsersRolesContainer.Visibility = Visibility.Visible;
            ViewHeaderTitle.Text = "Tài khoản & Phân quyền";
            ViewHeaderSubtitle.Text = "Quản trị tài khoản đăng nhập, vai trò RBAC, ma trận phân quyền & yêu cầu cấp lại mật khẩu";
            ViewUsersRolesContainer.Configure(_apiClient, _currentUser, (msg, isErr) => SetViewStatus(msg, isErr));
            _ = LoadViewOnceAsync("users-roles", "Đang tải danh sách tài khoản & phân quyền...", () => ViewUsersRolesContainer.EnsureLoadedAsync(force: true), "Tải người dùng, vai trò RBAC và hàng đợi đặt lại mật khẩu");
        }
        else if (sender == NavCompanySettings)
        {
            SetActiveArea(null);
            ViewCompanySettingsContainer.Visibility = Visibility.Visible;
            ViewHeaderTitle.Text = "Cài đặt Công ty & Chi nhánh";
            ViewHeaderSubtitle.Text = "Hồ sơ doanh nghiệp, nhận diện thương hiệu, bật/tắt phân hệ (Feature Flags) & danh sách chi nhánh";
            ViewCompanySettingsContainer.Configure(
                _apiClient,
                _currentUser,
                (msg, isErr) => SetViewStatus(msg, isErr),
                (enabledModules, brandName) => ApplyUpdatedTenantSettings(enabledModules, brandName));
            _ = LoadViewOnceAsync("company-settings", "Đang tải cài đặt doanh nghiệp & chi nhánh...", () => ViewCompanySettingsContainer.EnsureLoadedAsync(force: true), "Tải hồ sơ công ty, cấu hình phân hệ và chi nhánh");
        }
        else if (sender == NavLms)
        {
            SetActiveArea(TechnologySegment);
            ViewLmsContainer.Visibility = Visibility.Visible;
            ViewHeaderTitle.Text = "Đồng bộ Web CSCA Course";
            ViewHeaderSubtitle.Text = "Liên kết khóa học, tự động kích hoạt tài khoản học viên khi đóng học phí và theo dõi tiến trình gửi Web";
            _ = LoadViewOnceAsync("csca-lms", "Đang tải trạng thái đồng bộ Web CSCA...", LoadLmsIntegrationAsync, "Kiểm tra liên kết khóa học và tài khoản học viên Web");
        }
        else if (IsPayrollNavigationItem(sender))
        {
            var isFashionPayroll = IsFashionPayrollNavigationItem(sender);
            SetActiveArea(isFashionPayroll ? FashionSegment : TechnologySegment);
            SetPayrollSubmenuVisibility(isFashionPayroll, true);
            ViewPayrollContainer.Visibility = Visibility.Visible;
            ViewHeaderTitle.Text = "Bảng lương";
            ViewHeaderSubtitle.Text = $"Kỳ lương và phiếu lương full-time/part-time riêng của mảng {ActiveSegmentName}";
            SelectPayrollFunction(sender);
            _ = LoadViewOnceAsync(SegmentViewKey("payroll"), "Đang tải bảng tính lương...", () => LoadPayrollPeriodsAsync(), $"Tổng hợp kỳ lương và phiếu lương của mảng {ActiveSegmentName}");
        }
        else if (sender == NavTechInternalCustomers || sender == NavFashionInternalCustomers)
        {
            SetActiveArea(sender == NavFashionInternalCustomers ? FashionSegment : TechnologySegment);
            ShowInternalDataView(InternalDataViewMode.Customers);
        }
        else if (sender == NavTechResources || sender == NavFashionResources)
        {
            SetActiveArea(sender == NavFashionResources ? FashionSegment : TechnologySegment);
            ShowInternalDataView(InternalDataViewMode.Resources);
        }
        else if (sender == NavFinance)
        {
            SetActiveArea(null);
            ViewFinanceHubContainer.Visibility = Visibility.Visible;
            ViewHeaderTitle.Text = "Tài chính & Kế toán";
            ViewHeaderSubtitle.Text = "Dòng tiền, công nợ, lương giáo viên, kế toán TT133, AP NCC, đối soát sao kê & Import Excel";
            ViewAccountingAndApContainer.Configure(_apiClient, (msg, isErr) => SetViewStatus(msg, isErr));
            _ = ViewAccountingAndApContainer.EnsureLoadedAsync();
            _ = LoadViewOnceAsync("finance-hub", "Đang đối soát toàn bộ dữ liệu tài chính...", LoadFinanceHubAsync,
                "Đối chiếu doanh thu, công nợ, bảng lương MolyCourse và chi phí hợp nhất");
        }
        else if (IsFashionInventoryNavigationItem(sender))
        {
            SetActiveArea(FashionSegment);
            SetFashionSubmenuVisibility(true);
            ViewFashionContainer.Visibility = Visibility.Visible;
            ViewHeaderTitle.Text = "Thời trang & Quản lý kho";
            ViewHeaderSubtitle.Text = "Một luồng dữ liệu từ API nội bộ: sản phẩm → SKU → PO/nhập kho → chuyển kho/kiểm kê → đơn hàng";
            ViewFashionContainer.ConfigureWarehouseOps(_apiClient, (msg, isErr) => SetViewStatus(msg, isErr));
            SelectFashionFunction(sender);
            _ = LoadViewOnceAsync("fashion-products", "Đang tải danh mục sản phẩm thời trang...", LoadFashionDataAsync, "Tổng hợp danh mục thiết kế, định mức nguyên phụ liệu & tồn kho xưởng");
        }
    }

    private void HideAllViews()
    {
        ViewDashboardContainer.Visibility = Visibility.Collapsed;
        ViewCoursesContainer.Visibility = Visibility.Collapsed;
        ViewQuestionsContainer.Visibility = Visibility.Collapsed;
        ViewInterviewContainer.Visibility = Visibility.Collapsed;
        ViewEmployeesContainer.Visibility = Visibility.Collapsed;
        ViewAttendanceContainer.Visibility = Visibility.Collapsed;
        ViewCustomersContainer.Visibility = Visibility.Collapsed;
        ViewSyncContainer.Visibility = Visibility.Collapsed;
        ViewServers.Visibility = Visibility.Collapsed;
        ViewLmsContainer.Visibility = Visibility.Collapsed;
        ViewPayrollContainer.Visibility = Visibility.Collapsed;
        if (ViewFashionContainer != null) ViewFashionContainer.Visibility = Visibility.Collapsed;
        ViewFinanceHubContainer.Visibility = Visibility.Collapsed;
        ViewInternalDataContainer.Visibility = Visibility.Collapsed;
        if (ViewUsersRolesContainer != null) ViewUsersRolesContainer.Visibility = Visibility.Collapsed;
        if (ViewCompanySettingsContainer != null) ViewCompanySettingsContainer.Visibility = Visibility.Collapsed;
        if (ViewCrmContainer != null) ViewCrmContainer.Visibility = Visibility.Collapsed;
    }

    private async Task<List<ApiClient.BusinessUnitProfitItem>> LoadBusinessUnitsSafeAsync()
    {
        try
        {
            return await _apiClient.GetBusinessUnitProfitSummaryAsync() ?? new List<ApiClient.BusinessUnitProfitItem>();
        }
        catch
        {
            return new List<ApiClient.BusinessUnitProfitItem>();
        }
    }
}
