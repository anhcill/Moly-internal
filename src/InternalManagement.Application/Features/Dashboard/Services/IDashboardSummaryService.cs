using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Dashboard.DTOs;

namespace InternalManagement.Application.Features.Dashboard.Services;

public interface IDashboardSummaryService
{
    Task<Result<CashForecastDto>> ForecastAsync(CashForecastRequest request, CancellationToken ct = default);

    Task<Result<DashboardTodayDto>> GetTodayAsync(string? scope, CancellationToken ct = default);

    Task<Result<DashboardSummaryDto>> GetSummaryAsync(
        string? scope,
        int? year,
        CancellationToken ct = default);
}
