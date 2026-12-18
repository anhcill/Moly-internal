using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Domain.Entities.Finance;

namespace InternalManagement.Application.Features.Finance.Services;

public interface IAccountingService
{
    Task EnsureDefaultChartOfAccountsAsync(Guid companyId, CancellationToken ct = default);
    Task<Result<IReadOnlyList<ChartOfAccountDto>>> GetChartOfAccountsAsync(CancellationToken ct = default);
    Task<Result<ChartOfAccountDto>> CreateAccountAsync(CreateChartOfAccountRequest request, CancellationToken ct = default);
    Task<Result<PaginatedResult<JournalEntryDto>>> GetJournalEntriesAsync(
        DateTime? from = null,
        DateTime? to = null,
        string? referenceType = null,
        int pageIndex = 1,
        int pageSize = 50,
        CancellationToken ct = default);
    Task<Result<JournalEntryDto>> CreateManualJournalEntryAsync(CreateJournalEntryRequest request, CancellationToken ct = default);
    Task<Result<JournalEntryDto>> PostAutoJournalForTransactionAsync(FinanceTransaction transaction, CancellationToken ct = default);
    Task<Result<TrialBalanceDto>> GetTrialBalanceAsync(DateTime? from = null, DateTime? to = null, CancellationToken ct = default);
    Task<Result<PnlStatementDto>> GetPnlStatementAsync(int year, int? month = null, CancellationToken ct = default);
}

public interface ISupplierPayableService
{
    Task<Result<SupplierPayablesSummaryDto>> GetSupplierPayablesAsync(
        Guid? supplierId = null,
        string? status = null,
        CancellationToken ct = default);
    Task<Result<SupplierPayableDto>> CreateSupplierPayableAsync(CreateSupplierPayableRequest request, CancellationToken ct = default);
    Task<Result<SupplierPayableDto>> RecordPayablePaymentAsync(Guid id, RecordSupplierPaymentRequest request, CancellationToken ct = default);
}

public interface IEInvoiceProvider
{
    string ProviderName { get; }
    Task<EInvoiceProviderResult> IssueAsync(EInvoiceDocument doc, CancellationToken ct = default);
    Task<EInvoiceProviderResult> CancelAsync(EInvoiceDocument doc, string reason, CancellationToken ct = default);
}

public interface IEInvoiceService
{
    Task<Result<IReadOnlyList<EInvoiceDocumentDto>>> GetEInvoicesAsync(string? status = null, CancellationToken ct = default);
    Task<Result<EInvoiceDocumentDto>> CreateDraftAsync(CreateEInvoiceDraftRequest request, CancellationToken ct = default);
    Task<Result<EInvoiceDocumentDto>> IssueAsync(Guid id, CancellationToken ct = default);
    Task<Result<EInvoiceDocumentDto>> CancelAsync(Guid id, string reason, CancellationToken ct = default);
}
