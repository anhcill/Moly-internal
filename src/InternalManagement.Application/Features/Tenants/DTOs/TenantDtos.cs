namespace InternalManagement.Application.Features.Tenants.DTOs;

public sealed record TenantRegisterRequest(
    string CompanyCode,
    string CompanyName,
    string? TaxNumber,
    string? Address,
    string OwnerUsername,
    string OwnerEmail,
    string OwnerFullName,
    string? OwnerPhone,
    string OwnerPassword,
    IReadOnlyList<string>? EnabledModules = null);

public sealed record TenantRegisterResponse(
    Guid CompanyId,
    string CompanyCode,
    string CompanyName,
    Guid OwnerUserId,
    string OwnerUsername,
    IReadOnlyList<string> EnabledModules);

public sealed record CompanyModuleDto(
    string ModuleCode,
    string Name,
    string Description,
    bool IsEnabled);

public sealed record CompanySettingsDto(
    Guid CompanyId,
    string Code,
    string Name,
    string BrandName,
    string? TaxNumber,
    string? Address,
    string? PhoneNumber,
    string? Email,
    string? Website,
    string? LogoUrl,
    string PrimaryColor,
    string Timezone,
    string CurrencyCode,
    string? InvoiceFooterNote,
    IReadOnlyList<CompanyModuleDto> Modules);

public sealed record UpdateCompanyModuleItem(string ModuleCode, bool IsEnabled);

public sealed record UpdateCompanySettingsRequest(
    string Name,
    string BrandName,
    string? TaxNumber,
    string? Address,
    string? PhoneNumber,
    string? Email,
    string? Website,
    string? LogoUrl,
    string PrimaryColor,
    string Timezone,
    string CurrencyCode,
    string? InvoiceFooterNote,
    IReadOnlyList<UpdateCompanyModuleItem>? Modules = null);

public sealed record BranchItemDto(
    Guid Id,
    string Code,
    string Name,
    string? Address,
    string? PhoneNumber,
    string? Email,
    string? ManagerName,
    bool IsHeadquarters,
    bool IsActive,
    DateTime CreatedAt);

public sealed record CreateBranchRequest(
    string Code,
    string Name,
    string? Address,
    string? PhoneNumber,
    string? Email,
    string? ManagerName,
    bool IsHeadquarters = false,
    bool IsActive = true);

public sealed record UpdateBranchRequest(
    string Name,
    string? Address,
    string? PhoneNumber,
    string? Email,
    string? ManagerName,
    bool IsHeadquarters,
    bool IsActive);
