using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Dashboard.DTOs;
using InternalManagement.Application.Features.Dashboard.Services;

namespace InternalManagement.Api.Controllers;

[Authorize]
[Route("api/v1/dashboard")]
public sealed class DashboardController : BaseApiController
{
    private readonly IDashboardSummaryService _dashboardService;

    public DashboardController(IDashboardSummaryService dashboardService)
    {
        _dashboardService = dashboardService;
    }

    /// <summary>
    /// Tổng hợp nhanh toàn bộ chỉ số Dashboard (tài chính, dòng tiền 12 tháng, nhân sự, chấm công,
    /// đào tạo CSCA/EdTech, thời trang & tồn kho, đồng bộ & hàng đợi lỗi) trong một request duy nhất.
    /// </summary>
    [HttpGet("summary")]
    [ProducesResponseType(typeof(ApiResponse<DashboardSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<DashboardSummaryDto>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetSummary(
        [FromQuery] string? scope = "company",
        [FromQuery] int? year = null,
        CancellationToken ct = default)
    {
        var result = await _dashboardService.GetSummaryAsync(scope, year, ct);
        if (!result.Succeeded || result.Value is null)
        {
            return BadRequest(ApiResponse<DashboardSummaryDto>.Fail(
                result.Errors.FirstOrDefault() ?? "Không thể tải tổng quan hệ thống."));
        }

        return Ok(ApiResponse<DashboardSummaryDto>.Ok(
            result.Value,
            "Lấy dữ liệu tổng quan thành công."));
    }
}
