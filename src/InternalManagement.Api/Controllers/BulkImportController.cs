using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Integration.DTOs;
using InternalManagement.Application.Features.Integration.Services;

namespace InternalManagement.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/bulk-import")]
public sealed class BulkImportController : BaseApiController
{
    private readonly IBulkImportService _bulkImportService;

    public BulkImportController(IBulkImportService bulkImportService)
    {
        _bulkImportService = bulkImportService;
    }

    [HttpGet("templates/{importType}")]
    public async Task<IActionResult> DownloadTemplate(string importType, CancellationToken ct)
    {
        var result = await _bulkImportService.GenerateTemplateXlsxAsync(importType, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<string>.Fail(result.Errors.FirstOrDefault() ?? "Không thể tạo file mẫu."));

        return File(
            result.Value.Content,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            result.Value.FileName);
    }

    [HttpPost("{importType}")]
    [EnableRateLimiting("api-heavy-export")]
    [RequestSizeLimit(20_000_000)]
    public async Task<IActionResult> ImportFile(
        string importType,
        [FromForm] IFormFile file,
        [FromQuery] bool dryRun = true,
        CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            return BadRequest(ApiResponse<BulkImportPreviewResultDto>.Fail("Vui lòng đính kèm file Excel (.xlsx) hoặc CSV (.csv)."));

        await using var stream = file.OpenReadStream();
        var result = await _bulkImportService.ImportAsync(importType, stream, file.FileName, dryRun, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<BulkImportPreviewResultDto>.Fail(result.Errors.FirstOrDefault() ?? "Import thất bại."));

        var msg = dryRun
            ? $"Kiểm tra trước xong: {result.Value!.ValidRows} dòng hợp lệ, {result.Value.ErrorRows} dòng lỗi."
            : $"Đã nhập thành công {result.Value!.ImportedCount} dòng (bỏ qua {result.Value.SkippedDuplicateCount} trùng lặp, {result.Value.ErrorRows} lỗi).";

        return Ok(ApiResponse<BulkImportPreviewResultDto>.Ok(result.Value!, msg));
    }
}
