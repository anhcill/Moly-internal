using System.Windows;
using System.Windows.Controls;

namespace InternalManagement.Desktop.Views;

public partial class DashboardView : UserControl
{
    public event RoutedEventHandler? OpenCoursesRequested;
    public event RoutedEventHandler? OpenQuestionsRequested;
    public event EventHandler<DashboardScopeChangedEventArgs>? ScopeChanged;
    public event RoutedEventHandler? RefreshRequested;

    private bool _suppressScopeChanged;

    public string SelectedScope { get; private set; } = "company";

    public DashboardView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => SetValue(WideProperty, ActualWidth >= 1280);
    }

    public static readonly DependencyProperty WideProperty =
        DependencyProperty.Register(nameof(Wide), typeof(bool), typeof(DashboardView));
    public bool Wide => (bool)GetValue(WideProperty);
    public event Action<string>? NavigateRequested;

    private void Forecast_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.DashboardViewModel { CanForecast: true } model) return;
        new CashForecastWindow(model) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void Today_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ViewModels.TodayCard card }) return;
        var window = new DashboardTodayWindow(card) { Owner = Window.GetWindow(this) };
        var navigate = window.ShowDialog() == true;
        if (DataContext is ViewModels.DashboardViewModel model)
            model.RefreshReminders(card.Snapshot);
        if (navigate) NavigateRequested?.Invoke(card.Group.Target);
    }

    private void Action_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string target }) return;
        if (target == "Refresh") Refresh_Click(sender, e);
        else NavigateRequested?.Invoke(target);
    }

    public void SelectScope(string scope, bool notify = false)
    {
        var normalized = NormalizeScope(scope);
        _suppressScopeChanged = true;
        try
        {
            CompanyScopeButton.IsChecked = normalized == "company";
            EducationScopeButton.IsChecked = normalized == "education";
            FashionScopeButton.IsChecked = normalized == "fashion";
            SelectedScope = normalized;
        }
        finally
        {
            _suppressScopeChanged = false;
        }

        if (notify)
            ScopeChanged?.Invoke(this, new DashboardScopeChangedEventArgs(normalized));
    }

    private void Scope_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton radio || radio.Tag is not string scope) return;
        SelectedScope = NormalizeScope(scope);
        if (!_suppressScopeChanged)
            ScopeChanged?.Invoke(this, new DashboardScopeChangedEventArgs(SelectedScope));
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) =>
        RefreshRequested?.Invoke(sender, e);

    private void PrevYear_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.DashboardViewModel vm)
        {
            vm.SelectedYear -= 1;
            RefreshRequested?.Invoke(sender, e);
        }
    }

    private void NextYear_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.DashboardViewModel vm)
        {
            vm.SelectedYear += 1;
            RefreshRequested?.Invoke(sender, e);
        }
    }

    private void GoToCourses_Click(object sender, RoutedEventArgs e) =>
        OpenCoursesRequested?.Invoke(sender, e);

    private void GoToQuestions_Click(object sender, RoutedEventArgs e) =>
        OpenQuestionsRequested?.Invoke(sender, e);

    private static string NormalizeScope(string? scope) => scope?.Trim().ToLowerInvariant() switch
    {
        "education" => "education",
        "fashion" => "fashion",
        _ => "company"
    };
}

public sealed class DashboardScopeChangedEventArgs(string scope) : EventArgs
{
    public string Scope { get; } = scope;
}
