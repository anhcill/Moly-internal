using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.HrPayroll.DTOs;
using InternalManagement.Application.Features.HrPayroll.Services;

namespace InternalManagement.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/hr")]
public sealed class HrAdvancedController : BaseApiController
{
    private readonly IHrAdvancedService _hrService;

    public HrAdvancedController(IHrAdvancedService hrService)
    {
        _hrService = hrService;
    }

    // ── Leave Requests ──

    [HttpGet("leave-requests")]
    [HasPermission(Permissions.EmployeesView)]
    public async Task<IActionResult> GetLeaveRequests([FromQuery] string? status = null, [FromQuery] Guid? employeeId = null, CancellationToken ct = default)
    {
        var result = await _hrService.GetLeaveRequestsAsync(status, employeeId, ct);
        return result.Succeeded
            ? Ok(ApiResponse<IReadOnlyList<LeaveRequestDto>>.Ok(result.Value!))
            : BadRequest(ApiResponse<IReadOnlyList<LeaveRequestDto>>.Fail(result.Errors.FirstOrDefault() ?? "Lỗi tải đơn nghỉ phép."));
    }

    [HttpPost("leave-requests")]
    [HasPermission(Permissions.EmployeesManage)]
    public async Task<IActionResult> CreateLeaveRequest([FromBody] CreateLeaveRequestDto request, CancellationToken ct)
    {
        var result = await _hrService.CreateLeaveRequestAsync(request, ct);
        return result.Succeeded
            ? Ok(ApiResponse<LeaveRequestDto>.Ok(result.Value!, "Đã tạo đơn nghỉ phép."))
            : BadRequest(ApiResponse<LeaveRequestDto>.Fail(result.Errors.FirstOrDefault() ?? "Tạo đơn nghỉ phép thất bại."));
    }

    [HttpPost("leave-requests/{id:guid}/approve")]
    [HasPermission(Permissions.EmployeesManage)]
    public async Task<IActionResult> ApproveLeaveRequest(Guid id, CancellationToken ct)
    {
        var result = await _hrService.ApproveLeaveRequestAsync(id, ct);
        return result.Succeeded
            ? Ok(ApiResponse<LeaveRequestDto>.Ok(result.Value!, "Đã duyệt đơn nghỉ phép và đồng bộ chấm công."))
            : BadRequest(ApiResponse<LeaveRequestDto>.Fail(result.Errors.FirstOrDefault() ?? "Duyệt đơn nghỉ phép thất bại."));
    }

    [HttpPost("leave-requests/{id:guid}/reject")]
    [HasPermission(Permissions.EmployeesManage)]
    public async Task<IActionResult> RejectLeaveRequest(Guid id, [FromBody] ApprovalDecisionRequest? request, CancellationToken ct)
    {
        var result = await _hrService.RejectLeaveRequestAsync(id, request?.Reason, ct);
        return result.Succeeded
            ? Ok(ApiResponse<LeaveRequestDto>.Ok(result.Value!, "Đã từ chối đơn nghỉ phép."))
            : BadRequest(ApiResponse<LeaveRequestDto>.Fail(result.Errors.FirstOrDefault() ?? "Từ chối đơn nghỉ phép thất bại."));
    }

    // ── Overtime Requests ──

    [HttpGet("overtime-requests")]
    [HasPermission(Permissions.EmployeesView)]
    public async Task<IActionResult> GetOvertimeRequests([FromQuery] string? status = null, [FromQuery] Guid? employeeId = null, CancellationToken ct = default)
    {
        var result = await _hrService.GetOvertimeRequestsAsync(status, employeeId, ct);
        return result.Succeeded
            ? Ok(ApiResponse<IReadOnlyList<OvertimeRequestDto>>.Ok(result.Value!))
            : BadRequest(ApiResponse<IReadOnlyList<OvertimeRequestDto>>.Fail(result.Errors.FirstOrDefault() ?? "Lỗi tải đơn tăng ca."));
    }

    [HttpPost("overtime-requests")]
    [HasPermission(Permissions.EmployeesManage)]
    public async Task<IActionResult> CreateOvertimeRequest([FromBody] CreateOvertimeRequestDto request, CancellationToken ct)
    {
        var result = await _hrService.CreateOvertimeRequestAsync(request, ct);
        return result.Succeeded
            ? Ok(ApiResponse<OvertimeRequestDto>.Ok(result.Value!, "Đã tạo đơn tăng ca (OT)."))
            : BadRequest(ApiResponse<OvertimeRequestDto>.Fail(result.Errors.FirstOrDefault() ?? "Tạo đơn tăng ca thất bại."));
    }

