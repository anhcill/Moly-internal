using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.HrPayroll.DTOs;
using InternalManagement.Application.Features.HrPayroll.Services;

namespace InternalManagement.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/me")]
public sealed class MeController : BaseApiController
{
    private readonly IHrAdvancedService _hrService;

    public MeController(IHrAdvancedService hrService)
    {
        _hrService = hrService;
    }

    [HttpGet("profile")]
    public async Task<IActionResult> GetMyProfile(CancellationToken ct)
    {
        var result = await _hrService.GetMyProfileAsync(ct);
        return result.Succeeded
            ? Ok(ApiResponse<SelfProfileDto>.Ok(result.Value!))
            : NotFound(ApiResponse<SelfProfileDto>.Fail(result.Errors.FirstOrDefault() ?? "Chưa liên kết hồ sơ nhân sự."));
    }

    [HttpGet("payslips")]
    public async Task<IActionResult> GetMyPayslips(CancellationToken ct)
    {
        var result = await _hrService.GetMyPayslipsAsync(ct);
        return result.Succeeded
            ? Ok(ApiResponse<IReadOnlyList<PayslipDto>>.Ok(result.Value!))
            : NotFound(ApiResponse<IReadOnlyList<PayslipDto>>.Fail(result.Errors.FirstOrDefault() ?? "Không thể tải phiếu lương cá nhân."));
    }

    [HttpGet("attendance")]
    public async Task<IActionResult> GetMyAttendance([FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null, CancellationToken ct = default)
    {
        var result = await _hrService.GetMyAttendanceAsync(from, to, ct);
        return result.Succeeded
            ? Ok(ApiResponse<IReadOnlyList<AttendanceRecordDto>>.Ok(result.Value!))
            : NotFound(ApiResponse<IReadOnlyList<AttendanceRecordDto>>.Fail(result.Errors.FirstOrDefault() ?? "Không thể tải bảng chấm công cá nhân."));
    }

    [HttpGet("leave-requests")]
    public async Task<IActionResult> GetMyLeaveRequests(CancellationToken ct)
    {
        var result = await _hrService.GetMyLeaveRequestsAsync(ct);
        return result.Succeeded
            ? Ok(ApiResponse<IReadOnlyList<LeaveRequestDto>>.Ok(result.Value!))
            : NotFound(ApiResponse<IReadOnlyList<LeaveRequestDto>>.Fail(result.Errors.FirstOrDefault() ?? "Không thể tải đơn nghỉ phép cá nhân."));
    }

    [HttpPost("leave-requests")]
    public async Task<IActionResult> SubmitMyLeaveRequest([FromBody] SelfCreateLeaveRequestDto request, CancellationToken ct)
    {
        var result = await _hrService.SubmitMyLeaveRequestAsync(request, ct);
        return result.Succeeded
            ? Ok(ApiResponse<LeaveRequestDto>.Ok(result.Value!, "Đã gửi đơn xin nghỉ phép."))
            : BadRequest(ApiResponse<LeaveRequestDto>.Fail(result.Errors.FirstOrDefault() ?? "Gửi đơn nghỉ phép thất bại."));
    }

    [HttpGet("overtime-requests")]
    public async Task<IActionResult> GetMyOvertimeRequests(CancellationToken ct)
    {
        var result = await _hrService.GetMyOvertimeRequestsAsync(ct);
        return result.Succeeded
            ? Ok(ApiResponse<IReadOnlyList<OvertimeRequestDto>>.Ok(result.Value!))
            : NotFound(ApiResponse<IReadOnlyList<OvertimeRequestDto>>.Fail(result.Errors.FirstOrDefault() ?? "Không thể tải đơn tăng ca cá nhân."));
    }

    [HttpPost("overtime-requests")]
    public async Task<IActionResult> SubmitMyOvertimeRequest([FromBody] SelfCreateOvertimeRequestDto request, CancellationToken ct)
    {
        var result = await _hrService.SubmitMyOvertimeRequestAsync(request, ct);
        return result.Succeeded
            ? Ok(ApiResponse<OvertimeRequestDto>.Ok(result.Value!, "Đã gửi đăng ký tăng ca (OT)."))
            : BadRequest(ApiResponse<OvertimeRequestDto>.Fail(result.Errors.FirstOrDefault() ?? "Gửi đăng ký tăng ca thất bại."));
    }

    [HttpPut("bank-details")]
    public async Task<IActionResult> UpdateMyBankDetails([FromBody] SelfUpdateBankDetailsRequest request, CancellationToken ct)
    {
        var result = await _hrService.UpdateMyBankDetailsAsync(request, ct);
        return result.Succeeded
            ? Ok(ApiResponse<SelfProfileDto>.Ok(result.Value!, "Đã cập nhật thông tin tài khoản ngân hàng nhận lương."))
            : BadRequest(ApiResponse<SelfProfileDto>.Fail(result.Errors.FirstOrDefault() ?? "Cập nhật tài khoản ngân hàng thất bại."));
    }
}
