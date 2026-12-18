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

namespace InternalManagement.Desktop;

public partial class MainWindow
{
    // ── CSCA & Interview Actions (Ngày 10) ──

    private void CscaSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isUiReady) return;
        CscaSearchPlaceholder.Visibility = string.IsNullOrEmpty(CscaSearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        _ = DebounceSearchAsync("csca", "Đang tìm dữ liệu CSCA...", async () =>
        {
            await LoadCscaClassesAsync(CscaSearchBox.Text);
            await LoadCscaOnlineAsync(CscaSearchBox.Text);
        });
    }

    private void RefreshCsca_Click(object sender, RoutedEventArgs e) => _ = RunWithBusyAsync("Đang tải dữ liệu CSCA...", async () =>
    {
        await LoadCscaClassesAsync(CscaSearchBox.Text);
        await LoadCscaOnlineAsync(CscaSearchBox.Text);
    });

    private void RefreshCscaOnline_Click(object sender, RoutedEventArgs e)
        => _ = RunWithBusyAsync("Đang tải nội dung CSCA từ website...", () => LoadCscaOnlineAsync(CscaSearchBox.Text));

    private void CscaClassesDataGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        => _ = ShowSelectedCscaClassDetailsAsync();

    private void ViewCscaClassDetails_Click(object sender, RoutedEventArgs e)
        => _ = ShowSelectedCscaClassDetailsAsync();

    private void ViewCscaFinanceDetails_Click(object sender, RoutedEventArgs e)
        => _ = ShowSelectedCscaFinanceDetailsAsync();

    private void CscaFinanceDataGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        => _ = ShowSelectedCscaFinanceDetailsAsync();

    private void CscaFinanceDataGrid_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        _ = ShowSelectedCscaFinanceDetailsAsync();
    }

    private async Task ShowSelectedCscaFinanceDetailsAsync()
    {
        if (CscaFinanceDataGrid.SelectedItem is not ApiClient.CscaClassItem selectedClass)
        {
            ShowToast("Hãy chọn một lớp để xem chi tiết tài chính học viên.");
            return;
        }

        var detailWindow = new CscaClassFinanceDetailWindow(_apiClient, selectedClass.Id)
        {
            Owner = this
        };
        detailWindow.ShowDialog();
        await LoadCscaClassesAsync(CscaSearchBox.Text);
        await LoadCscaFinanceAsync();
    }

    private async Task ShowSelectedCscaClassDetailsAsync()
    {
        if (CscaClassesDataGrid.SelectedItem is not ApiClient.CscaClassItem selectedClass)
        {
            ShowToast("Hãy chọn một lớp CSCA để xem chi tiết.");
            return;
        }

        var detailWindow = new CscaClassDetailWindow(_apiClient, selectedClass.Id)
        {
            Owner = this
        };
        detailWindow.ShowDialog();
        await LoadCscaClassesAsync(CscaSearchBox.Text);
    }

    private async void CreateCscaClassDialog_Click(object sender, RoutedEventArgs e)
    {
        var courses = await _apiClient.GetCoursesAsync();
        if (courses is null)
        {
            ShowToast("Không tải được danh sách khóa học. Hãy thử lại trước khi tạo lớp.", true);
            return;
        }

        if (courses.Items.Count == 0)
        {
            MessageBox.Show(this, "Hãy tạo khóa học trước, sau đó mới thêm lớp học vào khóa học đó.", "Chưa có khóa học", MessageBoxButton.OK, MessageBoxImage.Information);
            NavCourses.IsChecked = true;
            return;
        }

        var allClasses = await _apiClient.GetAllCscaClassesAsync() ?? Array.Empty<ApiClient.CscaClassItem>();
        var nextCode = await _apiClient.GetNextCscaClassCodeAsync() ?? string.Empty;
        var defaultBillingType = CscaTabTrialButton?.IsChecked == true ? "trial" : "paid";
        var defaultLearningMode = CscaTabRecordButton?.IsChecked == true ? "RECORDING_MIRROR" : "LIVE";

        if (!CscaClassDialog.TryShowCreate(
            this,
            courses.Items,
            allClasses,
            _selectedCourseFilterId,
            _selectedCscaSubjectCode,
            defaultBillingType,
            defaultLearningMode,
            nextCode,
            out var dialogResult) || dialogResult is null)
        {
            return;
        }

        var classType = dialogResult.LearningMode == "LIVE" ? "LIVE" : "RECORDING";
        var recordingContentMode = dialogResult.LearningMode switch
        {
            "RECORDING_INDEPENDENT" => "INDEPENDENT",
            "RECORDING_MIRROR" => "MIRROR",
            _ => null
        };

        await RunWithBusyAsync("Đang tạo lớp học mới...", async () =>
        {
            var created = await _apiClient.CreateCscaClassAsync(
                dialogResult.Code,
                dialogResult.Name,
                dialogResult.Batch,
                string.Empty,
                dialogResult.TuitionFee,
                dialogResult.CourseId,
                isTrial: dialogResult.IsTrial,
                classType: classType,
                recordingContentMode: recordingContentMode,
                sourceClassId: dialogResult.SourceClassId,
                startDate: dialogResult.StartDate,
                endDate: dialogResult.EndDate,
                molySubjectCode: dialogResult.SubjectCode);

            if (created is not null && !string.IsNullOrWhiteSpace(dialogResult.SubjectCode))
            {
                try
                {
                    await _apiClient.UpdateClassMolySubjectAsync(created.Id, dialogResult.SubjectCode);
                }
                catch
                {
                    // Non-fatal if current account lacks Moly VIP subject permission.
                }
            }

            var targetTabMode = (dialogResult.IsTrial || dialogResult.TuitionFee == 0) ? 3 : classType == "RECORDING" ? 2 : 1;
            SelectCscaClassMode(targetTabMode);
            if (!string.IsNullOrWhiteSpace(_selectedCscaSubjectCode) &&
                !string.Equals(_selectedCscaSubjectCode, dialogResult.SubjectCode, StringComparison.OrdinalIgnoreCase))
            {
                SelectCscaSubjectTab(dialogResult.SubjectCode);
            }
            await LoadCscaClassesAsync();
            await LoadCoursesAsync();
            var nextStep = classType == "RECORDING"
                ? recordingContentMode == "INDEPENDENT"
                    ? "Khóa video độc lập đã được tạo; quản lý nội dung chi tiết trên MolyCourse."
                    : "Lớp Record sẽ kế thừa buổi học, học liệu và bản ghi từ lớp Live nguồn; không cần tạo lịch riêng."
                : "Bước tiếp theo: chọn lớp và mở Chi tiết lớp → Lịch học để lập thời khóa biểu.";
            var displayedCode = string.IsNullOrWhiteSpace(dialogResult.Code) ? (created?.Code ?? "mã tự động") : dialogResult.Code;
            var subjectLabel = CscaCatalogHelper.GetSubjectLabel(dialogResult.SubjectCode);
            MessageBox.Show(
                $"Tạo thành công lớp '{displayedCode}' — '{dialogResult.Name}'\nMôn: {subjectLabel} • Đợt: {dialogResult.Batch}\n\n{nextStep}",
                "Thành Công",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        });
    }

    private async void EditCscaClass_Click(object sender, RoutedEventArgs e)
    {
        if (CscaClassesDataGrid.SelectedItem is not ApiClient.CscaClassItem cls)
        {
            ShowToast("Hãy chọn một lớp học để sửa.");
            return;
        }

        var courses = await _apiClient.GetCoursesAsync();
        var courseList = courses?.Items ?? _cachedCourses;
        var allClasses = await _apiClient.GetAllCscaClassesAsync() ?? Array.Empty<ApiClient.CscaClassItem>();

        if (!CscaClassDialog.TryShowEdit(this, courseList, allClasses, cls, out var dialogResult) || dialogResult is null)
            return;

        var classType = dialogResult.LearningMode == "LIVE" ? "LIVE" : "RECORDING";
        var recordingContentMode = dialogResult.LearningMode switch
        {
            "RECORDING_INDEPENDENT" => "INDEPENDENT",
            "RECORDING_MIRROR" => "MIRROR",
            _ => null
        };

        await RunWithBusyAsync("Đang cập nhật lớp học...", async () =>
        {
            await _apiClient.UpdateCscaClassAsync(
                cls.Id,
                dialogResult.Name,
                dialogResult.Batch,
                cls.Schedule,
                dialogResult.TuitionFee,
                dialogResult.StartDate,
                dialogResult.EndDate,
                dialogResult.Status,
                courseId: dialogResult.CourseId,
                isTrial: dialogResult.IsTrial,
                classType: classType,
                recordingContentMode: recordingContentMode,
                sourceClassId: dialogResult.SourceClassId,
                molySubjectCode: dialogResult.SubjectCode);

            if (!string.IsNullOrWhiteSpace(dialogResult.SubjectCode))
            {
                try
                {
                    await _apiClient.UpdateClassMolySubjectAsync(cls.Id, dialogResult.SubjectCode);
                }
                catch
                {
                    // Non-fatal if current account lacks Moly VIP subject permission.
                }
            }

            var targetTabMode = (dialogResult.IsTrial || dialogResult.TuitionFee == 0) ? 3 : classType == "RECORDING" ? 2 : 1;
            if (CscaClassTypeFilterComboBox?.SelectedIndex != 0)
            {
                SelectCscaClassMode(targetTabMode);
            }
            await LoadCscaClassesAsync();
            MessageBox.Show($"Cập nhật thông tin lớp {cls.Code} thành công!", "Thành Công", MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    private async void DeleteCscaClass_Click(object sender, RoutedEventArgs e)
    {
        if (CscaClassesDataGrid.SelectedItem is not ApiClient.CscaClassItem cls)
        {
            ShowToast("Hãy chọn một lớp học cần xóa.");
            return;
        }

        var confirmation = MessageBox.Show(
            $"Bạn có chắc chắn muốn xóa lớp học '{cls.Code} — {cls.Name}'?",
            "Xác nhận xóa lớp học",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirmation != MessageBoxResult.Yes) return;

        await RunWithBusyAsync("Đang xóa lớp học...", async () =>
        {
            await _apiClient.DeleteCscaClassAsync(cls.Id);
            await LoadCscaClassesAsync();
            await LoadCoursesAsync();
            MessageBox.Show($"Đã xóa thành công lớp học: '{cls.Code}'.", "Thành Công", MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    private async void SyncInterviewFromWebsite_Click(object sender, RoutedEventArgs e)
    {
        var result = await _apiClient.TriggerSyncAsync("WEBSITE_INTERVIEW", "InterviewCustomers");
        if (result is null)
        {
            MessageBox.Show(
                "Đồng bộ CSCA Interview thất bại. Hãy kiểm tra Integrations__CscaInterview__IntegrationKey hoặc BearerToken và CustomersPath trên API.",
                "Lỗi Đồng Bộ CSCA Interview",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var image = result.RecordsFailed > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information;
        MessageBox.Show(
            $"Đồng bộ CSCA Interview hoàn tất!\nĐã đọc: {result.RecordsRead}\nĐã ghi: {result.RecordsWritten}\nBỏ qua: {result.RecordsSkipped}\nLỗi: {result.RecordsFailed}",
            "Kết Quả Đồng Bộ CSCA Interview",
            MessageBoxButton.OK,
            image);

        await LoadInterviewCustomersAsync(ViewInterviewContainer.SearchText);
    }

    private async void CreateInterviewCustomerDialog_Click(object sender, RoutedEventArgs e)
    {
        if (!PromptDialog.TryShow(this, "Tạo hồ sơ khách hàng Interview", new[]
        {
            new PromptField("name", "Họ và tên"),
            new PromptField("email", "Email"),
            new PromptField("phone", "Số điện thoại"),
            new PromptField("packageName", "Tên gói dịch vụ"),
            new PromptField("sessions", "Số buổi", InitialValue: "1"),
            new PromptField("paidAmount", "Số tiền đã thanh toán", InitialValue: "0")
        }, out var values)) return;

        if (!int.TryParse(values["sessions"], out var sessions) || sessions <= 0 ||
            !decimal.TryParse(values["paidAmount"], out var paidAmount) || paidAmount < 0)
        {
            MessageBox.Show("Số buổi phải lớn hơn 0; số tiền thanh toán phải là số không âm.", "Dữ liệu không hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var name = values["name"];
        var success = await _apiClient.CreateInterviewCustomerAsync(name, values["email"], values["phone"], values["packageName"], sessions, paidAmount);
        if (success)
        {
            MessageBox.Show($"Tạo thành công hồ sơ phỏng vấn: '{name}'!", "Thành Công", MessageBoxButton.OK, MessageBoxImage.Information);
            await LoadInterviewCustomersAsync();
        }
        else
        {
            MessageBox.Show("Tạo hồ sơ Interview thất bại. Bạn cần có quyền InterviewCustomers.Manage.", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

}
