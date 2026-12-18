using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Crm.DTOs;
using InternalManagement.Application.Features.Crm.Services;

namespace InternalManagement.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/crm/leads")]
public sealed class CrmLeadsController : BaseApiController
{
    private readonly ICrmLeadService _crmLeadService;

    public CrmLeadsController(ICrmLeadService crmLeadService)
    {
        _crmLeadService = crmLeadService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PaginatedResult<CrmLeadDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetLeads(
        [FromQuery] string? businessSegment = null,
        [FromQuery] string? stage = null,
        [FromQuery] string? source = null,
        [FromQuery] Guid? assignedEmployeeId = null,
        [FromQuery] bool followUpTodayOnly = false,
        [FromQuery] string? search = null,
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 80,
        CancellationToken ct = default)
    {
        var result = await _crmLeadService.GetLeadsAsync(
            businessSegment,
            stage,
            source,
            assignedEmployeeId,
            followUpTodayOnly,
            search,
            pageIndex,
            pageSize,
            ct);

        if (!result.Succeeded)
            return BadRequest(ApiResponse<PaginatedResult<CrmLeadDto>>.Fail(result.Errors.FirstOrDefault() ?? "Không thể tải danh sách khách tiềm năng."));

        return Ok(ApiResponse<PaginatedResult<CrmLeadDto>>.Ok(result.Value!));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<CrmLeadDetailDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CrmLeadDetailDto>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetLeadById(Guid id, CancellationToken ct)
    {
        var result = await _crmLeadService.GetLeadByIdAsync(id, ct);
        if (!result.Succeeded)
            return NotFound(ApiResponse<CrmLeadDetailDto>.Fail(result.Errors.FirstOrDefault() ?? "Không tìm thấy Lead."));

        return Ok(ApiResponse<CrmLeadDetailDto>.Ok(result.Value!));
    }

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<CrmLeadDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<CrmLeadDto>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateLead([FromBody] CreateCrmLeadRequest request, CancellationToken ct)
    {
        var result = await _crmLeadService.CreateLeadAsync(request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<CrmLeadDto>.Fail(result.Errors.FirstOrDefault() ?? "Tạo Lead thất bại."));

        return CreatedAtAction(nameof(GetLeadById), new { id = result.Value!.Id }, ApiResponse<CrmLeadDto>.Ok(result.Value, "Đã thêm khách hàng tiềm năng mới."));
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<CrmLeadDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateLead(Guid id, [FromBody] UpdateCrmLeadRequest request, CancellationToken ct)
    {
        var result = await _crmLeadService.UpdateLeadAsync(id, request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<CrmLeadDto>.Fail(result.Errors.FirstOrDefault() ?? "Cập nhật Lead thất bại."));

        return Ok(ApiResponse<CrmLeadDto>.Ok(result.Value!, "Đã cập nhật thông tin Lead."));
    }

    [HttpPatch("{id:guid}/stage")]
    [ProducesResponseType(typeof(ApiResponse<CrmLeadDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateStage(Guid id, [FromBody] UpdateCrmLeadStageRequest request, CancellationToken ct)
    {
        var result = await _crmLeadService.UpdateLeadStageAsync(id, request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<CrmLeadDto>.Fail(result.Errors.FirstOrDefault() ?? "Đổi giai đoạn thất bại."));

        return Ok(ApiResponse<CrmLeadDto>.Ok(result.Value!, "Đã cập nhật giai đoạn phễu bán hàng."));
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteLead(Guid id, CancellationToken ct)
    {
        var result = await _crmLeadService.DeleteLeadAsync(id, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<bool>.Fail(result.Errors.FirstOrDefault() ?? "Xóa Lead thất bại."));

        return Ok(ApiResponse<bool>.Ok(true, "Đã xóa Lead."));
    }

    [HttpPost("{id:guid}/activities")]
    [ProducesResponseType(typeof(ApiResponse<CrmLeadActivityDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> AddActivity(Guid id, [FromBody] AddCrmLeadActivityRequest request, CancellationToken ct)
    {
        var result = await _crmLeadService.AddActivityAsync(id, request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<CrmLeadActivityDto>.Fail(result.Errors.FirstOrDefault() ?? "Ghi lịch sử chăm sóc thất bại."));

        return Ok(ApiResponse<CrmLeadActivityDto>.Ok(result.Value!, "Đã lưu lịch sử tư vấn."));
    }

    [HttpPost("{id:guid}/convert-to-csca-student")]
    [ProducesResponseType(typeof(ApiResponse<CrmConvertResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ConvertToCscaStudent(Guid id, [FromBody] ConvertLeadToCscaStudentRequest request, CancellationToken ct)
    {
        var result = await _crmLeadService.ConvertToCscaStudentAsync(id, request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<CrmConvertResultDto>.Fail(result.Errors.FirstOrDefault() ?? "Chuyển đổi sang học viên CSCA thất bại."));

        return Ok(ApiResponse<CrmConvertResultDto>.Ok(result.Value!, "Đã chốt Lead và ghi danh học viên CSCA thành công."));
    }

    [HttpPost("{id:guid}/convert-to-sales-order")]
    [ProducesResponseType(typeof(ApiResponse<CrmConvertResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ConvertToSalesOrder(Guid id, [FromBody] ConvertLeadToSalesOrderRequest request, CancellationToken ct)
    {
        var result = await _crmLeadService.ConvertToSalesOrderAsync(id, request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<CrmConvertResultDto>.Fail(result.Errors.FirstOrDefault() ?? "Chốt đơn hàng thất bại."));

        return Ok(ApiResponse<CrmConvertResultDto>.Ok(result.Value!, "Đã chốt Lead sang đơn hàng Thời trang."));
    }

    [HttpGet("/api/v1/crm/analytics")]
    [ProducesResponseType(typeof(ApiResponse<CrmAnalyticsDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAnalytics(
        [FromQuery] string? businessSegment = null,
        [FromQuery] int? year = null,
        CancellationToken ct = default)
    {
        var result = await _crmLeadService.GetAnalyticsAsync(businessSegment, year, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<CrmAnalyticsDto>.Fail(result.Errors.FirstOrDefault() ?? "Không thể tải báo cáo CRM."));

        return Ok(ApiResponse<CrmAnalyticsDto>.Ok(result.Value!));
    }
}
