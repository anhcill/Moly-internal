using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop;

public partial class CscaClassDetailWindow : Window
{
    private readonly ApiClient _apiClient;
    private readonly Guid _classId;
    private bool _hasLoaded;
    private ApiClient.CscaClassDetailItem? _detail;

    public CscaClassDetailWindow(ApiClient apiClient, Guid classId)
    {
        InitializeComponent();
        Services.ThemeService.SetWindowDarkMode(this, Services.ThemeService.Instance.IsDark);
        _apiClient = apiClient;
        _classId = classId;

        // Tự động căn chỉnh kích thước theo vùng hiển thị thực tế (WorkArea) để không bị lệch mép trên/dưới màn hình
        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(1260, Math.Max(920, workArea.Width - 40));
        Height = Math.Min(760, Math.Max(540, workArea.Height - 40));
        Left = Math.Max(0, workArea.Left + (workArea.Width - Width) / 2);
        Top = Math.Max(0, workArea.Top + (workArea.Height - Height) / 2);
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (_hasLoaded) return;
        _hasLoaded = true;
        await LoadDetailAsync();
    }

    private async Task LoadDetailAsync()
    {
        SetBusy(true, "Đang tải thông tin lớp, học viên và giáo viên...");
        try
        {
            var detailTask = _apiClient.GetCscaClassDetailAsync(_classId);
            var sessionsTask = _apiClient.GetCscaLessonSessionsAsync(_classId);
            await Task.WhenAll(detailTask, sessionsTask);

            var detail = detailTask.Result;
            if (detail is null)
            {
                MessageBox.Show(this, "Không tải được chi tiết lớp. Vui lòng kiểm tra quyền truy cập hoặc thử lại.", "Không tải được dữ liệu", MessageBoxButton.OK, MessageBoxImage.Warning);
                Close();
                return;
            }

            _detail = detail;
            _calendarSessions = sessionsTask.Result ?? [];
            RenderDetail(detail);
            if (_calendarSessions.Count > 0)
                ScheduleCoverageText.Text += $"  •  {_calendarSessions.Count} buổi đã tạo; sửa lịch tuần không đổi các buổi đã tạo";
            if (DetailTabs.SelectedItem == AttendanceReportTab)
                await LoadAttendanceReportAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không tải được chi tiết lớp:\n{ex.Message}", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
        finally
        {
            SetBusy(false, string.Empty);
        }
    }

    private void RenderDetail(ApiClient.CscaClassDetailItem detail)
    {
        Title = $"Chi tiết lớp {detail.Code}";
        ClassTitleText.Text = $"{detail.Code} — {detail.Name}";
        var scheduleRows = detail.Schedules
            .OrderBy(schedule => schedule.DayOfWeek == 0 ? 7 : schedule.DayOfWeek)
            .ThenBy(schedule => schedule.StartTime)
            .Select(ScheduleRow.From)
            .ToList();
        var scheduleSummary = string.IsNullOrWhiteSpace(detail.Schedule)
            ? "Chưa thiết lập thời khóa biểu"
            : detail.Schedule;

        ClassSubtitleText.Text = $"{detail.Batch}  •  {scheduleSummary}  •  Mở ngày {FormatDate(detail.CreatedAt)}";
        if (detail.IsTrial || detail.TuitionFee == 0)
        {
            ClassTypeBadge.Background = Brush("#FEF3C7");
            ClassTypeBadge.BorderBrush = Brush("#FDE68A");
            ClassTypeBadge.BorderThickness = new Thickness(1);
            ClassTypeText.Foreground = Brush("#B45309");
            ClassTypeText.Text = "LỚP HỌC THỬ (0 đ)";
        }
        else
        {
            ClassTypeBadge.Background = Brush("#ECFDF5");
            ClassTypeBadge.BorderBrush = Brush("#A7F3D0");
            ClassTypeBadge.BorderThickness = new Thickness(1);
            ClassTypeText.Foreground = Brush("#065F46");
            ClassTypeText.Text = "LỚP CHÍNH THỨC";
        }
        StudentCountText.Text = detail.Students.Count.ToString(CultureInfo.CurrentCulture);
        RevenueText.Text = Money(detail.FinancialSummary.ActualRevenue);
        DebtText.Text = Money(Math.Max(0, detail.FinancialSummary.ExpectedRevenue - detail.FinancialSummary.ActualRevenue));

        ClassCodeText.Text = detail.Code;
        ClassNameText.Text = detail.Name;
        ClassBatchText.Text = detail.Batch;
        ClassScheduleText.Text = scheduleSummary;
        ClassTuitionText.Text = Money(detail.TuitionFee);
        ClassStatusText.Text = detail.Status;
        ClassStartDateText.Text = FormatDate(detail.StartDate);
        ClassEndDateText.Text = FormatDate(detail.EndDate);
        ClassCourseText.Text = detail.CourseTitle;
        FinancialSummaryText.Text =
            $"Dự thu: {Money(detail.FinancialSummary.ExpectedRevenue)}    |    Đã thu: {Money(detail.FinancialSummary.ActualRevenue)}    |    Còn nợ: {Money(Math.Max(0, detail.FinancialSummary.ExpectedRevenue - detail.FinancialSummary.ActualRevenue))}    |    Sau thù lao GV: {Money(detail.FinancialSummary.NetProfit)}";

        var studentRows = detail.Students
            .Select(student => StudentRow.From(student, detail.TuitionFee))
            .ToList();
        StudentsDataGrid.ItemsSource = studentRows;
        StudentFinanceDataGrid.ItemsSource = studentRows;
        var teacherRows = detail.Staff
            .Select(TeacherRow.From)
            .ToList();
        TeachersDataGrid.ItemsSource = teacherRows;
        TeacherFinanceDataGrid.ItemsSource = teacherRows;
        SchedulesDataGrid.ItemsSource = scheduleRows;
        RenderScheduleCalendar(scheduleRows);

        var weeklyDuration = scheduleRows.Aggregate(TimeSpan.Zero, (total, schedule) => total + (schedule.EndTime - schedule.StartTime));
        ScheduleSummaryText.Text = scheduleRows.Count == 0
            ? "Chưa có khung giờ cố định. Hãy thêm các buổi học hằng tuần."
            : $"{scheduleRows.Count} buổi/tuần  •  Tổng thời lượng {FormatDuration(weeklyDuration)}";
        ScheduleCoverageText.Text = scheduleRows.Count == 0
            ? "Thêm các khung giờ cố định trong tuần, sau đó nhập ngày bắt đầu và tổng số buổi; ngày kết thúc sẽ được tự tính."
            : $"{scheduleRows.Select(schedule => schedule.DayOfWeek).Distinct().Count()} ngày học/tuần  •  {FormatDate(detail.StartDate)} – {FormatDate(detail.EndDate)}";
    }

    private async void EditClass_Click(object sender, RoutedEventArgs e)
    {
        if (_detail is null) return;

        var courses = (await _apiClient.GetCoursesAsync())?.Items ?? Array.Empty<ApiClient.CourseItem>();
        var allClasses = await _apiClient.GetAllCscaClassesAsync() ?? Array.Empty<ApiClient.CscaClassItem>();
        var existingItem = allClasses.FirstOrDefault(c => c.Id == _detail.Id)
            ?? new ApiClient.CscaClassItem(
                _detail.Id,
                _detail.Code,
                _detail.Name,
                _detail.Batch,
                _detail.Schedule,
                _detail.TuitionFee,
                _detail.StartDate,
                _detail.EndDate,
                _detail.Status,
                _detail.Students.Count,
                _detail.Staff.Count,
                _detail.FinancialSummary.ActualRevenue,
                _detail.FinancialSummary.TotalStaffExpense,
                _detail.FinancialSummary.ActualRevenue - _detail.FinancialSummary.TotalStaffExpense,
                _detail.CreatedAt,
                _detail.CourseId,
                _detail.CourseTitle,
                IsTrial: _detail.IsTrial,
                ClassType: _detail.ClassType,
                RecordingContentMode: _detail.RecordingContentMode,
                SourceClassId: _detail.SourceClassId,
                SourceClassCode: _detail.SourceClassCode,
                SourceClassName: _detail.SourceClassName,
                MolySubjectCode: _detail.MolySubjectCode);

        if (!CscaClassDialog.TryShowEdit(this, courses, allClasses, existingItem, out var result) || result is null)
            return;

        var classType = result.LearningMode == "LIVE" ? "LIVE" : "RECORDING";
        var recordingContentMode = result.LearningMode switch
        {
            "RECORDING_INDEPENDENT" => "INDEPENDENT",
            "RECORDING_MIRROR" => "MIRROR",
            _ => null
        };

        await SaveAsync(
            async () =>
            {
                var updated = await _apiClient.UpdateCscaClassAsync(
                    _classId,
                    result.Name,
                    result.Batch,
                    _detail.Schedule,
                    result.IsTrial ? 0m : result.TuitionFee,
                    result.StartDate,
                    result.EndDate,
                    result.Status,
                    result.CourseId,
                    result.IsTrial,
                    classType,
                    recordingContentMode,
                    result.SourceClassId,
                    result.SubjectCode);

                if (updated && !string.IsNullOrWhiteSpace(result.SubjectCode))
                {
                    try { await _apiClient.UpdateClassMolySubjectAsync(_classId, result.SubjectCode); }
                    catch { }
                }
                return updated;
            },
            "Cập nhật thông tin lớp thành công.");
    }

    private async void DeleteClass_Click(object sender, RoutedEventArgs e)
    {
        if (_detail is null) return;

        var confirmation = MessageBox.Show(
            this,
            $"Bạn có chắc muốn xóa lớp '{_detail.Code} — {_detail.Name}'?\nDữ liệu sẽ được ẩn khỏi danh sách lớp.",
            "Xác nhận xóa lớp",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirmation != MessageBoxResult.Yes) return;

        SetBusy(true, "Đang xóa lớp...");
        try
        {
            if (!await _apiClient.DeleteCscaClassAsync(_classId))
            {
                MessageBox.Show(this, "Không thể xóa lớp. Tài khoản hiện tại có thể chưa có quyền quản lý lớp.", "Không thể xóa", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            MessageBox.Show(this, "Đã xóa lớp học. Bạn có thể xem lại danh sách lớp để tiếp tục quản lý.", "Đã xóa lớp", MessageBoxButton.OK, MessageBoxImage.Information);
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không thể xóa lớp:\n{ex.Message}", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false, string.Empty);
        }
    }

}
