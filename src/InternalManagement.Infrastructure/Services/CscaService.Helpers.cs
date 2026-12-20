using System.Security.Cryptography;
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
    private static string DayShortLabel(int dayOfWeek) => dayOfWeek switch
    {
        1 => "T2",
        2 => "T3",
        3 => "T4",
        4 => "T5",
        5 => "T6",
        6 => "T7",
        0 => "CN",
        _ => $"T{dayOfWeek + 1}"
    };

    public static string FormatScheduleSummary(IEnumerable<CscaClassSchedule> schedules)
    {
        var list = schedules
            .OrderBy(s => s.DayOfWeek == 0 ? 7 : s.DayOfWeek)
            .ThenBy(s => s.StartTime)
            .ToList();

        if (list.Count == 0) return string.Empty;

        var timeGroups = list
            .GroupBy(s => (s.StartTime, s.EndTime))
            .ToList();

        var groupSummaries = new List<string>();
        foreach (var group in timeGroups)
        {
            var dayNames = group.Select(s => DayShortLabel(s.DayOfWeek)).Distinct().ToList();
            var daysPart = dayNames.Count switch
            {
                1 => dayNames[0],
                2 => $"{dayNames[0]} - {dayNames[1]}",
                _ => string.Join(", ", dayNames)
            };

            var startStr = group.Key.StartTime.ToString(@"hh\:mm", System.Globalization.CultureInfo.InvariantCulture);
            var endStr = group.Key.EndTime.ToString(@"hh\:mm", System.Globalization.CultureInfo.InvariantCulture);
            groupSummaries.Add($"{daysPart} ({startStr} - {endStr})");
        }

        return string.Join(", ", groupSummaries);
    }

    private async Task RefreshClassScheduleStringAsync(Guid classId, CancellationToken ct)
    {
        var cls = await _db.CscaClasses
            .Include(c => c.Schedules)
            .FirstOrDefaultAsync(c => c.Id == classId && !c.IsDeleted, ct);

        if (cls != null)
        {
            cls.Schedule = FormatScheduleSummary(cls.Schedules);
            cls.UpdatedAt = DateTime.UtcNow;
            cls.UpdatedBy = _currentUser.Username ?? "System";
            await _db.SaveChangesAsync(ct);
        }
    }

    private static string? ValidateSchedule(int dayOfWeek, TimeSpan startTime, TimeSpan endTime)
    {
        if (dayOfWeek is < 0 or > 6)
            return "Ngày trong tuần phải nằm trong khoảng 0 (Chủ nhật) đến 6 (Thứ bảy).";
        if (startTime >= endTime)
            return "Giờ bắt đầu phải trước giờ kết thúc.";
        return null;
    }

    private static string? ValidateMeetingUrl(string? meetingUrl)
    {
        if (string.IsNullOrWhiteSpace(meetingUrl))
            return null;

        return Uri.TryCreate(meetingUrl.Trim(), UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? null
            : "Link học trực tuyến phải bắt đầu bằng http:// hoặc https://.";
    }

    private static string? ResolveNewLessonMeetingUrl(
        string? explicitMeetingUrl, bool isOnlineSession, Guid sessionId)
    {
        if (!string.IsNullOrWhiteSpace(explicitMeetingUrl))
            return explicitMeetingUrl.Trim();

        return isOnlineSession ? CreateJitsiMeetingUrl(sessionId) : null;
    }

    private static string? ResolveUpdatedLessonMeetingUrl(
        string? requestedMeetingUrl, string? currentMeetingUrl, bool isOnlineSession, Guid sessionId)
    {
        if (!string.IsNullOrWhiteSpace(requestedMeetingUrl))
            return requestedMeetingUrl.Trim();
        if (!isOnlineSession)
            return null;
        if (!string.IsNullOrWhiteSpace(currentMeetingUrl))
            return currentMeetingUrl.Trim();

        return CreateJitsiMeetingUrl(sessionId);
    }

    private static string CreateJitsiMeetingUrl(Guid sessionId)
    {
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(18)).ToLowerInvariant();
        return $"https://meet.jit.si/csca-{sessionId:N}-{secret}";
    }

    private static string? ValidateClassroom(string code, string name, int? capacity)
    {
        if (string.IsNullOrWhiteSpace(code))
            return "Mã phòng là bắt buộc.";
        if (string.IsNullOrWhiteSpace(name))
            return "Tên phòng là bắt buộc.";
        if (capacity is < 1)
            return "Sức chứa phải lớn hơn 0.";
        return null;
    }

    private static string? ValidateLessonSession(DateOnly lessonDate, TimeSpan startTime, TimeSpan endTime, string? status)
    {
        if (lessonDate == default)
            return "Ngày học là bắt buộc.";
        if (startTime >= endTime)
            return "Giờ bắt đầu phải trước giờ kết thúc.";
        return IsValidLessonStatus(status)
            ? null
            : "Trạng thái buổi học phải là Đã lên lịch, Đổi lịch, Đã hủy hoặc Hoàn thành.";
    }

    private static bool IsValidLessonStatus(string? status) => new[] { "Scheduled", "Rescheduled", "Cancelled", "Completed" }
        .Contains(status?.Trim(), StringComparer.OrdinalIgnoreCase);

    private static string? ValidateSessionKind(string? kind) => new[] { "Regular", "Makeup", "Supplemental" }
        .Contains(kind?.Trim(), StringComparer.OrdinalIgnoreCase)
            ? null
            : "Loại buổi phải là buổi thường, học bù hoặc bổ sung. Chèn giáo trình chưa được hỗ trợ.";

    private static string? ValidateCurriculumAction(string? action) => new[] { "Append", "FillCancelled", "None" }
        .Contains(action?.Trim(), StringComparer.OrdinalIgnoreCase)
            ? null
            : "Cách xếp giáo trình phải là nối cuối, bù buổi hủy hoặc không thay đổi. Chèn giáo trình chưa được hỗ trợ.";

    private static string NormalizeSessionKind(string kind) => kind.Trim() switch
    {
        var value when value.Equals("Makeup", StringComparison.OrdinalIgnoreCase) => "Makeup",
        var value when value.Equals("Supplemental", StringComparison.OrdinalIgnoreCase) => "Supplemental",
        _ => "Regular"
    };

    private static string NormalizeCurriculumAction(string action) => action.Trim() switch
    {
        var value when value.Equals("FillCancelled", StringComparison.OrdinalIgnoreCase) => "FillCancelled",
        var value when value.Equals("None", StringComparison.OrdinalIgnoreCase) => "None",
        _ => "Append"
    };

    private async Task<bool> HasSettledTeacherCostAsync(CscaLessonSession session, CancellationToken ct)
    {
        if (_integrationDb == null) return false;
        var sourceIds = new[] { session.Id.ToString(), session.Id.ToString("N") };
        var externalId = long.TryParse(session.ExternalSessionId, out var lmsId) ? lmsId : (long?)null;
        return await _integrationDb.CscaTeacherCostSnapshots.AsNoTracking().AnyAsync(cost =>
            cost.IsCurrent &&
            (sourceIds.Contains(cost.SessionSourceId) || (externalId.HasValue && cost.SessionLmsId == externalId.Value)) &&
            (cost.PaymentStatus == "paid" || cost.PaymentStatus == "settled"), ct);
    }

    private static bool IsValidAttendanceStatus(string? status) => new[] { "Present", "Late", "Absent", "Excused" }
        .Contains(status?.Trim(), StringComparer.OrdinalIgnoreCase);

    private static bool IsLmsCalendarProjection(string? sourceSystem) =>
        string.Equals(sourceSystem, LmsIntegrationSourceSystems.CscaCourseLms, StringComparison.Ordinal);

    private Task<bool> HasLmsCalendarProjectionAsync(Guid classId, CancellationToken ct) =>
        _db.CscaClassSchedules.AnyAsync(schedule => schedule.ClassId == classId &&
            schedule.ExternalSource == LmsIntegrationSourceSystems.CscaCourseLms, ct);

    private async Task<Result<CscaClassroom?>> ResolveClassroomAsync(
        Guid? classroomId, Guid companyId, Guid? businessUnitId, CancellationToken ct)
    {
        if (!classroomId.HasValue)
            return Result<CscaClassroom?>.Success(null);

        var classroom = await _db.CscaClassrooms.FirstOrDefaultAsync(room => room.Id == classroomId.Value &&
            room.CompanyId == companyId && room.IsActive &&
            (room.BusinessUnitId == null || !businessUnitId.HasValue || room.BusinessUnitId == businessUnitId), ct);
        return classroom is null
            ? Result<CscaClassroom?>.Failure("Phòng học không tồn tại, đang ngừng dùng hoặc không thuộc đơn vị hiện tại.")
            : Result<CscaClassroom?>.Success(classroom);
    }

    private async Task<string?> ValidateRecurringClassroomAvailabilityAsync(
        Guid? classroomId, Guid classId, int dayOfWeek, TimeSpan startTime, TimeSpan endTime, Guid? excludedScheduleId, CancellationToken ct)
    {
        if (!classroomId.HasValue)
            return null;

        var hasConflict = await _db.CscaClassSchedules.AnyAsync(schedule => schedule.ClassroomId == classroomId.Value &&
            schedule.ClassId != classId && schedule.DayOfWeek == dayOfWeek &&
            (!excludedScheduleId.HasValue || schedule.Id != excludedScheduleId.Value) &&
            startTime < schedule.EndTime && endTime > schedule.StartTime && schedule.Class.Status == "Active", ct);
        return hasConflict
            ? "Phòng học đã được một lớp khác dùng ở khung giờ này trong lịch tuần. Hãy chọn phòng hoặc giờ khác."
            : null;
    }

    private async Task<string?> ValidateDatedSessionAvailabilityAsync(
        Guid? classroomId, Guid classId, DateOnly lessonDate, TimeSpan startTime, TimeSpan endTime, Guid? excludedSessionId, string status, CancellationToken ct)
    {
        if (string.Equals(status, "Cancelled", StringComparison.OrdinalIgnoreCase))
            return null;

        var classConflict = await _db.CscaLessonSessions.AnyAsync(session => session.ClassId == classId && session.LessonDate == lessonDate &&
            (!excludedSessionId.HasValue || session.Id != excludedSessionId.Value) && session.Status != "Cancelled" &&
            startTime < session.EndTime && endTime > session.StartTime, ct);
        if (classConflict)
            return "Buổi học bị chồng giờ với một buổi khác của lớp trong ngày này.";
        if (!classroomId.HasValue)
            return null;

        var classroomConflict = await _db.CscaLessonSessions.AnyAsync(session => session.ClassroomId == classroomId.Value && session.ClassId != classId &&
            session.LessonDate == lessonDate && (!excludedSessionId.HasValue || session.Id != excludedSessionId.Value) &&
            session.Status != "Cancelled" && startTime < session.EndTime && endTime > session.StartTime, ct);
        return classroomConflict
            ? "Phòng học đã được một lớp khác sử dụng trong khung giờ này."
            : null;
    }

    private static string? ValidateStaffAssignment(string? roleInClass, decimal compensationRate)
    {
        if (string.IsNullOrWhiteSpace(roleInClass))
            return "Vai trò của giáo viên / nhân sự là bắt buộc.";
        if (compensationRate < 0)
            return "Mức thù lao không được âm.";

        var allowedRoles = new[] { "Teacher", "TeachingAssistant", "Mentor" };
        return allowedRoles.Contains(roleInClass.Trim(), StringComparer.OrdinalIgnoreCase)
            ? null
            : "Vai trò phải là Giáo viên, Trợ giảng hoặc Mentor.";
    }

    private static CscaScheduleDto ToScheduleDto(CscaClassSchedule schedule) => new()
    {
        Id = schedule.Id, ClassId = schedule.ClassId, DayOfWeek = schedule.DayOfWeek,
        ClassroomId = schedule.ClassroomId, ClassroomName = schedule.Classroom?.Name,
        StartTime = schedule.StartTime, EndTime = schedule.EndTime, Room = schedule.Room,
        MeetingUrl = schedule.MeetingUrl, Notes = schedule.Notes
    };

    private static CscaClassroomDto ToClassroomDto(CscaClassroom classroom) => new()
    {
        Id = classroom.Id,
        Code = classroom.Code,
        Name = classroom.Name,
        Capacity = classroom.Capacity,
        Location = classroom.Location,
        IsActive = classroom.IsActive
    };

    private static CscaLessonSessionDto ToLessonSessionDto(CscaLessonSession session) => new()
    {
        Id = session.Id,
        ClassId = session.ClassId,
        ScheduleId = session.ScheduleId,
        ClassroomId = session.ClassroomId,
        ClassroomName = session.Classroom?.Name,
        LessonDate = session.LessonDate,
        StartTime = session.StartTime,
        EndTime = session.EndTime,
        Status = session.Status,
        SessionKind = session.SessionKind,
        ReplacementForSessionId = session.ReplacementForSessionId,
        IsPayable = session.IsPayable,
        CancelReason = session.CancelReason,
        CancelledAt = session.CancelledAt,
        MeetingUrl = session.MeetingUrl,
        Notes = session.Notes
    };

    private static CscaLessonAttendanceDto ToAttendanceDto(CscaLessonAttendance attendance, string studentName) => new()
    {
        Id = attendance.Id,
        LessonSessionId = attendance.LessonSessionId,
        StudentId = attendance.StudentId,
        StudentName = studentName,
        Status = attendance.Status,
        CheckInAt = attendance.CheckInAt,
        Notes = attendance.Notes
    };

    private async Task<bool> IsClassInScopeAsync(Guid classId, CancellationToken ct)
    {
        var (companyId, businessUnitId) = await GetContextAsync(ct);
        return await _db.CscaClasses.AsNoTracking().AnyAsync(c => c.Id == classId && !c.IsDeleted &&
            c.CompanyId == companyId && (!businessUnitId.HasValue || c.BusinessUnitId == businessUnitId), ct);
    }

    private async Task<Result<Domain.Entities.EdTech.Course>> ResolveCourseAsync(
        Guid? requestedCourseId, Guid companyId, Guid? businessUnitId, CancellationToken ct)
    {
        if (requestedCourseId.HasValue)
        {
            var selected = await _db.Courses.FirstOrDefaultAsync(c => c.Id == requestedCourseId.Value &&
                c.CompanyId == companyId && !c.IsDeleted, ct);
            return selected is null
                ? Result<Domain.Entities.EdTech.Course>.Failure("Khóa học không tồn tại hoặc không thuộc mảng hiện tại.")
                : Result<Domain.Entities.EdTech.Course>.Success(selected);
        }

        // Backward-compatible fallback for old clients/tests. The desktop flow always requires
        // the operator to select an existing course before creating a class.
        const string legacySourceId = "LEGACY-CSCA-COURSE";
        var legacy = await _db.Courses.FirstOrDefaultAsync(c => c.CompanyId == companyId && c.CourseSourceId == legacySourceId, ct);
        if (legacy != null)
            return Result<Domain.Entities.EdTech.Course>.Success(legacy);

        legacy = new Domain.Entities.EdTech.Course
        {
            CompanyId = companyId,
            BusinessUnitId = businessUnitId,
            CourseSourceId = legacySourceId,
            Title = "Khóa học CSCA chưa phân loại",
            Description = "Khóa học tạm dùng để tương thích dữ liệu lớp học cũ.",
            Price = 0,
            Status = "Draft",
            CreatedBy = _currentUser.Username ?? "System"
        };
        _db.Courses.Add(legacy);
        await _db.SaveChangesAsync(ct);
        return Result<Domain.Entities.EdTech.Course>.Success(legacy);
    }

    private async Task SyncClassProfitAllocationAsync(CscaClass cls, CancellationToken ct)
    {
        var allocation = await _db.ProfitAllocations
            .FirstOrDefaultAsync(p => p.ReferenceType == "CscaClass" && p.ReferenceId == cls.Id, ct);

        var actualRevenue = cls.Students.Sum(s => s.PaidAmount);
        var teacherCost = await GetClassTeacherCostAsync(cls, ct);
        var totalStaffExpense = teacherCost.AccruedAmount;

        if (allocation == null)
        {
            allocation = new ProfitAllocation
            {
                CompanyId = cls.CompanyId,
                BusinessUnitId = cls.BusinessUnitId,
                ReferenceType = "CscaClass",
                ReferenceId = cls.Id,
                IncomeAmount = actualRevenue,
                ExpenseAmount = totalStaffExpense,
                AllocatedAt = DateTime.UtcNow
            };
            _db.ProfitAllocations.Add(allocation);
        }
        else
        {
            allocation.IncomeAmount = actualRevenue;
            allocation.ExpenseAmount = totalStaffExpense;
            allocation.AllocatedAt = DateTime.UtcNow;
        }
    }

    private async Task<(decimal AccruedAmount, decimal ProjectedAmount, DateTime? LastSyncedAt)> GetClassTeacherCostAsync(
        CscaClass cls, CancellationToken ct, DateTime? from = null, DateTime? to = null)
    {
        // Manual staff compensation is not a finance source for CSCA classes.
        // Without the integration context, report no LMS-backed cost.
        if (_integrationDb is null)
            return (0, 0, null);

        var sourceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            cls.Id.ToString("N"),
            cls.Id.ToString("D")
        };
        var mappedSourceIds = await _integrationDb.ApplicationClassMaps.AsNoTracking()
            .Where(x => x.CompanyId == cls.CompanyId && x.CscaClassId == cls.Id)
            .Select(x => x.ExternalClassId)
            .ToListAsync(ct);
        foreach (var mappedId in mappedSourceIds.Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            sourceIds.Add(mappedId.Trim());
        }

        var exactSourceIds = sourceIds.ToList();
        var query = _integrationDb.CscaTeacherCostSnapshots.AsNoTracking()
            .Where(x => x.CompanyId == cls.CompanyId && x.SourceSystem == "CSCA_COURSE" && x.IsCurrent &&
                        exactSourceIds.Contains(x.ClassSourceId));
        if (from.HasValue) query = query.Where(x => x.StartTime >= from.Value);
        if (to.HasValue) query = query.Where(x => x.StartTime < to.Value);

        var grouped = await query
            .GroupBy(x => x.ClassSourceId)
            .Select(g => new
            {
                Accrued = g.Sum(x => x.AccruedAmount),
                Projected = g.Sum(x => x.ProjectedAmount ?? 0m),
                LastSyncedAt = g.Max(x => (DateTime?)x.SyncedAt)
            })
            .ToListAsync(ct);

        return (grouped.Sum(x => x.Accrued), grouped.Sum(x => x.Projected),
            grouped.Count == 0 ? null : grouped.Max(x => x.LastSyncedAt));
    }

    private async Task<Dictionary<Guid, (decimal AccruedAmount, decimal ProjectedAmount, DateTime? LastSyncedAt)>>
        GetClassTeacherCostMapAsync(IReadOnlyCollection<Guid> classIds, Guid companyId, CancellationToken ct)
    {
        var result = classIds.ToDictionary(id => id, _ => (0m, 0m, (DateTime?)null));
        if (_integrationDb is null || classIds.Count == 0)
            return result;

        var idList = classIds.ToList();
        var sourceToClass = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in idList)
        {
            sourceToClass[id.ToString("N")] = id;
            sourceToClass[id.ToString("D")] = id;
        }

        var mapped = await _integrationDb.ApplicationClassMaps.AsNoTracking()
            .Where(x => x.CompanyId == companyId && idList.Contains(x.CscaClassId))
            .Select(x => new { x.CscaClassId, x.ExternalClassId })
            .ToListAsync(ct);
        foreach (var map in mapped.Where(x => !string.IsNullOrWhiteSpace(x.ExternalClassId)))
            sourceToClass[map.ExternalClassId.Trim()] = map.CscaClassId;

        var sourceKeys = sourceToClass.Keys.ToList();
        var grouped = await _integrationDb.CscaTeacherCostSnapshots.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.SourceSystem == "CSCA_COURSE" && x.IsCurrent &&
                        sourceKeys.Contains(x.ClassSourceId))
            .GroupBy(x => x.ClassSourceId)
            .Select(g => new
            {
                ClassSourceId = g.Key,
                Accrued = g.Sum(x => x.AccruedAmount),
                Projected = g.Sum(x => x.ProjectedAmount ?? 0m),
                LastSyncedAt = g.Max(x => (DateTime?)x.SyncedAt)
            })
            .ToListAsync(ct);

        foreach (var group in grouped
                     .Where(x => sourceToClass.ContainsKey(x.ClassSourceId))
                     .GroupBy(x => sourceToClass[x.ClassSourceId]))
        {
            result[group.Key] = (
                group.Sum(x => x.Accrued),
                group.Sum(x => x.Projected),
                group.Max(x => x.LastSyncedAt));
        }

        return result;
    }
}
