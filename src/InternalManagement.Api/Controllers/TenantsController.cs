using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Tenants.DTOs;
using InternalManagement.Application.Features.Tenants.Services;

namespace InternalManagement.Api.Controllers;

[ApiController]
[Route("api/v1/tenants")]
public sealed class TenantsController : BaseApiController
{
    private readonly ITenantManagementService _tenantService;

    public TenantsController(ITenantManagementService tenantService)
    {
        _tenantService = tenantService;
    }

    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-login")]
    [ProducesResponseType(typeof(ApiResponse<TenantRegisterResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<TenantRegisterResponse>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Register([FromBody] TenantRegisterRequest request, CancellationToken ct)
    {
        var result = await _tenantService.RegisterTenantAsync(request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<TenantRegisterResponse>.Fail(result.Errors.FirstOrDefault() ?? "Đăng ký công ty thất bại."));

        return Ok(ApiResponse<TenantRegisterResponse>.Ok(result.Value!, "Khởi tạo không gian làm việc doanh nghiệp thành công."));
    }
}
