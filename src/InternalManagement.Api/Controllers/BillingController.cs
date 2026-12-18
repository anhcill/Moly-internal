using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Saas.DTOs;
using InternalManagement.Application.Features.Saas.Services;

namespace InternalManagement.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/billing")]
public sealed class BillingController : BaseApiController
{
    private readonly ISaasBillingService _billingService;

    public BillingController(ISaasBillingService billingService)
    {
        _billingService = billingService;
    }

    [HttpGet("overview")]
    [ProducesResponseType(typeof(ApiResponse<BillingOverviewDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetOverview(CancellationToken ct)
    {
        var result = await _billingService.GetBillingOverviewAsync(ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<BillingOverviewDto>.Fail(result.Errors.FirstOrDefault() ?? "Không thể tải thông tin gói dịch vụ."));

        return Ok(ApiResponse<BillingOverviewDto>.Ok(result.Value!));
    }

    [HttpPost("invoices")]
    [HasPermission(Permissions.UsersManage)]
    [ProducesResponseType(typeof(ApiResponse<TenantInvoiceDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<TenantInvoiceDto>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateInvoice([FromBody] CreateInvoiceRequest request, CancellationToken ct)
    {
        var result = await _billingService.CreateUpgradeOrRenewInvoiceAsync(request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<TenantInvoiceDto>.Fail(result.Errors.FirstOrDefault() ?? "Không thể tạo hóa đơn nâng cấp/gia hạn."));

        return Ok(ApiResponse<TenantInvoiceDto>.Ok(result.Value!, "Đã tạo hóa đơn thanh toán VietQR."));
    }

    [HttpPost("invoices/{invoiceId:guid}/submit-transfer-proof")]
    [HasPermission(Permissions.UsersManage)]
    [ProducesResponseType(typeof(ApiResponse<TenantInvoiceDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<TenantInvoiceDto>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SubmitTransferProof(Guid invoiceId, [FromBody] SubmitTransferProofRequest request, CancellationToken ct)
    {
        var result = await _billingService.SubmitTransferProofAsync(invoiceId, request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<TenantInvoiceDto>.Fail(result.Errors.FirstOrDefault() ?? "Không thể gửi xác nhận chuyển khoản."));

        return Ok(ApiResponse<TenantInvoiceDto>.Ok(result.Value!, "Đã ghi nhận xác nhận chuyển khoản để đối soát."));
    }
}
