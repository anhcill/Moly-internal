using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Identity.DTOs;
using InternalManagement.Application.Features.Identity.Services;

namespace InternalManagement.Api.Controllers;

[ApiController]
[Route("api/v1/users")]
[Authorize]
public sealed class UsersController : BaseApiController
{
    private readonly IIdentityManagementService _identityService;

    public UsersController(IIdentityManagementService identityService)
        => _identityService = identityService;

    [HttpGet]
    [HasPermission(Permissions.UsersView)]
    public async Task<IActionResult> GetUsers(
        [FromQuery] string? search = null,
        [FromQuery] Guid? roleId = null,
        [FromQuery] bool? isActive = null,
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        var result = await _identityService.GetUsersAsync(search, roleId, isActive, pageIndex, pageSize, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<PaginatedResult<UserManagementItemDto>>.Fail(result.Errors.FirstOrDefault() ?? "Không tải được danh sách tài khoản."));
        return Ok(ApiResponse<PaginatedResult<UserManagementItemDto>>.Ok(result.Value!, "Lấy danh sách tài khoản thành công."));
    }

    [HttpPost]
    [HasPermission(Permissions.UsersManage)]
    public async Task<IActionResult> CreateUser([FromBody] CreateUserRequest request, CancellationToken ct = default)
    {
        var result = await _identityService.CreateUserAsync(request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<CreateUserResponse>.Fail(result.Errors.FirstOrDefault() ?? "Tạo tài khoản thất bại."));
        return Ok(ApiResponse<CreateUserResponse>.Ok(result.Value!, "Tạo tài khoản người dùng thành công."));
    }

    [HttpPut("{id:guid}")]
    [HasPermission(Permissions.UsersManage)]
    public async Task<IActionResult> UpdateUser(Guid id, [FromBody] UpdateUserRequest request, CancellationToken ct = default)
    {
        var result = await _identityService.UpdateUserAsync(id, request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<UserManagementItemDto>.Fail(result.Errors.FirstOrDefault() ?? "Cập nhật tài khoản thất bại."));
        return Ok(ApiResponse<UserManagementItemDto>.Ok(result.Value!, "Cập nhật tài khoản người dùng thành công."));
    }

    [HttpPost("{id:guid}/toggle-active")]
    [HasPermission(Permissions.UsersManage)]
    public async Task<IActionResult> ToggleActive(Guid id, [FromBody] ToggleUserActiveRequest request, CancellationToken ct = default)
    {
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        var result = await _identityService.ToggleUserActiveAsync(id, request.IsActive, ipAddress, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<UserManagementItemDto>.Fail(result.Errors.FirstOrDefault() ?? "Thao tác thất bại."));
        return Ok(ApiResponse<UserManagementItemDto>.Ok(result.Value!, request.IsActive ? "Đã mở khóa tài khoản." : "Đã khóa tài khoản."));
    }

    [HttpPost("{id:guid}/unlock")]
    [HasPermission(Permissions.UsersManage)]
    public async Task<IActionResult> Unlock(Guid id, CancellationToken ct = default)
    {
        var result = await _identityService.UnlockUserAsync(id, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<UserManagementItemDto>.Fail(result.Errors.FirstOrDefault() ?? "Không gỡ khóa được tài khoản."));
        return Ok(ApiResponse<UserManagementItemDto>.Ok(result.Value!, "Đã gỡ khóa đăng nhập tài khoản."));
    }

    [HttpPost("{id:guid}/reset-password")]
    [HasPermission(Permissions.UsersManage)]
    public async Task<IActionResult> AdminResetPassword(Guid id, [FromBody] AdminResetPasswordRequest? request, CancellationToken ct = default)
    {
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        var result = await _identityService.AdminResetPasswordAsync(id, request ?? new AdminResetPasswordRequest(), ipAddress, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<AdminResetPasswordResponse>.Fail(result.Errors.FirstOrDefault() ?? "Cấp lại mật khẩu thất bại."));
        return Ok(ApiResponse<AdminResetPasswordResponse>.Ok(result.Value!, "Đã đặt lại mật khẩu thành công."));
    }

    [HttpDelete("{id:guid}")]
    [HasPermission(Permissions.UsersManage)]
    public async Task<IActionResult> DeleteUser(Guid id, CancellationToken ct = default)
    {
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        var result = await _identityService.DeleteUserAsync(id, ipAddress, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<string>.Fail(result.Errors.FirstOrDefault() ?? "Xóa tài khoản thất bại."));
        return Ok(ApiResponse<string>.Ok("Đã xóa tài khoản thành công.", "Đã xóa tài khoản thành công."));
    }

    [HttpGet("password-reset-requests")]
    [HasPermission(Permissions.UsersView)]
    public async Task<IActionResult> GetPasswordResetRequests(CancellationToken ct = default)
    {
        var result = await _identityService.GetPendingPasswordResetRequestsAsync(ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<IReadOnlyList<PasswordResetRequestItemDto>>.Fail(result.Errors.FirstOrDefault() ?? "Không tải được danh sách yêu cầu."));
        return Ok(ApiResponse<IReadOnlyList<PasswordResetRequestItemDto>>.Ok(result.Value!, "Lấy danh sách yêu cầu cấp lại mật khẩu thành công."));
    }
}
