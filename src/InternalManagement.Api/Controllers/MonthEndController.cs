using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Application.Features.Finance.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InternalManagement.Api.Controllers;

[Authorize]
[Route("api/v1/finance/month-end/{year:int}/{month:int}")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class MonthEndController(IMonthEndService service) : BaseApiController
{
    [HttpGet]
    [HasPermission(Permissions.FinanceReportsView)]
    public Task<IActionResult> Review(int year, int month, CancellationToken ct) =>
        Execute(() => service.ReviewAsync(year, month, ct));

    [HttpPost("close")]
    [HasPermission(Permissions.FinanceMonthClose)]
    public Task<IActionResult> Close(int year, int month, [FromBody] CloseMonthRequest request, CancellationToken ct) =>
        Execute(() => service.CloseAsync(year, month, request, ct));

    [HttpPost("adjustments")]
    [HasPermission(Permissions.FinanceMonthClose)]
    public Task<IActionResult> Adjust(int year, int month, [FromBody] MonthAdjustmentRequest request, CancellationToken ct) =>
        Execute(() => service.AdjustAsync(year, month, request, ct));

    [HttpPost("journals/{transactionId:guid}")]
    [HasPermission(Permissions.FinanceMonthClose)]
    public Task<IActionResult> PostMissing(int year, int month, Guid transactionId, CancellationToken ct) =>
        Execute(() => service.PostMissingAsync(year, month, transactionId, ct));

    private async Task<IActionResult> Execute<T>(Func<Task<T>> action)
    {
        try { return Ok(ApiResponse<T>.Ok(await action())); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (ArgumentException ex) { return BadRequest(ApiResponse<T>.Fail(ex.Message)); }
    }
}
