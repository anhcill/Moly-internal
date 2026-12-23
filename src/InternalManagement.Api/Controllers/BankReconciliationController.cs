using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Integration.DTOs;
using InternalManagement.Application.Features.Integration.Services;

namespace InternalManagement.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/bank-reconciliation")]
public sealed class BankReconciliationController : BaseApiController
{
    private readonly IBankReconciliationService _reconciliationService;

    public BankReconciliationController(IBankReconciliationService reconciliationService)
    {
        _reconciliationService = reconciliationService;
    }

    [HttpGet]
    [HasPermission(Permissions.FinanceReportsView)]
    public async Task<IActionResult> GetOverview([FromQuery] int limit = 100, CancellationToken ct = default)
    {
        var result = await _reconciliationService.GetReconciliationOverviewAsync(limit, ct);
        return result.Succeeded
            ? Ok(ApiResponse<BankReconciliationOverviewDto>.Ok(result.Value!))
            : BadRequest(ApiResponse<BankReconciliationOverviewDto>.Fail(result.Errors.FirstOrDefault() ?? "Lỗi tải danh sách đối soát sao kê."));
    }

    [HttpPost("{bankTransactionId:guid}/apply-match")]
    [HasPermission(Permissions.FinanceTransactionsManage)]
    public async Task<IActionResult> ApplyMatch(Guid bankTransactionId, [FromBody] ApplyBankMatchRequest request, CancellationToken ct)
    {
        var result = await _reconciliationService.ApplyMatchAsync(bankTransactionId, request, ct);
        return result.Succeeded
            ? Ok(ApiResponse<BankReconciliationApplyResultDto>.Ok(result.Value!, result.Value!.Message))
            : BadRequest(ApiResponse<BankReconciliationApplyResultDto>.Fail(result.Errors.FirstOrDefault() ?? "Đối soát giao dịch thất bại."));
    }

    [HttpGet("sepay-status")]
    [HasPermission(Permissions.FinanceReportsView)]
    public async Task<IActionResult> GetSePayStatus(CancellationToken ct = default)
    {
        var result = await _reconciliationService.GetSePayStatusAsync(ct);
        return result.Succeeded
            ? Ok(ApiResponse<SePayIntegrationStatusDto>.Ok(result.Value!))
            : BadRequest(ApiResponse<SePayIntegrationStatusDto>.Fail(result.Errors.FirstOrDefault() ?? "Không thể kiểm tra trạng thái SePay."));
    }

    [HttpPost("sync-sepay")]
    [HasPermission(Permissions.FinanceTransactionsManage)]
    public async Task<IActionResult> SyncFromSePay([FromQuery] int limit = 100, CancellationToken ct = default)
    {
        var result = await _reconciliationService.SyncFromSePayApiAsync(limit, ct);
        return result.Succeeded
            ? Ok(ApiResponse<SePaySyncResultDto>.Ok(result.Value!, result.Value!.Message))
            : BadRequest(ApiResponse<SePaySyncResultDto>.Fail(result.Errors.FirstOrDefault() ?? "Đồng bộ giao dịch SePay thất bại."));
    }
}
