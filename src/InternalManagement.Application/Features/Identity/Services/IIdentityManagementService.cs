using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Identity.DTOs;

namespace InternalManagement.Application.Features.Identity.Services;

public interface IIdentityManagementService
{
    Task<Result<PaginatedResult<UserManagementItemDto>>> GetUsersAsync(
        string? search,
        Guid? roleId,
        bool? isActive,
        int pageIndex,
        int pageSize,
        CancellationToken ct = default);

    Task<Result<CreateUserResponse>> CreateUserAsync(
        CreateUserRequest request,
        CancellationToken ct = default);

    Task<Result<UserManagementItemDto>> UpdateUserAsync(
        Guid userId,
        UpdateUserRequest request,
        CancellationToken ct = default);

    Task<Result<UserManagementItemDto>> ToggleUserActiveAsync(
        Guid userId,
        bool isActive,
        string? ipAddress,
        CancellationToken ct = default);

    Task<Result<UserManagementItemDto>> UnlockUserAsync(
        Guid userId,
        CancellationToken ct = default);

    Task<Result<AdminResetPasswordResponse>> AdminResetPasswordAsync(
        Guid userId,
        AdminResetPasswordRequest request,
        string? ipAddress,
        CancellationToken ct = default);

    Task<Result> DeleteUserAsync(
        Guid userId,
        string? ipAddress,
        CancellationToken ct = default);

    Task<Result<IReadOnlyList<PasswordResetRequestItemDto>>> GetPendingPasswordResetRequestsAsync(
        CancellationToken ct = default);

    Task<Result<IReadOnlyList<RoleItemDto>>> GetRolesAsync(CancellationToken ct = default);
    Task<Result<IReadOnlyList<PermissionItemDto>>> GetPermissionsAsync(CancellationToken ct = default);
    Task<Result<RoleItemDto>> CreateRoleAsync(CreateRoleRequest request, CancellationToken ct = default);
    Task<Result<RoleItemDto>> UpdateRoleAsync(Guid roleId, UpdateRoleRequest request, CancellationToken ct = default);
    Task<Result> DeleteRoleAsync(Guid roleId, CancellationToken ct = default);
    Task<Result<RoleItemDto>> UpdateRolePermissionsAsync(Guid roleId, IReadOnlyList<Guid> permissionIds, CancellationToken ct = default);
}
