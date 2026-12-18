using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Tenants.DTOs;
using InternalManagement.Application.Features.Tenants.Services;

namespace InternalManagement.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/company")]
public sealed class CompanyController : BaseApiController
{
    private readonly ITenantManagementService _tenantService;

    public CompanyController(ITenantManagementService tenantService)
    {
        _tenantService = tenantService;
    }

    [HttpGet("settings")]
    [ProducesResponseType(typeof(ApiResponse<CompanySettingsDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
    {
        var result = await _tenantService.GetCompanySettingsAsync(ct);
        if (!result.Succeeded)
            return NotFound(ApiResponse<CompanySettingsDto>.Fail(result.Errors.FirstOrDefault() ?? "Không tìm thấy cấu hình công ty."));

        return Ok(ApiResponse<CompanySettingsDto>.Ok(result.Value!));
    }

    [HttpPut("settings")]
    [Authorize(Policy = Permissions.UsersManage)]
    [ProducesResponseType(typeof(ApiResponse<CompanySettingsDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CompanySettingsDto>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateSettings([FromBody] UpdateCompanySettingsRequest request, CancellationToken ct)
    {
        var result = await _tenantService.UpdateCompanySettingsAsync(request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<CompanySettingsDto>.Fail(result.Errors.FirstOrDefault() ?? "Cập nhật cấu hình công ty thất bại."));

        return Ok(ApiResponse<CompanySettingsDto>.Ok(result.Value!, "Đã lưu cấu hình công ty và phân hệ."));
    }
}
