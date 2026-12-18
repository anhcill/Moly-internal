using System.Windows;
using System.Windows.Controls;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public partial class WarehouseOpsView : UserControl
{
    private ApiClient? _apiClient;
    private Action<string, bool>? _statusCallback;
    private bool _hasLoadedOnce;

    public WarehouseOpsView()
    {
        InitializeComponent();
    }

    public void Configure(ApiClient apiClient, Action<string, bool>? statusCallback = null)
    {
        _apiClient = apiClient;
        _statusCallback = statusCallback;
    }

    public async Task EnsureLoadedAsync(bool force = false)
    {
        if (!force && _hasLoadedOnce) return;
        await LoadAllAsync();
    }

    public async Task LoadAllAsync()
    {
        if (_apiClient is null) return;

        var poTask = _apiClient.GetPurchaseOrdersAsync();
        var trTask = _apiClient.GetStockTransfersAsync();
        var stTask = _apiClient.GetStocktakesAsync();
        await Task.WhenAll(poTask, trTask, stTask);

        if (poTask.Result is not null || trTask.Result is not null || stTask.Result is not null)
            _hasLoadedOnce = true;

        PurchaseOrdersGrid.ItemsSource = poTask.Result ?? [];
        TransfersGrid.ItemsSource = trTask.Result ?? [];
        StocktakesGrid.ItemsSource = stTask.Result ?? [];
    }

    private async void RefreshAll_Click(object sender, RoutedEventArgs e) => await LoadAllAsync();

    private async void ApprovePo_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || PurchaseOrdersGrid.SelectedItem is not ApiClient.PurchaseOrderSummaryItem po) return;
        if (po.Status != "Draft") return;
        if (await _apiClient.ApprovePurchaseOrderAsync(po.Id))
        {
            _statusCallback?.Invoke($"Đã duyệt đơn đặt mua {po.OrderNumber}.", false);
            await LoadAllAsync();
        }
    }
}
