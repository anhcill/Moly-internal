using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Tenants.DTOs;
using InternalManagement.Application.Features.Tenants.Services;
using InternalManagement.Domain.Common;
using InternalManagement.Domain.Entities.Identity;

namespace InternalManagement.Infrastructure.Services;

public sealed partial class TenantManagementService : ITenantManagementService
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly IPasswordHasher _passwordHasher;

    public TenantManagementService(
        IApplicationDbContext context,
        ICurrentUserService currentUserService,
        IPasswordHasher passwordHasher)
    {
        _context = context;
        _currentUserService = currentUserService;
        _passwordHasher = passwordHasher;
    }

    public async Task<Result<TenantRegisterResponse>> RegisterTenantAsync(TenantRegisterRequest request, CancellationToken ct = default)
    {
        var code = (request.CompanyCode ?? string.Empty).Trim().ToUpperInvariant();
        var companyName = (request.CompanyName ?? string.Empty).Trim();
        var ownerUsername = (request.OwnerUsername ?? string.Empty).Trim().ToLowerInvariant();
        var ownerEmail = (request.OwnerEmail ?? string.Empty).Trim().ToLowerInvariant();
        var ownerFullName = (request.OwnerFullName ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(code) || !CompanyCodeRegex().IsMatch(code))
            return Result<TenantRegisterResponse>.Failure("Mã công ty chỉ được gồm chữ cái, số, dấu gạch ngang/gạch dưới (2–30 ký tự).");
        if (string.IsNullOrWhiteSpace(companyName))
            return Result<TenantRegisterResponse>.Failure("Tên công ty không được để trống.");
        if (string.IsNullOrWhiteSpace(ownerUsername) || ownerUsername.Length < 3)
            return Result<TenantRegisterResponse>.Failure("Tên đăng nhập tài khoản quản trị phải từ 3 ký tự trở lên.");
        if (string.IsNullOrWhiteSpace(ownerEmail) || !ownerEmail.Contains('@'))
            return Result<TenantRegisterResponse>.Failure("Email tài khoản quản trị không hợp lệ.");
        if (string.IsNullOrWhiteSpace(ownerFullName))
            return Result<TenantRegisterResponse>.Failure("Họ tên người quản trị không được để trống.");

        var passwordError = ValidateStrongPassword(request.OwnerPassword);
        if (passwordError is not null)
            return Result<TenantRegisterResponse>.Failure(passwordError);

        var previousBypass = _context.BypassTenantFilter;
        _context.BypassTenantFilter = true;
        try
        {
            if (await _context.Companies.IgnoreQueryFilters().AnyAsync(c => c.Code.ToUpper() == code, ct))
                return Result<TenantRegisterResponse>.Failure($"Mã công ty '{code}' đã tồn tại trên hệ thống.");

            if (await _context.Users.IgnoreQueryFilters().AnyAsync(u => u.Username.ToLower() == ownerUsername, ct))
                return Result<TenantRegisterResponse>.Failure($"Tên đăng nhập '{ownerUsername}' đã được sử dụng.");

            if (await _context.Users.IgnoreQueryFilters().AnyAsync(u => u.Email.ToLower() == ownerEmail, ct))
                return Result<TenantRegisterResponse>.Failure($"Email '{ownerEmail}' đã được đăng ký cho tài khoản khác.");

            // Ensure global permissions catalog exists
            var existingPermCodes = await _context.Permissions.Select(p => p.Code).ToListAsync(ct);
            var missingPerms = Permissions.All
                .Where(p => !existingPermCodes.Contains(p))
                .Select(p =>
                {
                    var parts = p.Split('.');
                    return new Permission
                    {
                        Code = p,
                        Category = parts.Length > 1 ? parts[1] : "General",
                        Name = parts.Length > 2 ? $"{parts[1]} {parts[2]}" : p
                    };
                })
                .ToList();
            if (missingPerms.Count > 0)
            {
                _context.Permissions.AddRange(missingPerms);
                await _context.SaveChangesAsync(ct);
            }

            var allPermissions = await _context.Permissions.ToListAsync(ct);

            var company = new Company
            {
                Code = code,
                Name = companyName,
                TaxNumber = TrimOrNull(request.TaxNumber),
                Address = TrimOrNull(request.Address),
                IsActive = true
            };
            _context.Companies.Add(company);

            var tenantSetting = new TenantSetting
            {
                CompanyId = company.Id,
                BrandName = companyName,
                PrimaryColor = "#4F46E5",
                Timezone = "Asia/Ho_Chi_Minh",
                CurrencyCode = "VND",
                PhoneNumber = TrimOrNull(request.OwnerPhone),
                Email = ownerEmail
            };
            _context.TenantSettings.Add(tenantSetting);

            var requestedSet = request.EnabledModules is { Count: > 0 }
                ? new HashSet<string>(request.EnabledModules.Select(m => m.Trim().ToUpperInvariant()), StringComparer.OrdinalIgnoreCase)
                : null;

            var enabledModuleCodes = new List<string>();
            foreach (var def in TenantModules.Catalog)
            {
                var enabled = requestedSet is null ? def.DefaultEnabled : requestedSet.Contains(def.Code);
                _context.CompanyModules.Add(new CompanyModule
                {
                    CompanyId = company.Id,
                    ModuleCode = def.Code,
                    IsEnabled = enabled
                });
                if (enabled)
                    enabledModuleCodes.Add(def.Code);
            }

            var hqBu = new BusinessUnit
            {
                CompanyId = company.Id,
                Code = "HQ",
                Name = $"{companyName} — Trụ sở chính",
                Description = "Đơn vị vận hành chung toàn công ty",
                IsActive = true
            };
            var edtechBu = new BusinessUnit
            {
                CompanyId = company.Id,
                Code = "EDTECH",
                Name = "Công nghệ - Giáo dục",
                Description = "Khối đào tạo, khóa học & CSCA",
                IsActive = true
            };
            var fashionBu = new BusinessUnit
            {
                CompanyId = company.Id,
                Code = "FASHION",
                Name = "Thời trang & Bán lẻ",
                Description = "Khối sản phẩm, kho vận & bán lẻ",
                IsActive = true
            };
            _context.BusinessUnits.AddRange(hqBu, edtechBu, fashionBu);

            var hqBranch = new Branch
            {
                CompanyId = company.Id,
                Code = "HQ",
                Name = "Trụ sở chính",
                Address = TrimOrNull(request.Address),
                PhoneNumber = TrimOrNull(request.OwnerPhone),
                Email = ownerEmail,
                ManagerName = ownerFullName,
                IsHeadquarters = true,
                IsActive = true
            };
            _context.Branches.Add(hqBranch);

            var defaultDepts = new[]
            {
                new Department { CompanyId = company.Id, Code = "BOD", Name = "Ban Giám Đốc" },
                new Department { CompanyId = company.Id, Code = "HR", Name = "Phòng Nhân Sự" },
                new Department { CompanyId = company.Id, Code = "ACC", Name = "Phòng Kế Toán & Tài Chính" },
                new Department { CompanyId = company.Id, Code = "OPS", Name = "Phòng Vận Hành" }
            };
            _context.Departments.AddRange(defaultDepts);

            // Standard roles for new tenant
            var superAdminRole = new Role
            {
                CompanyId = company.Id,
                Code = "SuperAdmin",
                Name = "Admin Tổng",
                Description = "Toàn quyền điều hành doanh nghiệp",
                IsSystem = true
            };
            var systemAdminRole = new Role
            {
                CompanyId = company.Id,
                Code = "SystemAdmin",
                Name = "Quản Trị Hệ Thống",
                Description = "Quản trị tài khoản, vai trò và cấu hình công ty",
                IsSystem = true
            };
            var hrRole = new Role
            {
                CompanyId = company.Id,
                Code = "HrStaff",
                Name = "Chuyên Viên Nhân Sự",
                Description = "Quản lý nhân sự, chấm công và bảng lương",
                IsSystem = false
            };
            var financeRole = new Role
            {
                CompanyId = company.Id,
                Code = "FinanceManager",
                Name = "Kế Toán & Tài Chính",
                Description = "Quản lý thu chi, sổ quỹ và báo cáo tài chính",
                IsSystem = false
            };
            _context.Roles.AddRange(superAdminRole, systemAdminRole, hrRole, financeRole);

            foreach (var perm in allPermissions)
            {
                superAdminRole.RolePermissions.Add(new RolePermission { Role = superAdminRole, PermissionId = perm.Id });

                if (perm.Code is Permissions.UsersView or Permissions.UsersManage or Permissions.RolesView or Permissions.RolesManage
                    or Permissions.AuditLogsView or Permissions.SystemSyncView or Permissions.SystemSyncTrigger)
                {
                    systemAdminRole.RolePermissions.Add(new RolePermission { Role = systemAdminRole, PermissionId = perm.Id });
                }

                if (perm.Code is Permissions.EmployeesView or Permissions.EmployeesManage or Permissions.AttendanceImport
                    or Permissions.PayrollViewAll or Permissions.PayrollCalculate or Permissions.PayrollViewPersonal)
                {
                    hrRole.RolePermissions.Add(new RolePermission { Role = hrRole, PermissionId = perm.Id });
                }

                if (perm.Code.StartsWith("Permissions.Finance", StringComparison.OrdinalIgnoreCase)
                    || perm.Code == Permissions.PaymentsView)
                {
                    financeRole.RolePermissions.Add(new RolePermission { Role = financeRole, PermissionId = perm.Id });
                }
            }

            var owner = new User
            {
                CompanyId = company.Id,
                DefaultBusinessUnitId = hqBu.Id,
                Username = ownerUsername,
                Email = ownerEmail,
                FullName = ownerFullName,
                PhoneNumber = TrimOrNull(request.OwnerPhone),
                PasswordHash = _passwordHasher.HashPassword(request.OwnerPassword),
                IsActive = true,
                MustChangePassword = false
            };
            owner.UserRoles.Add(new UserRole { User = owner, Role = superAdminRole });
            _context.Users.Add(owner);

            var starterPlan = await _context.SaasPlans.FirstOrDefaultAsync(p => p.Code == "STARTER", ct)
                ?? await _context.SaasPlans.OrderBy(p => p.SortOrder).FirstOrDefaultAsync(ct);
            if (starterPlan is not null)
            {
                _context.TenantSubscriptions.Add(new InternalManagement.Domain.Entities.Saas.TenantSubscription
                {
                    CompanyId = company.Id,
                    PlanId = starterPlan.Id,
                    BillingCycle = "Monthly",
                    Status = "Trialing",
                    TrialEndsAt = DateTime.UtcNow.AddDays(14),
                    CurrentPeriodStart = DateTime.UtcNow,
                    CurrentPeriodEnd = DateTime.UtcNow.AddDays(14),
                    AutoRenew = true,
                    Notes = "Gói dùng thử 14 ngày tự động khi đăng ký doanh nghiệp mới"
                });
            }

            _context.AuditLogs.Add(new AuditLog
            {
                CompanyId = company.Id,
                UserId = owner.Id,
                Action = "TenantRegister",
                EntityName = nameof(Company),
                EntityId = company.Id.ToString("D"),
                NewValues = JsonSerializer.Serialize(new { company.Code, company.Name, owner.Username, EnabledModules = enabledModuleCodes })
            });

            await _context.SaveChangesAsync(ct);

            return Result<TenantRegisterResponse>.Success(new TenantRegisterResponse(
                company.Id,
                company.Code,
                company.Name,
                owner.Id,
                owner.Username,
                enabledModuleCodes));
        }
        finally
        {
            _context.BypassTenantFilter = previousBypass;
        }
    }

    public async Task<Result<CompanySettingsDto>> GetCompanySettingsAsync(CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result<CompanySettingsDto>.Failure("Không xác định được công ty hiện tại.");

        var company = await _context.Companies
            .Include(c => c.TenantSetting)
            .Include(c => c.Modules)
            .FirstOrDefaultAsync(c => c.Id == companyId.Value, ct);

        if (company is null)
            return Result<CompanySettingsDto>.Failure("Không tìm thấy hồ sơ công ty.");

        var changed = false;
        if (company.TenantSetting is null)
        {
            company.TenantSetting = new TenantSetting
            {
                CompanyId = company.Id,
                BrandName = company.Name,
                PrimaryColor = "#4F46E5",
                Timezone = "Asia/Ho_Chi_Minh",
                CurrencyCode = "VND"
            };
            _context.TenantSettings.Add(company.TenantSetting);
            changed = true;
        }

        foreach (var def in TenantModules.Catalog)
        {
            if (!company.Modules.Any(m => string.Equals(m.ModuleCode, def.Code, StringComparison.OrdinalIgnoreCase)))
            {
                var module = new CompanyModule
                {
                    CompanyId = company.Id,
                    ModuleCode = def.Code,
                    IsEnabled = def.DefaultEnabled
                };
                company.Modules.Add(module);
                _context.CompanyModules.Add(module);
                changed = true;
            }
        }

        if (changed)
        {
            try
            {
                await _context.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                if (_context is DbContext dbContext)
                {
                    foreach (var entry in dbContext.ChangeTracker.Entries()
                                 .Where(e => e.State == EntityState.Added &&
                                             (e.Entity is TenantSetting || e.Entity is CompanyModule))
                                 .ToList())
                    {
                        entry.State = EntityState.Detached;
                    }
                }

                company = await _context.Companies
                    .AsNoTracking()
                    .Include(c => c.TenantSetting)
                    .Include(c => c.Modules)
                    .FirstOrDefaultAsync(c => c.Id == companyId.Value, ct) ?? company;
            }
        }

        return Result<CompanySettingsDto>.Success(MapCompanySettings(company));
    }

    public async Task<Result<CompanySettingsDto>> UpdateCompanySettingsAsync(UpdateCompanySettingsRequest request, CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result<CompanySettingsDto>.Failure("Không xác định được công ty hiện tại.");

        var name = (request.Name ?? string.Empty).Trim();
        var brandName = (request.BrandName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name))
            return Result<CompanySettingsDto>.Failure("Tên pháp lý công ty không được để trống.");
        if (string.IsNullOrWhiteSpace(brandName))
            brandName = name;

        var primaryColor = string.IsNullOrWhiteSpace(request.PrimaryColor) ? "#4F46E5" : request.PrimaryColor.Trim();
        if (!HexColorRegex().IsMatch(primaryColor))
            return Result<CompanySettingsDto>.Failure("Mã màu chủ đạo không hợp lệ (ví dụ: #4F46E5).");

        var company = await _context.Companies
            .Include(c => c.TenantSetting)
            .Include(c => c.Modules)
            .FirstOrDefaultAsync(c => c.Id == companyId.Value, ct);

        if (company is null)
            return Result<CompanySettingsDto>.Failure("Không tìm thấy hồ sơ công ty.");

        company.Name = name;
        company.TaxNumber = TrimOrNull(request.TaxNumber);
        company.Address = TrimOrNull(request.Address);

        if (company.TenantSetting is null)
        {
            company.TenantSetting = new TenantSetting { CompanyId = company.Id };
            _context.TenantSettings.Add(company.TenantSetting);
        }

        company.TenantSetting.BrandName = brandName;
        company.TenantSetting.LogoUrl = TrimOrNull(request.LogoUrl);
        company.TenantSetting.PrimaryColor = primaryColor;
        company.TenantSetting.Timezone = string.IsNullOrWhiteSpace(request.Timezone) ? "Asia/Ho_Chi_Minh" : request.Timezone.Trim();
        company.TenantSetting.CurrencyCode = string.IsNullOrWhiteSpace(request.CurrencyCode) ? "VND" : request.CurrencyCode.Trim().ToUpperInvariant();
        company.TenantSetting.PhoneNumber = TrimOrNull(request.PhoneNumber);
        company.TenantSetting.Email = TrimOrNull(request.Email);
        company.TenantSetting.Website = TrimOrNull(request.Website);
        company.TenantSetting.InvoiceFooterNote = TrimOrNull(request.InvoiceFooterNote);

        if (request.Modules is { Count: > 0 })
        {
            foreach (var item in request.Modules)
            {
                var moduleCode = (item.ModuleCode ?? string.Empty).Trim().ToUpperInvariant();
                if (!TenantModules.ValidCodes.Contains(moduleCode))
                    continue;

                var existing = company.Modules.FirstOrDefault(m => string.Equals(m.ModuleCode, moduleCode, StringComparison.OrdinalIgnoreCase));
                if (existing is null)
                {
                    var created = new CompanyModule
                    {
                        CompanyId = company.Id,
                        ModuleCode = moduleCode,
                        IsEnabled = item.IsEnabled
                    };
                    company.Modules.Add(created);
                    _context.CompanyModules.Add(created);
                }
                else
                {
                    existing.IsEnabled = item.IsEnabled;
                }
            }
        }

        _context.AuditLogs.Add(new AuditLog
        {
            CompanyId = company.Id,
            UserId = _currentUserService.UserId,
            Action = "UpdateCompanySettings",
            EntityName = nameof(Company),
            EntityId = company.Id.ToString("D"),
            NewValues = JsonSerializer.Serialize(new
            {
                company.Name,
                company.TaxNumber,
                company.TenantSetting.BrandName,
                company.TenantSetting.PrimaryColor,
                EnabledModules = company.Modules.Where(m => m.IsEnabled).Select(m => m.ModuleCode).ToArray()
            })
        });

        await _context.SaveChangesAsync(ct);

        return Result<CompanySettingsDto>.Success(MapCompanySettings(company));
    }

    public async Task<Result<IReadOnlyList<BranchItemDto>>> GetBranchesAsync(CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result<IReadOnlyList<BranchItemDto>>.Failure("Không xác định được công ty hiện tại.");

        var branches = await _context.Branches
            .AsNoTracking()
            .Where(b => b.CompanyId == companyId.Value)
            .OrderByDescending(b => b.IsHeadquarters)
            .ThenBy(b => b.Code)
            .Select(b => new BranchItemDto(
                b.Id,
                b.Code,
                b.Name,
                b.Address,
                b.PhoneNumber,
                b.Email,
                b.ManagerName,
                b.IsHeadquarters,
                b.IsActive,
                b.CreatedAt))
            .ToListAsync(ct);

        return Result<IReadOnlyList<BranchItemDto>>.Success(branches);
    }

    public async Task<Result<BranchItemDto>> CreateBranchAsync(CreateBranchRequest request, CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result<BranchItemDto>.Failure("Không xác định được công ty hiện tại.");

        var code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
        var name = (request.Name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(code))
            return Result<BranchItemDto>.Failure("Mã chi nhánh không được để trống.");
        if (string.IsNullOrWhiteSpace(name))
            return Result<BranchItemDto>.Failure("Tên chi nhánh không được để trống.");

        if (await _context.Branches.AnyAsync(b => b.CompanyId == companyId.Value && b.Code.ToUpper() == code, ct))
            return Result<BranchItemDto>.Failure($"Mã chi nhánh '{code}' đã tồn tại.");

        if (request.IsHeadquarters)
        {
            var existingHqs = await _context.Branches.Where(b => b.CompanyId == companyId.Value && b.IsHeadquarters).ToListAsync(ct);
            foreach (var hq in existingHqs)
                hq.IsHeadquarters = false;
        }

        var branch = new Branch
        {
            CompanyId = companyId.Value,
            Code = code,
            Name = name,
            Address = TrimOrNull(request.Address),
            PhoneNumber = TrimOrNull(request.PhoneNumber),
            Email = TrimOrNull(request.Email),
            ManagerName = TrimOrNull(request.ManagerName),
            IsHeadquarters = request.IsHeadquarters,
            IsActive = request.IsActive
        };
        _context.Branches.Add(branch);
        await _context.SaveChangesAsync(ct);

        return Result<BranchItemDto>.Success(MapBranch(branch));
    }

    public async Task<Result<BranchItemDto>> UpdateBranchAsync(Guid id, UpdateBranchRequest request, CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result<BranchItemDto>.Failure("Không xác định được công ty hiện tại.");

        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == id && b.CompanyId == companyId.Value, ct);
        if (branch is null)
            return Result<BranchItemDto>.Failure("Không tìm thấy chi nhánh.");

        var name = (request.Name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name))
            return Result<BranchItemDto>.Failure("Tên chi nhánh không được để trống.");

        if (request.IsHeadquarters && !branch.IsHeadquarters)
        {
            var existingHqs = await _context.Branches
                .Where(b => b.CompanyId == companyId.Value && b.Id != id && b.IsHeadquarters)
                .ToListAsync(ct);
            foreach (var hq in existingHqs)
                hq.IsHeadquarters = false;
        }

        branch.Name = name;
        branch.Address = TrimOrNull(request.Address);
        branch.PhoneNumber = TrimOrNull(request.PhoneNumber);
        branch.Email = TrimOrNull(request.Email);
        branch.ManagerName = TrimOrNull(request.ManagerName);
        branch.IsHeadquarters = request.IsHeadquarters;
        branch.IsActive = request.IsActive;

        await _context.SaveChangesAsync(ct);
        return Result<BranchItemDto>.Success(MapBranch(branch));
    }

    public async Task<Result> DeleteBranchAsync(Guid id, CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result.Failure("Không xác định được công ty hiện tại.");

        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == id && b.CompanyId == companyId.Value, ct);
        if (branch is null)
            return Result.Failure("Không tìm thấy chi nhánh.");

        if (branch.IsHeadquarters)
            return Result.Failure("Không thể xóa chi nhánh đang đặt là Trụ sở chính. Hãy chọn chi nhánh khác làm trụ sở chính trước.");

        var linkedEmployees = await _context.Employees.AnyAsync(e => e.BranchId == id, ct);
        if (linkedEmployees)
            return Result.Failure("Không thể xóa chi nhánh đang có nhân sự trực thuộc. Hãy chuyển nhân sự sang chi nhánh khác hoặc tạm ngưng chi nhánh này.");

        _context.Branches.Remove(branch);
        await _context.SaveChangesAsync(ct);
        return Result.Success();
    }

    private static CompanySettingsDto MapCompanySettings(Company company)
    {
        var setting = company.TenantSetting;
        var moduleLookup = company.Modules.ToDictionary(m => m.ModuleCode, m => m.IsEnabled, StringComparer.OrdinalIgnoreCase);

        var modules = TenantModules.Catalog
            .Select(def => new CompanyModuleDto(
                def.Code,
                def.Name,
                def.Description,
                moduleLookup.TryGetValue(def.Code, out var enabled) ? enabled : def.DefaultEnabled))
            .ToList();

        return new CompanySettingsDto(
            company.Id,
            company.Code,
            company.Name,
            string.IsNullOrWhiteSpace(setting?.BrandName) ? company.Name : setting!.BrandName,
            company.TaxNumber,
            company.Address,
            setting?.PhoneNumber,
            setting?.Email,
            setting?.Website,
            setting?.LogoUrl,
            string.IsNullOrWhiteSpace(setting?.PrimaryColor) ? "#4F46E5" : setting!.PrimaryColor,
            string.IsNullOrWhiteSpace(setting?.Timezone) ? "Asia/Ho_Chi_Minh" : setting!.Timezone,
            string.IsNullOrWhiteSpace(setting?.CurrencyCode) ? "VND" : setting!.CurrencyCode,
            setting?.InvoiceFooterNote,
            modules);
    }

    private static BranchItemDto MapBranch(Branch b) => new(
        b.Id,
        b.Code,
        b.Name,
        b.Address,
        b.PhoneNumber,
        b.Email,
        b.ManagerName,
        b.IsHeadquarters,
        b.IsActive,
        b.CreatedAt);

    private static string? TrimOrNull(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? ValidateStrongPassword(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 12)
            return "Mật khẩu phải có tối thiểu 12 ký tự.";
        if (password != password.Trim())
            return "Mật khẩu không được chứa khoảng trắng ở đầu hoặc cuối.";
        if (!password.Any(char.IsUpper) || !password.Any(char.IsLower) || !password.Any(char.IsDigit) || !password.Any(c => !char.IsLetterOrDigit(c)))
            return "Mật khẩu phải gồm chữ HOA, chữ thường, chữ số và ký tự đặc biệt.";
        return null;
    }

    [GeneratedRegex(@"^[A-Z0-9_-]{2,30}$", RegexOptions.Compiled)]
    private static partial Regex CompanyCodeRegex();

    [GeneratedRegex(@"^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled)]
    private static partial Regex HexColorRegex();
}
