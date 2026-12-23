using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Application.Features.Finance.Services;

namespace InternalManagement.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/finance")]
public sealed class AccountingController : BaseApiController
{
    private readonly IAccountingService _accountingService;
    private readonly ISupplierPayableService _payableService;
    private readonly IEInvoiceService _eInvoiceService;

    public AccountingController(
        IAccountingService accountingService,
        ISupplierPayableService payableService,
        IEInvoiceService eInvoiceService)
    {
        _accountingService = accountingService;
        _payableService = payableService;
        _eInvoiceService = eInvoiceService;
    }

    [HttpGet("chart-of-accounts")]
    [HasPermission(Permissions.FinanceReportsView)]
    public async Task<IActionResult> GetChartOfAccounts(CancellationToken ct)
    {
        var result = await _accountingService.GetChartOfAccountsAsync(ct);
        return result.Succeeded
            ? Ok(ApiResponse<IReadOnlyList<ChartOfAccountDto>>.Ok(result.Value!))
            : BadRequest(ApiResponse<IReadOnlyList<ChartOfAccountDto>>.Fail(result.Errors.FirstOrDefault() ?? "Lỗi tải hệ thống tài khoản."));
    }

    [HttpPost("chart-of-accounts")]
    [HasPermission(Permissions.FinanceTransactionsManage)]
    public async Task<IActionResult> CreateAccount([FromBody] CreateChartOfAccountRequest request, CancellationToken ct)
    {
        var result = await _accountingService.CreateAccountAsync(request, ct);
        return result.Succeeded
            ? Ok(ApiResponse<ChartOfAccountDto>.Ok(result.Value!, "Đã tạo tài khoản kế toán."))
            : BadRequest(ApiResponse<ChartOfAccountDto>.Fail(result.Errors.FirstOrDefault() ?? "Tạo tài khoản thất bại."));
    }

