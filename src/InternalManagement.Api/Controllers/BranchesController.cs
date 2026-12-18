using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Tenants.DTOs;
using InternalManagement.Application.Features.Tenants.Services;

namespace InternalManagement.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/branches")]
public sealed class BranchesController : BaseApiController
{
    private readonly ITenantManagementService _tenantService;

    public BranchesController(ITenantManagementService tenantService)
    {
        _tenantService = tenantService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<BranchItemDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var result = await _tenantService.GetBranchesAsync(ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<IReadOnlyList<BranchItemDto>>.Fail(result.Errors.FirstOrDefault() ?? "Không thể tải danh sách chi nhánh."));

        return Ok(ApiResponse<IReadOnlyList<BranchItemDto>>.Ok(result.Value!));
    }

    [HttpPost]
    [Authorize(Policy = Permissions.UsersManage)]
    [ProducesResponseType(typeof(ApiResponse<BranchItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<BranchItemDto>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Create([FromBody] CreateBranchRequest request, CancellationToken ct)
    {
        var result = await _tenantService.CreateBranchAsync(request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<BranchItemDto>.Fail(result.Errors.FirstOrDefault() ?? "Tạo chi nhánh thất bại."));

        return Ok(ApiResponse<BranchItemDto>.Ok(result.Value!, "Đã tạo chi nhánh mới."));
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = Permissions.UsersManage)]
    [ProducesResponseType(typeof(ApiResponse<BranchItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<BranchItemDto>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<BranchItemDto>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateBranchRequest request, CancellationToken ct)
    {
        var result = await _tenantService.UpdateBranchAsync(id, request, ct);
        if (!result.Succeeded)
        {
            var err = result.Errors.FirstOrDefault() ?? "Cập nhật chi nhánh thất bại.";
            if (err.Contains("Không tìm thấy", StringComparison.OrdinalIgnoreCase))
                return NotFound(ApiResponse<BranchItemDto>.Fail(err));
            return BadRequest(ApiResponse<BranchItemDto>.Fail(err));
        }

        return Ok(ApiResponse<BranchItemDto>.Ok(result.Value!, "Đã cập nhật thông tin chi nhánh."));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = Permissions.UsersManage)]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _tenantService.DeleteBranchAsync(id, ct);
        if (!result.Succeeded)
        {
            var err = result.Errors.FirstOrDefault() ?? "Xóa chi nhánh thất bại.";
            if (err.Contains("Không tìm thấy", StringComparison.OrdinalIgnoreCase))
                return NotFound(ApiResponse<string>.Fail(err));
            return BadRequest(ApiResponse<string>.Fail(err));
        }

        return Ok(ApiResponse<string>.Ok("Đã xóa chi nhánh.", "Đã xóa chi nhánh."));
    }
}
