using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using InternalManagement.Desktop;
using InternalManagement.Desktop.Behaviors;
using InternalManagement.Desktop.Services;
using InternalManagement.Desktop.Views;

namespace InternalManagement.DesktopTests;

public sealed class WpfCompositionTests
{
    [Fact]
    public void MainWindow_LoadsMergedStylesAndFeatureViews()
    {
        Exception? failure = null;
        var stage = "init";
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var thread = new Thread(() =>
        {
            try
            {
                stage = "App.InitializeComponent";
                var app = new App();
                app.InitializeComponent();
                Assert.NotNull(app.TryFindResource("ModernPrimaryButton"));
                Assert.NotNull(app.TryFindResource("DataGridTextCellStyle"));

                stage = "new MainWindow";
                var window = new MainWindow();
                var loginView = Assert.IsType<LoginView>(window.FindName("LoginContainer"));
                Assert.NotNull(loginView.FindName("ResultIcon"));
                Assert.NotNull(loginView.FindName("ForgotRequestPanel"));
                Assert.NotNull(loginView.FindName("ForgotResetPanel"));
                Assert.NotNull(loginView.FindName("ForgotResetTokenBox"));
                Assert.NotNull(loginView.FindName("ForgotNewPasswordBox"));
                Assert.NotNull(loginView.FindName("ConfirmResetPasswordButton"));
                Assert.NotNull(window.FindName("ViewDashboardContainer"));
                var sample = new ApiClient.TodayGroup("in", "cash", "Thực thu", "Finance", true,
                    [new ApiClient.TodayRow(Guid.NewGuid(), "Học phí", "CSCA", DateTime.UtcNow, 500000m, null)], 1, 500000m);
                var snapshot = new ApiClient.TodaySnapshot(Guid.NewGuid(), null, "company", DateTime.UtcNow, [sample]);
                var today = new DashboardTodayWindow(new InternalManagement.Desktop.ViewModels.TodayCard(sample, snapshot));
                var details = Assert.IsType<InternalManagement.Desktop.ViewModels.DashboardTodayDetails>(today.DataContext);
                Assert.Equal("Học phí", details.Selected!.Item.Title);
                today.Close();
                Assert.NotNull(window.FindName("ViewQuestionsContainer"));
                Assert.NotNull(window.FindName("ViewInterviewContainer"));
                Assert.NotNull(window.FindName("ViewCustomersContainer"));
                var coursesView = Assert.IsType<CourseManagementView>(window.FindName("ViewCoursesContainer"));
                var coursesDataGrid = Assert.IsType<System.Windows.Controls.DataGrid>(coursesView.FindName("CoursesDataGrid"));
                Assert.True(DataGridColumnWidthPersistence.GetIsEnabled(coursesDataGrid));
                var openCourseClassesRaised = false;
                coursesView.OpenCourseClassesRequested += (_, _) => openCourseClassesRaised = true;
                coursesDataGrid.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                {
                    RoutedEvent = Control.MouseDoubleClickEvent
                });
                Assert.True(openCourseClassesRaised);
                stage = "VerifyColumnWidthPersistence";
                VerifyColumnWidthPersistence();
                stage = "after VerifyColumnWidthPersistence";
                var employeesView = Assert.IsType<EmployeesView>(window.FindName("ViewEmployeesContainer"));
                Assert.NotNull(employeesView.ViewModel);
                var attendanceView = Assert.IsType<AttendanceView>(window.FindName("ViewAttendanceContainer"));
                var attendanceDataGrid = Assert.IsType<DataGrid>(attendanceView.FindName("AttendanceDataGrid"));
                Assert.Equal(ScrollBarVisibility.Auto, ScrollViewer.GetHorizontalScrollBarVisibility(attendanceDataGrid));
                Assert.Equal(90, attendanceDataGrid.MinColumnWidth);
                Assert.IsType<SyncRunsView>(window.FindName("ViewSyncContainer"));
                var servers = Assert.IsType<ServerCenterView>(window.FindName("ViewServers"));
                var ops = Assert.IsType<ServerOperationsView>(servers.FindName("Operations"));
                Assert.Equal(Visibility.Collapsed, Assert.IsType<Button>(ops.FindName("QuickBackup")).Visibility);
                Assert.Equal(Visibility.Collapsed, Assert.IsType<TabItem>(ops.FindName("DbTab")).Visibility);
                var controls = Assert.IsType<TabItem>(ops.FindName("ControlTab"));
                Assert.Equal(Visibility.Collapsed, controls.Visibility);
                var providersTab = Assert.IsType<TabItem>(servers.FindName("ProvidersTab"));
                var providers = Assert.IsType<ProviderCostsView>(servers.FindName("Providers"));
                Assert.Equal(Visibility.Collapsed, providersTab.Visibility);
                foreach (var name in new[] { "Sources", "Breakdown" })
                    Assert.True(Assert.IsType<DataGrid>(providers.FindName(name)).IsReadOnly);
                servers.SetBackupAccess(true, Guid.NewGuid());
                Assert.Equal(Visibility.Visible, providersTab.Visibility);
                var apiKey = Assert.IsType<PasswordBox>(providers.FindName("BunnyKey"));
                apiKey.Password = "placeholder";
                Assert.Equal(Visibility.Visible, controls.Visibility);
                Assert.False(Assert.IsType<Button>(ops.FindName("ExecuteControl")).IsEnabled);
                servers.SetBackupAccess(false);
                Assert.Equal(Visibility.Collapsed, providersTab.Visibility);
                Assert.Empty(apiKey.Password);
                Assert.Equal(Visibility.Collapsed, controls.Visibility);
                foreach (var name in new[] { "Logs", "Alerts", "Deploys", "Archives" })
                    Assert.True(Assert.IsType<DataGrid>(ops.FindName(name)).IsReadOnly);
                Assert.Equal(System.Windows.Visibility.Collapsed, servers.Visibility);
                Assert.Equal(System.Windows.Visibility.Collapsed,
                    Assert.IsType<RadioButton>(window.FindName("NavServers")).Visibility);
                foreach (var gridName in new[] { "ServicesGrid", "CostsGrid" })
                {
                    var grid = Assert.IsType<DataGrid>(servers.FindName(gridName));
                    Assert.True(grid.IsReadOnly);
                    Assert.Empty(grid.Items);
                }
                Assert.IsType<LmsOperationsView>(window.FindName("ViewLmsContainer"));
                var payrollView = Assert.IsType<PayrollView>(window.FindName("ViewPayrollContainer"));
                Assert.NotNull(payrollView.FindName("PayrollGuideView"));
                Assert.IsType<FashionView>(window.FindName("ViewFashionContainer"));
                Assert.IsType<CompanyFinanceView>(window.FindName("ViewCompanyFinanceContainer"));
                var financeWorkspace = Assert.IsType<FinanceWorkspaceView>(window.FindName("ViewFinanceWorkspaceContainer"));
                Assert.NotNull(financeWorkspace.FindName("FinanceChartCanvas"));
                financeWorkspace.SetCanManage(false);
                Assert.NotNull(window.FindName("NavFinance") ?? window.FindName("NavFinanceWorkspace"));
                Assert.IsType<InternalDataView>(window.FindName("ViewInternalDataContainer"));
                using var api = new ApiClient("http://localhost:5000/");
                var period = new ApiClient.PayrollPeriodItem(
                    Guid.NewGuid(), Guid.NewGuid(), null, "Kỳ lương kiểm thử",
                    new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31),
                    0, 0m, 0m, 0, null, null, DateTime.UtcNow);
                stage = "PayrollWorkEntriesWindow";
                var workWindow = new PayrollWorkEntriesWindow(api, period, "TECHNOLOGY_EDUCATION");
                Assert.NotNull(workWindow.FindName("EntriesGrid"));
                workWindow.Close();

                stage = "TeacherPayrollEditorWindow";
                var manualTeacherId = Guid.NewGuid();
                var manualReport = new ApiClient.FinanceWorkspaceReportItem(
                    From: new DateTime(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc),
                    To: new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
                    CurrentCash: 0, StudentDebt: 0, TeacherPayable: 0, ForecastClosingCash: 0,
                    Months: [], Receivables: [],
                    TeacherCosts:
                    [
                        new ApiClient.FinanceTeacherCostItem(manualTeacherId, "GV Thủ Công", 0, 0, 0, 0, 0, 0, 0)
                        {
                            HourlyRate = 250_000m,
                            HasManualSessions = false,
                            HasLmsSessions = false
                        }
                    ],
                    PlannedMovements: []);
                stage = "SyncReviewWindow";
                var syncReview = new SyncReviewWindow(api);
                var sampleDate = new DateTime(2026, 12, 23, 3, 25, 0, DateTimeKind.Utc);
                syncReview.Render(new(sampleDate, sampleDate.AddMinutes(-5), 2, 0, 46, 48, 4, 95, 3, 112, null,
                    [new("Lớp CSCA", Guid.NewGuid(), "Lệch số tiền", 2400000, 2100000),
                     new("Website", Guid.NewGuid(), "Chưa ghi giao dịch", 580000, 0),
                     new("Mock Interview", Guid.NewGuid(), "Kiểm tra bút toán", 900000, 900000)]));
                CheckReviewLayout(syncReview, "Discrepancies");
                syncReview.Close();

                stage = "MonthEndWindow";
                var closing = new MonthEndWindow(api);
                var review = new InternalManagement.Desktop.Services.ApiClient.MonthReport(2026, 11, false, null, null, "preview",
                    new(185000000, 63800000, 121200000, 45200000, 76000000, 41.1m),
                    [new("missing-journal", "Thiếu bút toán", Guid.NewGuid(), "Chi phí văn phòng", "Kiểm tra chứng từ rồi lập bút toán.", 3200000),
                     new("bank", "Ngân hàng", Guid.NewGuid(), "MB-241126", "Chưa ghép giao dịch SePay với chứng từ.", 1500000),
                     new("order", "Chưa giao", Guid.NewGuid(), "DH-1108", "Kiểm tra trạng thái giao hàng.", 980000),
                     new("cost", "Giá vốn", Guid.NewGuid(), "DH-1127", "Cập nhật chi phí thực tế.", null)],
                    [new(Guid.NewGuid(), "Tháng 11", new DateTime(2026,11,25), Guid.NewGuid(), Guid.NewGuid(), 8500000,
                        [new(Guid.NewGuid(), Guid.NewGuid(), "Nguyễn Minh Anh", 8500000, "Overhead", null, "Chi phí chung")])],
                    false, false, [new("Overhead", null, "Chi phí chung")], 8500000, []);
                closing.Render(review);
                CheckReviewLayout(closing, "Issues");
                closing.Render(review with { CanClose = true, Issues = [] });
                ((Button)closing.FindName("Salary")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                CheckReviewLayout(closing, "Lines");
                closing.Render(review with { Locked = true, CanAdjust = true, Issues = [], ClosedBy = "MOLY",
                    ClosedAt = new DateTime(2026,12,1), Adjustments = [new(Guid.NewGuid(), "DC-01", new DateTime(2026,12,2), 550000, "Điều chỉnh phí giao hàng")] });
                CheckReviewLayout(closing, "Breakdown");
                ((Button)closing.FindName("Changes")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                CheckReviewLayout(closing, "History");
                closing.Close();

                stage = "CashForecastWindow";
                var forecast = new CashForecastWindow(new InternalManagement.Desktop.ViewModels.DashboardViewModel(api));
                var startDay = new DateOnly(2026, 12, 20);
                var days = Enumerable.Range(0, 30).Select(i => new ApiClient.ForecastDay(startDay.AddDays(i),
                    i == 1 ? 8000000 : 0, i == 5 ? 25000000 : 0, i < 5 ? 20000000 : -5000000,
                    i == 0 ? 20000000 : i < 5 ? 28000000 : 3000000,
                    i == 5 ? [new ApiClient.ForecastItem(Guid.NewGuid(), "payroll", "Lương tháng 12", "Ngày chi giả định", -25000000, startDay.AddDays(5), null)] : [])).ToArray();
                Assert.IsType<TextBox>(forecast.FindName("Threshold")).Text = "4000000";
                Assert.IsType<DatePicker>(forecast.FindName("Payday")).SelectedDate = startDay.AddDays(5).ToDateTime(TimeOnly.MinValue);
                forecast.RenderForecast(new("company", new DateTime(2026, 12, 20, 2, 0, 0, DateTimeKind.Utc),
                    20000000, false, 4000000, startDay.AddDays(5), startDay.AddDays(5), days, [], []));
                CheckReviewLayout(forecast, "Days");
                Assert.Single(Assert.IsType<DataGrid>(forecast.FindName("Details")).Items.Cast<object>());
                forecast.Close();
                stage = "TuitionReviewWindow";
                var tuitionWindow = new TuitionReviewWindow(api, EducationReviewTests.TuitionSample(), null);
                CheckReviewLayout(tuitionWindow, "Enrollments");
                tuitionWindow.Close();
                stage = "TeacherReviewWindow";
                var teacherWindow = new TeacherReviewWindow(EducationReviewTests.TeacherSample());
                CheckReviewLayout(teacherWindow, "Payments");
                teacherWindow.Close();
                stage = "TeacherPayrollEditorWindow";
                var payrollEditor = new TeacherPayrollEditorWindow(
                    api, manualReport, manualTeacherId, new DateTime(2026, 8, 1), canWrite: true,
                    () => Task.FromResult<ApiClient.FinanceWorkspaceReportItem?>(manualReport));
                Assert.NotNull(payrollEditor.FindName("BatchGenerateSessionsButton"));
                Assert.Equal(Visibility.Visible, Assert.IsType<Button>(payrollEditor.FindName("DeletePayrollButton")).Visibility);
                Assert.Equal(Visibility.Visible, Assert.IsType<Border>(payrollEditor.FindName("ManualEmptySessionsOverlay")).Visibility);
                Assert.True(Assert.IsType<ComboBox>(payrollEditor.FindName("AddSessionClassCombo")).IsEditable);
                stage = "payrollEditor.Close";
                payrollEditor.Close();

                stage = "window.Close";
                window.Close();
                stage = "app.Shutdown";
                app.Shutdown();
                stage = "done";
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), $"WPF composition did not finish loading (stuck at '{stage}' after {sw.ElapsedMilliseconds}ms).");
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void VerifyColumnWidthPersistence()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"moly-grid-behavior-tests-{Guid.NewGuid():N}");
        var storagePath = Path.Combine(directory, "table-layouts.json");

        try
        {
            var (firstWindow, firstColumn) = CreatePersistenceTestWindow(storagePath);
            firstWindow.Show();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            firstColumn.Width = new DataGridLength(321, DataGridLengthUnitType.Pixel);
            Thread.Sleep(350);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(File.Exists(storagePath));
            firstWindow.Close();

            var (secondWindow, secondColumn) = CreatePersistenceTestWindow(storagePath);
            secondWindow.Show();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

            Assert.Equal(DataGridLengthUnitType.Pixel, secondColumn.Width.UnitType);
            Assert.Equal(321, secondColumn.Width.Value, precision: 1);
            secondWindow.Close();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static void CheckReviewLayout(Window window, string gridName)
    {
        var root = Assert.IsType<Grid>(window.Content);
        var grid = Assert.IsType<DataGrid>(window.FindName(gridName));
        foreach (var size in new[] { new Size(840, 536), new Size(1220, 752) })
        {
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            root.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
            root.UpdateLayout();
            Assert.True(grid.ActualHeight >= 84, $"{gridName} height {grid.ActualHeight}");
            Assert.True(grid.HasItems);
            if (Environment.GetEnvironmentVariable("MOLY_UI_PREVIEW") != "1") continue;
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            var background = new System.Windows.Media.DrawingVisual();
            using (var drawing = background.RenderOpen())
                drawing.DrawRectangle(window.Background, null, new Rect(size));
            bmp.Render(background);
            bmp.Render(root);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using var stream = File.Create(Path.Combine(Path.GetTempPath(), $"MolyReview-{gridName}-{size.Width}.png"));
            encoder.Save(stream);
        }
    }

    private static (Window Window, DataGridColumn Column) CreatePersistenceTestWindow(string storagePath)
    {
        var column = new DataGridTextColumn
        {
            Header = "TÊN KHÓA HỌC",
            Binding = new Binding("Title"),
            Width = new DataGridLength(1, DataGridLengthUnitType.Star)
        };
        var dataGrid = new DataGrid
        {
            Name = "PersistenceTestGrid",
            AutoGenerateColumns = false
        };
        dataGrid.Columns.Add(column);
        DataGridColumnWidthPersistence.SetIsEnabled(dataGrid, true);
        DataGridColumnWidthPersistence.SetStoragePath(dataGrid, storagePath);

        var owner = new UserControl { Content = dataGrid };
        var window = new Window
        {
            Content = owner,
            Width = 640,
            Height = 480,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            Opacity = 0
        };

        return (window, column);
    }
}
