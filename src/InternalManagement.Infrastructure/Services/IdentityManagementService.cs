using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Identity.DTOs;
using InternalManagement.Application.Features.Identity.Services;
using InternalManagement.Application.Features.Saas.DTOs;
using InternalManagement.Application.Features.Saas.Services;
using InternalManagement.Domain.Entities.Identity;

namespace InternalManagement.Infrastructure.Services;

public sealed class IdentityManagementService : IIdentityManagementService
{
    private readonly IApplicationDbContext _db;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ICurrentUserService _currentUser;
    private readonly ITenantQuotaService? _quotaService;
    private readonly ITransactionalEmailService? _emailService;

    public IdentityManagementService(
        IApplicationDbContext db,
        IPasswordHasher passwordHasher,
        ICurrentUserService currentUser,
        ITenantQuotaService? quotaService = null,
        ITransactionalEmailService? emailService = null)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _currentUser = currentUser;
        _quotaService = quotaService;
        _emailService = emailService;
    }

    public async Task<Result<PaginatedResult<UserManagementItemDto>>> GetUsersAsync(
        string? search,
        Guid? roleId,
        bool? isActive,
        int pageIndex,
        int pageSize,
        CancellationToken ct = default)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        if (companyId == Guid.Empty)
            return Result<PaginatedResult<UserManagementItemDto>>.Failure("Không xác định được công ty hiện tại.");

        pageIndex = Math.Max(1, pageIndex);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = _db.Users
            .AsNoTracking()
            .Where(u => u.CompanyId == companyId && !u.IsDeleted)
            .Include(u => u.DefaultBusinessUnit)
            .Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
            .AsSplitQuery()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(u =>
                u.Username.ToLower().Contains(term) ||
                u.Email.ToLower().Contains(term) ||
                u.FullName.ToLower().Contains(term) ||
                (u.PhoneNumber != null && u.PhoneNumber.ToLower().Contains(term)));
        }

        if (roleId.HasValue && roleId.Value != Guid.Empty)
        {
            query = query.Where(u => u.UserRoles.Any(ur => ur.RoleId == roleId.Value));
        }

        if (isActive.HasValue)
        {
            query = query.Where(u => u.IsActive == isActive.Value);
        }

        var total = await query.CountAsync(ct);
        var users = await query
            .OrderByDescending(u => u.IsActive)
            .ThenBy(u => u.Username)
            .Skip((pageIndex - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var userIds = users.Select(u => u.Id).ToList();
        var employeeLinks = await _db.Employees
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId && !e.IsDeleted && e.UserId.HasValue && userIds.Contains(e.UserId.Value))
            .Select(e => new { UserId = e.UserId!.Value, e.Id, e.EmployeeCode, e.FullName })
            .ToListAsync(ct);
        var empByUserId = employeeLinks.ToDictionary(x => x.UserId);

        var items = users.Select(u =>
        {
            empByUserId.TryGetValue(u.Id, out var emp);
            return ToUserDto(u, emp?.Id, emp?.EmployeeCode, emp?.FullName);
        }).ToList();

        return Result<PaginatedResult<UserManagementItemDto>>.Success(
            new PaginatedResult<UserManagementItemDto>(items, total, pageIndex, pageSize));
    }

    public async Task<Result<CreateUserResponse>> CreateUserAsync(
        CreateUserRequest request,
        CancellationToken ct = default)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        if (companyId == Guid.Empty)
            return Result<CreateUserResponse>.Failure("Không xác định được công ty hiện tại.");

        if (_quotaService is not null)
            await _quotaService.EnsureWithinQuotaAsync(companyId, QuotaResource.Users, ct: ct);

        var username = request.Username?.Trim() ?? string.Empty;
        var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        var fullName = request.FullName?.Trim() ?? string.Empty;

        if (username.Length is < 3 or > 64 || !Regex.IsMatch(username, @"^[a-zA-Z0-9._-]+$"))
            return Result<CreateUserResponse>.Failure("Tên đăng nhập phải từ 3–64 ký tự và chỉ gồm chữ, số, dấu chấm, gạch dưới hoặc gạch nối.");
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@') || email.Length > 200)
            return Result<CreateUserResponse>.Failure("Email tài khoản không hợp lệ.");
        if (string.IsNullOrWhiteSpace(fullName) || fullName.Length > 200)
            return Result<CreateUserResponse>.Failure("Họ và tên không được để trống.");

        var usernameLower = username.ToLowerInvariant();
        if (await _db.Users.IgnoreQueryFilters().AnyAsync(u => u.Username.ToLower() == usernameLower, ct))
            return Result<CreateUserResponse>.Failure($"Tên đăng nhập '{username}' đã tồn tại trong hệ thống.");
        if (await _db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email.ToLower() == email, ct))
            return Result<CreateUserResponse>.Failure($"Email '{email}' đã được sử dụng cho một tài khoản khác.");

        var rawPassword = string.IsNullOrWhiteSpace(request.Password)
            ? GenerateStrongTemporaryPassword()
            : request.Password;
        var passwordError = ValidatePassword(rawPassword);
        if (passwordError is not null)
            return Result<CreateUserResponse>.Failure(passwordError);

        if (request.DefaultBusinessUnitId.HasValue)
        {
            var buExists = await _db.BusinessUnits.AsNoTracking()
                .AnyAsync(b => b.Id == request.DefaultBusinessUnitId.Value && b.CompanyId == companyId && b.IsActive, ct);
            if (!buExists)
                return Result<CreateUserResponse>.Failure("Đơn vị kinh doanh mặc định không hợp lệ.");
        }

        var requestedRoleIds = (request.RoleIds ?? Array.Empty<Guid>()).Distinct().ToList();
        if (requestedRoleIds.Count == 0)
            return Result<CreateUserResponse>.Failure("Vui lòng gán ít nhất một vai trò cho tài khoản.");

        var roles = await _db.Roles
            .Where(r => r.CompanyId == companyId && requestedRoleIds.Contains(r.Id))
            .ToListAsync(ct);
        if (roles.Count != requestedRoleIds.Count)
            return Result<CreateUserResponse>.Failure("Một hoặc nhiều vai trò được chọn không hợp lệ.");

        Domain.Entities.HrPayroll.Employee? employeeToLink = null;
        if (request.EmployeeId.HasValue && request.EmployeeId.Value != Guid.Empty)
        {
            employeeToLink = await _db.Employees
                .FirstOrDefaultAsync(e => e.Id == request.EmployeeId.Value && e.CompanyId == companyId && !e.IsDeleted, ct);
            if (employeeToLink is null)
                return Result<CreateUserResponse>.Failure("Không tìm thấy hồ sơ nhân sự để liên kết.");
            if (employeeToLink.UserId.HasValue)
                return Result<CreateUserResponse>.Failure($"Nhân sự '{employeeToLink.FullName}' đã được liên kết với một tài khoản khác.");
        }

        var user = new User
        {
            CompanyId = companyId,
            DefaultBusinessUnitId = request.DefaultBusinessUnitId,
            Username = username,
            Email = email,
            FullName = fullName,
            PhoneNumber = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim(),
            PasswordHash = _passwordHasher.HashPassword(rawPassword),
            IsActive = true,
            MustChangePassword = request.MustChangePassword
        };

        foreach (var role in roles)
        {
            user.UserRoles.Add(new UserRole { User = user, RoleId = role.Id, Role = role });
        }

        _db.Users.Add(user);
        if (employeeToLink is not null)
        {
            employeeToLink.UserId = user.Id;
        }

        WriteAuditLog(companyId, "UserCreated", "User", user.Id.ToString(), null, new
        {
            user.Username,
            user.Email,
            user.FullName,
            Roles = roles.Select(r => r.Code).ToArray(),
            EmployeeId = employeeToLink?.Id,
            user.MustChangePassword
        });

        await _db.SaveChangesAsync(ct);

        var saved = await LoadUserDtoByIdAsync(companyId, user.Id, ct);
        return Result<CreateUserResponse>.Success(new CreateUserResponse(saved!, rawPassword));
    }

    public async Task<Result<UserManagementItemDto>> UpdateUserAsync(
        Guid userId,
        UpdateUserRequest request,
        CancellationToken ct = default)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        var user = await _db.Users
            .Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Id == userId && u.CompanyId == companyId && !u.IsDeleted, ct);
        if (user is null)
            return Result<UserManagementItemDto>.Failure("Không tìm thấy tài khoản người dùng.");

        var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        var fullName = request.FullName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@') || email.Length > 200)
            return Result<UserManagementItemDto>.Failure("Email tài khoản không hợp lệ.");
        if (string.IsNullOrWhiteSpace(fullName) || fullName.Length > 200)
            return Result<UserManagementItemDto>.Failure("Họ và tên không được để trống.");

        if (await _db.Users.IgnoreQueryFilters().AnyAsync(u => u.Id != userId && u.Email.ToLower() == email, ct))
            return Result<UserManagementItemDto>.Failure($"Email '{email}' đã được sử dụng cho một tài khoản khác.");

        if (request.DefaultBusinessUnitId.HasValue)
        {
            var buExists = await _db.BusinessUnits.AsNoTracking()
                .AnyAsync(b => b.Id == request.DefaultBusinessUnitId.Value && b.CompanyId == companyId && b.IsActive, ct);
            if (!buExists)
                return Result<UserManagementItemDto>.Failure("Đơn vị kinh doanh mặc định không hợp lệ.");
        }

        var requestedRoleIds = (request.RoleIds ?? Array.Empty<Guid>()).Distinct().ToList();
        if (requestedRoleIds.Count == 0)
            return Result<UserManagementItemDto>.Failure("Tài khoản phải có ít nhất một vai trò.");

        var roles = await _db.Roles
            .Where(r => r.CompanyId == companyId && requestedRoleIds.Contains(r.Id))
            .ToListAsync(ct);
        if (roles.Count != requestedRoleIds.Count)
            return Result<UserManagementItemDto>.Failure("Một hoặc nhiều vai trò được chọn không hợp lệ.");

        // Guard against stripping SuperAdmin from the last active SuperAdmin in the company
        var wasSuperAdmin = user.UserRoles.Any(ur => string.Equals(ur.Role.Code, "SuperAdmin", StringComparison.OrdinalIgnoreCase));
        var willBeSuperAdmin = roles.Any(r => string.Equals(r.Code, "SuperAdmin", StringComparison.OrdinalIgnoreCase));
        if (wasSuperAdmin && !willBeSuperAdmin)
        {
            var otherActiveSuperAdmins = await _db.Users
                .AsNoTracking()
                .CountAsync(u => u.CompanyId == companyId && !u.IsDeleted && u.IsActive && u.Id != user.Id
                    && u.UserRoles.Any(ur => ur.Role.Code == "SuperAdmin"), ct);
            if (otherActiveSuperAdmins == 0)
                return Result<UserManagementItemDto>.Failure("Không thể gỡ vai trò SuperAdmin khỏi quản trị viên tổng cuối cùng của công ty.");
        }

        var oldSnapshot = new
        {
            user.Email,
            user.FullName,
            user.PhoneNumber,
            user.DefaultBusinessUnitId,
            Roles = user.UserRoles.Select(ur => ur.Role.Code).ToArray()
        };

        user.Email = email;
        user.FullName = fullName;
        user.PhoneNumber = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim();
        user.DefaultBusinessUnitId = request.DefaultBusinessUnitId;

        var existingRoles = user.UserRoles.ToList();
        foreach (var ur in existingRoles.Where(x => !requestedRoleIds.Contains(x.RoleId)))
            _db.UserRoles.Remove(ur);
        foreach (var role in roles.Where(r => existingRoles.All(x => x.RoleId != r.Id)))
            _db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id });

        // Update linked employee cleanly
        var currentlyLinkedEmployees = await _db.Employees
            .Where(e => e.CompanyId == companyId && !e.IsDeleted && e.UserId == user.Id)
            .ToListAsync(ct);
        if (request.EmployeeId.HasValue && request.EmployeeId.Value != Guid.Empty)
        {
            var targetEmployee = await _db.Employees
                .FirstOrDefaultAsync(e => e.Id == request.EmployeeId.Value && e.CompanyId == companyId && !e.IsDeleted, ct);
            if (targetEmployee is null)
                return Result<UserManagementItemDto>.Failure("Không tìm thấy hồ sơ nhân sự để liên kết.");
            if (targetEmployee.UserId.HasValue && targetEmployee.UserId.Value != user.Id)
                return Result<UserManagementItemDto>.Failure($"Nhân sự '{targetEmployee.FullName}' đã được liên kết với tài khoản khác.");

            foreach (var oldEmp in currentlyLinkedEmployees.Where(e => e.Id != targetEmployee.Id))
                oldEmp.UserId = null;
            targetEmployee.UserId = user.Id;
        }
        else
        {
            foreach (var oldEmp in currentlyLinkedEmployees)
                oldEmp.UserId = null;
        }

        WriteAuditLog(companyId, "UserUpdated", "User", user.Id.ToString(), oldSnapshot, new
        {
            user.Email,
            user.FullName,
            user.PhoneNumber,
            user.DefaultBusinessUnitId,
            Roles = roles.Select(r => r.Code).ToArray(),
            request.EmployeeId
        });

        await _db.SaveChangesAsync(ct);
        var updated = await LoadUserDtoByIdAsync(companyId, user.Id, ct);
        return Result<UserManagementItemDto>.Success(updated!);
    }

    public async Task<Result<UserManagementItemDto>> ToggleUserActiveAsync(
        Guid userId,
        bool isActive,
        string? ipAddress,
        CancellationToken ct = default)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        if (!isActive && _currentUser.UserId == userId)
            return Result<UserManagementItemDto>.Failure("Không thể tự khóa tài khoản đang đăng nhập.");

        var user = await _db.Users
            .Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Id == userId && u.CompanyId == companyId && !u.IsDeleted, ct);
        if (user is null)
            return Result<UserManagementItemDto>.Failure("Không tìm thấy tài khoản người dùng.");

        if (!isActive && user.UserRoles.Any(ur => string.Equals(ur.Role.Code, "SuperAdmin", StringComparison.OrdinalIgnoreCase)))
        {
            var otherActiveSuperAdmins = await _db.Users
                .AsNoTracking()
                .CountAsync(u => u.CompanyId == companyId && !u.IsDeleted && u.IsActive && u.Id != user.Id
                    && u.UserRoles.Any(ur => ur.Role.Code == "SuperAdmin"), ct);
            if (otherActiveSuperAdmins == 0)
                return Result<UserManagementItemDto>.Failure("Không thể khóa tài khoản SuperAdmin hoạt động cuối cùng của công ty.");
        }

        user.IsActive = isActive;
        if (isActive)
        {
            user.FailedLoginCount = 0;
            user.LastFailedLoginAt = null;
            user.LockoutEndAt = null;
        }
        else
        {
            await RevokeAllRefreshTokensAsync(user.Id, ipAddress ?? "ADMIN_DEACTIVATED", "ADMIN_DEACTIVATED", ct);
        }

        WriteAuditLog(companyId, isActive ? "UserActivated" : "UserDeactivated", "User", user.Id.ToString(), null, new { user.Username, user.IsActive });
        await _db.SaveChangesAsync(ct);

        var updated = await LoadUserDtoByIdAsync(companyId, user.Id, ct);
        return Result<UserManagementItemDto>.Success(updated!);
    }

    public async Task<Result<UserManagementItemDto>> UnlockUserAsync(Guid userId, CancellationToken ct = default)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        var user = await _db.Users
            .FirstOrDefaultAsync(u => u.Id == userId && u.CompanyId == companyId && !u.IsDeleted, ct);
        if (user is null)
            return Result<UserManagementItemDto>.Failure("Không tìm thấy tài khoản người dùng.");

        user.FailedLoginCount = 0;
        user.LastFailedLoginAt = null;
        user.LockoutEndAt = null;

        WriteAuditLog(companyId, "UserUnlocked", "User", user.Id.ToString(), null, new { user.Username });
        await _db.SaveChangesAsync(ct);

        var updated = await LoadUserDtoByIdAsync(companyId, user.Id, ct);
        return Result<UserManagementItemDto>.Success(updated!);
    }

    public async Task<Result<AdminResetPasswordResponse>> AdminResetPasswordAsync(
        Guid userId,
        AdminResetPasswordRequest request,
        string? ipAddress,
        CancellationToken ct = default)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        var user = await _db.Users
            .FirstOrDefaultAsync(u => u.Id == userId && u.CompanyId == companyId && !u.IsDeleted, ct);
        if (user is null)
            return Result<AdminResetPasswordResponse>.Failure("Không tìm thấy tài khoản người dùng.");

        var tempPassword = string.IsNullOrWhiteSpace(request.NewPassword)
            ? GenerateStrongTemporaryPassword()
            : request.NewPassword;
        var passwordError = ValidatePassword(tempPassword);
        if (passwordError is not null)
            return Result<AdminResetPasswordResponse>.Failure(passwordError);

        user.PasswordHash = _passwordHasher.HashPassword(tempPassword);
        user.MustChangePassword = request.MustChangePassword;
        user.FailedLoginCount = 0;
        user.LastFailedLoginAt = null;
        user.LockoutEndAt = null;

        await RevokeAllRefreshTokensAsync(user.Id, ipAddress ?? "ADMIN_PASSWORD_RESET", "ADMIN_PASSWORD_RESET", ct);

        // Mark any pending reset tokens as used
        var now = DateTime.UtcNow;
        var activeResetTokens = await _db.PasswordResetTokens
            .Where(t => t.UserId == user.Id && t.UsedAt == null)
            .ToListAsync(ct);
        foreach (var t in activeResetTokens)
            t.UsedAt = now;

        // Auto-mark pending PasswordResets notifications for this user as read
        var userIdTarget = user.Id.ToString("D");
        var pendingNotifs = await _db.AppNotifications
            .Where(n => n.CompanyId == companyId && !n.IsRead
                && n.TargetType == "PasswordResets" && n.TargetId == userIdTarget)
            .ToListAsync(ct);
        foreach (var notif in pendingNotifs)
        {
            notif.IsRead = true;
            notif.ReadAt = now;
        }

        WriteAuditLog(companyId, "AdminPasswordReset", "User", user.Id.ToString(), null, new
        {
            user.Username,
            request.MustChangePassword,
            request.SendEmail,
            ResetBy = _currentUser.Username
        });

        // Commit the new password hash before emailing credentials to the user.
        await _db.SaveChangesAsync(ct);

        var emailSent = false;
        string? emailDeliveryNote = null;
        if (request.SendEmail)
        {
            if (!EmailAddressHelper.IsDeliverableExternalEmail(user.Email))
            {
                emailDeliveryNote = "Tài khoản đang dùng email nội bộ, không thể gửi email ra ngoài.";
            }
            else if (_emailService is null || !_emailService.IsConfigured)
            {
                emailDeliveryNote = "Máy chủ chưa cấu hình dịch vụ email Brevo.";
            }
            else
            {
                var (subject, html, text) = PasswordResetEmailTemplates.BuildAdminResetPasswordEmail(
                    user.FullName,
                    user.Username,
                    tempPassword,
                    user.MustChangePassword,
                    _currentUser.Username);
                var delivery = await _emailService.SendHtmlAsync(user.Email, user.FullName, subject, html, text, ct);
                emailSent = delivery.Sent;
                emailDeliveryNote = delivery.Sent
                    ? $"Đã gửi thông tin mật khẩu mới tới {EmailAddressHelper.MaskEmail(user.Email)}."
                    : $"Chưa gửi được email ({delivery.Error ?? "lỗi Brevo"}).";
            }
        }

        return Result<AdminResetPasswordResponse>.Success(
            new AdminResetPasswordResponse(
                user.Id,
                user.Username,
                tempPassword,
                user.MustChangePassword,
                emailSent,
                emailDeliveryNote));
    }

    public async Task<Result> DeleteUserAsync(
        Guid userId,
        string? ipAddress,
        CancellationToken ct = default)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        if (_currentUser.UserId == userId)
            return Result.Failure("Không thể tự xóa tài khoản đang đăng nhập.");

        var user = await _db.Users
            .Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Id == userId && u.CompanyId == companyId && !u.IsDeleted, ct);
        if (user is null)
            return Result.Failure("Không tìm thấy tài khoản người dùng.");

        var isSuperAdmin = user.UserRoles.Any(ur => string.Equals(ur.Role.Code, "SuperAdmin", StringComparison.OrdinalIgnoreCase));
        if (isSuperAdmin && user.IsActive)
        {
            var otherActiveSuperAdmins = await _db.Users
                .AsNoTracking()
                .CountAsync(u => u.CompanyId == companyId && !u.IsDeleted && u.IsActive && u.Id != user.Id
                    && u.UserRoles.Any(ur => ur.Role.Code == "SuperAdmin"), ct);
            if (otherActiveSuperAdmins == 0)
                return Result.Failure("Không thể xóa tài khoản SuperAdmin hoạt động cuối cùng của công ty.");
        }

        var now = DateTime.UtcNow;
        var originalUsername = user.Username;
        var originalEmail = user.Email;
        var roleCodes = user.UserRoles.Select(ur => ur.Role.Code).ToArray();

        await RevokeAllRefreshTokensAsync(user.Id, ipAddress ?? "ADMIN_USER_DELETED", "ADMIN_USER_DELETED", ct);

        var activeResetTokens = await _db.PasswordResetTokens
            .Where(t => t.UserId == user.Id && t.UsedAt == null)
            .ToListAsync(ct);
        foreach (var t in activeResetTokens)
            t.UsedAt = now;

        var linkedEmployees = await _db.Employees
            .Where(e => e.CompanyId == companyId && !e.IsDeleted && e.UserId == user.Id)
            .ToListAsync(ct);
        foreach (var emp in linkedEmployees)
            emp.UserId = null;

        foreach (var ur in user.UserRoles.ToList())
            _db.UserRoles.Remove(ur);

        // Soft-delete while freeing original username/email and invalidating credentials so audit trail remains intact
        var suffix = user.Id.ToString("N")[..8];
        user.IsDeleted = true;
        user.DeletedAt = now;
        user.IsActive = false;
        user.TwoFactorEnabled = false;
        user.TwoFactorSecret = null;
        user.TwoFactorPendingSecret = null;
        user.RecoveryCodesHashJson = null;
        user.Username = $"{originalUsername}__deleted_{suffix}";
        user.Email = $"deleted_{suffix}@removed.local";
        user.PasswordHash = _passwordHasher.HashPassword(GenerateStrongTemporaryPassword());

        WriteAuditLog(companyId, "UserDeleted", "User", user.Id.ToString(), new
        {
            Username = originalUsername,
            Email = originalEmail,
            user.FullName,
            Roles = roleCodes
        }, new
        {
            DeletedBy = _currentUser.Username,
            DeletedAtUtc = now
        });

        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<PasswordResetRequestItemDto>>> GetPendingPasswordResetRequestsAsync(CancellationToken ct = default)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        var cutoff = DateTime.UtcNow.AddDays(-30);

        var resetLogs = await _db.AuditLogs
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.CreatedAt >= cutoff
                && (a.Action == "PasswordResetRequested" || a.Action == "AdminPasswordReset" || a.Action == "PasswordResetCompleted"))
            .OrderByDescending(a => a.CreatedAt)
            .Take(200)
            .ToListAsync(ct);

        var resolvedByUser = new Dictionary<Guid, (DateTime ResolvedAt, string Action)>();
        foreach (var log in resetLogs.Where(a => a.Action is "AdminPasswordReset" or "PasswordResetCompleted"))
        {
            if (Guid.TryParse(log.EntityId, out var uid) && !resolvedByUser.ContainsKey(uid))
                resolvedByUser[uid] = (log.CreatedAt, log.Action);
        }

        var items = new List<PasswordResetRequestItemDto>();
        foreach (var log in resetLogs.Where(a => a.Action == "PasswordResetRequested"))
        {
            string usernameOrEmail = string.Empty;
            Guid? matchedUserId = log.UserId;
            string? matchedUsername = null;
            string? fullName = null;
            string? phone = null;
            string? note = null;
            var emailCodeSent = false;

            if (!string.IsNullOrWhiteSpace(log.NewValues))
            {
                try
                {
                    using var doc = JsonDocument.Parse(log.NewValues);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("UsernameOrEmail", out var uoe)) usernameOrEmail = uoe.GetString() ?? string.Empty;
                    if (root.TryGetProperty("MatchedUserId", out var muid) && muid.ValueKind == JsonValueKind.String && Guid.TryParse(muid.GetString(), out var g))
                        matchedUserId = g;
                    if (root.TryGetProperty("MatchedUsername", out var mun)) matchedUsername = mun.GetString();
                    if (root.TryGetProperty("FullName", out var fn)) fullName = fn.GetString();
                    if (root.TryGetProperty("PhoneNumber", out var ph)) phone = ph.GetString();
                    if (root.TryGetProperty("Note", out var nt)) note = nt.GetString();
                    if (root.TryGetProperty("EmailSent", out var es) && es.ValueKind == JsonValueKind.True) emailCodeSent = true;
                }
                catch (JsonException) { }
            }

            string status;
            if (matchedUserId.HasValue
                && resolvedByUser.TryGetValue(matchedUserId.Value, out var resolved)
                && resolved.ResolvedAt >= log.CreatedAt)
            {
                status = string.Equals(resolved.Action, "PasswordResetCompleted", StringComparison.Ordinal)
                    ? "Đã tự đặt lại"
                    : "Đã cấp lại";
            }
            else if (matchedUserId.HasValue)
            {
                status = "Chờ xử lý";
            }
            else
            {
                status = "Không khớp tài khoản";
            }

            items.Add(new PasswordResetRequestItemDto(
                log.Id,
                matchedUserId,
                string.IsNullOrWhiteSpace(usernameOrEmail) ? log.EntityId : usernameOrEmail,
                matchedUsername,
                fullName,
                phone,
                note,
                log.IpAddress,
                log.CreatedAt,
                status,
                emailCodeSent));
        }

        return Result<IReadOnlyList<PasswordResetRequestItemDto>>.Success(items);
    }

    public async Task<Result<IReadOnlyList<RoleItemDto>>> GetRolesAsync(CancellationToken ct = default)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        var roles = await _db.Roles
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId)
            .Include(r => r.UserRoles)
            .Include(r => r.RolePermissions)
                .ThenInclude(rp => rp.Permission)
            .AsSplitQuery()
            .OrderByDescending(r => r.IsSystem)
            .ThenBy(r => r.Name)
            .ToListAsync(ct);

        var dtos = roles.Select(ToRoleDto).ToList();
        return Result<IReadOnlyList<RoleItemDto>>.Success(dtos);
    }

    public async Task<Result<IReadOnlyList<PermissionItemDto>>> GetPermissionsAsync(CancellationToken ct = default)
    {
        var permissions = await _db.Permissions
            .AsNoTracking()
            .OrderBy(p => p.Category)
            .ThenBy(p => p.Code)
            .Select(p => new PermissionItemDto(p.Id, p.Code, p.Name, p.Category))
            .ToListAsync(ct);
        return Result<IReadOnlyList<PermissionItemDto>>.Success(permissions);
    }

    public async Task<Result<RoleItemDto>> CreateRoleAsync(CreateRoleRequest request, CancellationToken ct = default)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        var code = request.Code?.Trim() ?? string.Empty;
        var name = request.Name?.Trim() ?? string.Empty;

        if (code.Length is < 2 or > 64 || !Regex.IsMatch(code, @"^[a-zA-Z0-9_-]+$"))
            return Result<RoleItemDto>.Failure("Mã vai trò phải từ 2–64 ký tự và chỉ gồm chữ, số, gạch dưới hoặc gạch nối.");
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200)
            return Result<RoleItemDto>.Failure("Tên vai trò không được để trống.");

        var codeLower = code.ToLowerInvariant();
        if (await _db.Roles.AnyAsync(r => r.CompanyId == companyId && r.Code.ToLower() == codeLower, ct))
            return Result<RoleItemDto>.Failure($"Mã vai trò '{code}' đã tồn tại.");

        var role = new Role
        {
            CompanyId = companyId,
            Code = code,
            Name = name,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            IsSystem = false
        };

        var permissionIds = (request.PermissionIds ?? Array.Empty<Guid>()).Distinct().ToList();
        if (permissionIds.Count > 0)
        {
            var validPermissions = await _db.Permissions.Where(p => permissionIds.Contains(p.Id)).ToListAsync(ct);
            foreach (var perm in validPermissions)
            {
                role.RolePermissions.Add(new RolePermission { Role = role, PermissionId = perm.Id, Permission = perm });
            }
        }

        _db.Roles.Add(role);
        WriteAuditLog(companyId, "RoleCreated", "Role", role.Id.ToString(), null, new { role.Code, role.Name, PermissionCount = role.RolePermissions.Count });
        await _db.SaveChangesAsync(ct);

        return Result<RoleItemDto>.Success(ToRoleDto(role));
    }

    public async Task<Result<RoleItemDto>> UpdateRoleAsync(Guid roleId, UpdateRoleRequest request, CancellationToken ct = default)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        var role = await _db.Roles
            .Include(r => r.UserRoles)
            .Include(r => r.RolePermissions)
                .ThenInclude(rp => rp.Permission)
            .AsSplitQuery()
            .FirstOrDefaultAsync(r => r.Id == roleId && r.CompanyId == companyId, ct);
        if (role is null)
            return Result<RoleItemDto>.Failure("Không tìm thấy vai trò.");

        var name = request.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200)
            return Result<RoleItemDto>.Failure("Tên vai trò không được để trống.");

        role.Name = name;
        role.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        WriteAuditLog(companyId, "RoleUpdated", "Role", role.Id.ToString(), null, new { role.Code, role.Name, role.Description });
        await _db.SaveChangesAsync(ct);

        return Result<RoleItemDto>.Success(ToRoleDto(role));
    }

    public async Task<Result> DeleteRoleAsync(Guid roleId, CancellationToken ct = default)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        var role = await _db.Roles
            .Include(r => r.UserRoles)
            .Include(r => r.RolePermissions)
            .FirstOrDefaultAsync(r => r.Id == roleId && r.CompanyId == companyId, ct);
        if (role is null)
            return Result.Failure("Không tìm thấy vai trò.");
        if (role.IsSystem)
            return Result.Failure("Không thể xóa vai trò hệ thống mặc định.");
        if (role.UserRoles.Count > 0)
            return Result.Failure($"Không thể xóa vai trò '{role.Name}' vì đang có {role.UserRoles.Count} tài khoản sử dụng. Hãy đổi vai trò của các tài khoản đó trước.");

        _db.RolePermissions.RemoveRange(role.RolePermissions);
        _db.Roles.Remove(role);
        WriteAuditLog(companyId, "RoleDeleted", "Role", role.Id.ToString(), new { role.Code, role.Name }, null);
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result<RoleItemDto>> UpdateRolePermissionsAsync(
        Guid roleId,
        IReadOnlyList<Guid> permissionIds,
        CancellationToken ct = default)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        var role = await _db.Roles
            .Include(r => r.UserRoles)
            .Include(r => r.RolePermissions)
                .ThenInclude(rp => rp.Permission)
            .AsSplitQuery()
            .FirstOrDefaultAsync(r => r.Id == roleId && r.CompanyId == companyId, ct);
        if (role is null)
            return Result<RoleItemDto>.Failure("Không tìm thấy vai trò.");

        if (string.Equals(role.Code, "SuperAdmin", StringComparison.OrdinalIgnoreCase))
            return Result<RoleItemDto>.Failure("Vai trò SuperAdmin luôn giữ toàn quyền hệ thống để đảm bảo không bị khóa quyền quản trị.");

        var distinctIds = (permissionIds ?? Array.Empty<Guid>()).Distinct().ToList();
        var validPermissions = await _db.Permissions
            .Where(p => distinctIds.Contains(p.Id))
            .ToListAsync(ct);

        var oldCodes = role.RolePermissions.Select(rp => rp.Permission.Code).OrderBy(c => c).ToArray();
        var existing = role.RolePermissions.ToList();
        foreach (var rp in existing.Where(x => !distinctIds.Contains(x.PermissionId)))
            _db.RolePermissions.Remove(rp);
        foreach (var perm in validPermissions.Where(p => existing.All(x => x.PermissionId != p.Id)))
            _db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = perm.Id, Permission = perm });

        WriteAuditLog(companyId, "RolePermissionsUpdated", "Role", role.Id.ToString(),
            new { role.Code, Permissions = oldCodes },
            new { role.Code, Permissions = validPermissions.Select(p => p.Code).OrderBy(c => c).ToArray() });

        await _db.SaveChangesAsync(ct);

        var reloaded = await _db.Roles
            .AsNoTracking()
            .Include(r => r.UserRoles)
            .Include(r => r.RolePermissions)
                .ThenInclude(rp => rp.Permission)
            .AsSplitQuery()
            .FirstAsync(r => r.Id == roleId, ct);

        return Result<RoleItemDto>.Success(ToRoleDto(reloaded));
    }

    private async Task<Guid> ResolveCompanyIdAsync(CancellationToken ct)
    {
        if (_currentUser.CompanyId.HasValue && _currentUser.CompanyId.Value != Guid.Empty)
            return _currentUser.CompanyId.Value;
        return await _db.Companies.AsNoTracking().Select(c => c.Id).FirstOrDefaultAsync(ct);
    }

    private async Task<UserManagementItemDto?> LoadUserDtoByIdAsync(Guid companyId, Guid userId, CancellationToken ct)
    {
        var user = await _db.Users
            .AsNoTracking()
            .Include(u => u.DefaultBusinessUnit)
            .Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
            .AsSplitQuery()
            .FirstOrDefaultAsync(u => u.Id == userId && u.CompanyId == companyId && !u.IsDeleted, ct);
        if (user is null) return null;

        var emp = await _db.Employees
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId && !e.IsDeleted && e.UserId == user.Id)
            .Select(e => new { e.Id, e.EmployeeCode, e.FullName })
            .FirstOrDefaultAsync(ct);

        return ToUserDto(user, emp?.Id, emp?.EmployeeCode, emp?.FullName);
    }

    private async Task RevokeAllRefreshTokensAsync(Guid userId, string revokedByIp, string reason, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var activeTokens = await _db.UserRefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ToListAsync(ct);
        foreach (var token in activeTokens)
        {
            token.RevokedAt = now;
            token.RevokedByIp = revokedByIp;
            token.ReplacedByTokenHash = reason;
        }
    }

    private void WriteAuditLog(Guid companyId, string action, string entityName, string entityId, object? oldValues, object? newValues)
    {
        _db.AuditLogs.Add(new AuditLog
        {
            CompanyId = companyId,
            BusinessUnitId = _currentUser.BusinessUnitId,
            UserId = _currentUser.UserId,
            Action = action,
            EntityName = entityName,
            EntityId = entityId,
            OldValues = oldValues is null ? null : JsonSerializer.Serialize(oldValues),
            NewValues = newValues is null ? null : JsonSerializer.Serialize(newValues),
            CreatedAt = DateTime.UtcNow
        });
    }

    private static UserManagementItemDto ToUserDto(User u, Guid? empId, string? empCode, string? empName)
        => new(
            u.Id,
            u.Username,
            u.Email,
            u.FullName,
            u.PhoneNumber,
            u.IsActive,
            u.MustChangePassword,
            u.DefaultBusinessUnitId,
            u.DefaultBusinessUnit?.Code,
            u.DefaultBusinessUnit?.Name,
            empId,
            empCode,
            empName,
            u.LastLoginAt,
            u.FailedLoginCount,
            u.LockoutEndAt,
            u.CreatedAt,
            u.UserRoles
                .OrderByDescending(ur => ur.Role.IsSystem)
                .ThenBy(ur => ur.Role.Name)
                .Select(ur => new UserRoleSummaryDto(ur.RoleId, ur.Role.Code, ur.Role.Name))
                .ToArray());

    private static RoleItemDto ToRoleDto(Role r)
        => new(
            r.Id,
            r.Code,
            r.Name,
            r.Description,
            r.IsSystem,
            r.UserRoles.Count,
            r.RolePermissions.Select(rp => rp.PermissionId).Distinct().ToArray(),
            r.RolePermissions.Select(rp => rp.Permission.Code).Distinct().OrderBy(c => c).ToArray());

    private static string? ValidatePassword(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 12)
            return "Mật khẩu phải có ít nhất 12 ký tự.";
        if (password.Length > 256)
            return "Mật khẩu không được vượt quá 256 ký tự.";
        if (password != password.Trim())
            return "Mật khẩu không được có khoảng trắng ở đầu hoặc cuối.";
        if (!password.Any(char.IsUpper) || !password.Any(char.IsLower) ||
            !password.Any(char.IsDigit) || !password.Any(ch => !char.IsLetterOrDigit(ch)))
            return "Mật khẩu cần có chữ hoa, chữ thường, số và ký tự đặc biệt.";
        return null;
    }

    private static string GenerateStrongTemporaryPassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnopqrstuvwxyz";
        const string digits = "23456789";
        const string special = "@#$%!&*";
        var all = upper + lower + digits + special;

        var chars = new char[14];
        chars[0] = upper[RandomNumberGenerator.GetInt32(upper.Length)];
        chars[1] = lower[RandomNumberGenerator.GetInt32(lower.Length)];
        chars[2] = digits[RandomNumberGenerator.GetInt32(digits.Length)];
        chars[3] = special[RandomNumberGenerator.GetInt32(special.Length)];
        for (var i = 4; i < chars.Length; i++)
            chars[i] = all[RandomNumberGenerator.GetInt32(all.Length)];

        for (var i = chars.Length - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }

        return new string(chars);
    }
}
