using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Auth.DTOs;
using InternalManagement.Domain.Entities.Identity;
using InternalManagement.Infrastructure.Security;

namespace InternalManagement.Infrastructure.Services;

public partial class AuthService
{
    public async Task<Result<LoginResponse>> VerifyTwoFactorLoginAsync(
        VerifyTwoFactorLoginRequest request,
        string? ipAddress,
        string? userAgent = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.PendingToken) || string.IsNullOrWhiteSpace(request.Code))
            return Result<LoginResponse>.Failure("Vui lòng nhập đầy đủ mã xác thực 2FA.");

        var masterSecret = GetMasterSecret();
        if (!TotpHelper.TryValidatePendingLoginToken(request.PendingToken, masterSecret, out var userId))
            return Result<LoginResponse>.Failure("Phiên xác thực 2FA đã hết hạn hoặc không hợp lệ. Vui lòng đăng nhập lại.");

        var user = await _context.Users
            .Include(u => u.Company)
            .Include(u => u.DefaultBusinessUnit)
            .Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
                    .ThenInclude(r => r.RolePermissions)
                        .ThenInclude(rp => rp.Permission)
            .AsSplitQuery()
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null || !user.IsActive || !user.TwoFactorEnabled || string.IsNullOrWhiteSpace(user.TwoFactorSecret))
            return Result<LoginResponse>.Failure("Tài khoản không ở trạng thái xác thực 2FA hợp lệ.");

        var plainSecret = TotpHelper.UnprotectSecret(user.TwoFactorSecret, masterSecret);
        var verified = !string.IsNullOrWhiteSpace(plainSecret) && TotpHelper.VerifyCode(plainSecret, request.Code);

        if (!verified)
        {
            verified = TryConsumeRecoveryCode(user, request.Code);
        }

        if (!verified)
            return Result<LoginResponse>.Failure("Mã OTP 6 số hoặc mã khôi phục không chính xác.");

        return await IssueFullLoginSessionAsync(user, ipAddress, userAgent, DateTime.UtcNow, ct);
    }

    public async Task<Result<TwoFactorSetupResponse>> SetupTwoFactorAsync(CancellationToken ct = default)
    {
        var currentUserId = _currentUserService.UserId;
        if (!currentUserId.HasValue)
            return Result<TwoFactorSetupResponse>.Failure("Người dùng chưa được xác thực.");

        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == currentUserId.Value, ct);
        if (user is null)
            return Result<TwoFactorSetupResponse>.Failure("Không tìm thấy tài khoản.");

        var plainSecret = TotpHelper.GenerateBase32Secret();
        user.TwoFactorPendingSecret = TotpHelper.ProtectSecret(plainSecret, GetMasterSecret());
        await _context.SaveChangesAsync(ct);

        var formatted = FormatSharedKey(plainSecret);
        var otpUri = TotpHelper.BuildOtpAuthUri("MOLY ERP", user.Email ?? user.Username, plainSecret);
        return Result<TwoFactorSetupResponse>.Success(new TwoFactorSetupResponse(plainSecret, formatted, otpUri));
    }

    public async Task<Result<TwoFactorEnableResponse>> EnableTwoFactorAsync(VerifyTwoFactorCodeRequest request, CancellationToken ct = default)
    {
        var currentUserId = _currentUserService.UserId;
        if (!currentUserId.HasValue)
            return Result<TwoFactorEnableResponse>.Failure("Người dùng chưa được xác thực.");

        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == currentUserId.Value, ct);
        if (user is null)
            return Result<TwoFactorEnableResponse>.Failure("Không tìm thấy tài khoản.");

        if (string.IsNullOrWhiteSpace(user.TwoFactorPendingSecret))
            return Result<TwoFactorEnableResponse>.Failure("Chưa khởi tạo mã 2FA. Hãy bấm Tạo mã QR trước.");

        var masterSecret = GetMasterSecret();
        var plainSecret = TotpHelper.UnprotectSecret(user.TwoFactorPendingSecret, masterSecret);
        if (string.IsNullOrWhiteSpace(plainSecret) || !TotpHelper.VerifyCode(plainSecret, request.Code))
            return Result<TwoFactorEnableResponse>.Failure("Mã OTP 6 số chưa chính xác. Vui lòng kiểm tra lại đồng hồ trên ứng dụng Authenticator.");

        var recoveryCodes = TotpHelper.GenerateRecoveryCodes(8);
        var hashes = recoveryCodes.Select(TotpHelper.HashRecoveryCode).ToList();

        user.TwoFactorSecret = user.TwoFactorPendingSecret;
        user.TwoFactorPendingSecret = null;
        user.TwoFactorEnabled = true;
        user.RecoveryCodesHashJson = JsonSerializer.Serialize(hashes);

        _context.AuditLogs.Add(new AuditLog
        {
            CompanyId = user.CompanyId,
            UserId = user.Id,
            Action = "Enable2FA",
            EntityName = nameof(User),
            EntityId = user.Id.ToString("D"),
            NewValues = "{\"twoFactorEnabled\":true}"
        });

        await _context.SaveChangesAsync(ct);
        return Result<TwoFactorEnableResponse>.Success(new TwoFactorEnableResponse(true, recoveryCodes));
    }

    public async Task<Result> DisableTwoFactorAsync(DisableTwoFactorRequest request, CancellationToken ct = default)
    {
        var currentUserId = _currentUserService.UserId;
        if (!currentUserId.HasValue)
            return Result.Failure("Người dùng chưa được xác thực.");

        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == currentUserId.Value, ct);
        if (user is null)
            return Result.Failure("Không tìm thấy tài khoản.");

        if (!_passwordHasher.VerifyPassword(request.CurrentPassword ?? string.Empty, user.PasswordHash))
            return Result.Failure("Mật khẩu hiện tại không chính xác.");

        if (user.TwoFactorEnabled && !string.IsNullOrWhiteSpace(user.TwoFactorSecret))
        {
            var plainSecret = TotpHelper.UnprotectSecret(user.TwoFactorSecret, GetMasterSecret());
            var validOtp = !string.IsNullOrWhiteSpace(plainSecret) && TotpHelper.VerifyCode(plainSecret, request.Code);
            if (!validOtp && !TryConsumeRecoveryCode(user, request.Code))
                return Result.Failure("Mã OTP 6 số hoặc mã khôi phục không chính xác.");
        }

        user.TwoFactorEnabled = false;
        user.TwoFactorSecret = null;
        user.TwoFactorPendingSecret = null;
        user.RecoveryCodesHashJson = null;

        _context.AuditLogs.Add(new AuditLog
        {
            CompanyId = user.CompanyId,
            UserId = user.Id,
            Action = "Disable2FA",
            EntityName = nameof(User),
            EntityId = user.Id.ToString("D"),
            NewValues = "{\"twoFactorEnabled\":false}"
        });

        await _context.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<ActiveSessionDto>>> GetActiveSessionsAsync(CancellationToken ct = default)
    {
        var currentUserId = _currentUserService.UserId;
        if (!currentUserId.HasValue)
            return Result<IReadOnlyList<ActiveSessionDto>>.Failure("Người dùng chưa được xác thực.");

        var now = DateTime.UtcNow;
        var sessions = await _context.UserRefreshTokens
            .AsNoTracking()
            .Where(t => t.UserId == currentUserId.Value && t.RevokedAt == null && t.ExpiresAt > now)
            .OrderByDescending(t => t.LastUsedAt ?? t.CreatedAt)
            .Select(t => new ActiveSessionDto(
                t.Id,
                string.IsNullOrWhiteSpace(t.DeviceName) ? "Thiết bị Windows / API" : t.DeviceName,
                t.CreatedByIp,
                t.UserAgent,
                t.CreatedAt,
                t.LastUsedAt,
                t.ExpiresAt))
            .ToListAsync(ct);

        return Result<IReadOnlyList<ActiveSessionDto>>.Success(sessions);
    }

    public async Task<Result> RevokeSessionAsync(Guid sessionId, string? ipAddress, CancellationToken ct = default)
    {
        var currentUserId = _currentUserService.UserId;
        if (!currentUserId.HasValue)
            return Result.Failure("Người dùng chưa được xác thực.");

        var token = await _context.UserRefreshTokens
            .FirstOrDefaultAsync(t => t.Id == sessionId && t.UserId == currentUserId.Value, ct);

        if (token is null)
            return Result.Failure("Không tìm thấy phiên đăng nhập.");

        if (token.RevokedAt is null)
        {
            token.RevokedAt = DateTime.UtcNow;
            token.RevokedByIp = ipAddress;
            await _context.SaveChangesAsync(ct);
        }

        return Result.Success();
    }

    private async Task<Result<LoginResponse>> IssueFullLoginSessionAsync(
        User user,
        string? ipAddress,
        string? userAgent,
        DateTime now,
        CancellationToken ct)
    {
        var roles = user.UserRoles.Select(ur => ur.Role.Code).Distinct().ToList();
        var permissions = user.UserRoles
            .SelectMany(ur => ur.Role.RolePermissions)
            .Select(rp => rp.Permission.Code)
            .Distinct()
            .ToList();

        var (accessToken, accessExpiresAt) = _jwtTokenGenerator.GenerateAccessToken(
            user.Id,
            user.Username,
            user.Email,
            user.CompanyId,
            user.DefaultBusinessUnitId,
            roles,
            permissions);

        var (refreshToken, refreshExpiresAt) = _jwtTokenGenerator.GenerateRefreshToken();

        var userRefreshToken = new UserRefreshToken
        {
            UserId = user.Id,
            TokenHash = HashRefreshToken(refreshToken),
            ExpiresAt = refreshExpiresAt,
            CreatedAt = now,
            LastUsedAt = now,
            DeviceName = InferDeviceName(userAgent),
            UserAgent = Truncate(userAgent, 400),
            CreatedByIp = ipAddress
        };

        _context.UserRefreshTokens.Add(userRefreshToken);
        user.LastLoginAt = now;

        await _context.SaveChangesAsync(ct);

        var userDto = await BuildUserDtoAsync(user, ct, roles, permissions);

        return Result<LoginResponse>.Success(new LoginResponse(
            accessToken,
            refreshToken,
            accessExpiresAt,
            userDto,
            RequiresTwoFactor: false,
            PendingTwoFactorToken: null));
    }

    private async Task<UserDto> BuildUserDtoAsync(
        User user,
        CancellationToken ct,
        List<string>? roles = null,
        List<string>? permissions = null)
    {
        roles ??= user.UserRoles.Select(ur => ur.Role.Code).Distinct().ToList();
        permissions ??= user.UserRoles
            .SelectMany(ur => ur.Role.RolePermissions)
            .Select(rp => rp.Permission.Code)
            .Distinct()
            .ToList();

        var accessibleBus = await _context.BusinessUnits
            .Where(b => b.CompanyId == user.CompanyId && b.IsActive)
            .Select(b => new BusinessUnitDto(b.Id, b.Code, b.Name))
            .ToListAsync(ct);

        var enabledModules = await GetEnabledModulesAsync(user.CompanyId, ct);

        return new UserDto(
            user.Id,
            user.CompanyId,
            user.Company.Name,
            user.DefaultBusinessUnitId,
            user.DefaultBusinessUnit?.Code,
            user.Username,
            user.Email,
            user.FullName,
            user.PhoneNumber,
            roles,
            permissions,
            accessibleBus,
            user.MustChangePassword,
            enabledModules,
            user.TwoFactorEnabled);
    }

    private string GetMasterSecret()
        => _configuration["JwtSettings:Secret"] ?? "MolyInternalFallbackKey-DoNotUseInProd-2026!";

    private static bool TryConsumeRecoveryCode(User user, string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(user.RecoveryCodesHashJson))
            return false;

        try
        {
            var hashes = JsonSerializer.Deserialize<List<string>>(user.RecoveryCodesHashJson) ?? [];
            var targetHash = TotpHelper.HashRecoveryCode(code);
            var idx = hashes.FindIndex(h => string.Equals(h, targetHash, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) return false;

            hashes.RemoveAt(idx);
            user.RecoveryCodesHashJson = JsonSerializer.Serialize(hashes);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string FormatSharedKey(string raw)
    {
        var chunks = Enumerable.Range(0, (raw.Length + 3) / 4)
            .Select(i => raw.Substring(i * 4, Math.Min(4, raw.Length - i * 4)));
        return string.Join(" ", chunks);
    }

    private static string InferDeviceName(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent)) return "MOLY Desktop (Windows)";
        if (userAgent.Contains("MOLY-Desktop", StringComparison.OrdinalIgnoreCase)) return "MOLY Desktop (Windows)";
        if (userAgent.Contains("Edg", StringComparison.OrdinalIgnoreCase)) return "Microsoft Edge";
        if (userAgent.Contains("Chrome", StringComparison.OrdinalIgnoreCase)) return "Google Chrome";
        if (userAgent.Contains("Safari", StringComparison.OrdinalIgnoreCase)) return "Safari";
        if (userAgent.Contains("Firefox", StringComparison.OrdinalIgnoreCase)) return "Mozilla Firefox";
        return userAgent.Length > 48 ? userAgent[..48] : userAgent;
    }

    private static string? Truncate(string? value, int maxLength)
        => string.IsNullOrWhiteSpace(value) ? null : (value.Length <= maxLength ? value.Trim() : value.Trim()[..maxLength]);
}
