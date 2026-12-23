using System.Windows;
using InternalManagement.Desktop.Services;
using InternalManagement.Desktop.ViewModels;

namespace InternalManagement.Desktop.Views;

public partial class TeacherReviewWindow : Window
{
    private readonly TeacherReviewModel _model;

    public TeacherReviewWindow(TeacherReviewModel model)
    {
        InitializeComponent();
        DataContext = _model = model;
        MaxWidth = SystemParameters.WorkArea.Width;
        MaxHeight = SystemParameters.WorkArea.Height;
        ((FrameworkElement)Content).SizeChanged += (_, e) =>
            Explanation.Visibility = e.NewSize.Height < 640 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Reconciliation_Click(object sender, RoutedEventArgs e) =>
        MessageBox.Show(this, _model.Reconciliation, _model.Title, MessageBoxButton.OK, MessageBoxImage.Information);

    private void Prev_Click(object sender, RoutedEventArgs e) => _model.Move(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => _model.Move(1);
    private void Proof_Click(object sender, RoutedEventArgs e)
    {
        if (Payments.SelectedItem is not ReviewedPayout row)
            MessageBox.Show(this, "Chọn phiếu chi cần kiểm tra.", Title);
        else if (!row.Payment.HasProof)
            MessageBox.Show(this, "Phiếu này chưa có chứng từ. Có thể bổ sung ở Lịch sử chuyển lương.", Title);
        else TeacherPayoutDialog.ShowProofViewer(this, row.Payment);
    }
}
