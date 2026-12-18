using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Notifications.DTOs;

namespace InternalManagement.Application.Features.Notifications.Services;

public interface IAuditLogQueryService
{
    Task<Result<PaginatedResult<AuditLogItemDto>>> GetAuditLogsAsync(
        string? entityName = null,
        string? action = null,
        Guid? userId = null,
        string? search = null,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        int pageIndex = 1,
        int pageSize = 50,
        CancellationToken ct = default);

    Task<Result<byte[]>> ExportAuditLogsCsvAsync(
        string? entityName = null,
        string? action = null,
        string? search = null,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        CancellationToken ct = default);
}

public interface INotificationService
{
    Task<Result<NotificationFeedDto>> GetNotificationsAsync(bool unreadOnly = false, string? category = null, int limit = 60, CancellationToken ct = default);
    Task<Result> MarkAsReadAsync(Guid id, CancellationToken ct = default);
    Task<Result<int>> MarkAllAsReadAsync(CancellationToken ct = default);
    Task<Result<AlertsScanResultDto>> RunOperationalAlertsScanAsync(Guid? companyId = null, CancellationToken ct = default);
}
