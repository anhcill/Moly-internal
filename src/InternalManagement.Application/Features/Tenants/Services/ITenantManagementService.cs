using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Tenants.DTOs;

namespace InternalManagement.Application.Features.Tenants.Services;

public interface ITenantManagementService
{
    Task<Result<TenantRegisterResponse>> RegisterTenantAsync(TenantRegisterRequest request, CancellationToken ct = default);
    Task<Result<CompanySettingsDto>> GetCompanySettingsAsync(CancellationToken ct = default);
    Task<Result<CompanySettingsDto>> UpdateCompanySettingsAsync(UpdateCompanySettingsRequest request, CancellationToken ct = default);

    Task<Result<IReadOnlyList<BranchItemDto>>> GetBranchesAsync(CancellationToken ct = default);
    Task<Result<BranchItemDto>> CreateBranchAsync(CreateBranchRequest request, CancellationToken ct = default);
    Task<Result<BranchItemDto>> UpdateBranchAsync(Guid id, UpdateBranchRequest request, CancellationToken ct = default);
    Task<Result> DeleteBranchAsync(Guid id, CancellationToken ct = default);
}
