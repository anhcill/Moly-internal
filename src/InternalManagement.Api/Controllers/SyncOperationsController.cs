using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Integration.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace InternalManagement.Api.Controllers;

[Route("api/v1/system/sync/operations")]
public sealed class SyncOperationsController(ISyncOperationsService service) : BaseApiController
{
    [HttpGet]
    [HasPermission(Permissions.SystemSyncView)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        try { return Ok(ApiResponse<SyncOperationsReport>.Ok(await service.GetAsync(ct))); }
        catch (UnauthorizedAccessException) { return Forbid(); }
    }
}
