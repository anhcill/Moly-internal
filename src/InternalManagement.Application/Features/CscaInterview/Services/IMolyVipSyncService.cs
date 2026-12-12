using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.CscaInterview.DTOs;

namespace InternalManagement.Application.Features.CscaInterview.Services;

public interface IMolyVipSyncService
{
    Task<MolyVipCatalogDto> GetCatalogAndSyncSubjectsAsync(CancellationToken ct = default);
    Task<MolyVipLiveStudentsResponseDto> GetLiveStudentsWorkspaceAsync(MolyVipLiveStudentsQuery query, CancellationToken ct = default);
    Task<Result<MolyVipClassOverviewDto>> UpdateClassMolySubjectAsync(Guid classId, string? molySubjectCode, CancellationToken ct = default);
    Task<AutoMapSubjectsResultDto> AutoMapMissingClassSubjectsAsync(CancellationToken ct = default);
    Task<Result<GrantMolyVipResponseDto>> GrantVipAsync(GrantMolyVipRequest request, CancellationToken ct = default);
    Task<Result<RevokeMolyVipResponseDto>> RevokeVipAsync(RevokeMolyVipRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<MolyVipGrantLogDto>> GetGrantHistoryAsync(string? search, int limit = 100, CancellationToken ct = default);
}
