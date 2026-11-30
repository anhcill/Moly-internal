using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.CscaInterview.DTOs;
using InternalManagement.Application.Features.CscaInterview.Services;
using InternalManagement.Application.Features.Finance.Services;
using InternalManagement.Application.Features.Integration.Interfaces;
using InternalManagement.Application.Features.Integration.Models;
using InternalManagement.Application.Features.MasterData.Services;
using InternalManagement.Domain.Entities.CscaInterview;
using InternalManagement.Domain.Entities.Documents;
using InternalManagement.Domain.Entities.Integration;
using InternalManagement.Domain.Entities.MasterData;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Services;

public sealed partial class CscaService
{
    public async Task<Result<CscaStaffDto>> AssignStaffAsync(Guid classId, AssignStaffRequest request, CancellationToken ct)
    {
        var validation = ValidateStaffAssignment(request.RoleInClass, request.CompensationRate);
        if (validation != null)
            return Result<CscaStaffDto>.Failure(validation);

        if (!await IsClassInScopeAsync(classId, ct))
            return Result<CscaStaffDto>.Failure("Không tìm thấy lớp học CSCA.");
        var cls = await _db.CscaClasses
            .Include(c => c.Course)
            .Include(c => c.Staff)
                .ThenInclude(item => item.Employee)
            .Include(c => c.Students)
            .FirstOrDefaultAsync(c => c.Id == classId && !c.IsDeleted, ct);

        if (cls == null)
        {
            return Result<CscaStaffDto>.Failure("Không tìm thấy lớp học CSCA.");
        }
        if (IsMirrorRecordingClass(cls))
            return Result<CscaStaffDto>.Failure("Lớp Record kế thừa giảng viên từ lớp Live nguồn và không có phân công riêng.");

        var employee = await _db.Employees.FirstOrDefaultAsync(e => e.Id == request.EmployeeId && e.CompanyId == cls.CompanyId && !e.IsDeleted, ct);
        if (employee == null)
        {
            return Result<CscaStaffDto>.Failure("Không tìm thấy nhân viên/giảng viên được chọn trong công ty hiện tại.");
        }
        if (string.Equals(employee.Status, "Resigned", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(employee.Status, "Inactive", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(employee.Status, "Blacklisted", StringComparison.OrdinalIgnoreCase))
        {
            return Result<CscaStaffDto>.Failure($"Không thể phân công nhân sự đang ở trạng thái '{employee.Status}'.");
        }

        var effectiveCompensationRate = request.CompensationRate > 0m
            ? request.CompensationRate
            : (employee.PartTimeUnitRate ?? 0m);
        var existingStaff = cls.Staff.FirstOrDefault(s => s.EmployeeId == request.EmployeeId);
        RevokedTeacherAssignment[]? revokedAssignments = null;
        if (existingStaff != null)
        {
            var previousTeachingRole = LmsTeacherRosterSync.ResolveTeachingRole(cls, existingStaff);
            existingStaff.RoleInClass = request.RoleInClass.Trim();
            existingStaff.CompensationRate = effectiveCompensationRate;
            existingStaff.Notes = request.Notes?.Trim();
            existingStaff.UpdatedAt = DateTime.UtcNow;
            existingStaff.UpdatedBy = _currentUser.Username ?? "System";
            if (previousTeachingRole is not null &&
                !string.Equals(previousTeachingRole,
                    LmsTeacherRosterSync.ResolveTeachingRole(cls, existingStaff), StringComparison.OrdinalIgnoreCase))
                revokedAssignments = [new RevokedTeacherAssignment(existingStaff.EmployeeId, previousTeachingRole)];
        }
        else
        {
            existingStaff = new CscaClassStaff
            {
                ClassId = classId,
                EmployeeId = request.EmployeeId,
                Employee = employee,
                RoleInClass = request.RoleInClass.Trim(),
                CompensationRate = effectiveCompensationRate,
                Notes = request.Notes?.Trim(),
                CreatedAt = DateTime.UtcNow,
                CreatedBy = _currentUser.Username ?? "System"
            };
            cls.Staff.Add(existingStaff);
            _db.CscaClassStaffs.Add(existingStaff);
        }

        await SyncClassProfitAllocationAsync(cls, ct);
        var syncError = await QueueTeacherRosterForWebAsync(cls, employee, ct, revokedAssignments);
        if (syncError is not null)
            return Result<CscaStaffDto>.Failure(syncError);
        await _db.SaveChangesAsync(ct);
        await TryDispatchLmsCalendarOutboxAsync(ct);

        var dto = new CscaStaffDto
        {
            Id = existingStaff.Id,
            ClassId = classId,
            EmployeeId = employee.Id,
            EmployeeName = employee.FullName,
            EmployeeCode = employee.EmployeeCode,
            RoleInClass = existingStaff.RoleInClass,
            CompensationRate = existingStaff.CompensationRate,
            Notes = existingStaff.Notes
        };

        return Result<CscaStaffDto>.Success(dto);
    }

    public async Task<Result<CscaStaffDto>> UpdateStaffAsync(
        Guid classId, Guid staffId, UpdateCscaStaffRequest request, CancellationToken ct)
    {
        var validation = ValidateStaffAssignment(request.RoleInClass, request.CompensationRate);
        if (validation != null)
            return Result<CscaStaffDto>.Failure(validation);

        if (!await IsClassInScopeAsync(classId, ct))
            return Result<CscaStaffDto>.Failure("Không tìm thấy lớp học CSCA.");

        var staff = await _db.CscaClassStaffs
            .Include(item => item.Class)
                .ThenInclude(cls => cls.Course)
            .Include(item => item.Class)
                .ThenInclude(cls => cls.Staff)
                    .ThenInclude(item => item.Employee)
            .Include(item => item.Class)
                .ThenInclude(cls => cls.Students)
            .Include(item => item.Employee)
            .FirstOrDefaultAsync(item => item.Id == staffId && item.ClassId == classId, ct);
        if (staff is null || staff.Employee is null)
            return Result<CscaStaffDto>.Failure("Không tìm thấy phân công nhân sự trong lớp.");
        if (staff.Class is not null && IsMirrorRecordingClass(staff.Class))
            return Result<CscaStaffDto>.Failure("Lớp Record kế thừa giảng viên từ lớp Live nguồn và không có phân công riêng.");

        var previousTeachingRole = staff.Class is null
            ? null
            : LmsTeacherRosterSync.ResolveTeachingRole(staff.Class, staff);
        var effectiveCompensationRate = request.CompensationRate > 0m
            ? request.CompensationRate
            : (staff.Employee?.PartTimeUnitRate ?? 0m);
        staff.RoleInClass = request.RoleInClass.Trim();
        staff.CompensationRate = effectiveCompensationRate;
        staff.Notes = request.Notes?.Trim();
        staff.UpdatedAt = DateTime.UtcNow;
        staff.UpdatedBy = _currentUser.Username ?? "System";

        if (staff.Class is not null)
        {
            await SyncClassProfitAllocationAsync(staff.Class, ct);
            var currentTeachingRole = LmsTeacherRosterSync.ResolveTeachingRole(staff.Class, staff);
            var revokedAssignments = previousTeachingRole is null ||
                                     string.Equals(previousTeachingRole, currentTeachingRole, StringComparison.OrdinalIgnoreCase)
                ? null
                : new[] { new RevokedTeacherAssignment(staff.EmployeeId, previousTeachingRole) };
            var syncError = await QueueTeacherRosterForWebAsync(
                staff.Class, staff.Employee, ct, revokedAssignments);
            if (syncError is not null)
                return Result<CscaStaffDto>.Failure(syncError);
        }

        await _db.SaveChangesAsync(ct);
        await TryDispatchLmsCalendarOutboxAsync(ct);
        return Result<CscaStaffDto>.Success(new CscaStaffDto
        {
            Id = staff.Id,
            ClassId = staff.ClassId,
            EmployeeId = staff.EmployeeId,
            EmployeeName = staff.Employee.FullName,
            EmployeeCode = staff.Employee.EmployeeCode,
            RoleInClass = staff.RoleInClass,
            CompensationRate = staff.CompensationRate,
            Notes = staff.Notes
        });
    }

    public async Task<Result<bool>> RemoveStaffAsync(Guid classId, Guid staffId, CancellationToken ct)
    {
        if (!await IsClassInScopeAsync(classId, ct))
            return Result<bool>.Failure("Không tìm thấy lớp học CSCA.");
        var staff = await _db.CscaClassStaffs
            .Include(s => s.Class)
                .ThenInclude(c => c.Course)
            .Include(s => s.Class)
                .ThenInclude(c => c.Staff)
                    .ThenInclude(item => item.Employee)
            .Include(s => s.Class)
                .ThenInclude(c => c.Students)
            .Include(s => s.Employee)
            .FirstOrDefaultAsync(s => s.Id == staffId && s.ClassId == classId, ct);

        if (staff == null)
        {
            return Result<bool>.Failure("Không tìm thấy phân công nhân sự trong lớp.");
        }
        if (staff.Class is not null && IsMirrorRecordingClass(staff.Class))
            return Result<bool>.Failure("Lớp Record kế thừa giảng viên từ lớp Live nguồn và không có phân công riêng.");

        var cls = staff.Class;
        var previousTeachingRole = cls is null
            ? null
            : LmsTeacherRosterSync.ResolveTeachingRole(cls, staff);
        _db.CscaClassStaffs.Remove(staff);

        if (cls != null)
        {
            cls.Staff.Remove(staff);
            await SyncClassProfitAllocationAsync(cls, ct);
            var revokedAssignments = previousTeachingRole is null
                ? null
                : new[] { new RevokedTeacherAssignment(staff.EmployeeId, previousTeachingRole) };
            var syncError = await QueueTeacherRosterForWebAsync(
                cls, staff.Employee, ct, revokedAssignments);
            if (syncError is not null)
                return Result<bool>.Failure(syncError);
        }

        await _db.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }

    public async Task<Result<ClassFinancialSummaryDto>> GetClassFinancialSummaryAsync(Guid classId, CancellationToken ct)
    {
        var (companyId, businessUnitId) = await GetContextAsync(ct);
        var cls = await _db.CscaClasses
            .AsNoTracking()
            .Include(c => c.Students)
            .Include(c => c.Staff)
            .FirstOrDefaultAsync(c => c.Id == classId && !c.IsDeleted && c.CompanyId == companyId &&
                (!businessUnitId.HasValue || c.BusinessUnitId == businessUnitId), ct);

        if (cls == null)
        {
            return Result<ClassFinancialSummaryDto>.Failure("Không tìm thấy lớp học CSCA.");
        }

        var totalStudents = cls.Students.Count;
        var paidStudents = cls.Students.Count(s => s.PaymentStatus == PaymentStatus.Paid);
        var actualRevenue = cls.Students.Sum(s => s.PaidAmount);
        var expectedRevenue = cls.Students.Sum(s => GetPayableTuition(cls.TuitionFee, s.DiscountAmount));
        var teacherCost = await GetClassTeacherCostAsync(cls, ct);

        var summary = new ClassFinancialSummaryDto
        {
            ClassId = cls.Id,
            ClassCode = cls.Code,
            ClassName = cls.Name,
            TotalStudents = totalStudents,
            PaidStudents = paidStudents,
            ExpectedRevenue = expectedRevenue,
            ActualRevenue = actualRevenue,
            TotalStaffExpense = teacherCost.AccruedAmount,
            ProjectedStaffExpense = teacherCost.ProjectedAmount,
            StaffExpenseLastSyncedAt = teacherCost.LastSyncedAt
        };

        return Result<ClassFinancialSummaryDto>.Success(summary);
    }

}
