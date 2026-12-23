using System.Windows;
using InternalManagement.Desktop.ViewModels;

namespace InternalManagement.Desktop.Views;

public partial class DashboardTodayWindow : Window
{
    private readonly DashboardTodayDetails _model;

    public DashboardTodayWindow(TodayCard card)
    {
        InitializeComponent();
        DataContext = _model = new DashboardTodayDetails(card);
        MaxHeight = SystemParameters.WorkArea.Height;
        MaxWidth = SystemParameters.WorkArea.Width;
    }

    private void Open_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    private void Save_Click(object sender, RoutedEventArgs e) => _model.Save();
}
