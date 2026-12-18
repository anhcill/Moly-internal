using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Notifications.DTOs;
using InternalManagement.Application.Features.Notifications.Services;

namespace InternalManagement.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/audit-logs")]
public sealed class AuditLogsController : BaseApiController
{
    private readonly IAuditLogQueryService _auditLogQueryService;

    public AuditLogsController(IAuditLogQueryService auditLogQueryService)
    {
        _auditLogQueryService = auditLogQueryService;
    }

    [HttpGet]
    [HasPermission(Permissions.AuditLogsView)]
    [ProducesResponseType(typeof(ApiResponse<PaginatedResult<AuditLogItemDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAuditLogs(
        [FromQuery] string? entityName = null,
        [FromQuery] string? action = null,
        [FromQuery] Guid? userId = null,
        [FromQuery] string? search = null,
        [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toUtc = null,
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        var result = await _auditLogQueryService.GetAuditLogsAsync(
            entityName,
            action,
            userId,
            search,
            fromUtc,
            toUtc,
            pageIndex,
            pageSize,
            ct);

        if (!result.Succeeded)
            return BadRequest(ApiResponse<PaginatedResult<AuditLogItemDto>>.Fail(result.Errors.FirstOrDefault() ?? "Không thể tải nhật ký kiểm toán."));

        return Ok(ApiResponse<PaginatedResult<AuditLogItemDto>>.Ok(result.Value!));
    }

    [HttpGet("export-csv")]
    [HasPermission(Permissions.AuditLogsView)]
    [EnableRateLimiting("api-heavy-export")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> ExportCsv(
        [FromQuery] string? entityName = null,
        [FromQuery] string? action = null,
        [FromQuery] string? search = null,
        [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toUtc = null,
        CancellationToken ct = default)
    {
        var result = await _auditLogQueryService.ExportAuditLogsCsvAsync(
            entityName,
            action,
            search,
            fromUtc,
            toUtc,
            ct);

        if (!result.Succeeded)
            return BadRequest(ApiResponse<string>.Fail(result.Errors.FirstOrDefault() ?? "Không thể xuất CSV nhật ký kiểm toán."));

        var fileName = $"audit-logs-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv";
        return File(result.Value!, "text/csv; charset=utf-8", fileName);
    }
}