    [HttpPost("overtime-requests/{id:guid}/approve")]
    [HasPermission(Permissions.EmployeesManage)]
    public async Task<IActionResult> ApproveOvertimeRequest(Guid id, CancellationToken ct)
    {
        var result = await _hrService.ApproveOvertimeRequestAsync(id, ct);
        return result.Succeeded
            ? Ok(ApiResponse<OvertimeRequestDto>.Ok(result.Value!, "Đã duyệt tăng ca (OT) — sẽ tự động tính vào bảng lương."))
            : BadRequest(ApiResponse<OvertimeRequestDto>.Fail(result.Errors.FirstOrDefault() ?? "Duyệt đơn tăng ca thất bại."));
    }

    [HttpPost("overtime-requests/{id:guid}/reject")]
    [HasPermission(Permissions.EmployeesManage)]
    public async Task<IActionResult> RejectOvertimeRequest(Guid id, [FromBody] ApprovalDecisionRequest? request, CancellationToken ct)
    {
        var result = await _hrService.RejectOvertimeRequestAsync(id, request?.Reason, ct);
        return result.Succeeded
            ? Ok(ApiResponse<OvertimeRequestDto>.Ok(result.Value!, "Đã từ chối đơn tăng ca."))
            : BadRequest(ApiResponse<OvertimeRequestDto>.Fail(result.Errors.FirstOrDefault() ?? "Từ chối đơn tăng ca thất bại."));
    }

    // ── Employee Contracts ──

    [HttpGet("contracts")]
    [HasPermission(Permissions.EmployeesView)]
    public async Task<IActionResult> GetContracts([FromQuery] string? status = null, [FromQuery] Guid? employeeId = null, [FromQuery] bool expiringOnly = false, CancellationToken ct = default)
    {
        var result = await _hrService.GetContractsAsync(status, employeeId, expiringOnly, ct);
        return result.Succeeded
            ? Ok(ApiResponse<IReadOnlyList<EmployeeContractDto>>.Ok(result.Value!))
            : BadRequest(ApiResponse<IReadOnlyList<EmployeeContractDto>>.Fail(result.Errors.FirstOrDefault() ?? "Lỗi tải danh sách hợp đồng."));
    }

    [HttpPost("contracts")]
    [HasPermission(Permissions.EmployeesManage)]
    public async Task<IActionResult> CreateContract([FromBody] CreateEmployeeContractRequest request, CancellationToken ct)
    {
        var result = await _hrService.CreateContractAsync(request, ct);
        return result.Succeeded
            ? Ok(ApiResponse<EmployeeContractDto>.Ok(result.Value!, "Đã tạo hợp đồng lao động."))
            : BadRequest(ApiResponse<EmployeeContractDto>.Fail(result.Errors.FirstOrDefault() ?? "Tạo hợp đồng thất bại."));
    }

    [HttpPut("contracts/{id:guid}")]
    [HasPermission(Permissions.EmployeesManage)]
    public async Task<IActionResult> UpdateContract(Guid id, [FromBody] UpdateEmployeeContractRequest request, CancellationToken ct)
    {
        var result = await _hrService.UpdateContractAsync(id, request, ct);
        return result.Succeeded
            ? Ok(ApiResponse<EmployeeContractDto>.Ok(result.Value!, "Đã cập nhật hợp đồng lao động."))
            : BadRequest(ApiResponse<EmployeeContractDto>.Fail(result.Errors.FirstOrDefault() ?? "Cập nhật hợp đồng thất bại."));
    }

    [HttpDelete("contracts/{id:guid}")]
    [HasPermission(Permissions.EmployeesManage)]
    public async Task<IActionResult> DeleteContract(Guid id, CancellationToken ct)
    {
        var result = await _hrService.DeleteContractAsync(id, ct);
        return result.Succeeded
            ? Ok(ApiResponse<bool>.Ok(true, "Đã xóa hợp đồng lao động."))
            : BadRequest(ApiResponse<bool>.Fail(result.Errors.FirstOrDefault() ?? "Xóa hợp đồng thất bại."));
    }
}
