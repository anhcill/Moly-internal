using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public partial class TeacherPayrollEditorWindow
{
    private async void PrintPayslip_Click(object sender, RoutedEventArgs e)
    {
        if (_currentTeacher is null) return;
        try
        {
            var (liveTeacher, liveSessions, _) = BuildLiveExportSnapshot();
            var monthStart = new DateTime(_selectedMonth.Year, _selectedMonth.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-7);
            var html = FinanceReportExporter.BuildTeacherStatementHtml(
                liveTeacher,
                DateTime.UtcNow,
                liveSessions,
                monthStart,
                monthStart.AddMonths(1));
            await FinanceReportExporter.SaveAndOpenHtmlReportAsync($"phieu-luong-{SanitizeFileName(liveTeacher.TeacherName)}", html);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Không thể in phiếu lương", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void ExportExcel_Click(object sender, RoutedEventArgs e)
    {
        if (_currentTeacher is null) return;
        try
        {
            var (liveTeacher, liveSessions, scopeSuffix) = BuildLiveExportSnapshot();
            var fileScope = string.IsNullOrWhiteSpace(scopeSuffix) ? string.Empty : $"_{SanitizeFileName(scopeSuffix)}";
            var dialog = new SaveFileDialog
            {
                Title = "Xuất bảng lương giáo viên (.xlsx)",
                Filter = "Excel Workbook (*.xlsx)|*.xlsx",
                DefaultExt = ".xlsx",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = $"BangLuong_{SanitizeFileName(_currentTeacher.TeacherName)}{fileScope}_{_selectedMonth:yyyyMM}.xlsx"
            };
            if (dialog.ShowDialog(this) != true) return;

            var monthStart = new DateTime(_selectedMonth.Year, _selectedMonth.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-7);
            var bytes = FinanceExcelExporter.BuildTeacherDetailedPayrollWorkbook(
                [liveTeacher],
                liveSessions,
                monthStart,
                monthStart.AddMonths(1));
            await File.WriteAllBytesAsync(dialog.FileName, bytes);

            var saveLabel = _currentTeacher.IsManualOnly ? "Lưu bảng lương" : "Lưu & Đồng bộ Course";
            var unsavedHint = HasUnsavedChanges
                ? $"\n\n(Tệp đã xuất đúng số liệu mới bạn vừa chỉnh trên màn hình — nhớ bấm '{saveLabel}' để lưu vào hệ thống.)"
                : string.Empty;
            if (MessageBox.Show(
                this,
                $"Đã xuất bảng lương Excel thành công:\n{dialog.FileName}{unsavedHint}\n\nBạn có muốn mở tệp ngay không?",
                "Xuất Excel thành công",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Không thể xuất Excel", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
