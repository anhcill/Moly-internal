using System.Net.Http;
using System.Net.Http.Json;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    public sealed record CompanyModuleItem(
        string ModuleCode,
        string Name,
        string Description,
        bool IsEnabled);

    public sealed record CompanySettingsItem(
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
        IReadOnlyList<CompanyModuleItem> Modules);

    public sealed record UpdateCompanyModulePayload(string ModuleCode, bool IsEnabled);

    public sealed record BranchItem(
        Guid Id,
        string Code,
        string Name,
        string? Address,
        string? PhoneNumber,
        string? Email,
        string? ManagerName,
        bool IsHeadquarters,
        bool IsActive,
        DateTime CreatedAt)
    {
        public string RoleLabel => IsHeadquarters ? "Trụ sở chính" : "Chi nhánh";
        public string ContactDisplay => string.Join(" · ", new[] { PhoneNumber, Email }.Where(s => !string.IsNullOrWhiteSpace(s)));
        public string StatusToneKey => IsActive ? "ACTIVE" : "FAILED";
        public string StatusLabel => IsActive ? "Hoạt động" : "Tạm ngưng";
    }

    public async Task<CompanySettingsItem?> GetCompanySettingsAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync("api/v1/company/settings", ct), ct);
        if (!await CheckManagementResponseAsync(response, "Tải cấu hình công ty", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CompanySettingsItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<CompanySettingsItem?> UpdateCompanySettingsAsync(
        string name,
        string brandName,
        string? taxNumber,
        string? address,
        string? phoneNumber,
        string? email,
        string? website,
        string? logoUrl,
        string primaryColor,
        string timezone,
        string currencyCode,
        string? invoiceFooterNote,
        IReadOnlyList<UpdateCompanyModulePayload>? modules = null,
        CancellationToken ct = default)
    {
        var req = new
        {
            Name = name,
            BrandName = brandName,
            TaxNumber = taxNumber,
            Address = address,
            PhoneNumber = phoneNumber,
            Email = email,
            Website = website,
            LogoUrl = logoUrl,
            PrimaryColor = primaryColor,
            Timezone = timezone,
            CurrencyCode = currencyCode,
            InvoiceFooterNote = invoiceFooterNote,
            Modules = modules
        };

        using var response = await SendWithRefreshAsync(() => _httpClient.PutAsJsonAsync("api/v1/company/settings", req, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Lưu cấu hình công ty", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CompanySettingsItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<List<BranchItem>?> GetBranchesAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync("api/v1/branches", ct), ct);
        if (!await CheckManagementResponseAsync(response, "Tải danh sách chi nhánh", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<BranchItem>>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<BranchItem?> CreateBranchAsync(
        string code,
        string name,
        string? address,
        string? phoneNumber,
        string? email,
        string? managerName,
        bool isHeadquarters,
        bool isActive,
        CancellationToken ct = default)
    {
        var req = new
        {
            Code = code,
            Name = name,
            Address = address,
            PhoneNumber = phoneNumber,
            Email = email,
            ManagerName = managerName,
            IsHeadquarters = isHeadquarters,
            IsActive = isActive
        };
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync("api/v1/branches", req, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Tạo chi nhánh mới", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<BranchItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<BranchItem?> UpdateBranchAsync(
        Guid id,
        string name,
        string? address,
        string? phoneNumber,
        string? email,
        string? managerName,
        bool isHeadquarters,
        bool isActive,
        CancellationToken ct = default)
    {
        var req = new
        {
            Name = name,
            Address = address,
            PhoneNumber = phoneNumber,
            Email = email,
            ManagerName = managerName,
            IsHeadquarters = isHeadquarters,
            IsActive = isActive
        };
        using var response = await SendWithRefreshAsync(() => _httpClient.PutAsJsonAsync($"api/v1/branches/{id:D}", req, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Cập nhật chi nhánh", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<BranchItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<bool> DeleteBranchAsync(Guid id, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.DeleteAsync($"api/v1/branches/{id:D}", ct), ct);
        return await CheckManagementResponseAsync(response, "Xóa chi nhánh", ct);
    }
}
