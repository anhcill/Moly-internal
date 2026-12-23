using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InternalManagement.Desktop.Services;
using InternalManagement.Desktop.ViewModels;

namespace InternalManagement.Desktop.Views;

public partial class TuitionReviewWindow : Window
{
    private readonly ApiClient _client;
    private readonly TuitionReviewModel _model;

    public TuitionReviewWindow(ApiClient client, ApiClient.TuitionReview data, Guid? student)
    {
        _client = client;
        _model = new(data, student);
        InitializeComponent();
        DataContext = _model;
        MaxWidth = SystemParameters.WorkArea.Width;
        MaxHeight = SystemParameters.WorkArea.Height;
        Loaded += (_, _) => ScrollToStudent();
    }

    private void ScrollToStudent()
    {
        if (_model.Selected is not null) Enrollments.ScrollIntoView(_model.Selected);
    }

    private async void Class_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { SelectedItem: TuitionClassChoice choice }) return;
        _model.Class = choice;
        await _model.LoadAnalysisAsync(_client);
    }

    private void Profile_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid { SelectedItem: ApiClient.TuitionEnrollment entry }) return;
        _model.SelectEnrollment(entry);
        ScrollToStudent();
    }

    private void Filter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ReviewMetric tile })
            _model.Mode = _model.Mode == tile.Filter ? 0 : tile.Filter;
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _model.Search = "";
        _model.Class = _model.Classes[0];
        _model.Mode = 0;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (!_model.CanContact) return;
        try
        {
            Clipboard.SetText(_model.Preview);
            _model.Message = "Đã sao chép. Chưa gửi tin nhắn.";
        }
        catch (System.Runtime.InteropServices.COMException) { _model.Message = "Không sao chép được. Vui lòng thử lại."; }
    }

    private void Save_Click(object sender, RoutedEventArgs e) => _model.Save(false);
    private void Contact_Click(object sender, RoutedEventArgs e) => _model.Save(true);
}
