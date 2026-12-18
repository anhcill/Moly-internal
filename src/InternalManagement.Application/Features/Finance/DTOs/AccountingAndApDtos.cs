namespace InternalManagement.Application.Features.Finance.DTOs;

public sealed record ChartOfAccountDto(
    Guid Id,
    string AccountCode,
    string AccountName,
    string AccountType,
    string? ParentCode,
    bool IsActive,
    bool IsSystem);

public sealed record CreateChartOfAccountRequest(
    string AccountCode,
    string AccountName,
    string AccountType,
    string? ParentCode = null);

public sealed record JournalLineDto(
    Guid Id,
    Guid AccountId,
    string AccountCode,
    string AccountName,
    string? Description,
    decimal DebitAmount,
    decimal CreditAmount);

public sealed record JournalEntryDto(
    Guid Id,
    string EntryNumber,
    DateTime EntryDate,
    string Description,
    string? ReferenceType,
    Guid? ReferenceId,
    string Status,
    decimal TotalDebit,
    decimal TotalCredit,
    DateTime CreatedAt,
    string? CreatedBy,
    IReadOnlyList<JournalLineDto> Lines);

public sealed record CreateJournalLineInput(
    string AccountCode,
    decimal DebitAmount,
    decimal CreditAmount,
    string? Description = null);

public sealed record CreateJournalEntryRequest(
    DateTime EntryDate,
    string Description,
    IReadOnlyList<CreateJournalLineInput> Lines,
    string? ReferenceType = "Manual",
    Guid? ReferenceId = null);

public sealed record TrialBalanceRowDto(
    string AccountCode,
    string AccountName,
    string AccountType,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal EndingDebit,
    decimal EndingCredit);

public sealed record TrialBalanceDto(
    DateTime? FromDate,
    DateTime? ToDate,
    decimal GrandTotalDebit,
    decimal GrandTotalCredit,
    decimal GrandEndingDebit,
    decimal GrandEndingCredit,
    bool IsBalanced,
    IReadOnlyList<TrialBalanceRowDto> Rows);

public sealed record PnlStatementDto(
    int Year,
    int? Month,
    decimal Revenue,
    decimal CostOfGoodsSold,
    decimal GrossProfit,
    decimal OperatingExpenses,
    decimal NetProfit,
    decimal GrossMarginPercent,
    decimal NetMarginPercent);

public sealed record SupplierPayableDto(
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
    string? Notes);

public sealed record SupplierPayablesSummaryDto(
    decimal TotalPayable,
    decimal TotalPaid,
    decimal TotalRemaining,
    decimal NotDueAmount,
    decimal Days1To30Amount,
    decimal Days31To60Amount,
    decimal Days61To90Amount,
    decimal Over90DaysAmount,
    IReadOnlyList<SupplierPayableDto> Items);

public sealed record CreateSupplierPayableRequest(
    Guid SupplierId,
    string? BillNumber,
    DateTime BillDate,
    DateTime DueDate,
    decimal TotalAmount,
    Guid? PurchaseReceiptId = null,
    Guid? PurchaseOrderId = null,
    string? Notes = null);

public sealed record RecordSupplierPaymentRequest(
    decimal Amount,
    string? PaymentReference = null,
    DateTime? PaidAt = null,
    string? Notes = null);

public sealed record EInvoiceDocumentDto(
    Guid Id,
    string ProviderName,
    string SourceEntityType,
    Guid? SourceEntityId,
    string InvoiceSerial,
    string InvoiceNo,
    string? LookupCode,
    string BuyerName,
    string? BuyerTaxCode,
    string? BuyerEmail,
    decimal SubTotal,
    decimal VatRate,
    decimal VatAmount,
    decimal TotalAmount,
    string Status,
    string? XmlUrl,
    string? PdfUrl,
    DateTime? IssuedAt,
    DateTime? CancelledAt,
    string? CancelReason,
    DateTime CreatedAt);

public sealed record CreateEInvoiceDraftRequest(
    string SourceEntityType,
    Guid? SourceEntityId,
    string BuyerName,
    string? BuyerTaxCode,
    string? BuyerEmail,
    decimal SubTotal,
    decimal VatRate = 8m,
    string? ProviderName = "ViettelSInvoice",
    string? InvoiceSerial = "1C26TML");

public sealed record CancelEInvoiceRequest(string Reason);

public sealed record EInvoiceProviderResult(
    bool Succeeded,
    string? InvoiceNo,
    string? LookupCode,
    string? XmlUrl,
    string? PdfUrl,
    string? ErrorMessage = null);
