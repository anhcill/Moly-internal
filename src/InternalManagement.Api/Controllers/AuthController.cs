using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Auth.DTOs;
using InternalManagement.Application.Features.Auth.Services;

namespace InternalManagement.Api.Controllers;

[ApiController]
[Route("api/v1/[controller]")]
public class AuthController : BaseApiController
{
    private readonly IAuthService _authService;

    public AuthController(IAuthService authService)
    {
        _authService = authService;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-login")]
    [ProducesResponseType(typeof(ApiResponse<LoginResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<LoginResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<LoginResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        PreventTokenCaching();
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        var userAgent = Request.Headers.UserAgent.ToString();
        var result = await _authService.LoginAsync(request, ipAddress, ct, userAgent);

        if (!result.Succeeded)
        {
            return Unauthorized(ApiResponse<LoginResponse>.Fail("Không thể đăng nhập với thông tin đã cung cấp."));
        }

        return Ok(ApiResponse<LoginResponse>.Ok(
            result.Value!,
            result.Value!.RequiresTwoFactor ? "Vui lòng nhập mã xác thực 2 lớp (2FA)." : "Đăng nhập thành công."));
    }

    [HttpPost("2fa/verify-login")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-login")]
    [ProducesResponseType(typeof(ApiResponse<LoginResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<LoginResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> VerifyTwoFactorLogin([FromBody] VerifyTwoFactorLoginRequest request, CancellationToken ct)
    {
        PreventTokenCaching();
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        var userAgent = Request.Headers.UserAgent.ToString();
        var result = await _authService.VerifyTwoFactorLoginAsync(request, ipAddress, userAgent, ct);

        if (!result.Succeeded)
        {
            return Unauthorized(ApiResponse<LoginResponse>.Fail(result.Errors.FirstOrDefault() ?? "Xác thực 2FA thất bại."));
        }

        return Ok(ApiResponse<LoginResponse>.Ok(result.Value!, "Xác thực 2FA và đăng nhập thành công."));
    }

    [HttpPost("2fa/setup")]
    [Authorize]
    [ProducesResponseType(typeof(ApiResponse<TwoFactorSetupResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetupTwoFactor(CancellationToken ct)
    {
        var result = await _authService.SetupTwoFactorAsync(ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<TwoFactorSetupResponse>.Fail(result.Errors.FirstOrDefault() ?? "Không thể tạo khóa 2FA."));

        return Ok(ApiResponse<TwoFactorSetupResponse>.Ok(result.Value!, "Đã khởi tạo khóa bảo mật 2FA."));
    }

    [HttpPost("2fa/enable")]
    [Authorize]
    [ProducesResponseType(typeof(ApiResponse<TwoFactorEnableResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> EnableTwoFactor([FromBody] VerifyTwoFactorCodeRequest request, CancellationToken ct)
    {
        var result = await _authService.EnableTwoFactorAsync(request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<TwoFactorEnableResponse>.Fail(result.Errors.FirstOrDefault() ?? "Bật 2FA thất bại."));

        return Ok(ApiResponse<TwoFactorEnableResponse>.Ok(result.Value!, "Đã bật xác thực 2 lớp (2FA). Hãy lưu lại 8 mã khôi phục."));
    }

    [HttpPost("2fa/disable")]
    [Authorize]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DisableTwoFactor([FromBody] DisableTwoFactorRequest request, CancellationToken ct)
    {
        var result = await _authService.DisableTwoFactorAsync(request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<string>.Fail(result.Errors.FirstOrDefault() ?? "Tắt 2FA thất bại."));

        return Ok(ApiResponse<string>.Ok("Đã tắt xác thực 2 lớp (2FA).", "Đã tắt xác thực 2 lớp (2FA)."));
    }

    [HttpGet("sessions")]
    [Authorize]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ActiveSessionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSessions(CancellationToken ct)
    {
        var result = await _authService.GetActiveSessionsAsync(ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<IReadOnlyList<ActiveSessionDto>>.Fail(result.Errors.FirstOrDefault() ?? "Không tải được danh sách thiết bị."));

        return Ok(ApiResponse<IReadOnlyList<ActiveSessionDto>>.Ok(result.Value!));
    }

    [HttpDelete("sessions/{sessionId:guid}")]
    [Authorize]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RevokeSession(Guid sessionId, CancellationToken ct)
    {
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        var result = await _authService.RevokeSessionAsync(sessionId, ipAddress, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<string>.Fail(result.Errors.FirstOrDefault() ?? "Không thể đăng xuất phiên này."));

        return Ok(ApiResponse<string>.Ok("Đã đăng xuất thiết bị khỏi hệ thống.", "Đã đăng xuất thiết bị khỏi hệ thống."));
    }

    [HttpPost("refresh-token")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-refresh")]
    [ProducesResponseType(typeof(ApiResponse<LoginResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<LoginResponse>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> RefreshToken([FromBody] RefreshTokenRequest request, CancellationToken ct)
    {
        PreventTokenCaching();
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        var userAgent = Request.Headers.UserAgent.ToString();
        var result = await _authService.RefreshTokenAsync(request, ipAddress, ct, userAgent);

        if (!result.Succeeded)
        {
            return BadRequest(ApiResponse<LoginResponse>.Fail(result.Errors.FirstOrDefault() ?? "Không thể cấp lại token."));
        }

        return Ok(ApiResponse<LoginResponse>.Ok(result.Value!, "Cấp lại access token thành công."));
    }

    [HttpPost("logout")]
    [Authorize]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        PreventTokenCaching();
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        var result = await _authService.LogoutAsync(ipAddress, ct);

        if (!result.Succeeded)
        {
            return BadRequest(ApiResponse<string>.Fail(result.Errors.FirstOrDefault() ?? "Đăng xuất thất bại."));
        }

        return Ok(ApiResponse<string>.Ok("Đăng xuất thành công.", "Đăng xuất thành công."));
    }

    private void PreventTokenCaching()
    {
        Response.Headers.CacheControl = "no-store, no-cache, max-age=0";
        Response.Headers.Pragma = "no-cache";
    }

    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType(typeof(ApiResponse<UserDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<UserDto>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetCurrentUser(CancellationToken ct)
    {
        var result = await _authService.GetCurrentUserAsync(ct);

        if (!result.Succeeded)
        {
            return Unauthorized(ApiResponse<UserDto>.Fail(result.Errors.FirstOrDefault() ?? "Không thể lấy thông tin người dùng."));
        }

        return Ok(ApiResponse<UserDto>.Ok(result.Value!, "Lấy thông tin người dùng thành công."));
    }

    [HttpPost("change-password")]
    [Authorize]
    [ProducesResponseType(typeof(ApiResponse<LoginResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<LoginResponse>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken ct)
    {
        PreventTokenCaching();
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        var userAgent = Request.Headers.UserAgent.ToString();
        var result = await _authService.ChangePasswordAsync(request, ipAddress, userAgent, ct);

        if (!result.Succeeded)
        {
            return BadRequest(ApiResponse<LoginResponse>.Fail(result.Errors.FirstOrDefault() ?? "Đổi mật khẩu thất bại."));
        }

        return Ok(ApiResponse<LoginResponse>.Ok(
            result.Value!,
            "Đổi mật khẩu thành công. Phiên hiện tại đã được làm mới an toàn, các thiết bị khác đã bị đăng xuất."));
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-login")]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ForgotPassword([FromBody] PasswordResetRequestDto request, CancellationToken ct)
    {
        PreventTokenCaching();
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        var result = await _authService.RequestPasswordResetAsync(request, ipAddress, ct);

        if (!result.Succeeded || result.Value is null)
        {
            return BadRequest(ApiResponse<string>.Fail(result.Errors.FirstOrDefault() ?? "Yêu cầu cấp lại mật khẩu không hợp lệ."));
        }

        // The anonymous response must not reveal whether the login exists or its destination.
        const string message = "Đã nhận yêu cầu. Nếu tài khoản có email phù hợp, hãy kiểm tra hộp thư và nhập mã. Nếu không nhận được mã, hãy liên hệ quản trị viên.";
        return Ok(ApiResponse<string>.Ok(message, message));
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-login")]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ResetPassword([FromBody] CompletePasswordResetRequest request, CancellationToken ct)
    {
        PreventTokenCaching();
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        var result = await _authService.CompletePasswordResetAsync(request, ipAddress, ct);

        if (!result.Succeeded)
        {
            return BadRequest(ApiResponse<string>.Fail(result.Errors.FirstOrDefault() ?? "Đặt lại mật khẩu thất bại."));
        }

        return Ok(ApiResponse<string>.Ok("Đặt lại mật khẩu thành công.", "Đặt lại mật khẩu thành công. Bạn có thể đăng nhập bằng mật khẩu mới."));
    }
}
