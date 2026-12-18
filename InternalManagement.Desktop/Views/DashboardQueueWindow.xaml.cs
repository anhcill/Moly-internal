using System.Windows;
using System.Windows.Controls;
using InternalManagement.Desktop.Services;
using InternalManagement.Desktop.ViewModels;

namespace InternalManagement.Desktop.Views;

public sealed partial class DashboardQueueWindow : Window, IDisposable
{
    private readonly DashboardViewModel _dashboard;
    private readonly CancellationTokenSource _closed = new();
    private ApiClient.PaginatedData<ApiClient.DeadLetterItem>? _page;
    private bool _loading;
    private bool _disposed;
    private SyncIssue[] _issues = [];
    private string[] _groups = [];

    public DashboardQueueWindow(DashboardViewModel dashboard, bool canViewJournal)
    {
        InitializeComponent();
        _dashboard = dashboard;
        Journal.Visibility = canViewJournal ? Visibility.Visible : Visibility.Collapsed;
        Rows.SelectionChanged += (_, _) => ShowSelection();
        _page = dashboard.Queue;
        if (_page != null) DisplayPage();
        else Loaded += async (_, _) => await LoadPageAsync(1);
        Closed += (_, _) => Dispose();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _closed.Cancel();
        _closed.Dispose();
    }

    private async Task LoadPageAsync(int index)
    {
        if (_loading) return;
        _loading = true;
        Summary.Text = "Đang tải bản ghi…";
        try
        {
            var page = await _dashboard.LoadQueuePageAsync(index, _closed.Token);
            if (_closed.IsCancellationRequested) return;
            if (page == null) { Summary.Text = "Không tải được dữ liệu. Kiểm tra kết nối và quyền truy cập."; return; }
            _page = page;
            Search.Clear();
            DisplayPage();
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested) { }
        catch (Exception) { Summary.Text = "Không thể tải bản ghi. Vui lòng thử lại."; }
        finally { _loading = false; }
    }

    private void DisplayPage()
    {
        if (_page == null) return;
        var pages = Math.Max(1, (int)Math.Ceiling(_page.TotalCount / (double)Math.Max(1, _page.PageSize)));
        Summary.Text = $"{_page.TotalCount:N0} bản ghi · Trang {_page.PageIndex}/{pages}";
        Previous.IsEnabled = _page.PageIndex > 1;
        Next.IsEnabled = _page.PageIndex < pages;
        _issues = _page.Items.Select(SyncIssue.Describe).ToArray();
        var counts = _issues.GroupBy(x => x.Title).OrderByDescending(g => g.Count()).ToArray();
        _groups = counts.Select(g => g.Key).ToArray();
        Groups.ItemsSource = counts.Select(g => $"{g.Key} ({g.Count()})").Prepend("Tất cả vấn đề").ToArray();
        Groups.SelectedIndex = 0;
        FilterRows();
    }

    private void FilterRows()
    {
        if (_page == null) return;
        var query = Search.Text.Trim();
        var index = Groups.SelectedIndex - 1;
        Rows.ItemsSource = _issues.Where(x => (index < 0 || (index < _groups.Length && x.Title == _groups[index])) &&
            $"{x.Title} {x.Record.SourceSystem} {x.Record.EntityType} {x.Record.SourceId} {x.Record.ErrorCode} {x.Record.ErrorMessage}"
                .Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        Rows.SelectedIndex = Rows.Items.Count > 0 ? 0 : -1;
        ShowSelection();
    }

    private void ShowSelection()
    {
        DetailScroll.ScrollToTop();
        Details.Visibility = Rows.SelectedItem == null ? Visibility.Collapsed : Visibility.Visible;
        Status.Text = Rows.SelectedItem is SyncIssue
            ? $"{Rows.Items.Count} kết quả trên trang · Chọn một dòng để xem hướng dẫn"
            : _page?.TotalCount == 0 ? "Không có bản ghi chờ xử lý." : "Không có kết quả phù hợp trên trang này.";
    }

    private void Group_Changed(object sender, SelectionChangedEventArgs e) => FilterRows();
    private void Search_Changed(object sender, TextChangedEventArgs e) => FilterRows();
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadPageAsync(1);
    private async void Previous_Click(object sender, RoutedEventArgs e) => await LoadPageAsync((_page?.PageIndex ?? 2) - 1);
    private async void Next_Click(object sender, RoutedEventArgs e) => await LoadPageAsync((_page?.PageIndex ?? 0) + 1);
    private void Journal_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
