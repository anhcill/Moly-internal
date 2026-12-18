using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Notifications.DTOs;
using InternalManagement.Application.Features.Notifications.Services;

namespace InternalManagement.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/notifications")]
public sealed class NotificationsController : BaseApiController
{
    private readonly INotificationService _notificationService;

    public NotificationsController(INotificationService notificationService)
    {
        _notificationService = notificationService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<NotificationFeedDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetNotifications(
        [FromQuery] bool unreadOnly = false,
        [FromQuery] string? category = null,
        [FromQuery] int limit = 60,
        CancellationToken ct = default)
    {
        var result = await _notificationService.GetNotificationsAsync(unreadOnly, category, limit, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<NotificationFeedDto>.Fail(result.Errors.FirstOrDefault() ?? "Không thể tải trung tâm thông báo."));

        return Ok(ApiResponse<NotificationFeedDto>.Ok(result.Value!));
    }

    [HttpPost("{id:guid}/read")]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
    public async Task<IActionResult> MarkAsRead(Guid id, CancellationToken ct)
    {
        var result = await _notificationService.MarkAsReadAsync(id, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<bool>.Fail(result.Errors.FirstOrDefault() ?? "Không thể cập nhật trạng thái thông báo."));

        return Ok(ApiResponse<bool>.Ok(true, "Đã đánh dấu đã đọc."));
    }

    [HttpPost("read-all")]
    [ProducesResponseType(typeof(ApiResponse<int>), StatusCodes.Status200OK)]
    public async Task<IActionResult> MarkAllAsRead(CancellationToken ct)
    {
        var result = await _notificationService.MarkAllAsReadAsync(ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<int>.Fail(result.Errors.FirstOrDefault() ?? "Không thể đánh dấu đã đọc tất cả."));

        return Ok(ApiResponse<int>.Ok(result.Value, "Đã đánh dấu đã đọc tất cả thông báo."));
    }

    [HttpPost("scan")]
    [ProducesResponseType(typeof(ApiResponse<AlertsScanResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RunOperationalAlertsScan(CancellationToken ct)
    {
        var result = await _notificationService.RunOperationalAlertsScanAsync(null, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<AlertsScanResultDto>.Fail(result.Errors.FirstOrDefault() ?? "Không thể quét nhắc việc tự động."));

        return Ok(ApiResponse<AlertsScanResultDto>.Ok(result.Value!, "Đã hoàn tất quét cảnh báo vận hành."));
    }
}
