using System.Windows;
using InternalManagement.Desktop.Services;
using InternalManagement.Desktop.ViewModels;

namespace InternalManagement.Desktop.Views;

public partial class FinanceWorkspaceView
{
    private async void ReviewTuition_Click(object sender, RoutedEventArgs e)
    {
        if (_working || _apiClient is null) return;
        var client = _apiClient;
        var studentId = (ReceivablesGrid.SelectedItem as ApiClient.FinanceReceivableItem)?.StudentId;
        _working = true;
        try
        {
            var data = await client.GetTuitionReviewAsync();
            if (data is null) { ShowError("Không tải được hồ sơ học phí."); return; }
            if (IsVisible && ReferenceEquals(client, _apiClient))
                new TuitionReviewWindow(client, data, studentId) { Owner = DialogOwner }.ShowDialog();
        }
        catch (Exception ex) { ShowError(ex.Message); }
        finally { _working = false; }
    }

    private void ReviewTeacher_Click(object sender, RoutedEventArgs e)
    {
        if (_report is null || TeacherCostsGrid.SelectedItem is not ApiClient.FinanceTeacherCostItem teacher)
        {
            ShowError("Chọn một giáo viên để đối chiếu lương.");
            return;
        }
        var month = ForecastFromMonthPicker.SelectedDate ?? DateTime.UtcNow.AddHours(7);
        new TeacherReviewWindow(new TeacherReviewModel(_report, teacher, month)) { Owner = DialogOwner }.ShowDialog();
    }
}
