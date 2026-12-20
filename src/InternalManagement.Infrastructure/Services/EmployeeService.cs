using System.Globalization;
using InternalManagement.Domain.Entities.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.HrPayroll.DTOs;
using InternalManagement.Application.Features.HrPayroll.Services;
using InternalManagement.Application.Features.Integration.Interfaces;
using InternalManagement.Application.Features.Saas.DTOs;
using InternalManagement.Application.Features.Saas.Services;
using InternalManagement.Domain.Entities.CscaInterview;
using InternalManagement.Domain.Entities.HrPayroll;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Services;

public sealed class EmployeeService : IEmployeeService
{
    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly ILogger<EmployeeService> _logger;
    private readonly ILmsOutboxDispatcher? _lmsOutboxDispatcher;
    private readonly ITenantQuotaService? _quotaService;

    public EmployeeService(
        IApplicationDbContext db,
        ICurrentUserService currentUser,
        ILogger<EmployeeService> logger,
        ILmsOutboxDispatcher? lmsOutboxDispatcher = null,
        ITenantQuotaService? quotaService = null)
    {
        _db = db;
        _currentUser = currentUser;
        _logger = logger;
        _lmsOutboxDispatcher = lmsOutboxDispatcher;
        _quotaService = quotaService;
    }

    private async Task<Guid> GetCompanyIdAsync(CancellationToken ct)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue || companyId.Value == Guid.Empty)
        {
            var company = await _db.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Code == "MOLI", ct);
            companyId = company?.Id ?? Guid.Empty;
        }

        return companyId.Value;
    }

    public async Task<PaginatedResult<EmployeeDto>> GetEmployeesAsync(
        string? search, Guid? departmentId, string? status, int pageIndex, int pageSize, CancellationToken ct,
        Guid? businessUnitId = null, string? businessSegment = null)
    {
        var companyId = await GetCompanyIdAsync(ct);
        var scopedBusinessUnitIds = await ResolveBusinessUnitIdsAsync(companyId, businessUnitId, businessSegment, ct);
        var query = _db.Employees
            .AsNoTracking()
            .Where(e => !e.IsDeleted && e.CompanyId == companyId)
            .Include(e => e.Department)
            .Include(e => e.User)
            .AsQueryable();

        if (scopedBusinessUnitIds != null)
        {
            query = query.Where(e => e.BusinessUnitId.HasValue && scopedBusinessUnitIds.Contains(e.BusinessUnitId.Value));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(e => e.EmployeeCode.ToLower().Contains(s) ||
                                     e.FullName.ToLower().Contains(s) ||
                                     e.Email.ToLower().Contains(s) ||
                                     (e.Phone != null && e.Phone.Contains(s)) ||
                                     (e.Position != null && e.Position.ToLower().Contains(s)));
        }

        if (departmentId.HasValue && departmentId.Value != Guid.Empty)
        {
            query = query.Where(e => e.DepartmentId == departmentId.Value);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalizedStatus = status.Trim().ToUpperInvariant();
            query = normalizedStatus switch
            {
                "WORKING" => query.Where(e => e.Status == "Active" || e.Status == "Probation" || e.Status == "OnLeave"),
                "RESIGNED" => query.Where(e => e.Status == "Resigned" || e.Status == "Inactive"),
                "BLACKLISTED" => query.Where(e => e.Status == "Blacklisted"),
                _ => query.Where(e => e.Status.ToUpper() == normalizedStatus)
            };
        }

        var count = await query.CountAsync(ct);
        var items = await query
            .OrderBy(e => e.EmployeeCode)
            .Skip((pageIndex - 1) * pageSize)
            .Take(pageSize)
            .Select(e => new EmployeeDto(
                e.Id,
                e.CompanyId,
                e.BusinessUnitId,
                null,
                e.DepartmentId,
                e.Department != null ? e.Department.Name : null,
                e.UserId,
                e.User != null ? e.User.Username : null,
                e.EmployeeCode,
                e.FullName,
                e.Email,
                e.Phone,
                e.Position,
                e.BaseSalary,
                e.JoinedDate,
                e.Status,
                e.CreatedAt,
                e.EmploymentType,
                e.EmploymentType == EmploymentType.PART_TIME ? "Bán thời gian" : "Toàn thời gian",
                e.PartTimeCalculationMethod,
                e.PartTimeCalculationMethod == PartTimeCalculationMethod.HOURLY ? "Theo giờ" :
                    e.PartTimeCalculationMethod == PartTimeCalculationMethod.SHIFT ? "Theo ca" :
                    e.PartTimeCalculationMethod == PartTimeCalculationMethod.OUTPUT ? "Theo đầu việc" : null,
                e.PartTimeUnitRate,
                e.CvUrlOrPath,
                e.ProfessionalSummary,
                e.Skills,
                e.Experience,
                e.StatusChangedAt,
                e.StatusReason,
                e.HasSocialInsurance,
                e.InsuranceSalaryBase,
                e.DependentsCount))
            .ToListAsync(ct);

        var pageBusinessUnitIds = items
            .Where(e => e.BusinessUnitId.HasValue)
            .Select(e => e.BusinessUnitId!.Value)
            .Distinct()
            .ToList();
        if (pageBusinessUnitIds.Count > 0)
        {
            var businessUnitNames = await _db.BusinessUnits
                .AsNoTracking()
                .Where(b => b.CompanyId == companyId && pageBusinessUnitIds.Contains(b.Id))
                .ToDictionaryAsync(b => b.Id, b => b.Name, ct);
            items = items
                .Select(e => e.BusinessUnitId.HasValue && businessUnitNames.TryGetValue(e.BusinessUnitId.Value, out var name)
                    ? e with { BusinessUnitName = name }
                    : e)
                .ToList();
        }

        return new PaginatedResult<EmployeeDto>(items, count, pageIndex, pageSize);
    }

    public async Task<Result<EmployeeDetailDto>> GetEmployeeByIdAsync(Guid id, CancellationToken ct)
    {
        var companyId = await GetCompanyIdAsync(ct);
        var emp = await _db.Employees
            .AsNoTracking()
            .Where(e => e.Id == id && !e.IsDeleted && e.CompanyId == companyId)
            .Select(e => new
            {
                e.Id,
                e.CompanyId,
                e.BusinessUnitId,
                e.DepartmentId,
                DepartmentName = e.Department != null ? e.Department.Name : null,
                e.UserId,
                Username = e.User != null ? e.User.Username : null,
                e.EmployeeCode,
                e.FullName,
                e.Email,
                e.Phone,
                e.Position,
                e.BaseSalary,
                e.JoinedDate,
                e.Status,
                e.CreatedAt,
                AttendanceCount = e.AttendanceRecords.Count,
                PayslipCount = e.Payslips.Count,
                e.EmploymentType,
                e.PartTimeCalculationMethod,
                e.PartTimeUnitRate,
                e.CvUrlOrPath,
                e.ProfessionalSummary,
                e.Skills,
                e.Experience,
                e.StatusChangedAt,
                e.StatusReason,
                e.HasSocialInsurance,
                e.InsuranceSalaryBase,
                e.DependentsCount
            })
            .FirstOrDefaultAsync(ct);

        if (emp == null)
        {
            return Result<EmployeeDetailDto>.Failure("Không tìm thấy nhân viên.");
        }

        var businessUnitName = emp.BusinessUnitId.HasValue
            ? await _db.BusinessUnits.AsNoTracking()
                .Where(b => b.Id == emp.BusinessUnitId.Value && b.CompanyId == companyId)
                .Select(b => b.Name)
                .FirstOrDefaultAsync(ct)
            : null;

        var detail = new EmployeeDetailDto(
            emp.Id,
            emp.CompanyId,
            emp.BusinessUnitId,
            businessUnitName,
            emp.DepartmentId,
            emp.DepartmentName,
            emp.UserId,
            emp.Username,
            emp.EmployeeCode,
            emp.FullName,
            emp.Email,
            emp.Phone,
            emp.Position,
            emp.BaseSalary,
            emp.JoinedDate,
            emp.Status,
            emp.CreatedAt,
            emp.AttendanceCount,
            emp.PayslipCount,
            emp.EmploymentType,
            GetEmploymentTypeNameVi(emp.EmploymentType),
            emp.PartTimeCalculationMethod,
            GetPartTimeMethodNameVi(emp.PartTimeCalculationMethod),
            emp.PartTimeUnitRate,
            emp.CvUrlOrPath,
            emp.ProfessionalSummary,
            emp.Skills,
            emp.Experience,
            emp.StatusChangedAt,
            emp.StatusReason,
            emp.HasSocialInsurance,
            emp.InsuranceSalaryBase,
            emp.DependentsCount);

        return Result<EmployeeDetailDto>.Success(detail);
    }

    public async Task<Result<string>> GetNextEmployeeCodeAsync(CancellationToken ct)
    {
        var companyId = await GetCompanyIdAsync(ct);
        var nextCode = await GenerateNextEmployeeCodeAsync(companyId, ct);
        return Result<string>.Success(nextCode);
    }

    public async Task<Result<EmployeePaymentDetailsDto>> GetEmployeePaymentDetailsAsync(Guid id, CancellationToken ct)
    {
        var companyId = await GetCompanyIdAsync(ct);
        var employee = await _db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == id && e.CompanyId == companyId && !e.IsDeleted, ct);
        if (employee is null)
            return Result<EmployeePaymentDetailsDto>.Failure("Không tìm thấy nhân viên.");

        return Result<EmployeePaymentDetailsDto>.Success(new EmployeePaymentDetailsDto(
            employee.Id, employee.BankName, employee.BankAccountNumber, employee.BankAccountHolder));
    }

    private async Task<string> GenerateNextEmployeeCodeAsync(Guid companyId, CancellationToken ct)
    {
        var yearPrefix = DateTime.UtcNow.ToString("yy", CultureInfo.InvariantCulture);
        var prefix = $"MOLY-{yearPrefix}";

        var existingCodes = await _db.Employees
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId && !e.IsDeleted && e.EmployeeCode.StartsWith(prefix))
            .Select(e => e.EmployeeCode)
            .ToListAsync(ct);

        var maxSeq = 0;
        foreach (var code in existingCodes)
        {
            var numPart = code.Substring(prefix.Length).Trim();
            if (int.TryParse(numPart, out var seq) && seq > maxSeq)
            {
                maxSeq = seq;
            }
        }

        if (maxSeq == 0)
        {
            var allMolyCodes = await _db.Employees
                .AsNoTracking()
                .Where(e => e.CompanyId == companyId && !e.IsDeleted && e.EmployeeCode.StartsWith("MOLY-"))
                .Select(e => e.EmployeeCode)
                .ToListAsync(ct);

            foreach (var code in allMolyCodes)
            {
                var digits = new string(code.Where(char.IsDigit).ToArray());
                if (digits.Length >= 3 && int.TryParse(digits.Substring(Math.Max(0, digits.Length - 3)), out var seq) && seq > maxSeq)
                {
                    maxSeq = seq;
                }
            }
        }

        var nextSeq = Math.Max(maxSeq + 1, 1);
        return $"MOLY-{yearPrefix}{nextSeq:D3}";
    }

    private async Task<bool> IsEducationTeacherCandidateAsync(Employee employee, CancellationToken ct)
    {
        if (employee.BusinessUnitId.HasValue)
        {
            var buCode = await _db.BusinessUnits.AsNoTracking()
                .Where(b => b.Id == employee.BusinessUnitId.Value && b.CompanyId == employee.CompanyId)
                .Select(b => b.Code)
                .FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(buCode))
            {
                if (string.Equals(buCode, "CSCA", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(buCode, "EDTECH", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                // Explicitly skip non-education units (e.g., Fashion/Warehouse) unless assigned to a class.
                return await _db.CscaClassStaffs.AsNoTracking()
                    .AnyAsync(s => s.EmployeeId == employee.Id && s.Class.CompanyId == employee.CompanyId && !s.Class.IsDeleted, ct);
            }
        }

        if (!string.IsNullOrWhiteSpace(employee.Position))
        {
            var pos = employee.Position.Trim().ToLowerInvariant();
            if (pos.Contains("giáo viên") || pos.Contains("giảng viên") || pos.Contains("trợ giảng") ||
                pos.Contains("teacher") || pos.Contains("mentor") || pos.Contains("tutor"))
            {
                return true;
            }
        }

        return await _db.CscaClassStaffs.AsNoTracking()
            .AnyAsync(s => s.EmployeeId == employee.Id && s.Class.CompanyId == employee.CompanyId && !s.Class.IsDeleted, ct);
    }

    private async Task TrySyncTeacherToLmsAsync(Employee employee, CancellationToken ct)
    {
        try
        {
            if (!await IsEducationTeacherCandidateAsync(employee, ct))
                return;

            var link = await _db.LmsCourseLinks.FirstOrDefaultAsync(l =>
                l.CompanyId == employee.CompanyId &&
                l.SourceSystem == LmsIntegrationSourceSystems.CscaCourseLms &&
                l.Status != IntegrationStatus.Pending, ct);

            if (link is null) return;

            var now = DateTime.UtcNow;
            var correlationId = Guid.NewGuid().ToString("N");
            string? deptName = null;
            if (employee.DepartmentId.HasValue)
            {
                var dept = await _db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == employee.DepartmentId.Value, ct);
                deptName = dept?.Name;
            }

            LmsManagementOutboxQueue.Queue(_db, _currentUser, link, "teacher.upserted", new
            {
                TeacherSourceId = employee.Id.ToString("N"),
                LegacyTeacherSourceIds = new[] { employee.EmployeeCode },
                TeacherCode = employee.EmployeeCode,
                employee.FullName,
                employee.Email,
                Phone = employee.Phone,
                employee.Position,
                Department = deptName,
                HourlyRate = employee.PartTimeUnitRate ?? 0m,
                BaseSalary = employee.BaseSalary,
                AccountStatus = LmsTeacherRosterSync.HasActiveAccount(employee) ? "active" : "suspended",
                SourceUpdatedAt = now
            }, now, correlationId);

            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not queue LMS sync for employee {EmployeeId}", employee.Id);
        }
    }

    public async Task<Result<EmployeeDto>> CreateEmployeeAsync(CreateEmployeeRequest request, CancellationToken ct)
    {
        var companyId = await GetCompanyIdAsync(ct);

        if (_quotaService is not null && companyId != Guid.Empty)
        {
            await _quotaService.EnsureWithinQuotaAsync(companyId, QuotaResource.Employees, ct: ct);
        }

        var employeeCode = !string.IsNullOrWhiteSpace(request.EmployeeCode) ? request.EmployeeCode.Trim() : await GenerateNextEmployeeCodeAsync(companyId, ct);

        if (string.IsNullOrWhiteSpace(request.FullName))
        {
            return Result<EmployeeDto>.Failure("Họ và tên nhân viên không được để trống.");
        }

        var compensationValidation = ValidateCompensation(
            request.EmploymentType,
            request.BaseSalary,
            request.PartTimeCalculationMethod,
            request.PartTimeUnitRate);
        if (compensationValidation != null)
        {
            return Result<EmployeeDto>.Failure(compensationValidation);
        }

        var bankName = NormalizeOptional(request.BankName);
        var bankAccountNumber = NormalizeAccountNumber(request.BankAccountNumber);
        var bankAccountHolder = NormalizeOptional(request.BankAccountHolder);
        var paymentValidation = ValidatePaymentDetails(bankName, bankAccountNumber, bankAccountHolder);
        if (paymentValidation != null)
            return Result<EmployeeDto>.Failure(paymentValidation);

        if (request.BusinessUnitId.HasValue && !await IsValidBusinessUnitAsync(companyId, request.BusinessUnitId.Value, ct))
        {
            return Result<EmployeeDto>.Failure("Đơn vị kinh doanh của nhân viên không hợp lệ.");
        }

        var linkedUsername = await ValidateEmployeeUserLinkAsync(companyId, request.UserId, null, ct);
        if (linkedUsername is null && request.UserId.HasValue)
        {
            return Result<EmployeeDto>.Failure("Tài khoản liên kết không hợp lệ, đã bị khóa hoặc đã liên kết với nhân viên khác.");
        }

        var codeExists = await _db.Employees.AnyAsync(e =>
            !e.IsDeleted && e.CompanyId == companyId && e.EmployeeCode == employeeCode, ct);
        if (codeExists)
        {
            return Result<EmployeeDto>.Failure($"Mã nhân viên '{employeeCode}' đã tồn tại trong hệ thống.");
        }

        var normalizedEmail = NormalizeEmail(request.Email);
        var emailExists = await _db.Employees.AnyAsync(e =>
            !e.IsDeleted && e.CompanyId == companyId && e.Email.ToLower() == normalizedEmail, ct);
        if (emailExists)
        {
            return Result<EmployeeDto>.Failure($"Email nhân viên '{request.Email.Trim()}' đã tồn tại trong hệ thống.");
        }

        var employeeStatus = NormalizeEmployeeStatus(request.Status);
        var emp = new Employee
        {
            CompanyId = companyId,
            BusinessUnitId = request.BusinessUnitId,
            DepartmentId = request.DepartmentId,
            UserId = request.UserId,
            EmployeeCode = employeeCode.ToUpperInvariant(),
            FullName = request.FullName.Trim(),
            Email = normalizedEmail,
            Phone = request.Phone?.Trim(),
            Position = request.Position?.Trim(),
            BaseSalary = request.BaseSalary,
            EmploymentType = request.EmploymentType,
            PartTimeCalculationMethod = request.EmploymentType == EmploymentType.PART_TIME
                ? request.PartTimeCalculationMethod
                : null,
            PartTimeUnitRate = request.EmploymentType == EmploymentType.PART_TIME
                ? request.PartTimeUnitRate
                : null,
            BankName = bankName,
            BankAccountNumber = bankAccountNumber,
            BankAccountHolder = bankAccountHolder,
            HasSocialInsurance = request.HasSocialInsurance,
            InsuranceSalaryBase = request.InsuranceSalaryBase,
            DependentsCount = Math.Max(0, request.DependentsCount),
            CvUrlOrPath = NormalizeOptional(request.CvUrlOrPath),
            ProfessionalSummary = NormalizeOptional(request.ProfessionalSummary),
            Skills = NormalizeOptional(request.Skills),
            Experience = NormalizeOptional(request.Experience),
            JoinedDate = NormalizeCalendarDate(request.JoinedDate) ?? DateTime.UtcNow,
            Status = employeeStatus,
            StatusChangedAt = NormalizeInstant(request.StatusChangedAt) ?? (employeeStatus == "Active" ? null : DateTime.UtcNow),
            StatusReason = NormalizeOptional(request.StatusReason),
            CreatedBy = _currentUser.Username ?? "system",
            CreatedAt = DateTime.UtcNow
        };

        _db.Employees.Add(emp);
        await _db.SaveChangesAsync(ct);
        await TrySyncTeacherToLmsAsync(emp, ct);
        await TryDispatchLmsOutboxAsync(ct);

        var deptName = request.DepartmentId.HasValue
            ? (await _db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == request.DepartmentId.Value, ct))?.Name
            : null;
        var businessUnitName = emp.BusinessUnitId.HasValue
            ? await _db.BusinessUnits.AsNoTracking()
                .Where(b => b.Id == emp.BusinessUnitId.Value && b.CompanyId == companyId)
                .Select(b => b.Name)
                .FirstOrDefaultAsync(ct)
            : null;

        var dto = new EmployeeDto(
            emp.Id,
            emp.CompanyId,
            emp.BusinessUnitId,
            businessUnitName,
            emp.DepartmentId,
            deptName,
            emp.UserId,
            linkedUsername,
            emp.EmployeeCode,
            emp.FullName,
            emp.Email,
            emp.Phone,
            emp.Position,
            emp.BaseSalary,
            emp.JoinedDate,
            emp.Status,
            emp.CreatedAt,
            emp.EmploymentType,
            GetEmploymentTypeNameVi(emp.EmploymentType),
            emp.PartTimeCalculationMethod,
            GetPartTimeMethodNameVi(emp.PartTimeCalculationMethod),
            emp.PartTimeUnitRate,
            emp.CvUrlOrPath,
            emp.ProfessionalSummary,
            emp.Skills,
            emp.Experience,
            emp.StatusChangedAt,
            emp.StatusReason,
            emp.HasSocialInsurance,
            emp.InsuranceSalaryBase,
            emp.DependentsCount);

        return Result<EmployeeDto>.Success(dto);
    }

    public async Task<Result<EmployeeDto>> UpdateEmployeeAsync(Guid id, UpdateEmployeeRequest request, CancellationToken ct)
    {
        var companyId = await GetCompanyIdAsync(ct);
        var emp = await _db.Employees.FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted && e.CompanyId == companyId, ct);
        if (emp == null)
        {
            return Result<EmployeeDto>.Failure("Không tìm thấy nhân viên cần cập nhật.");
        }

        var normalizedEmail = NormalizeEmail(request.Email);
        var emailExists = await _db.Employees.AnyAsync(e =>
            !e.IsDeleted && e.CompanyId == companyId && e.Id != emp.Id && e.Email.ToLower() == normalizedEmail, ct);
        if (emailExists)
        {
            return Result<EmployeeDto>.Failure($"Email nhân viên '{request.Email.Trim()}' đã tồn tại trong hệ thống.");
        }

        var previousFullName = emp.FullName;
        var previousEmail = emp.Email;
        var previousStatus = emp.Status;
        var previousBaseSalary = emp.BaseSalary;
        var previousPartTimeUnitRate = emp.PartTimeUnitRate;
        var linkedTeacherClasses = await LoadLinkedTeacherClassesAsync(emp, ct);

        var employmentType = request.EmploymentType ?? emp.EmploymentType;
        var partTimeMethod = request.PartTimeCalculationMethod ?? emp.PartTimeCalculationMethod;
        var partTimeUnitRate = partTimeMethod == PartTimeCalculationMethod.OUTPUT
            ? null : request.PartTimeUnitRate ?? emp.PartTimeUnitRate;
        var compensationValidation = ValidateCompensation(
            employmentType,
            request.BaseSalary,
            partTimeMethod,
            partTimeUnitRate);
        if (compensationValidation != null)
        {
            return Result<EmployeeDto>.Failure(compensationValidation);
        }

        var bankName = request.BankName is null ? emp.BankName : NormalizeOptional(request.BankName);
        var bankAccountNumber = request.BankAccountNumber is null
            ? emp.BankAccountNumber : NormalizeAccountNumber(request.BankAccountNumber);
        var bankAccountHolder = request.BankAccountHolder is null
            ? emp.BankAccountHolder : NormalizeOptional(request.BankAccountHolder);
        var paymentValidation = ValidatePaymentDetails(bankName, bankAccountNumber, bankAccountHolder);
        if (paymentValidation != null)
            return Result<EmployeeDto>.Failure(paymentValidation);

        if (request.BusinessUnitId.HasValue && !await IsValidBusinessUnitAsync(companyId, request.BusinessUnitId.Value, ct))
        {
            return Result<EmployeeDto>.Failure("Đơn vị kinh doanh của nhân viên không hợp lệ.");
        }

        var linkedUsername = emp.UserId.HasValue
            ? await _db.Users.AsNoTracking()
                .Where(user => user.Id == emp.UserId.Value && user.CompanyId == companyId && !user.IsDeleted)
                .Select(user => user.Username)
                .FirstOrDefaultAsync(ct)
            : null;
        if (request.UserId.HasValue)
        {
            linkedUsername = await ValidateEmployeeUserLinkAsync(companyId, request.UserId, emp.Id, ct);
            if (linkedUsername is null)
            {
                return Result<EmployeeDto>.Failure("Tài khoản liên kết không hợp lệ, đã bị khóa hoặc đã liên kết với nhân viên khác.");
            }

            emp.UserId = request.UserId;
        }

        emp.FullName = request.FullName.Trim();
        emp.Email = normalizedEmail;
        emp.Phone = request.Phone?.Trim();
        emp.Position = request.Position?.Trim();
        emp.BaseSalary = request.BaseSalary;
        emp.EmploymentType = employmentType;
        emp.PartTimeCalculationMethod = employmentType == EmploymentType.PART_TIME ? partTimeMethod : null;
        emp.PartTimeUnitRate = employmentType == EmploymentType.PART_TIME ? partTimeUnitRate : null;
        emp.BankName = bankName;
        emp.BankAccountNumber = bankAccountNumber;
        emp.BankAccountHolder = bankAccountHolder;
        emp.HasSocialInsurance = request.HasSocialInsurance;
        emp.InsuranceSalaryBase = request.InsuranceSalaryBase;
        emp.DependentsCount = Math.Max(0, request.DependentsCount);
        if (request.CvUrlOrPath != null) emp.CvUrlOrPath = NormalizeOptional(request.CvUrlOrPath);
        if (request.ProfessionalSummary != null) emp.ProfessionalSummary = NormalizeOptional(request.ProfessionalSummary);
        if (request.Skills != null) emp.Skills = NormalizeOptional(request.Skills);
        if (request.Experience != null) emp.Experience = NormalizeOptional(request.Experience);
        emp.DepartmentId = request.DepartmentId;
        emp.BusinessUnitId = request.BusinessUnitId;
        if (request.JoinedDate.HasValue) emp.JoinedDate = NormalizeCalendarDate(request.JoinedDate);
        var requestedStatus = NormalizeEmployeeStatus(request.Status);
        if (!string.Equals(emp.Status, requestedStatus, StringComparison.OrdinalIgnoreCase))
        {
            emp.Status = requestedStatus;
            emp.StatusChangedAt = NormalizeInstant(request.StatusChangedAt) ?? DateTime.UtcNow;
            emp.StatusReason = NormalizeOptional(request.StatusReason);
        }
        else
        {
            if (request.StatusChangedAt.HasValue) emp.StatusChangedAt = NormalizeInstant(request.StatusChangedAt);
            if (request.StatusReason != null) emp.StatusReason = NormalizeOptional(request.StatusReason);
        }
        emp.UpdatedAt = DateTime.UtcNow;
        emp.UpdatedBy = _currentUser.Username ?? "system";

        var teacherIdentityChanged =
            !string.Equals(previousFullName, emp.FullName, StringComparison.Ordinal) ||
            !string.Equals(previousEmail, emp.Email, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(previousStatus, emp.Status, StringComparison.OrdinalIgnoreCase) ||
            previousBaseSalary != emp.BaseSalary ||
            previousPartTimeUnitRate != emp.PartTimeUnitRate;
        if (previousPartTimeUnitRate != emp.PartTimeUnitRate)
            SyncInheritedClassStaffRates(emp, previousPartTimeUnitRate, linkedTeacherClasses);

        if (teacherIdentityChanged && linkedTeacherClasses.Count > 0)
        {
            var syncError = await QueueTeacherRosterUpdatesAsync(
                emp,
                linkedTeacherClasses,
                revokeAssignments: !LmsTeacherRosterSync.HasActiveAccount(emp),
                ct);
            if (syncError is not null)
                return Result<EmployeeDto>.Failure(syncError);
        }

        await _db.SaveChangesAsync(ct);
        if (teacherIdentityChanged && linkedTeacherClasses.Count == 0)
            await TrySyncTeacherToLmsAsync(emp, ct);
        if (teacherIdentityChanged)
            await TryDispatchLmsOutboxAsync(ct);

        var deptName = emp.DepartmentId.HasValue
            ? (await _db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == emp.DepartmentId.Value, ct))?.Name
            : null;
        var businessUnitName = emp.BusinessUnitId.HasValue
            ? await _db.BusinessUnits.AsNoTracking()
                .Where(b => b.Id == emp.BusinessUnitId.Value && b.CompanyId == companyId)
                .Select(b => b.Name)
                .FirstOrDefaultAsync(ct)
            : null;

        var dto = new EmployeeDto(
            emp.Id,
            emp.CompanyId,
            emp.BusinessUnitId,
            businessUnitName,
            emp.DepartmentId,
            deptName,
            emp.UserId,
            linkedUsername,
            emp.EmployeeCode,
            emp.FullName,
            emp.Email,
            emp.Phone,
            emp.Position,
            emp.BaseSalary,
            emp.JoinedDate,
            emp.Status,
            emp.CreatedAt,
            emp.EmploymentType,
            GetEmploymentTypeNameVi(emp.EmploymentType),
            emp.PartTimeCalculationMethod,
            GetPartTimeMethodNameVi(emp.PartTimeCalculationMethod),
            emp.PartTimeUnitRate,
            emp.CvUrlOrPath,
            emp.ProfessionalSummary,
            emp.Skills,
            emp.Experience,
            emp.StatusChangedAt,
            emp.StatusReason,
            emp.HasSocialInsurance,
            emp.InsuranceSalaryBase,
            emp.DependentsCount);

        return Result<EmployeeDto>.Success(dto);
    }

    public async Task<Result<bool>> DeleteEmployeeAsync(Guid id, CancellationToken ct)
    {
        var companyId = await GetCompanyIdAsync(ct);
        var emp = await _db.Employees.FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted && e.CompanyId == companyId, ct);
        if (emp == null)
        {
            return Result<bool>.Failure("Không tìm thấy nhân viên cần xóa.");
        }

        var linkedTeacherClasses = await LoadLinkedTeacherClassesAsync(emp, ct);
        emp.IsDeleted = true;
        emp.DeletedAt = DateTime.UtcNow;
        emp.DeletedBy = _currentUser.Username ?? "system";

        var syncError = await QueueTeacherRosterUpdatesAsync(
            emp,
            linkedTeacherClasses,
            revokeAssignments: true,
            ct);
        if (syncError is not null)
            return Result<bool>.Failure(syncError);

        await _db.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }

    // The UI sends a calendar day from DatePicker. Preserve that day when storing it in UTC.
    private static DateTime? NormalizeCalendarDate(DateTime? value) => value.HasValue
        ? DateTime.SpecifyKind(value.Value.Date, DateTimeKind.Utc)
        : null;

    private static DateTime? NormalizeInstant(DateTime? value) => value?.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.Value.ToUniversalTime(),
        DateTimeKind.Unspecified => DateTime.SpecifyKind(value.Value, DateTimeKind.Utc),
        _ => null
    };

    private static string? ValidateCompensation(
        EmploymentType employmentType,
        decimal baseSalary,
        PartTimeCalculationMethod? partTimeMethod,
        decimal? partTimeUnitRate)
    {
        if (baseSalary < 0)
        {
            return "Lương cơ bản không được âm.";
        }

        if (employmentType == EmploymentType.PART_TIME && !partTimeMethod.HasValue)
        {
            return "Nhân sự bán thời gian phải chọn cách tính lương theo giờ, theo ca hoặc theo đầu việc.";
        }

        if (employmentType == EmploymentType.PART_TIME && partTimeMethod != PartTimeCalculationMethod.OUTPUT &&
            (!partTimeUnitRate.HasValue || partTimeUnitRate <= 0))
        {
            return "Nhân sự bán thời gian phải có đơn giá lớn hơn 0.";
        }

        if (employmentType == EmploymentType.PART_TIME && partTimeMethod == PartTimeCalculationMethod.OUTPUT &&
            partTimeUnitRate.GetValueOrDefault() > 0)
            return "Nhân sự theo đầu việc nhập đơn giá ở từng đầu việc, không đặt đơn giá thời gian.";

        return null;
    }

    private static string GetEmploymentTypeNameVi(EmploymentType employmentType) =>
        employmentType == EmploymentType.PART_TIME ? "Bán thời gian" : "Toàn thời gian";

    private static string? GetPartTimeMethodNameVi(PartTimeCalculationMethod? method) => method switch
    {
        PartTimeCalculationMethod.HOURLY => "Theo giờ",
        PartTimeCalculationMethod.SHIFT => "Theo ca",
        PartTimeCalculationMethod.OUTPUT => "Theo đầu việc",
        _ => null
    };

    private static string? ValidatePaymentDetails(string? bankName, string? accountNumber, string? accountHolder)
    {
        if (bankName is null && accountNumber is null && accountHolder is null)
            return null;
        if (bankName is null || accountNumber is null || accountHolder is null)
            return "Thông tin chuyển khoản phải có đủ ngân hàng, số tài khoản và tên chủ tài khoản.";
        if (bankName.Length > 120 || accountHolder.Length > 200 ||
            accountNumber.Length is < 6 or > 34 ||
            !accountNumber.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'Z'))
            return "Thông tin tài khoản ngân hàng không hợp lệ.";
        return null;
    }

    private static string? NormalizeAccountNumber(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : new string(value.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()).ToUpperInvariant();

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string NormalizeEmail(string value) => value.Trim().ToLowerInvariant();

    private async Task<List<(CscaClass Class, RevokedTeacherAssignment PreviousAssignment)>>
        LoadLinkedTeacherClassesAsync(Employee employee, CancellationToken ct)
    {
        var classes = await _db.CscaClasses
            .AsSplitQuery()
            .Include(cls => cls.Staff)
            .ThenInclude(staff => staff.Employee)
            .Include(cls => cls.Students)
            .Where(cls =>
                !cls.IsDeleted &&
                cls.CompanyId == employee.CompanyId &&
                cls.Staff.Any(staff =>
                    staff.EmployeeId == employee.Id &&
                    (staff.RoleInClass.ToLower() == "teacher" ||
                     staff.RoleInClass.ToLower() == "mentor" ||
                     staff.RoleInClass.ToLower() == "teachingassistant")))
            .ToListAsync(ct);

        return classes.Select(cls =>
        {
            var assignment = cls.Staff.First(staff =>
                staff.EmployeeId == employee.Id &&
                LmsTeacherRosterSync.MapTeachingRole(staff.RoleInClass) is not null);
            return (cls, new RevokedTeacherAssignment(
                employee.Id,
                LmsTeacherRosterSync.ResolveTeachingRole(cls, assignment) ?? "co_teacher"));
        }).ToList();
    }

    private async Task<string?> QueueTeacherRosterUpdatesAsync(
        Employee employee,
        IReadOnlyCollection<(CscaClass Class, RevokedTeacherAssignment PreviousAssignment)> linkedClasses,
        bool revokeAssignments,
        CancellationToken ct)
    {
        foreach (var linkedClass in linkedClasses)
        {
            var error = await LmsTeacherRosterSync.QueueAsync(
                _db,
                _currentUser,
                linkedClass.Class,
                employee,
                revokeAssignments ? [linkedClass.PreviousAssignment] : null,
                ct);
            if (error is not null)
                return error;
        }

        return null;
    }

    private static string NormalizeEmployeeStatus(string? value) => value?.Trim().ToUpperInvariant() switch
    {
        "PROBATION" => "Probation",
        "ONLEAVE" or "ON_LEAVE" => "OnLeave",
        "RESIGNED" or "INACTIVE" => "Resigned",
        "BLACKLISTED" or "BLACKLIST" => "Blacklisted",
        _ => "Active"
    };

    private async Task<List<Guid>?> ResolveBusinessUnitIdsAsync(
        Guid companyId,
        Guid? businessUnitId,
        string? segment,
        CancellationToken ct)
    {
        if (businessUnitId.HasValue && businessUnitId.Value != Guid.Empty)
        {
            return [businessUnitId.Value];
        }

        if (string.IsNullOrWhiteSpace(segment))
        {
            return null;
        }

        var normalizedSegment = NormalizeSegment(segment);
        var units = _db.BusinessUnits.AsNoTracking().Where(b =>
            b.CompanyId == companyId && !b.IsDeleted && b.IsActive);

        if (normalizedSegment == "FASHION" || normalizedSegment == "THOI_TRANG")
        {
            units = units.Where(b => b.Code.ToUpper() == "FASHION");
        }
        else if (normalizedSegment is "TECH_EDUCATION" or "TECHNOLOGY_EDUCATION" or "CONG_NGHE_GIAO_DUC" or "MOLY")
        {
            units = units.Where(b => b.Code.ToUpper() == "EDTECH" ||
                                     b.Code.ToUpper() == "CSCA" ||
                                     b.Code.ToUpper() == "INTERVIEW");
        }
        else
        {
            units = units.Where(b => b.Code.ToUpper() == normalizedSegment);
        }

        return await units.Select(b => b.Id).ToListAsync(ct);
    }

    private static string NormalizeSegment(string segment) => segment
        .Trim()
        .ToUpperInvariant()
        .Replace('-', '_')
        .Replace(' ', '_');

    private Task<bool> IsValidBusinessUnitAsync(Guid companyId, Guid businessUnitId, CancellationToken ct) =>
        _db.BusinessUnits.AsNoTracking().AnyAsync(b =>
            b.Id == businessUnitId && b.CompanyId == companyId && !b.IsDeleted && b.IsActive, ct);

    private async Task<string?> ValidateEmployeeUserLinkAsync(
        Guid companyId,
        Guid? userId,
        Guid? excludingEmployeeId,
        CancellationToken ct)
    {
        if (!userId.HasValue || userId.Value == Guid.Empty)
        {
            return null;
        }

        var username = await _db.Users.AsNoTracking()
            .Where(user => user.Id == userId.Value && user.CompanyId == companyId && !user.IsDeleted && user.IsActive)
            .Select(user => user.Username)
            .FirstOrDefaultAsync(ct);
        if (username is null)
        {
            return null;
        }

        var alreadyLinked = await _db.Employees.AsNoTracking().AnyAsync(employee =>
            !employee.IsDeleted &&
            employee.UserId == userId.Value &&
            (!excludingEmployeeId.HasValue || employee.Id != excludingEmployeeId.Value), ct);

        return alreadyLinked ? null : username;
    }

    private static void SyncInheritedClassStaffRates(
        Employee emp,
        decimal? previousPartTimeUnitRate,
        IReadOnlyCollection<(CscaClass Class, RevokedTeacherAssignment PreviousAssignment)> linkedTeacherClasses)
    {
        var updatedRate = emp.PartTimeUnitRate ?? 0m;
        foreach (var item in linkedTeacherClasses)
        {
            foreach (var assignment in item.Class.Staff)
            {
                if (assignment.EmployeeId != emp.Id)
                    continue;
                if (assignment.CompensationRate <= 0m ||
                    (previousPartTimeUnitRate.HasValue && assignment.CompensationRate == previousPartTimeUnitRate.Value))
                {
                    assignment.CompensationRate = updatedRate;
                }
            }
        }
    }

    private async Task TryDispatchLmsOutboxAsync(CancellationToken ct)
    {
        if (_lmsOutboxDispatcher is null)
            return;
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
            await _lmsOutboxDispatcher.DispatchPendingAsync(10, timeoutCts.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Best-effort LMS outbox dispatch after employee sync failed; outbox remains pending for background retry.");
        }
    }
}
