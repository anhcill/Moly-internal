namespace InternalManagement.Application.Features.Notifications.DTOs;

public sealed record AuditLogItemDto(
    Guid Id,
    Guid? UserId,
    string Username,
    string? UserFullName,
    string Action,
    string EntityName,
    string EntityId,
    string? OldValues,
    string? NewValues,
    string? IpAddress,
    DateTime CreatedAt);

public sealed record AppNotificationDto(
    Guid Id,
    string Category,
    string Severity,
    string Title,
    string Message,
    string? TargetType,
    string? TargetId,
    bool IsRead,
    DateTime? ReadAt,
    DateTime CreatedAt);

public sealed record NotificationFeedDto(
    int UnreadCount,
    IReadOnlyList<AppNotificationDto> Items);

public sealed record AlertsScanResultDto(
    int CreatedCount,
    int DebtAlerts,
    int InventoryAlerts,
    int PayrollAlerts,
    int DeadLetterAlerts,
    DateTime ScannedAtUtc);
