using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Saas.DTOs;
using InternalManagement.Application.Features.Saas.Services;

namespace InternalManagement.Api.Controllers;

[ApiController]
[Authorize(Roles = "SuperAdmin")]
[Route("api/v1/admin/tenants")]
public sealed class AdminTenantsController : BaseApiController
{
    private readonly ISaasBillingService _billingService;
    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public AdminTenantsController(
        ISaasBillingService billingService,
        IApplicationDbContext db,
        ICurrentUserService currentUser)
    {
        _billingService = billingService;
        _db = db;
        _currentUser = currentUser;
    }

    private async Task<bool> IsPlatformOperatorAsync(CancellationToken ct)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue) return false;

        var code = await _db.Companies
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.Id == companyId.Value && !c.IsDeleted)
            .Select(c => c.Code)
            .FirstOrDefaultAsync(ct);

        return string.Equals(code, "MOLI", StringComparison.OrdinalIgnoreCase);
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<AdminControlPlaneSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetTenants(CancellationToken ct)
    {
        if (!await IsPlatformOperatorAsync(ct))
            return Forbid();

        var result = await _billingService.GetAdminTenantsOverviewAsync(ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<AdminControlPlaneSummaryDto>.Fail(result.Errors.FirstOrDefault() ?? "Không thể tải danh sách tenant."));

        return Ok(ApiResponse<AdminControlPlaneSummaryDto>.Ok(result.Value!));
    }

    [HttpPost("{companyId:guid}/change-plan")]
    public async Task<IActionResult> ChangePlan(Guid companyId, [FromBody] AdminChangePlanRequest request, CancellationToken ct)
    {
        if (!await IsPlatformOperatorAsync(ct))
            return Forbid();

        var result = await _billingService.AdminChangeTenantPlanAsync(companyId, request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<TenantSubscriptionDto>.Fail(result.Errors.FirstOrDefault() ?? "Đổi gói dịch vụ thất bại."));

        return Ok(ApiResponse<TenantSubscriptionDto>.Ok(result.Value!, "Đã cập nhật gói dịch vụ cho doanh nghiệp."));
    }

    [HttpPost("{companyId:guid}/extend-subscription")]
    public async Task<IActionResult> ExtendSubscription(Guid companyId, [FromBody] AdminExtendSubscriptionRequest request, CancellationToken ct)
    {
        if (!await IsPlatformOperatorAsync(ct))
            return Forbid();

        var result = await _billingService.AdminExtendSubscriptionAsync(companyId, request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<TenantSubscriptionDto>.Fail(result.Errors.FirstOrDefault() ?? "Gia hạn thất bại."));

        return Ok(ApiResponse<TenantSubscriptionDto>.Ok(result.Value!, "Đã gia hạn gói dịch vụ."));
    }

    [HttpPost("{companyId:guid}/suspend")]
    public async Task<IActionResult> SuspendTenant(Guid companyId, [FromBody] AdminSuspendTenantRequest request, CancellationToken ct)
    {
        if (!await IsPlatformOperatorAsync(ct))
            return Forbid();

        var result = await _billingService.AdminSuspendTenantAsync(companyId, request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<TenantSubscriptionDto>.Fail(result.Errors.FirstOrDefault() ?? "Cập nhật trạng thái thất bại."));

        return Ok(ApiResponse<TenantSubscriptionDto>.Ok(result.Value!, request.Suspend ? "Đã tạm khóa (Read-Only) doanh nghiệp." : "Đã kích hoạt lại doanh nghiệp."));
    }

    [HttpPost("invoices/{invoiceId:guid}/mark-paid")]
    public async Task<IActionResult> MarkInvoicePaid(Guid invoiceId, [FromBody] AdminMarkInvoicePaidRequest? request, CancellationToken ct)
    {
        if (!await IsPlatformOperatorAsync(ct))
            return Forbid();

        var result = await _billingService.AdminMarkInvoicePaidAsync(invoiceId, request ?? new AdminMarkInvoicePaidRequest(), ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<TenantInvoiceDto>.Fail(result.Errors.FirstOrDefault() ?? "Xác nhận thanh toán thất bại."));

        return Ok(ApiResponse<TenantInvoiceDto>.Ok(result.Value!, "Đã xác nhận thanh toán & kích hoạt gói cho doanh nghiệp."));
    }
}
