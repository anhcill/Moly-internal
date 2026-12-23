using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    private static readonly CultureInfo ViCultureAcc = CultureInfo.GetCultureInfo("vi-VN");

    public sealed record TrialBalanceRowItem(
        string AccountCode,
        string AccountName,
        string AccountType,
        decimal TotalDebit,
        decimal TotalCredit,
        decimal EndingDebit,
        decimal EndingCredit)
    {
        public string DebitDisplay => TotalDebit.ToString("#,##0", ViCultureAcc) + " đ";
        public string CreditDisplay => TotalCredit.ToString("#,##0", ViCultureAcc) + " đ";
        public string EndingDebitDisplay => EndingDebit > 0 ? EndingDebit.ToString("#,##0", ViCultureAcc) + " đ" : "—";
        public string EndingCreditDisplay => EndingCredit > 0 ? EndingCredit.ToString("#,##0", ViCultureAcc) + " đ" : "—";
    }

    public sealed record TrialBalanceItem(
        DateTime? FromDate,
        DateTime? ToDate,
        decimal GrandTotalDebit,
        decimal GrandTotalCredit,
        decimal GrandEndingDebit,
        decimal GrandEndingCredit,
        bool IsBalanced,
        IReadOnlyList<TrialBalanceRowItem> Rows);

    public sealed record PnlStatementItem(
        int Year,
        int? Month,
        decimal Revenue,
        decimal CostOfGoodsSold,
        decimal GrossProfit,
        decimal OperatingExpenses,
        decimal NetProfit,
        decimal GrossMarginPercent,
        decimal NetMarginPercent);

    public sealed record SupplierPayableItem(
        Guid Id,
        Guid SupplierId,
        string SupplierCode,
        string SupplierName,
        string? SupplierBankAccounts,
        Guid? PurchaseReceiptId,
        Guid? PurchaseOrderId,
        string BillNumber,
        DateTime BillDate,
        DateTime DueDate,
        decimal TotalAmount,
        decimal PaidAmount,
        decimal RemainingAmount,
        string Status,
        int DaysOverdue,
        string AgingBucket,
        string? PaymentReference,
        DateTime? PaidAt,
        string? Notes)
    {
        public string DueDateDisplay => DueDate.AddHours(7).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        public string TotalDisplay => TotalAmount.ToString("#,##0", ViCultureAcc) + " đ";
        public string PaidDisplay => PaidAmount.ToString("#,##0", ViCultureAcc) + " đ";
        public string RemainingDisplay => RemainingAmount.ToString("#,##0", ViCultureAcc) + " đ";
        public string AgingLabel => AgingBucket switch
        {
            "Paid" => "Đã thanh toán",
            "NotDue" => "Chưa đến hạn",
            "1-30" => $"Quá hạn {DaysOverdue}n (1-30)",
            "31-60" => $"Quá hạn {DaysOverdue}n (31-60)",
            "61-90" => $"Quá hạn {DaysOverdue}n (61-90)",
            _ => $"Quá hạn {DaysOverdue}n (>90)"
        };
    }

    public sealed record SupplierPayablesSummaryItem(
        decimal TotalPayable,
        decimal TotalPaid,
        decimal TotalRemaining,
        decimal NotDueAmount,
        decimal Days1To30Amount,
        decimal Days31To60Amount,
        decimal Days61To90Amount,
        decimal Over90DaysAmount,
        IReadOnlyList<SupplierPayableItem> Items);

    public sealed record BankReconciliationRowItem(
        Guid BankTransactionId,
        long SePayId,
        DateTime TransactionDateUtc,
        string TransferType,
        decimal TransferAmount,
        string Gateway,
        string AccountNumber,
        string ReferenceCode,
        string Content,
        string MatchStatus,
        string? MatchedEntityType,
        Guid? MatchedEntityId,
        string? SuggestedLabel,
        int ConfidenceScore)
    {
        public string DateDisplay => TransactionDateUtc.AddHours(7).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        public string TypeLabel => TransferType == "in" ? "Tiền vào (+)" : "Tiền ra (-)";
        public string AmountDisplay => (TransferType == "in" ? "+" : "-") + TransferAmount.ToString("#,##0", ViCultureAcc) + " đ";
        public string StatusLabel => MatchStatus switch
        {
            "Matched" => "Đã đối soát",
            "SuggestedMatch" => $"Gợi ý ({ConfidenceScore}%)",
            _ => "Chưa khớp"
        };
    }

    public sealed record BankReconciliationSummaryItem(
        int TotalCount,
        int MatchedCount,
        int SuggestedCount,
        int UnmatchedCount,
        decimal TotalIncomingAmount,
        decimal TotalOutgoingAmount,
        IReadOnlyList<BankReconciliationRowItem> Items);

    public sealed record SePayBankAccountItem(
        string Id,
        string BankBrandName,
        string AccountNumber,
        string AccountHolderName,
        decimal Accumulated,
        bool Active);

    public sealed record SePayIntegrationStatusItem(
        bool WebhookConfigured,
        bool UserApiConfigured,
        string WebhookEndpointPath,
        int ConnectedBankCount,
        IReadOnlyList<SePayBankAccountItem> ConnectedBanks,
        int StoredTransactionCount,
        DateTime? LastTransactionReceivedAtUtc,
        string SummaryMessage);

    public sealed record SePaySyncResultItem(
        int FetchedCount,
        int InsertedCount,
        int SkippedCount,
        int ConnectedBankCount,
        string Message);

    public sealed record BulkImportRowErrorItem(int RowNumber, string Column, string ErrorMessage, string? RawValue);

    public sealed record BulkImportPreviewItem(
        string ImportType,
        bool DryRun,
        int TotalRows,
        int ValidRows,
        int ErrorRows,
        int ImportedCount,
        int SkippedDuplicateCount,
        IReadOnlyList<BulkImportRowErrorItem> Errors);

    public sealed record PurchaseOrderSummaryItem(
        Guid Id,
        string OrderNumber,
        Guid SupplierId,
        string SupplierName,
        Guid WarehouseId,
        string WarehouseName,
        DateTime OrderDate,
        DateTime? ExpectedDate,
        string Status,
        decimal TotalAmount,
        string? ApprovedBy,
        string? Notes)
    {
        public string OrderDateDisplay => OrderDate.AddHours(7).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        public string TotalDisplay => TotalAmount.ToString("#,##0", ViCultureAcc) + " đ";
        public string StatusLabel => Status switch
        {
            "Approved" => "Đã duyệt",
            "PartiallyReceived" => "Nhận 1 phần",
            "Received" => "Đã nhận đủ",
            "Cancelled" => "Đã hủy",
            _ => "Bản nháp"
        };
    }

    public sealed record StockTransferSummaryItem(
        Guid Id,
        string TransferNumber,
        string FromWarehouseName,
        string ToWarehouseName,
        DateTime TransferDate,
        string Status,
        int TotalQuantity,
        string? Notes)
    {
        public string DateDisplay => TransferDate.AddHours(7).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
    }

    public sealed record StocktakeSummaryItem(
        Guid Id,
        string StocktakeNumber,
        string WarehouseName,
        DateTime StocktakeDate,
        string Status,
        int TotalVarianceQuantity,
        string? Notes)
    {
        public string DateDisplay => StocktakeDate.AddHours(7).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        public string StatusLabel => Status == "Completed" ? "Đã cân bằng" : "Đang kiểm kê";
    }

    public async Task<TrialBalanceItem?> GetTrialBalanceAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync("api/v1/finance/trial-balance", ct), ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (!await CheckManagementResponseAsync(response, "Tải bảng cân đối số phát sinh", ct)) return null;
        var env = await response.Content.ReadFromJsonAsync<ApiEnvelope<TrialBalanceItem>>(_jsonOptions, ct);
        return env?.Data;
    }

    public async Task<SupplierPayablesSummaryItem?> GetSupplierPayablesAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync("api/v1/finance/supplier-payables", ct), ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (!await CheckManagementResponseAsync(response, "Tải công nợ nhà cung cấp (AP)", ct)) return null;
        var env = await response.Content.ReadFromJsonAsync<ApiEnvelope<SupplierPayablesSummaryItem>>(_jsonOptions, ct);
        return env?.Data;
    }

    public async Task<bool> PaySupplierPayableAsync(Guid payableId, decimal amount, string? reference, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() =>
            _httpClient.PostAsJsonAsync($"api/v1/finance/supplier-payables/{payableId:D}/pay",
                new { Amount = amount, PaymentReference = reference }, _jsonOptions, ct), ct);
        return await CheckManagementResponseAsync(response, "Thanh toán công nợ NCC", ct);
    }

    public async Task<BankReconciliationSummaryItem?> GetBankReconciliationAsync(int limit = 100, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync($"api/v1/bank-reconciliation?limit={limit}", ct), ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (!await CheckManagementResponseAsync(response, "Tải đối soát sao kê ngân hàng", ct)) return null;
        var env = await response.Content.ReadFromJsonAsync<ApiEnvelope<BankReconciliationSummaryItem>>(_jsonOptions, ct);
        return env?.Data;
    }

    public async Task<bool> ApplyBankMatchAsync(Guid bankTxId, string targetType, Guid? targetId, string? notes, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() =>
            _httpClient.PostAsJsonAsync($"api/v1/bank-reconciliation/{bankTxId:D}/apply-match",
                new { TargetEntityType = targetType, TargetEntityId = targetId, Notes = notes }, _jsonOptions, ct), ct);
        return await CheckManagementResponseAsync(response, "Xác nhận khớp đối soát sao kê", ct);
    }

    public async Task<SePayIntegrationStatusItem?> GetSePayStatusAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync("api/v1/bank-reconciliation/sepay-status", ct), ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (!response.IsSuccessStatusCode) return null;
        var env = await response.Content.ReadFromJsonAsync<ApiEnvelope<SePayIntegrationStatusItem>>(_jsonOptions, ct);
        return env?.Data;
    }

    public async Task<SePaySyncResultItem?> SyncSePayTransactionsAsync(int limit = 100, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsync($"api/v1/bank-reconciliation/sync-sepay?limit={limit}", null, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Đồng bộ sao kê SePay API", ct)) return null;
        var env = await response.Content.ReadFromJsonAsync<ApiEnvelope<SePaySyncResultItem>>(_jsonOptions, ct);
        return env?.Data;
    }

    public async Task<byte[]?> DownloadBulkImportTemplateAsync(string importType, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync($"api/v1/bulk-import/templates/{importType}", ct), ct);
        if (!await CheckManagementResponseAsync(response, "Tải file Excel mẫu", ct)) return null;
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task<BulkImportPreviewItem?> UploadBulkImportFileAsync(string importType, string filePath, bool dryRun, CancellationToken ct = default)
    {
        var bytes = await File.ReadAllBytesAsync(filePath, ct);
        var fileName = Path.GetFileName(filePath);
        using var response = await SendWithRefreshAsync(() =>
        {
            var form = new MultipartFormDataContent();
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(content, "file", fileName);
            return _httpClient.PostAsync($"api/v1/bulk-import/{importType}?dryRun={dryRun.ToString().ToLowerInvariant()}", form, ct);
        }, ct);

        if (!await CheckManagementResponseAsync(response, dryRun ? "Kiểm tra trước file Import" : "Xác nhận Import dữ liệu", ct)) return null;
        var env = await response.Content.ReadFromJsonAsync<ApiEnvelope<BulkImportPreviewItem>>(_jsonOptions, ct);
        return env?.Data;
    }

    public async Task<List<PurchaseOrderSummaryItem>?> GetPurchaseOrdersAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync("api/v1/warehouse-ops/purchase-orders", ct), ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (!await CheckManagementResponseAsync(response, "Tải đơn đặt mua (PO)", ct)) return null;
        var env = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<PurchaseOrderSummaryItem>>>(_jsonOptions, ct);
        return env?.Data;
    }

    public async Task<bool> ApprovePurchaseOrderAsync(Guid id, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsync($"api/v1/warehouse-ops/purchase-orders/{id:D}/approve", null, ct), ct);
        return await CheckManagementResponseAsync(response, "Duyệt đơn đặt mua (PO)", ct);
    }

    public async Task<List<StockTransferSummaryItem>?> GetStockTransfersAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync("api/v1/warehouse-ops/stock-transfers", ct), ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (!await CheckManagementResponseAsync(response, "Tải phiếu chuyển kho", ct)) return null;
        var env = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<StockTransferSummaryItem>>>(_jsonOptions, ct);
        return env?.Data;
    }

    public async Task<List<StocktakeSummaryItem>?> GetStocktakesAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync("api/v1/warehouse-ops/stocktakes", ct), ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (!await CheckManagementResponseAsync(response, "Tải phiếu kiểm kê kho", ct)) return null;
        var env = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<StocktakeSummaryItem>>>(_jsonOptions, ct);
        return env?.Data;
    }
}
