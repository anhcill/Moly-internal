using Microsoft.AspNetCore.Mvc;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.CscaInterview.DTOs;
using InternalManagement.Application.Features.CscaInterview.Services;

namespace InternalManagement.Api.Controllers;

[Route("api/v1/csca/moly-vip")]
public sealed class CscaMolyVipController : BaseApiController
{
    private readonly IMolyVipSyncService _molyVipSyncService;

    public CscaMolyVipController(IMolyVipSyncService molyVipSyncService)
    {
        _molyVipSyncService = molyVipSyncService;
    }

    [HttpGet("catalog")]
    [HasPermission(Permissions.CscaClassesView)]
    [ProducesResponseType(typeof(ApiResponse<MolyVipCatalogDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetCatalog(CancellationToken ct = default)
    {
        var result = await _molyVipSyncService.GetCatalogAndSyncSubjectsAsync(ct);
        return Ok(ApiResponse<MolyVipCatalogDto>.Ok(result, "Đồng bộ danh mục môn học & gói VIP Moly thành công."));
    }

    [HttpGet("live-students")]
    [HasPermission(Permissions.CscaClassesView)]
    [ProducesResponseType(typeof(ApiResponse<MolyVipLiveStudentsResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetLiveStudents(
        [FromQuery] string? search,
        [FromQuery] string? batch,
        [FromQuery] Guid? classId,
        [FromQuery] string? subjectCode,
        [FromQuery] string? syncStatus,
        [FromQuery] string classType = "LIVE",
        [FromQuery] string paymentFilter = "PaidOrPartial",
        [FromQuery] string classLifecycle = "ALL",
        [FromQuery] bool includeTrial = false,
        [FromQuery] bool includeEndedClasses = true,
        CancellationToken ct = default)
    {
        var query = new MolyVipLiveStudentsQuery(
            Search: search,
            Batch: batch,
            ClassId: classId,
            SubjectCode: subjectCode,
            SyncStatus: syncStatus,
            ClassTypeFilter: classType,
            PaymentFilter: paymentFilter,
            ClassLifecycleFilter: classLifecycle,
            IncludeTrial: includeTrial,
            IncludeEndedClasses: includeEndedClasses);

        var result = await _molyVipSyncService.GetLiveStudentsWorkspaceAsync(query, ct);
        return Ok(ApiResponse<MolyVipLiveStudentsResponseDto>.Ok(result, "Tải danh sách học viên & đối chiếu VIP Moly thành công."));
    }

    [HttpPut("classes/{classId:guid}/subject")]
    [HasPermission(Permissions.CscaClassesManage)]
    [ProducesResponseType(typeof(ApiResponse<MolyVipClassOverviewDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<MolyVipClassOverviewDto>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateClassSubject(
        Guid classId,
        [FromBody] UpdateClassMolySubjectRequest request,
        CancellationToken ct = default)
    {
        var result = await _molyVipSyncService.UpdateClassMolySubjectAsync(classId, request.MolySubjectCode, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<MolyVipClassOverviewDto>.Fail(result.Errors.FirstOrDefault() ?? "Cập nhật môn học thất bại."));

        return Ok(ApiResponse<MolyVipClassOverviewDto>.Ok(result.Value!, "Đã cập nhật môn học Moly cho lớp."));
    }

    [HttpPost("classes/auto-map-subjects")]
    [HasPermission(Permissions.CscaClassesManage)]
    [ProducesResponseType(typeof(ApiResponse<AutoMapSubjectsResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> AutoMapClassSubjects(CancellationToken ct = default)
    {
        var result = await _molyVipSyncService.AutoMapMissingClassSubjectsAsync(ct);
        return Ok(ApiResponse<AutoMapSubjectsResultDto>.Ok(result, $"Đã tự động gán môn cho {result.UpdatedCount} lớp."));
    }

    [HttpPost("grant")]
    [HasPermission(Permissions.CscaStudentsManage)]
    [ProducesResponseType(typeof(ApiResponse<GrantMolyVipResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<GrantMolyVipResponseDto>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GrantVip([FromBody] GrantMolyVipRequest request, CancellationToken ct = default)
    {
        var result = await _molyVipSyncService.GrantVipAsync(request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<GrantMolyVipResponseDto>.Fail(result.Errors.FirstOrDefault() ?? "Cấp VIP Moly thất bại."));

        var v = result.Value!;
        return Ok(ApiResponse<GrantMolyVipResponseDto>.Ok(
            v,
            $"Hoàn tất duyệt cấp VIP: {v.GrantedCount} cấp ngay, {v.PendingCount} chờ kích hoạt, {v.SkippedCount} bỏ qua, {v.FailedCount} lỗi."));
    }

    [HttpPost("revoke")]
    [HasPermission(Permissions.CscaStudentsManage)]
    [ProducesResponseType(typeof(ApiResponse<RevokeMolyVipResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<RevokeMolyVipResponseDto>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> RevokeVip([FromBody] RevokeMolyVipRequest request, CancellationToken ct = default)
    {
        var result = await _molyVipSyncService.RevokeVipAsync(request, ct);
        if (!result.Succeeded)
            return BadRequest(ApiResponse<RevokeMolyVipResponseDto>.Fail(result.Errors.FirstOrDefault() ?? "Thu hồi VIP Moly thất bại."));

        return Ok(ApiResponse<RevokeMolyVipResponseDto>.Ok(result.Value!, result.Value!.Message));
    }

    [HttpGet("history")]
    [HasPermission(Permissions.CscaClassesView)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<MolyVipGrantLogDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetHistory(
        [FromQuery] string? search,
        [FromQuery] int limit = 100,
        CancellationToken ct = default)
    {
        var result = await _molyVipSyncService.GetGrantHistoryAsync(search, limit, ct);
        return Ok(ApiResponse<IReadOnlyList<MolyVipGrantLogDto>>.Ok(result, "Lấy lịch sử duyệt cấp VIP Moly thành công."));
    }
}
