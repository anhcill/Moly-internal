namespace InternalManagement.Application.Features.Auth.DTOs;

public record LoginRequest(string Username, string Password);

public record LoginResponse(
    string AccessToken,
    string RefreshToken,
    DateTime ExpiresAt,
    UserDto User,
    bool RequiresTwoFactor = false,
    string? PendingTwoFactorToken = null);

public record RefreshTokenRequest(string RefreshToken);

public record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public record CompletePasswordResetRequest(string Token, string NewPassword);

public record PasswordResetRequestDto(
    string UsernameOrEmail,
    string? FullName,
    string? PhoneNumber,
    string? Note);

public record PasswordResetRequestResult(
    bool EmailSent,
    string? MaskedEmail,
    int ExpiresInMinutes,
    string Message);

public record TwoFactorSetupResponse(
    string SharedKey,
    string FormattedKey,
    string OtpAuthUri);

public record VerifyTwoFactorCodeRequest(string Code);

public record TwoFactorEnableResponse(
    bool Enabled,
    IReadOnlyList<string> RecoveryCodes);

public record VerifyTwoFactorLoginRequest(
    string PendingToken,
    string Code);

public record DisableTwoFactorRequest(
    string CurrentPassword,
    string Code);

public record ActiveSessionDto(
    Guid Id,
    string DeviceName,
    string? IpAddress,
    string? UserAgent,
    DateTime CreatedAt,
    DateTime? LastUsedAt,
    DateTime ExpiresAt);

public record UserDto(
    Guid Id,
    Guid CompanyId,
    string CompanyName,
    Guid? DefaultBusinessUnitId,
    string? DefaultBusinessUnitCode,
    string Username,
    string Email,
    string FullName,
    string? PhoneNumber,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<BusinessUnitDto> AccessibleBusinessUnits,
    bool MustChangePassword = false,
    IReadOnlyList<string>? EnabledModules = null,
    bool TwoFactorEnabled = false);

public record BusinessUnitDto(Guid Id, string Code, string Name);
