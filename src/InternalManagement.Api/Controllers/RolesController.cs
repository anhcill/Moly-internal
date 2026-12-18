using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Identity.DTOs;
using InternalManagement.Application.Features.Identity.Services;

namespace InternalManagement.Api.Controllers;

[ApiController]
[Route("api/v1/roles")]
[Authorize]
public sealed class RolesController : BaseApiController
{
    private readonly IIdentityManagementService _identityService;

    public RolesController(IIdentityManagementService identityService)
        => _identityService = identityService;

    [HttpGet]
    [HasPermission(Permissions.RolesView)]
    public async Task<IActionResult> GetRoles(CancellationToken ct = default)
    {
        var result = await _identityService.GetRolesAsync(ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<IReadOnlyList<RoleItemDto>>.Fail(result.Errors.FirstOrDefault() ?? "Không tải được danh sách vai trò."));
        return Ok(ApiResponse<IReadOnlyList<RoleItemDto>>.Ok(result.Value!, "Lấy danh sách vai trò thành công."));
    }

    [HttpGet("permissions")]
    [HasPermission(Permissions.RolesView)]
    public async Task<IActionResult> GetPermissions(CancellationToken ct = default)
    {
        var result = await _identityService.GetPermissionsAsync(ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<IReadOnlyList<PermissionItemDto>>.Fail(result.Errors.FirstOrDefault() ?? "Không tải được danh sách quyền."));
        return Ok(ApiResponse<IReadOnlyList<PermissionItemDto>>.Ok(result.Value!, "Lấy danh sách quyền thành công."));
    }

    [HttpPost]
    [HasPermission(Permissions.RolesManage)]
    public async Task<IActionResult> CreateRole([FromBody] CreateRoleRequest request, CancellationToken ct = default)
    {
        var result = await _identityService.CreateRoleAsync(request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<RoleItemDto>.Fail(result.Errors.FirstOrDefault() ?? "Tạo vai trò thất bại."));
        return Ok(ApiResponse<RoleItemDto>.Ok(result.Value!, "Tạo vai trò mới thành công."));
    }

    [HttpPut("{id:guid}")]
    [HasPermission(Permissions.RolesManage)]
    public async Task<IActionResult> UpdateRole(Guid id, [FromBody] UpdateRoleRequest request, CancellationToken ct = default)
    {
        var result = await _identityService.UpdateRoleAsync(id, request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<RoleItemDto>.Fail(result.Errors.FirstOrDefault() ?? "Cập nhật vai trò thất bại."));
        return Ok(ApiResponse<RoleItemDto>.Ok(result.Value!, "Cập nhật vai trò thành công."));
    }

    [HttpDelete("{id:guid}")]
    [HasPermission(Permissions.RolesManage)]
    public async Task<IActionResult> DeleteRole(Guid id, CancellationToken ct = default)
    {
        var result = await _identityService.DeleteRoleAsync(id, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<string>.Fail(result.Errors.FirstOrDefault() ?? "Xóa vai trò thất bại."));
        return Ok(ApiResponse<string>.Ok("Đã xóa vai trò.", "Đã xóa vai trò."));
    }

    [HttpPut("{id:guid}/permissions")]
    [HasPermission(Permissions.RolesManage)]
    public async Task<IActionResult> UpdatePermissions(Guid id, [FromBody] UpdateRolePermissionsRequest request, CancellationToken ct = default)
    {
        var result = await _identityService.UpdateRolePermissionsAsync(id, request.PermissionIds, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<RoleItemDto>.Fail(result.Errors.FirstOrDefault() ?? "Cập nhật ma trận quyền thất bại."));
        return Ok(ApiResponse<RoleItemDto>.Ok(result.Value!, "Cập nhật ma trận quyền thành công."));
    }
}
