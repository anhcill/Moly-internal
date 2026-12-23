using InternalManagement.Application.Features.Finance.DTOs;

namespace InternalManagement.Application.Features.Finance.Services;

public interface IMonthEndService
{
    Task<MonthEndDto> ReviewAsync(int year, int month, CancellationToken ct);
    Task<MonthEndDto> CloseAsync(int year, int month, CloseMonthRequest request, CancellationToken ct);
    Task<MonthAdjustmentDto> AdjustAsync(int year, int month, MonthAdjustmentRequest request, CancellationToken ct);
    Task<MonthEndDto> PostMissingAsync(int year, int month, Guid transactionId, CancellationToken ct);
}
