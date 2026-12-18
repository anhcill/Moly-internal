using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Crm.DTOs;

namespace InternalManagement.Application.Features.Crm.Services;

public interface ICrmLeadService
{
    Task<Result<PaginatedResult<CrmLeadDto>>> GetLeadsAsync(
        string? businessSegment = null,
        string? stage = null,
        string? source = null,
        Guid? assignedEmployeeId = null,
        bool followUpTodayOnly = false,
        string? search = null,
        int pageIndex = 1,
        int pageSize = 80,
        CancellationToken ct = default);

    Task<Result<CrmLeadDetailDto>> GetLeadByIdAsync(Guid id, CancellationToken ct = default);
    Task<Result<CrmLeadDto>> CreateLeadAsync(CreateCrmLeadRequest request, CancellationToken ct = default);
    Task<Result<CrmLeadDto>> UpdateLeadAsync(Guid id, UpdateCrmLeadRequest request, CancellationToken ct = default);
    Task<Result<CrmLeadDto>> UpdateLeadStageAsync(Guid id, UpdateCrmLeadStageRequest request, CancellationToken ct = default);
    Task<Result<bool>> DeleteLeadAsync(Guid id, CancellationToken ct = default);
    Task<Result<CrmLeadActivityDto>> AddActivityAsync(Guid leadId, AddCrmLeadActivityRequest request, CancellationToken ct = default);
    Task<Result<CrmConvertResultDto>> ConvertToCscaStudentAsync(Guid leadId, ConvertLeadToCscaStudentRequest request, CancellationToken ct = default);
    Task<Result<CrmConvertResultDto>> ConvertToSalesOrderAsync(Guid leadId, ConvertLeadToSalesOrderRequest request, CancellationToken ct = default);
    Task<Result<CrmAnalyticsDto>> GetAnalyticsAsync(string? businessSegment = null, int? year = null, CancellationToken ct = default);
}
