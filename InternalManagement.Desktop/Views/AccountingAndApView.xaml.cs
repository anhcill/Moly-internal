using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public partial class AccountingAndApView : UserControl
{
    private ApiClient? _apiClient;
    private Action<string, bool>? _statusCallback;
    private string? _selectedImportFilePath;
    private bool _hasLoadedOnce;
    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");

    public sealed record ImportOption(string Key, string Label)
    {
        public override string ToString() => Label;
    }

    public AccountingAndApView()
    {
        InitializeComponent();
        ImportTypeCombo.ItemsSource = new[]
        {
            new ImportOption("employees", "1. Nhân sự & Tài khoản ngân hàng"),
            new ImportOption("csca-students", "2. Học viên & Ghi danh lớp CSCA"),
            new ImportOption("products", "3. Sản phẩm, SKU & Tồn kho đầu kỳ"),
            new ImportOption("bank-statement", "4. Sao kê ngân hàng (.xlsx / .csv)")
        };
        ImportTypeCombo.SelectedIndex = 0;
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

        var apTask = _apiClient.GetSupplierPayablesAsync();
        var tbTask = _apiClient.GetTrialBalanceAsync();
        var reconTask = _apiClient.GetBankReconciliationAsync();
        var sePayStatusTask = _apiClient.GetSePayStatusAsync();
        await Task.WhenAll(apTask, tbTask, reconTask, sePayStatusTask);

        if (apTask.Result is not null || tbTask.Result is not null || reconTask.Result is not null)
            _hasLoadedOnce = true;

        BindData(apTask.Result, tbTask.Result, reconTask.Result);
        BindSePayStatus(sePayStatusTask.Result);
    }

    private void BindSePayStatus(ApiClient.SePayIntegrationStatusItem? status)
    {
        if (SePayStatusText is null) return;
        if (status is null)
        {
            SePayStatusText.Text = "SePay Webhook (/api/v1/integrations/sepay/webhook) · Chưa tải được trạng thái chi tiết từ máy chủ.";
            return;
        }

        SePayStatusText.Text = status.SummaryMessage;
        if (SyncSePayButton is not null)
            SyncSePayButton.IsEnabled = status.UserApiConfigured;
    }

    public void SetPreviewData(
        ApiClient.SupplierPayablesSummaryItem ap,
        ApiClient.TrialBalanceItem tb,
        ApiClient.BankReconciliationSummaryItem recon,
        int subTabIndex = 0)
    {
        BindData(ap, tb, recon);
        AccountingSubTabs.SelectedIndex = Math.Clamp(subTabIndex, 0, 3);
    }

    private void BindData(
        ApiClient.SupplierPayablesSummaryItem? ap,
        ApiClient.TrialBalanceItem? tb,
        ApiClient.BankReconciliationSummaryItem? recon)
    {
        if (ap is not null)
        {
            SupplierPayablesGrid.ItemsSource = ap.Items;
            KpiApRemainingText.Text = ap.TotalRemaining.ToString("#,##0", ViCulture) + " đ";
            var overdue = ap.Days1To30Amount + ap.Days31To60Amount + ap.Days61To90Amount + ap.Over90DaysAmount;
            KpiApOverdueText.Text = "Quá hạn: " + overdue.ToString("#,##0", ViCulture) + " đ";
        }

        if (tb is not null)
        {
            TrialBalanceGrid.ItemsSource = tb.Rows;
            KpiTrialDebitText.Text = tb.GrandTotalDebit.ToString("#,##0", ViCulture) + " đ";
            KpiTrialStatusText.Text = tb.IsBalanced ? "✓ Cân bằng Nợ = Có (TT133)" : "⚠ Lệch cân đối";
        }

        if (recon is not null)
        {
            BankReconGrid.ItemsSource = recon.Items;
            KpiReconSuggestedText.Text = recon.SuggestedCount.ToString(CultureInfo.InvariantCulture);
            KpiReconMatchedText.Text = $"Đã đối soát: {recon.MatchedCount} · Chưa khớp: {recon.UnmatchedCount}";
        }
    }

    private async void RefreshAll_Click(object sender, RoutedEventArgs e) => await LoadAllAsync();

    private async void PaySupplier_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || SupplierPayablesGrid.SelectedItem is not ApiClient.SupplierPayableItem item) return;
        if (item.RemainingAmount <= 0m) return;

        var fields = new PromptField[]
        {
            new("amount", "Số tiền thanh toán (VND) *", InitialValue: item.RemainingAmount.ToString("0", CultureInfo.InvariantCulture), IsRequired: true),
            new("ref", "Mã tham chiếu / UNC ngân hàng", InitialValue: $"PAY-{item.BillNumber}", IsRequired: false)
        };
        if (!PromptDialog.TryShow(Window.GetWindow(this)!, $"Thanh toán NCC · {item.SupplierName}", fields, out var values)) return;
        decimal.TryParse(values.GetValueOrDefault("amount"), NumberStyles.Any, CultureInfo.InvariantCulture, out var amount);
        if (amount <= 0m) return;

        if (await _apiClient.PaySupplierPayableAsync(item.Id, amount, values.GetValueOrDefault("ref")))
        {
            _statusCallback?.Invoke($"Đã thanh toán {amount:N0} đ cho NCC {item.SupplierName} & hạch toán Nợ 331 / Có 112.", false);
            await LoadAllAsync();
        }
    }

    private async void ApplyBankMatch_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || BankReconGrid.SelectedItem is not ApiClient.BankReconciliationRowItem item) return;
        if (item.MatchStatus == "Matched") return;

        var targetType = item.MatchedEntityType ?? "FinanceTransaction";
        if (await _apiClient.ApplyBankMatchAsync(item.BankTransactionId, targetType, item.MatchedEntityId, item.Content))
        {
            _statusCallback?.Invoke("Đã xác nhận đối soát sao kê & tự động hạch toán.", false);
            await LoadAllAsync();
        }
    }

    private async void SyncSePay_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null) return;
        if (SyncSePayButton is not null)
            SyncSePayButton.IsEnabled = false;
        try
        {
            if (SePayStatusText is not null)
                SePayStatusText.Text = "↻ Đang kéo sao kê giao dịch mới nhất từ SePay API...";
            var result = await _apiClient.SyncSePayTransactionsAsync();
            if (result is not null)
            {
                _statusCallback?.Invoke(result.Message, false);
                if (SePayStatusText is not null)
                    SePayStatusText.Text = result.Message;
                await LoadAllAsync();
            }
            else
            {
                var err = _apiClient.LastManagementOperationError ?? _apiClient.TakeLastApiError() ?? "Không thể đồng bộ sao kê SePay.";
                _statusCallback?.Invoke(err, true);
                if (SePayStatusText is not null)
                    SePayStatusText.Text = "⚠ " + err;
            }
        }
        finally
        {
            if (SyncSePayButton is not null)
                SyncSePayButton.IsEnabled = true;
        }
    }

    private string SelectedImportType => (ImportTypeCombo.SelectedItem as ImportOption)?.Key ?? "employees";

    private async void DownloadTemplate_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null) return;
        var bytes = await _apiClient.DownloadBulkImportTemplateAsync(SelectedImportType);
        if (bytes is null || bytes.Length == 0) return;

        var dlg = new SaveFileDialog
        {
            Filter = "Excel Workbook (*.xlsx)|*.xlsx",
            FileName = $"MOLY-Mau-Import-{SelectedImportType}.xlsx"
        };
        if (dlg.ShowDialog() == true)
        {
            await File.WriteAllBytesAsync(dlg.FileName, bytes);
            _statusCallback?.Invoke($"Đã lưu file mẫu tại {Path.GetFileName(dlg.FileName)}", false);
        }
    }

    private async void PreviewImport_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null) return;
        var dlg = new OpenFileDialog
        {
            Title = "Chọn file Excel (.xlsx) hoặc CSV (.csv) để kiểm tra trước",
            Filter = "Excel & CSV (*.xlsx;*.csv)|*.xlsx;*.csv"
        };
        if (dlg.ShowDialog() != true) return;

        _selectedImportFilePath = dlg.FileName;
        var preview = await _apiClient.UploadBulkImportFileAsync(SelectedImportType, dlg.FileName, dryRun: true);
        if (preview is null)
        {
            ImportResultSummaryText.Text = _apiClient.TakeLastApiError() ?? "Kiểm tra file thất bại.";
            ConfirmImportButton.IsEnabled = false;
            return;
        }

        ImportErrorsGrid.ItemsSource = preview.Errors;
        ImportResultSummaryText.Text = $"[Dry-Run] File {Path.GetFileName(dlg.FileName)}: {preview.TotalRows} dòng · {preview.ValidRows} hợp lệ · {preview.ErrorRows} dòng lỗi · {preview.SkippedDuplicateCount} trùng lặp.";
        ConfirmImportButton.IsEnabled = preview.ValidRows > 0;
    }

    private async void CommitImport_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || string.IsNullOrWhiteSpace(_selectedImportFilePath)) return;
        ConfirmImportButton.IsEnabled = false;
        var result = await _apiClient.UploadBulkImportFileAsync(SelectedImportType, _selectedImportFilePath, dryRun: false);
        if (result is null)
        {
            _statusCallback?.Invoke(_apiClient.TakeLastApiError() ?? "Import thất bại.", true);
            return;
        }

        ImportErrorsGrid.ItemsSource = result.Errors;
        ImportResultSummaryText.Text = $"✓ Đã nhập thành công {result.ImportedCount} dòng (bỏ qua {result.SkippedDuplicateCount} trùng lặp, {result.ErrorRows} lỗi).";
        _statusCallback?.Invoke(ImportResultSummaryText.Text, false);
        await LoadAllAsync();
    }
}