    [HttpGet("journals")]
    [HasPermission(Permissions.FinanceReportsView)]
    public async Task<IActionResult> GetJournals(
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] string? referenceType = null,
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        var result = await _accountingService.GetJournalEntriesAsync(from, to, referenceType, pageIndex, pageSize, ct);
        return result.Succeeded
            ? Ok(ApiResponse<PaginatedResult<JournalEntryDto>>.Ok(result.Value!))
            : BadRequest(ApiResponse<PaginatedResult<JournalEntryDto>>.Fail(result.Errors.FirstOrDefault() ?? "Lỗi tải sổ nhật ký chung."));
    }

    [HttpPost("journals")]
    [HasPermission(Permissions.FinanceTransactionsManage)]
    public async Task<IActionResult> CreateJournal([FromBody] CreateJournalEntryRequest request, CancellationToken ct)
    {
        var reference = request.ReferenceType?.Trim();
        if (reference?.StartsWith("Adjust:", StringComparison.OrdinalIgnoreCase) == true ||
            string.Equals(reference, "MonthPayroll", StringComparison.OrdinalIgnoreCase))
            return BadRequest(ApiResponse<JournalEntryDto>.Fail("Hãy tạo bút toán này trong màn hình đóng kỳ."));
        var result = await _accountingService.CreateManualJournalEntryAsync(request, ct);
        return result.Succeeded
            ? Ok(ApiResponse<JournalEntryDto>.Ok(result.Value!, "Đã ghi bút toán kế toán cân bằng."))
            : BadRequest(ApiResponse<JournalEntryDto>.Fail(result.Errors.FirstOrDefault() ?? "Ghi bút toán thất bại."));
    }

    [HttpGet("trial-balance")]
    [HasPermission(Permissions.FinanceReportsView)]
    public async Task<IActionResult> GetTrialBalance([FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null, CancellationToken ct = default)
    {
        var result = await _accountingService.GetTrialBalanceAsync(from, to, ct);
        return result.Succeeded
            ? Ok(ApiResponse<TrialBalanceDto>.Ok(result.Value!))
            : BadRequest(ApiResponse<TrialBalanceDto>.Fail(result.Errors.FirstOrDefault() ?? "Lỗi lập bảng cân đối phát sinh."));
    }

    [HttpGet("pnl-statement")]
    [HasPermission(Permissions.FinanceReportsView)]
    public async Task<IActionResult> GetPnlStatement([FromQuery] int? year = null, [FromQuery] int? month = null, CancellationToken ct = default)
    {
        var result = await _accountingService.GetPnlStatementAsync(year ?? DateTime.UtcNow.AddHours(7).Year, month, ct);
        return result.Succeeded
            ? Ok(ApiResponse<PnlStatementDto>.Ok(result.Value!))
            : BadRequest(ApiResponse<PnlStatementDto>.Fail(result.Errors.FirstOrDefault() ?? "Lỗi lập báo cáo KQKD."));
    }

    [HttpGet("supplier-payables")]
    [HasPermission(Permissions.FinanceReportsView)]
    public async Task<IActionResult> GetSupplierPayables([FromQuery] Guid? supplierId = null, [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _payableService.GetSupplierPayablesAsync(supplierId, status, ct);
        return result.Succeeded
            ? Ok(ApiResponse<SupplierPayablesSummaryDto>.Ok(result.Value!))
            : BadRequest(ApiResponse<SupplierPayablesSummaryDto>.Fail(result.Errors.FirstOrDefault() ?? "Lỗi tải công nợ NCC."));
    }

    [HttpPost("supplier-payables")]
    [HasPermission(Permissions.FinanceTransactionsManage)]
    public async Task<IActionResult> CreateSupplierPayable([FromBody] CreateSupplierPayableRequest request, CancellationToken ct)
    {
        var result = await _payableService.CreateSupplierPayableAsync(request, ct);
        return result.Succeeded
            ? Ok(ApiResponse<SupplierPayableDto>.Ok(result.Value!, "Đã ghi nhận công nợ phải trả NCC."))
            : BadRequest(ApiResponse<SupplierPayableDto>.Fail(result.Errors.FirstOrDefault() ?? "Tạo công nợ NCC thất bại."));
    }

    [HttpPost("supplier-payables/{id:guid}/pay")]
    [HasPermission(Permissions.FinanceTransactionsManage)]
    public async Task<IActionResult> PaySupplierPayable(Guid id, [FromBody] RecordSupplierPaymentRequest request, CancellationToken ct)
    {
        var result = await _payableService.RecordPayablePaymentAsync(id, request, ct);
        return result.Succeeded
            ? Ok(ApiResponse<SupplierPayableDto>.Ok(result.Value!, "Đã thanh toán công nợ NCC & tự động hạch toán 331/112."))
            : BadRequest(ApiResponse<SupplierPayableDto>.Fail(result.Errors.FirstOrDefault() ?? "Thanh toán công nợ NCC thất bại."));
    }

    [HttpGet("e-invoices")]
    [HasPermission(Permissions.FinanceReportsView)]
    public async Task<IActionResult> GetEInvoices([FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _eInvoiceService.GetEInvoicesAsync(status, ct);
        return result.Succeeded
            ? Ok(ApiResponse<IReadOnlyList<EInvoiceDocumentDto>>.Ok(result.Value!))
            : BadRequest(ApiResponse<IReadOnlyList<EInvoiceDocumentDto>>.Fail(result.Errors.FirstOrDefault() ?? "Lỗi tải danh sách hóa đơn điện tử."));
    }

    [HttpPost("e-invoices")]
    [HasPermission(Permissions.FinanceTransactionsManage)]
    public async Task<IActionResult> CreateEInvoiceDraft([FromBody] CreateEInvoiceDraftRequest request, CancellationToken ct)
    {
        var result = await _eInvoiceService.CreateDraftAsync(request, ct);
        return result.Succeeded
            ? Ok(ApiResponse<EInvoiceDocumentDto>.Ok(result.Value!, "Đã tạo nháp hóa đơn điện tử."))
            : BadRequest(ApiResponse<EInvoiceDocumentDto>.Fail(result.Errors.FirstOrDefault() ?? "Tạo nháp HĐĐT thất bại."));
    }

    [HttpPost("e-invoices/{id:guid}/issue")]
    [HasPermission(Permissions.FinanceTransactionsManage)]
    public async Task<IActionResult> IssueEInvoice(Guid id, CancellationToken ct)
    {
        var result = await _eInvoiceService.IssueAsync(id, ct);
        return result.Succeeded
            ? Ok(ApiResponse<EInvoiceDocumentDto>.Ok(result.Value!, "Đã phát hành hóa đơn điện tử thành công."))
            : BadRequest(ApiResponse<EInvoiceDocumentDto>.Fail(result.Errors.FirstOrDefault() ?? "Phát hành HĐĐT thất bại."));
    }

    [HttpPost("e-invoices/{id:guid}/cancel")]
    [HasPermission(Permissions.FinanceTransactionsManage)]
    public async Task<IActionResult> CancelEInvoice(Guid id, [FromBody] CancelEInvoiceRequest request, CancellationToken ct)
    {
        var result = await _eInvoiceService.CancelAsync(id, request.Reason, ct);
        return result.Succeeded
            ? Ok(ApiResponse<EInvoiceDocumentDto>.Ok(result.Value!, "Đã hủy hóa đơn điện tử."))
            : BadRequest(ApiResponse<EInvoiceDocumentDto>.Fail(result.Errors.FirstOrDefault() ?? "Hủy HĐĐT thất bại."));
    }
}
