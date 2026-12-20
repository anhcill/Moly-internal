using System.Globalization;
using Microsoft.EntityFrameworkCore;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.HrPayroll.DTOs;
using InternalManagement.Application.Features.HrPayroll.Services;
using InternalManagement.Domain.Entities.HrPayroll;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Services;

public sealed class HrAdvancedService : IHrAdvancedService
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;

    public HrAdvancedService(IApplicationDbContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    // ── Leave Requests ──

    public async Task<Result<IReadOnlyList<LeaveRequestDto>>> GetLeaveRequestsAsync(
        string? status = null,
        Guid? employeeId = null,
        CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result<IReadOnlyList<LeaveRequestDto>>.Failure("Không xác định được doanh nghiệp.");

        var query = _context.LeaveRequests
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId.Value);

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(x => x.Status == status.Trim());
        if (employeeId.HasValue && employeeId.Value != Guid.Empty)
            query = query.Where(x => x.EmployeeId == employeeId.Value);

        var items = await query
            .OrderByDescending(x => x.CreatedAt)
            .Take(200)
            .Select(x => new LeaveRequestDto(
                x.Id,
                x.EmployeeId,
                x.Employee != null ? x.Employee.EmployeeCode : string.Empty,
                x.Employee != null ? x.Employee.FullName : string.Empty,
                x.LeaveType,
                x.StartDate,
                x.EndDate,
                x.TotalDays,
                x.Reason,
                x.Status,
                x.ApprovedByUserId,
                x.ApprovedAt,
                x.RejectionReason,
                x.CreatedAt))
            .ToListAsync(ct);

        return Result<IReadOnlyList<LeaveRequestDto>>.Success(items);
    }

    public async Task<Result<LeaveRequestDto>> CreateLeaveRequestAsync(CreateLeaveRequestDto request, CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result<LeaveRequestDto>.Failure("Không xác định được doanh nghiệp.");

        if (request.EndDate < request.StartDate)
            return Result<LeaveRequestDto>.Failure("Ngày kết thúc nghỉ phép phải lớn hơn hoặc bằng ngày bắt đầu.");
        if (string.IsNullOrWhiteSpace(request.Reason))
            return Result<LeaveRequestDto>.Failure("Vui lòng nhập lý do nghỉ phép.");

        var employee = await _context.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == request.EmployeeId && e.CompanyId == companyId.Value && !e.IsDeleted, ct);
        if (employee is null)
            return Result<LeaveRequestDto>.Failure("Không tìm thấy hồ sơ nhân sự.");

        var totalDays = request.TotalDays > 0m
            ? request.TotalDays
            : (request.EndDate.DayNumber - request.StartDate.DayNumber + 1);

        var entity = new LeaveRequest
        {
            CompanyId = companyId.Value,
            BusinessUnitId = employee.BusinessUnitId,
            EmployeeId = employee.Id,
            LeaveType = NormalizeLeaveType(request.LeaveType),
            StartDate = request.StartDate,
            EndDate = request.EndDate,
            TotalDays = totalDays,
            Reason = request.Reason.Trim(),
            Status = "Pending",
            CreatedAt = DateTime.UtcNow,
            CreatedBy = _currentUserService.Username ?? "System"
        };

        _context.LeaveRequests.Add(entity);
        await _context.SaveChangesAsync(ct);

        entity.Employee = employee;
        return Result<LeaveRequestDto>.Success(MapLeave(entity));
    }

    public async Task<Result<LeaveRequestDto>> ApproveLeaveRequestAsync(Guid id, CancellationToken ct = default)
    {
        var entity = await _context.LeaveRequests
            .Include(x => x.Employee)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (entity is null)
            return Result<LeaveRequestDto>.Failure("Không tìm thấy đơn nghỉ phép.");
        if (entity.Status != "Pending")
            return Result<LeaveRequestDto>.Failure("Chỉ có thể duyệt đơn đang ở trạng thái Chờ duyệt.");

        var now = DateTime.UtcNow;
        entity.Status = "Approved";
        entity.ApprovedByUserId = _currentUserService.UserId;
        entity.ApprovedAt = now;
        entity.RejectionReason = null;
        entity.UpdatedAt = now;
        entity.UpdatedBy = _currentUserService.Username ?? "System";

        // Automatically sync approved leave days into AttendanceRecords
        var isUnpaid = string.Equals(entity.LeaveType, "Unpaid", StringComparison.OrdinalIgnoreCase);
        var existingDates = await _context.AttendanceRecords
            .Where(a => a.CompanyId == entity.CompanyId
                && a.EmployeeId == entity.EmployeeId
                && a.Date >= entity.StartDate
                && a.Date <= entity.EndDate)
            .ToDictionaryAsync(a => a.Date, ct);

        for (var d = entity.StartDate; d <= entity.EndDate; d = d.AddDays(1))
        {
            if (existingDates.TryGetValue(d, out var rec))
            {
                rec.Status = "Leave";
                rec.WorkHours = isUnpaid ? 0m : 8m;
            }
            else
            {
                _context.AttendanceRecords.Add(new AttendanceRecord
                {
                    CompanyId = entity.CompanyId,
                    BusinessUnitId = entity.BusinessUnitId,
                    EmployeeId = entity.EmployeeId,
                    Date = d,
                    WorkHours = isUnpaid ? 0m : 8m,
                    Status = "Leave",
                    ImportBatchId = $"LEAVE-{entity.Id:N}"[..24]
                });
            }
        }

        await _context.SaveChangesAsync(ct);
        return Result<LeaveRequestDto>.Success(MapLeave(entity));
    }

    public async Task<Result<LeaveRequestDto>> RejectLeaveRequestAsync(Guid id, string? reason, CancellationToken ct = default)
    {
        var entity = await _context.LeaveRequests
            .Include(x => x.Employee)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (entity is null)
            return Result<LeaveRequestDto>.Failure("Không tìm thấy đơn nghỉ phép.");
        if (entity.Status != "Pending")
            return Result<LeaveRequestDto>.Failure("Chỉ có thể từ chối đơn đang ở trạng thái Chờ duyệt.");

        var now = DateTime.UtcNow;
        entity.Status = "Rejected";
        entity.ApprovedByUserId = _currentUserService.UserId;
        entity.ApprovedAt = now;
        entity.RejectionReason = string.IsNullOrWhiteSpace(reason) ? "Không được phê duyệt" : reason.Trim();
        entity.UpdatedAt = now;
        entity.UpdatedBy = _currentUserService.Username ?? "System";

        await _context.SaveChangesAsync(ct);
        return Result<LeaveRequestDto>.Success(MapLeave(entity));
    }

    // ── Overtime Requests ──

    public async Task<Result<IReadOnlyList<OvertimeRequestDto>>> GetOvertimeRequestsAsync(
        string? status = null,
        Guid? employeeId = null,
        CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result<IReadOnlyList<OvertimeRequestDto>>.Failure("Không xác định được doanh nghiệp.");

        var query = _context.OvertimeRequests
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId.Value);

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(x => x.Status == status.Trim());
        if (employeeId.HasValue && employeeId.Value != Guid.Empty)
            query = query.Where(x => x.EmployeeId == employeeId.Value);

        var items = await query
            .OrderByDescending(x => x.WorkDate)
            .ThenByDescending(x => x.CreatedAt)
            .Take(200)
            .Select(x => new OvertimeRequestDto(
                x.Id,
                x.EmployeeId,
                x.Employee != null ? x.Employee.EmployeeCode : string.Empty,
                x.Employee != null ? x.Employee.FullName : string.Empty,
                x.WorkDate,
                x.Hours,
                x.Multiplier,
                x.Reason,
                x.Status,
                x.ApprovedByUserId,
                x.ApprovedAt,
                x.RejectionReason,
                x.CreatedAt))
            .ToListAsync(ct);

        return Result<IReadOnlyList<OvertimeRequestDto>>.Success(items);
    }

    public async Task<Result<OvertimeRequestDto>> CreateOvertimeRequestAsync(CreateOvertimeRequestDto request, CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result<OvertimeRequestDto>.Failure("Không xác định được doanh nghiệp.");

        if (request.Hours <= 0m || request.Hours > 24m)
            return Result<OvertimeRequestDto>.Failure("Số giờ tăng ca phải từ 0.5 đến 24 giờ.");
        if (request.Multiplier is not (1.5m or 2.0m or 3.0m))
            return Result<OvertimeRequestDto>.Failure("Hệ số OT hợp lệ theo Luật Lao động VN là 1.5 (ngày thường), 2.0 (cuối tuần) hoặc 3.0 (lễ/Tết).");
        if (string.IsNullOrWhiteSpace(request.Reason))
            return Result<OvertimeRequestDto>.Failure("Vui lòng nhập lý do tăng ca.");

        var employee = await _context.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == request.EmployeeId && e.CompanyId == companyId.Value && !e.IsDeleted, ct);
        if (employee is null)
            return Result<OvertimeRequestDto>.Failure("Không tìm thấy hồ sơ nhân sự.");

        var entity = new OvertimeRequest
        {
            CompanyId = companyId.Value,
            BusinessUnitId = employee.BusinessUnitId,
            EmployeeId = employee.Id,
            WorkDate = request.WorkDate,
            Hours = request.Hours,
            Multiplier = request.Multiplier,
            Reason = request.Reason.Trim(),
            Status = "Pending",
            CreatedAt = DateTime.UtcNow,
            CreatedBy = _currentUserService.Username ?? "System"
        };

        _context.OvertimeRequests.Add(entity);
        await _context.SaveChangesAsync(ct);

        entity.Employee = employee;
        return Result<OvertimeRequestDto>.Success(MapOvertime(entity));
    }

    public async Task<Result<OvertimeRequestDto>> ApproveOvertimeRequestAsync(Guid id, CancellationToken ct = default)
    {
        var entity = await _context.OvertimeRequests
            .Include(x => x.Employee)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (entity is null)
            return Result<OvertimeRequestDto>.Failure("Không tìm thấy đơn đăng ký tăng ca.");
        if (entity.Status != "Pending")
            return Result<OvertimeRequestDto>.Failure("Chỉ có thể duyệt đơn đang Chờ duyệt.");

        var now = DateTime.UtcNow;
        entity.Status = "Approved";
        entity.ApprovedByUserId = _currentUserService.UserId;
        entity.ApprovedAt = now;
        entity.RejectionReason = null;
        entity.UpdatedAt = now;
        entity.UpdatedBy = _currentUserService.Username ?? "System";

        await _context.SaveChangesAsync(ct);
        return Result<OvertimeRequestDto>.Success(MapOvertime(entity));
    }

    public async Task<Result<OvertimeRequestDto>> RejectOvertimeRequestAsync(Guid id, string? reason, CancellationToken ct = default)
    {
        var entity = await _context.OvertimeRequests
            .Include(x => x.Employee)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (entity is null)
            return Result<OvertimeRequestDto>.Failure("Không tìm thấy đơn đăng ký tăng ca.");
        if (entity.Status != "Pending")
            return Result<OvertimeRequestDto>.Failure("Chỉ có thể từ chối đơn đang Chờ duyệt.");

        var now = DateTime.UtcNow;
        entity.Status = "Rejected";
        entity.ApprovedByUserId = _currentUserService.UserId;
        entity.ApprovedAt = now;
        entity.RejectionReason = string.IsNullOrWhiteSpace(reason) ? "Không được phê duyệt" : reason.Trim();
        entity.UpdatedAt = now;
        entity.UpdatedBy = _currentUserService.Username ?? "System";

        await _context.SaveChangesAsync(ct);
        return Result<OvertimeRequestDto>.Success(MapOvertime(entity));
    }

    // ── Employee Contracts ──

    public async Task<Result<IReadOnlyList<EmployeeContractDto>>> GetContractsAsync(
        string? status = null,
        Guid? employeeId = null,
        bool expiringOnly = false,
        CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result<IReadOnlyList<EmployeeContractDto>>.Failure("Không xác định được doanh nghiệp.");

        var query = _context.EmployeeContracts
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId.Value && !x.IsDeleted);

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(x => x.Status == status.Trim());
        if (employeeId.HasValue && employeeId.Value != Guid.Empty)
            query = query.Where(x => x.EmployeeId == employeeId.Value);

        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        if (expiringOnly)
        {
            var limit = today.AddDays(30);
            query = query.Where(x => x.Status == "Active" && x.EndDate != null && x.EndDate <= limit);
        }

        var rows = await query
            .OrderByDescending(x => x.StartDate)
            .Take(200)
            .Select(c => new
            {
                c.Id,
                c.EmployeeId,
                EmployeeCode = c.Employee != null ? c.Employee.EmployeeCode : string.Empty,
                EmployeeName = c.Employee != null ? c.Employee.FullName : string.Empty,
                c.ContractNumber,
                c.ContractType,
                c.StartDate,
                c.EndDate,
                c.SignedSalary,
                c.AttachmentDocumentId,
                c.Status,
                c.Notes,
                c.CreatedAt
            })
            .ToListAsync(ct);

        var items = rows.Select(c =>
        {
            int? daysRemaining = c.EndDate.HasValue ? c.EndDate.Value.DayNumber - today.DayNumber : null;
            var isExpiringSoon = c.Status == "Active" && daysRemaining.HasValue && daysRemaining.Value <= 30;
            return new EmployeeContractDto(
                c.Id,
                c.EmployeeId,
                c.EmployeeCode,
                c.EmployeeName,
                c.ContractNumber,
                c.ContractType,
                c.StartDate,
                c.EndDate,
                c.SignedSalary,
                c.AttachmentDocumentId,
                c.Status,
                isExpiringSoon,
                daysRemaining,
                c.Notes,
                c.CreatedAt);
        }).ToList();

        return Result<IReadOnlyList<EmployeeContractDto>>.Success(items);
    }

    public async Task<Result<EmployeeContractDto>> CreateContractAsync(CreateEmployeeContractRequest request, CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result<EmployeeContractDto>.Failure("Không xác định được doanh nghiệp.");

        if (request.EndDate.HasValue && request.EndDate.Value < request.StartDate)
            return Result<EmployeeContractDto>.Failure("Ngày hết hạn hợp đồng phải sau ngày bắt đầu.");

        var employee = await _context.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == request.EmployeeId && e.CompanyId == companyId.Value && !e.IsDeleted, ct);
        if (employee is null)
            return Result<EmployeeContractDto>.Failure("Không tìm thấy hồ sơ nhân sự.");

        var contractNumber = string.IsNullOrWhiteSpace(request.ContractNumber)
            ? await GenerateNextContractNumberAsync(companyId.Value, ct)
            : request.ContractNumber.Trim().ToUpperInvariant();

        var exists = await _context.EmployeeContracts
            .IgnoreQueryFilters()
            .AnyAsync(c => c.CompanyId == companyId.Value && c.ContractNumber == contractNumber, ct);
        if (exists)
            return Result<EmployeeContractDto>.Failure($"Số hợp đồng '{contractNumber}' đã tồn tại.");

        var entity = new EmployeeContract
        {
            CompanyId = companyId.Value,
            BusinessUnitId = employee.BusinessUnitId,
            EmployeeId = employee.Id,
            ContractNumber = contractNumber,
            ContractType = NormalizeContractType(request.ContractType),
            StartDate = request.StartDate,
            EndDate = request.EndDate,
            SignedSalary = Math.Max(0m, request.SignedSalary),
            AttachmentDocumentId = request.AttachmentDocumentId,
            Status = string.IsNullOrWhiteSpace(request.Status) ? "Active" : request.Status.Trim(),
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            CreatedAt = DateTime.UtcNow,
            CreatedBy = _currentUserService.Username ?? "System"
        };

        _context.EmployeeContracts.Add(entity);
        await _context.SaveChangesAsync(ct);

        entity.Employee = employee;
        return Result<EmployeeContractDto>.Success(MapContract(entity, DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7))));
    }

    public async Task<Result<EmployeeContractDto>> UpdateContractAsync(Guid id, UpdateEmployeeContractRequest request, CancellationToken ct = default)
    {
        var entity = await _context.EmployeeContracts
            .Include(x => x.Employee)
            .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct);
        if (entity is null)
            return Result<EmployeeContractDto>.Failure("Không tìm thấy hợp đồng lao động.");

        if (request.EndDate.HasValue && request.EndDate.Value < request.StartDate)
            return Result<EmployeeContractDto>.Failure("Ngày hết hạn hợp đồng phải sau ngày bắt đầu.");

        entity.ContractType = NormalizeContractType(request.ContractType);
        entity.StartDate = request.StartDate;
        entity.EndDate = request.EndDate;
        entity.SignedSalary = Math.Max(0m, request.SignedSalary);
        entity.AttachmentDocumentId = request.AttachmentDocumentId;
        entity.Status = string.IsNullOrWhiteSpace(request.Status) ? entity.Status : request.Status.Trim();
        entity.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = _currentUserService.Username ?? "System";

        await _context.SaveChangesAsync(ct);
        return Result<EmployeeContractDto>.Success(MapContract(entity, DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7))));
    }

    public async Task<Result<bool>> DeleteContractAsync(Guid id, CancellationToken ct = default)
    {
        var entity = await _context.EmployeeContracts.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct);
        if (entity is null)
            return Result<bool>.Failure("Không tìm thấy hợp đồng.");

        entity.IsDeleted = true;
        entity.DeletedAt = DateTime.UtcNow;
        entity.DeletedBy = _currentUserService.Username ?? "System";
        await _context.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }

    // ── Employee Self-Service (/api/v1/me/...) ──

    public async Task<Result<SelfProfileDto>> GetMyProfileAsync(CancellationToken ct = default)
    {
        var emp = await FindCurrentUserEmployeeAsync(asTracking: false, ct);
        if (emp is null)
            return Result<SelfProfileDto>.Failure("Tài khoản hiện tại chưa được liên kết với hồ sơ nhân sự.");

        return Result<SelfProfileDto>.Success(MapSelfProfile(emp));
    }

    public async Task<Result<IReadOnlyList<PayslipDto>>> GetMyPayslipsAsync(CancellationToken ct = default)
    {
        var emp = await FindCurrentUserEmployeeAsync(asTracking: false, ct);
        if (emp is null)
            return Result<IReadOnlyList<PayslipDto>>.Failure("Tài khoản hiện tại chưa được liên kết với hồ sơ nhân sự.");

        var slips = await _context.Payslips
            .AsNoTracking()
            .Include(p => p.PayrollPeriod)
            .Where(p => p.EmployeeId == emp.Id && p.PayrollPeriod.Status != PayrollStatus.Cancelled)
            .OrderByDescending(p => p.PayrollPeriod.StartDate)
            .Take(24)
            .ToListAsync(ct);

        var dtos = slips.Select(ps => new PayslipDto(
            ps.Id,
            ps.PayrollPeriodId,
            ps.PayrollPeriod.Name,
            ps.EmployeeId,
            emp.EmployeeCode,
            emp.FullName,
            emp.Department?.Name,
            emp.Position,
            ps.BaseSalary,
            ps.StandardWorkDays,
            ps.ActualWorkDays,
            ps.GrossSalary,
            ps.Allowances,
            ps.Deductions,
            ps.NetSalary,
            ps.Status,
            ps.PublishedAt,
            ps.CreatedAt,
            ps.EmploymentType,
            ps.EmploymentType == EmploymentType.PART_TIME ? "Bán thời gian" : "Toàn thời gian",
            ps.PartTimeCalculationMethod,
            ps.PartTimeCalculationMethod == PartTimeCalculationMethod.HOURLY ? "Theo giờ" :
                ps.PartTimeCalculationMethod == PartTimeCalculationMethod.SHIFT ? "Theo ca" : null,
            ps.PartTimeUnitRate,
            ps.ActualWorkHours,
            ps.ActualShifts,
            ps.KpiBonus,
            ps.HealthInsurance,
            ps.TotalIncome != 0 ? ps.TotalIncome : ps.GrossSalary,
            ps.TotalDeductions != 0 ? ps.TotalDeductions : ps.Deductions,
            ps.WorkEarnings,
            ps.OvertimePay,
            ps.SocialInsuranceEmployee,
            ps.SocialInsuranceEmployer,
            ps.PersonalIncomeTax)).ToList();

        return Result<IReadOnlyList<PayslipDto>>.Success(dtos);
    }

    public async Task<Result<IReadOnlyList<AttendanceRecordDto>>> GetMyAttendanceAsync(DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default)
    {
        var emp = await FindCurrentUserEmployeeAsync(asTracking: false, ct);
        if (emp is null)
            return Result<IReadOnlyList<AttendanceRecordDto>>.Failure("Tài khoản hiện tại chưa được liên kết với hồ sơ nhân sự.");

        var query = _context.AttendanceRecords
            .AsNoTracking()
            .Where(a => a.EmployeeId == emp.Id);

        if (from.HasValue) query = query.Where(a => a.Date >= from.Value);
        if (to.HasValue) query = query.Where(a => a.Date <= to.Value);

        var records = await query
            .OrderByDescending(a => a.Date)
            .Take(120)
            .Select(a => new AttendanceRecordDto(
                a.Id,
                a.EmployeeId,
                emp.EmployeeCode,
                emp.FullName,
                emp.Department != null ? emp.Department.Name : null,
                a.Date,
                a.CheckInTime,
                a.CheckOutTime,
                a.WorkHours,
                a.Status,
                a.ImportBatchId,
                a.Source,
                a.LateMinutes,
                a.EarlyLeaveMinutes,
                a.ActualDurationMinutes,
                a.FaceConfidenceScore,
                a.VerificationProvider,
                a.SessionCount,
                a.Notes))
            .ToListAsync(ct);

        return Result<IReadOnlyList<AttendanceRecordDto>>.Success(records);
    }

    public async Task<Result<IReadOnlyList<LeaveRequestDto>>> GetMyLeaveRequestsAsync(CancellationToken ct = default)
    {
        var emp = await FindCurrentUserEmployeeAsync(asTracking: false, ct);
        if (emp is null)
            return Result<IReadOnlyList<LeaveRequestDto>>.Failure("Tài khoản hiện tại chưa được liên kết với hồ sơ nhân sự.");

        return await GetLeaveRequestsAsync(null, emp.Id, ct);
    }

    public async Task<Result<LeaveRequestDto>> SubmitMyLeaveRequestAsync(SelfCreateLeaveRequestDto request, CancellationToken ct = default)
    {
        var emp = await FindCurrentUserEmployeeAsync(asTracking: false, ct);
        if (emp is null)
            return Result<LeaveRequestDto>.Failure("Tài khoản hiện tại chưa được liên kết với hồ sơ nhân sự.");

        return await CreateLeaveRequestAsync(new CreateLeaveRequestDto(
            emp.Id,
            request.LeaveType,
            request.StartDate,
            request.EndDate,
            request.TotalDays,
            request.Reason), ct);
    }

    public async Task<Result<IReadOnlyList<OvertimeRequestDto>>> GetMyOvertimeRequestsAsync(CancellationToken ct = default)
    {
        var emp = await FindCurrentUserEmployeeAsync(asTracking: false, ct);
        if (emp is null)
            return Result<IReadOnlyList<OvertimeRequestDto>>.Failure("Tài khoản hiện tại chưa được liên kết với hồ sơ nhân sự.");

        return await GetOvertimeRequestsAsync(null, emp.Id, ct);
    }

    public async Task<Result<OvertimeRequestDto>> SubmitMyOvertimeRequestAsync(SelfCreateOvertimeRequestDto request, CancellationToken ct = default)
    {
        var emp = await FindCurrentUserEmployeeAsync(asTracking: false, ct);
        if (emp is null)
            return Result<OvertimeRequestDto>.Failure("Tài khoản hiện tại chưa được liên kết với hồ sơ nhân sự.");

        return await CreateOvertimeRequestAsync(new CreateOvertimeRequestDto(
            emp.Id,
            request.WorkDate,
            request.Hours,
            request.Multiplier,
            request.Reason), ct);
    }

    public async Task<Result<SelfProfileDto>> UpdateMyBankDetailsAsync(SelfUpdateBankDetailsRequest request, CancellationToken ct = default)
    {
        var emp = await FindCurrentUserEmployeeAsync(asTracking: true, ct);
        if (emp is null)
            return Result<SelfProfileDto>.Failure("Tài khoản hiện tại chưa được liên kết với hồ sơ nhân sự.");

        emp.BankName = string.IsNullOrWhiteSpace(request.BankName) ? null : request.BankName.Trim();
        emp.BankAccountNumber = string.IsNullOrWhiteSpace(request.BankAccountNumber)
            ? null
            : new string(request.BankAccountNumber.Where(char.IsLetterOrDigit).ToArray());
        emp.BankAccountHolder = string.IsNullOrWhiteSpace(request.BankAccountHolder) ? null : request.BankAccountHolder.Trim().ToUpperInvariant();
        emp.UpdatedAt = DateTime.UtcNow;
        emp.UpdatedBy = _currentUserService.Username ?? "System";

        await _context.SaveChangesAsync(ct);
        return Result<SelfProfileDto>.Success(MapSelfProfile(emp));
    }

    private async Task<Employee?> FindCurrentUserEmployeeAsync(bool asTracking, CancellationToken ct)
    {
        var companyId = _currentUserService.CompanyId;
        var userId = _currentUserService.UserId;
        if (!companyId.HasValue || !userId.HasValue) return null;

        var q = _context.Employees.Include(e => e.Department).AsQueryable();
        if (!asTracking) q = q.AsNoTracking();

        return await q.FirstOrDefaultAsync(e => e.CompanyId == companyId.Value && e.UserId == userId.Value && !e.IsDeleted, ct);
    }

    private async Task<string> GenerateNextContractNumberAsync(Guid companyId, CancellationToken ct)
    {
        var year = DateTime.UtcNow.AddHours(7).Year;
        var prefix = $"HDLD-{year}-";
        var count = await _context.EmployeeContracts
            .IgnoreQueryFilters()
            .CountAsync(c => c.CompanyId == companyId && c.ContractNumber.StartsWith(prefix), ct);
        return $"{prefix}{(count + 1):0000}";
    }

    private static string NormalizeLeaveType(string? type) => type?.Trim() switch
    {
        "Sick" or "Ốm đau" => "Sick",
        "Unpaid" or "Không lương" => "Unpaid",
        "Maternity" or "Thai sản" => "Maternity",
        _ => "Annual"
    };

    private static string NormalizeContractType(string? type) => type?.Trim() switch
    {
        "Probation" or "Thử việc" => "Probation",
        "Indefinite" or "Không thời hạn" => "Indefinite",
        "Collaborator" or "CTV" => "Collaborator",
        _ => "FixedTerm"
    };

    private static LeaveRequestDto MapLeave(LeaveRequest x) => new(
        x.Id,
        x.EmployeeId,
        x.Employee?.EmployeeCode ?? string.Empty,
        x.Employee?.FullName ?? string.Empty,
        x.LeaveType,
        x.StartDate,
        x.EndDate,
        x.TotalDays,
        x.Reason,
        x.Status,
        x.ApprovedByUserId,
        x.ApprovedAt,
        x.RejectionReason,
        x.CreatedAt);

    private static OvertimeRequestDto MapOvertime(OvertimeRequest x) => new(
        x.Id,
        x.EmployeeId,
        x.Employee?.EmployeeCode ?? string.Empty,
        x.Employee?.FullName ?? string.Empty,
        x.WorkDate,
        x.Hours,
        x.Multiplier,
        x.Reason,
        x.Status,
        x.ApprovedByUserId,
        x.ApprovedAt,
        x.RejectionReason,
        x.CreatedAt);

    private static EmployeeContractDto MapContract(EmployeeContract c, DateOnly today)
    {
        int? daysRemaining = c.EndDate.HasValue ? c.EndDate.Value.DayNumber - today.DayNumber : null;
        var isExpiringSoon = c.Status == "Active" && daysRemaining.HasValue && daysRemaining.Value <= 30;
        return new EmployeeContractDto(
            c.Id,
            c.EmployeeId,
            c.Employee?.EmployeeCode ?? string.Empty,
            c.Employee?.FullName ?? string.Empty,
            c.ContractNumber,
            c.ContractType,
            c.StartDate,
            c.EndDate,
            c.SignedSalary,
            c.AttachmentDocumentId,
            c.Status,
            isExpiringSoon,
            daysRemaining,
            c.Notes,
            c.CreatedAt);
    }

    private static SelfProfileDto MapSelfProfile(Employee emp) => new(
        emp.Id,
        emp.EmployeeCode,
        emp.FullName,
        emp.Email,
        emp.Phone,
        emp.Position,
        emp.Department?.Name,
        emp.BaseSalary,
        emp.BankName,
        emp.BankAccountNumber,
        emp.BankAccountHolder,
        emp.HasSocialInsurance,
        emp.InsuranceSalaryBase,
        emp.DependentsCount);
}
