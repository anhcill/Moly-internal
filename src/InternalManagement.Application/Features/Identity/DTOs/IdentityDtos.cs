namespace InternalManagement.Application.Features.Identity.DTOs;

public sealed record UserRoleSummaryDto(Guid Id, string Code, string Name);

public sealed record UserManagementItemDto(
    Guid Id,
    string Username,
    string Email,
    string FullName,
    string? PhoneNumber,
    bool IsActive,
    bool MustChangePassword,
    Guid? DefaultBusinessUnitId,
    string? DefaultBusinessUnitCode,
    string? DefaultBusinessUnitName,
    Guid? LinkedEmployeeId,
    string? LinkedEmployeeCode,
    string? LinkedEmployeeName,
    DateTime? LastLoginAt,
    int FailedLoginCount,
    DateTime? LockoutEndAt,
    DateTime CreatedAt,
    IReadOnlyList<UserRoleSummaryDto> Roles);

public sealed record CreateUserRequest(
    string Username,
    string Email,
    string FullName,
    string? PhoneNumber,
    string? Password,
    Guid? DefaultBusinessUnitId,
    IReadOnlyList<Guid> RoleIds,
    Guid? EmployeeId = null,
    bool MustChangePassword = true);

public sealed record CreateUserResponse(
    UserManagementItemDto User,
    string? TemporaryPassword);

public sealed record UpdateUserRequest(
    string Email,
    string FullName,
    string? PhoneNumber,
    Guid? DefaultBusinessUnitId,
    IReadOnlyList<Guid> RoleIds,
    Guid? EmployeeId = null);

public sealed record ToggleUserActiveRequest(bool IsActive);

public sealed record AdminResetPasswordRequest(
    string? NewPassword = null,
    bool MustChangePassword = true,
    bool SendEmail = false);

public sealed record AdminResetPasswordResponse(
    Guid UserId,
    string Username,
    string TemporaryPassword,
    bool MustChangePassword,
    bool EmailSent = false,
    string? EmailDeliveryNote = null);

public sealed record RoleItemDto(
    Guid Id,
    string Code,
    string Name,
    string? Description,
    bool IsSystem,
    int UserCount,
    IReadOnlyList<Guid> PermissionIds,
    IReadOnlyList<string> PermissionCodes);

public sealed record PermissionItemDto(
    Guid Id,
    string Code,
    string Name,
    string Category);

public sealed record CreateRoleRequest(
    string Code,
    string Name,
    string? Description,
    IReadOnlyList<Guid>? PermissionIds = null);

public sealed record UpdateRoleRequest(
    string Name,
    string? Description);

public sealed record UpdateRolePermissionsRequest(IReadOnlyList<Guid> PermissionIds);

public sealed record PasswordResetRequestItemDto(
    Guid AuditLogId,
    Guid? MatchedUserId,
    string UsernameOrEmail,
    string? MatchedUsername,
    string? FullName,
    string? PhoneNumber,
    string? Note,
    string? IpAddress,
    DateTime RequestedAtUtc,
    string Status,
    bool EmailCodeSent = false);
