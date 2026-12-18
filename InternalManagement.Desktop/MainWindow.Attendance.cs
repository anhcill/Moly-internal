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
    // ── Day 11: Attendance & Excel Import Loaders & Handlers ──

    private async void RecordAttendance_Click(object sender, RoutedEventArgs e)
    {
        await RunWithBusyAsync("Đang tải danh sách nhân sự...", async () =>
        {
            var employees = await _apiClient.GetEmployeesAsync(status: "Active", businessSegment: _activeSegment);
            if (employees is null || employees.Items.Count == 0)
            {
                ShowToast("Chưa tải được nhân sự đang làm việc trong mảng này.", true);
                return;
            }

            var employeeOptions = employees.Items
                .Select(item => new PromptOption(item.Id.ToString(), $"{item.EmployeeCode} — {item.FullName}"))
                .ToList();
            if (!PromptDialog.TryShow(this, "Nhập giờ công theo ngày", new[]
            {
                new PromptField("employeeId", "Nhân sự", Options: employeeOptions),
                new PromptField("date", "Ngày làm việc (dd/MM/yyyy)", DateTime.Today.ToString("dd/MM/yyyy", CultureInfo.GetCultureInfo("vi-VN"))),
                new PromptField("hours", "Số giờ thực làm (0–24)", "8")
            }, out var values)) return;

            if (!Guid.TryParse(values["employeeId"], out var employeeId) ||
                !DateOnly.TryParseExact(values["date"], "dd/MM/yyyy", CultureInfo.GetCultureInfo("vi-VN"),
                    DateTimeStyles.None, out var workDate) ||
                !(decimal.TryParse(values["hours"], NumberStyles.Number, CultureInfo.GetCultureInfo("vi-VN"), out var hours) ||
                  decimal.TryParse(values["hours"], NumberStyles.Number, CultureInfo.InvariantCulture, out hours)) ||
                hours is <= 0 or > 24 || decimal.Round(hours, 2) != hours)
            {
                ShowToast("Ngày phải theo dd/MM/yyyy; số giờ phải lớn hơn 0, tối đa 24 và có tối đa 2 chữ số thập phân.", true);
                return;
            }

            var saved = await _apiClient.RecordAttendanceAsync(new ApiClient.RecordAttendanceModel(
                employeeId, workDate, null, null, hours, "Present"));
            if (saved is null)
            {
                ShowToast("Không ghi được giờ công. Vui lòng kiểm tra quyền và dữ liệu nhân sự.", true);
                return;
            }

            ShowToast($"Đã ghi {hours:0.##} giờ công ngày {workDate:dd/MM/yyyy}. Tính lại kỳ lương nháp để cập nhật phiếu lương.");
            await LoadAttendanceAsync();
        });
    }


    private async Task LoadAttendanceAsync()
    {
        try
        {
            DateOnly? fromDate = ViewAttendanceContainer.FromDate;
            DateOnly? toDate = ViewAttendanceContainer.ToDate;

            var recordsTask = _apiClient.GetAttendanceRecordsAsync(fromDate, toDate, businessSegment: _activeSegment);
            var summaryTask = _apiClient.GetAttendanceSummaryAsync(fromDate, toDate, businessSegment: _activeSegment);
            await Task.WhenAll(recordsTask, summaryTask);

            var records = await recordsTask;
            if (records != null)
            {
                ViewAttendanceContainer.SetRecords(records.Items);
                SetLoadedStatus("Chấm công", records.Items.Count);
            }
            else
            {
                ViewAttendanceContainer.SetRecords(null);
                SetViewStatus("Không tải được dữ liệu chấm công. Vui lòng thử lại.", isError: true);
            }

            var summary = await summaryTask;
            if (summary != null)
            {
                ViewAttendanceContainer.SetSummary(summary);
            }
        }
        catch (Exception ex)
        {
            SetViewStatus($"Không tải được chấm công: {ToFriendlyError(ex)}", isError: true);
        }
    }

    private void FilterAttendance_Click(object sender, RoutedEventArgs e) => _ = RunWithBusyAsync("Đang lọc dữ liệu chấm công...", () => LoadAttendanceAsync());
    private void RefreshAttendance_Click(object sender, RoutedEventArgs e) => _ = RunWithBusyAsync("Đang tải dữ liệu chấm công...", () => LoadAttendanceAsync());

    private async void SyncFaceAttendance_Click(object sender, RoutedEventArgs e)
    {
        await RunWithBusyAsync("Đang đồng bộ chấm công FaceID từ CSCA Course...", async () =>
        {
            var fromDate = ViewAttendanceContainer.FromDate;
            var toDate = ViewAttendanceContainer.ToDate;
            var result = await _apiClient.SyncCscaFaceAttendanceAsync(fromDate, toDate);
            if (result is null)
            {
                ShowToast("Không đồng bộ được chấm công FaceID. Vui lòng kiểm tra cấu hình LMS và quyền nhân sự.", true);
                return;
            }

            var detail = $"Đã đồng bộ {result.SnapshotsSynced} buổi LMS → cập nhật {result.AttendanceDaysUpserted} ngày công FaceID";
            if (result.AttendanceDaysSkippedManual > 0)
            {
                detail += $" (giữ nguyên {result.AttendanceDaysSkippedManual} bản ghi nhập tay)";
            }

            if (result.UnmappedTeacherCount > 0)
            {
                detail += $". Lưu ý: {result.UnmappedTeacherCount} GV chưa khớp hồ sơ ({string.Join(", ", result.UnmappedTeachers.Take(3))}).";
            }

            ShowToast(detail, isError: result.UnmappedTeacherCount > 0 && result.AttendanceDaysUpserted == 0);
            await LoadAttendanceAsync();
        });
    }

    private async void ExportAttendanceExcel_Click(object sender, RoutedEventArgs e)
    {
        await RunWithBusyAsync("Đang xuất file Excel chấm công...", async () =>
        {
            var file = await _apiClient.ExportAttendanceExcelAsync(
                ViewAttendanceContainer.FromDate,
                ViewAttendanceContainer.ToDate,
                businessSegment: _activeSegment);
            if (file is null)
            {
                ShowToast("Không xuất được file Excel chấm công. Vui lòng thử lại.", true);
                return;
            }

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Lưu bảng chấm công chi tiết (Excel)",
                FileName = file.FileName,
                Filter = "Excel Workbook (*.xlsx)|*.xlsx"
            };
            if (dialog.ShowDialog() == true)
            {
                await File.WriteAllBytesAsync(dialog.FileName, file.Content);
                ShowToast($"Đã xuất bảng chấm công: {Path.GetFileName(dialog.FileName)}");
            }
        });
    }

    private async void DownloadAttendanceTemplate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var file = await _apiClient.DownloadAttendanceImportTemplateAsync();
            if (file == null)
            {
                ShowToast("Không tải được mẫu Excel. Hãy kiểm tra quyền import chấm công.", true);
                return;
            }

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Lưu mẫu nhập chấm công",
                FileName = file.FileName,
                Filter = "Excel Workbook (*.xlsx)|*.xlsx"
            };
            if (dialog.ShowDialog() == true)
            {
                await File.WriteAllBytesAsync(dialog.FileName, file.Content);
                ShowToast("Đã tải mẫu Excel chấm công.");
            }
        }
        catch (Exception ex)
        {
            ShowToast($"Không tải được mẫu Excel: {ToFriendlyError(ex)}", true);
        }
    }

    private async void ImportAttendance_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Chọn file bảng tính Chấm Công (Excel / CSV)",
            Filter = "Bảng Tính (*.csv;*.xlsx;*.txt)|*.csv;*.xlsx;*.txt|Tất cả tệp (*.*)|*.*",
            Multiselect = false
        };

        if (dialog.ShowDialog() == true)
        {
            var filePath = dialog.FileName;
            try
            {
                var result = await _apiClient.ImportAttendanceFileAsync(filePath, _activeSegment);
                if (result != null)
                {
                    var msg = $"Xử lý Import File hoàn tất!\n" +
                              $"• Mã đợt import (BatchId): {result.ImportBatchId}\n" +
                              $"• Tổng số dòng: {result.TotalRowsProcessed}\n" +
                              $"• Thành công: {result.SuccessCount}\n" +
                              $"• Dòng lỗi: {result.ErrorCount}";

                    if (result.Errors.Count > 0)
                    {
                        msg += "\n\nChi tiết lỗi từng dòng:\n" +
                               string.Join("\n", result.Errors.Take(10).Select(err => $"  - [Dòng {err.RowNumber}] NV '{err.EmployeeCode}': {err.ErrorMessage}"));
                        if (result.Errors.Count > 10)
                        {
                            msg += $"\n  ... và {result.Errors.Count - 10} dòng lỗi khác.";
                        }
                    }

                    MessageBox.Show(
                        msg,
                        "Kết Quả Import Chấm Công",
                        MessageBoxButton.OK,
                        result.ErrorCount > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);

                    await LoadAttendanceAsync();
                }
                else
                {
                    MessageBox.Show("Import file thất bại. Vui lòng kiểm tra quyền Permissions.Attendance.Import hoặc định dạng file.", "Lỗi Import", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Lỗi khi tải file: {ex.Message}", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

}
