using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Auth.DTOs;

namespace InternalManagement.Application.Features.Auth.Services;

public interface IAuthService
{
    Task<Result<LoginResponse>> LoginAsync(LoginRequest request, string? ipAddress, CancellationToken ct = default, string? userAgent = null);
    Task<Result<LoginResponse>> VerifyTwoFactorLoginAsync(VerifyTwoFactorLoginRequest request, string? ipAddress, string? userAgent = null, CancellationToken ct = default);
    Task<Result<LoginResponse>> RefreshTokenAsync(RefreshTokenRequest request, string? ipAddress, CancellationToken ct = default, string? userAgent = null);
    Task<Result> LogoutAsync(string? ipAddress, CancellationToken ct = default);
    Task<Result<UserDto>> GetCurrentUserAsync(CancellationToken ct = default);
    Task<Result<LoginResponse>> ChangePasswordAsync(ChangePasswordRequest request, string? ipAddress = null, string? userAgent = null, CancellationToken ct = default);
    Task<Result<PasswordResetRequestResult>> RequestPasswordResetAsync(PasswordResetRequestDto request, string? ipAddress, CancellationToken ct = default);
    Task<Result> CompletePasswordResetAsync(CompletePasswordResetRequest request, string? ipAddress, CancellationToken ct = default);

    Task<Result<TwoFactorSetupResponse>> SetupTwoFactorAsync(CancellationToken ct = default);
    Task<Result<TwoFactorEnableResponse>> EnableTwoFactorAsync(VerifyTwoFactorCodeRequest request, CancellationToken ct = default);
    Task<Result> DisableTwoFactorAsync(DisableTwoFactorRequest request, CancellationToken ct = default);

    Task<Result<IReadOnlyList<ActiveSessionDto>>> GetActiveSessionsAsync(CancellationToken ct = default);
    Task<Result> RevokeSessionAsync(Guid sessionId, string? ipAddress, CancellationToken ct = default);
}
