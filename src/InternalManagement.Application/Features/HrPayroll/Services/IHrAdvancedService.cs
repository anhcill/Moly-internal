using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.HrPayroll.DTOs;

namespace InternalManagement.Application.Features.HrPayroll.Services;

public interface IHrAdvancedService
{
    // Leave Requests
    Task<Result<IReadOnlyList<LeaveRequestDto>>> GetLeaveRequestsAsync(string? status = null, Guid? employeeId = null, CancellationToken ct = default);
    Task<Result<LeaveRequestDto>> CreateLeaveRequestAsync(CreateLeaveRequestDto request, CancellationToken ct = default);
    Task<Result<LeaveRequestDto>> ApproveLeaveRequestAsync(Guid id, CancellationToken ct = default);
    Task<Result<LeaveRequestDto>> RejectLeaveRequestAsync(Guid id, string? reason, CancellationToken ct = default);

    // Overtime Requests
    Task<Result<IReadOnlyList<OvertimeRequestDto>>> GetOvertimeRequestsAsync(string? status = null, Guid? employeeId = null, CancellationToken ct = default);
    Task<Result<OvertimeRequestDto>> CreateOvertimeRequestAsync(CreateOvertimeRequestDto request, CancellationToken ct = default);
    Task<Result<OvertimeRequestDto>> ApproveOvertimeRequestAsync(Guid id, CancellationToken ct = default);
    Task<Result<OvertimeRequestDto>> RejectOvertimeRequestAsync(Guid id, string? reason, CancellationToken ct = default);

    // Employee Contracts
    Task<Result<IReadOnlyList<EmployeeContractDto>>> GetContractsAsync(string? status = null, Guid? employeeId = null, bool expiringOnly = false, CancellationToken ct = default);
    Task<Result<EmployeeContractDto>> CreateContractAsync(CreateEmployeeContractRequest request, CancellationToken ct = default);
    Task<Result<EmployeeContractDto>> UpdateContractAsync(Guid id, UpdateEmployeeContractRequest request, CancellationToken ct = default);
    Task<Result<bool>> DeleteContractAsync(Guid id, CancellationToken ct = default);

    // Employee Self-Service (/api/v1/me/...)
    Task<Result<SelfProfileDto>> GetMyProfileAsync(CancellationToken ct = default);
    Task<Result<IReadOnlyList<PayslipDto>>> GetMyPayslipsAsync(CancellationToken ct = default);
    Task<Result<IReadOnlyList<AttendanceRecordDto>>> GetMyAttendanceAsync(DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default);
    Task<Result<IReadOnlyList<LeaveRequestDto>>> GetMyLeaveRequestsAsync(CancellationToken ct = default);
    Task<Result<LeaveRequestDto>> SubmitMyLeaveRequestAsync(SelfCreateLeaveRequestDto request, CancellationToken ct = default);
    Task<Result<IReadOnlyList<OvertimeRequestDto>>> GetMyOvertimeRequestsAsync(CancellationToken ct = default);
    Task<Result<OvertimeRequestDto>> SubmitMyOvertimeRequestAsync(SelfCreateOvertimeRequestDto request, CancellationToken ct = default);
    Task<Result<SelfProfileDto>> UpdateMyBankDetailsAsync(SelfUpdateBankDetailsRequest request, CancellationToken ct = default);
}
