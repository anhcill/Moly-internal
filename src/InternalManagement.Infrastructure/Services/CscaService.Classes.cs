using System.Globalization;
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
    public async Task<PaginatedResult<CscaClassDto>> GetClassesAsync(
        string? search, string? batch, string? status, int pageIndex, int pageSize, CancellationToken ct)
    {
        var (companyId, _) = await GetContextAsync(ct);
        var query = _db.CscaClasses
            .AsNoTracking()
            .Where(c => !c.IsDeleted && c.CompanyId == companyId);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(c => c.Code.ToLower().Contains(s) || c.Name.ToLower().Contains(s));
        }

        if (!string.IsNullOrWhiteSpace(batch))
        {
            query = query.Where(c => c.Batch == batch);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(c => c.Status == status);
        }

        var count = await query.CountAsync(ct);
        var baseItems = await query
            .OrderByDescending(c => c.CreatedAt)
            .Skip((pageIndex - 1) * pageSize)
            .Take(pageSize)
            .Select(c => new
            {
                c.Id,
                c.CourseId,
                CourseTitle = c.Course.Title,
                c.Code,
                c.Name,
                c.Batch,
                c.Schedule,
                c.TuitionFee,
                c.IsTrial,
                c.ClassType,
                c.MolySubjectCode,
                c.RecordingContentMode,
                c.SourceClassId,
                SourceClassCode = c.SourceClass != null ? c.SourceClass.Code : null,
                SourceClassName = c.SourceClass != null ? c.SourceClass.Name : null,
                c.CurriculumSourceClassId,
                CurriculumSourceClassCode = c.CurriculumSourceClass != null ? c.CurriculumSourceClass.Code : null,
                CurriculumSourceClassName = c.CurriculumSourceClass != null ? c.CurriculumSourceClass.Name : null,
                c.StartDate,
                c.EndDate,
                c.Status,
                c.CreatedAt
            })
            .ToListAsync(ct);

        if (baseItems.Count == 0)
            return new PaginatedResult<CscaClassDto>([], count, pageIndex, pageSize);

        var pageClassIds = baseItems.Select(x => x.Id).ToList();
        var studentStats = await _db.CscaClassStudents
            .AsNoTracking()
            .Where(s => pageClassIds.Contains(s.ClassId))
            .GroupBy(s => s.ClassId)
            .Select(g => new
            {
                ClassId = g.Key,
                StudentCount = g.Count(),
                DiscountSum = g.Sum(s => s.DiscountAmount),
                PaidSum = g.Sum(s => s.PaidAmount)
            })
            .ToDictionaryAsync(x => x.ClassId, ct);

        var staffCounts = await _db.CscaClassStaffs
            .AsNoTracking()
            .Where(st => pageClassIds.Contains(st.ClassId))
            .GroupBy(st => st.ClassId)
            .Select(g => new { ClassId = g.Key, StaffCount = g.Count() })
            .ToDictionaryAsync(x => x.ClassId, x => x.StaffCount, ct);

        var teacherCosts = await GetClassTeacherCostMapAsync(pageClassIds, companyId, ct);
        var items = baseItems.Select(c =>
        {
            var isTrial = c.IsTrial || c.TuitionFee == 0;
            var stats = studentStats.GetValueOrDefault(c.Id);
            var studentCount = stats?.StudentCount ?? 0;
            var discountSum = stats?.DiscountSum ?? 0m;
            var paidSum = stats?.PaidSum ?? 0m;
            var cost = teacherCosts[c.Id];

            return new CscaClassDto
            {
                Id = c.Id,
                CourseId = c.CourseId,
                CourseTitle = c.CourseTitle,
                Code = c.Code,
                Name = c.Name,
                Batch = c.Batch,
                Schedule = c.Schedule,
                TuitionFee = isTrial ? 0 : c.TuitionFee,
                IsTrial = isTrial,
                ClassType = c.ClassType,
                MolySubjectCode = c.MolySubjectCode,
                RecordingContentMode = c.RecordingContentMode,
                SourceClassId = c.SourceClassId,
                SourceClassCode = c.SourceClassCode,
                SourceClassName = c.SourceClassName,
                CurriculumSourceClassId = c.CurriculumSourceClassId,
                CurriculumSourceClassCode = c.CurriculumSourceClassCode,
                CurriculumSourceClassName = c.CurriculumSourceClassName,
                StartDate = c.StartDate,
                EndDate = c.EndDate,
                Status = c.Status,
                StudentCount = studentCount,
                StaffCount = staffCounts.GetValueOrDefault(c.Id, 0),
                TotalDiscountAmount = isTrial ? 0 : discountSum,
                ExpectedRevenue = isTrial ? 0 : (studentCount * c.TuitionFee) - discountSum,
                TotalRevenue = isTrial ? 0 : paidSum,
                TotalStaffExpense = cost.AccruedAmount,
                ProjectedStaffExpense = cost.ProjectedAmount,
                StaffExpenseLastSyncedAt = cost.LastSyncedAt,
                CreatedAt = c.CreatedAt
            };
        }).ToList();

        return new PaginatedResult<CscaClassDto>(items, count, pageIndex, pageSize);
    }

    public async Task<Result<CscaClassDetailDto>> GetClassByIdAsync(Guid id, CancellationToken ct)
    {
        var (companyId, _) = await GetContextAsync(ct);
        var cls = await _db.CscaClasses
            .AsNoTracking()
            .AsSplitQuery()
            .Include(c => c.Course)
            .Include(c => c.SourceClass)
            .Include(c => c.CurriculumSourceClass)
            .Include(c => c.Students)
            .Include(c => c.Staff)
                .ThenInclude(st => st.Employee)
            .Include(c => c.Schedules)
                .ThenInclude(schedule => schedule.Classroom)
            .FirstOrDefaultAsync(c => c.Id == id && !c.IsDeleted && c.CompanyId == companyId, ct);

        if (cls == null)
        {
            return Result<CscaClassDetailDto>.Failure("Không tìm thấy lớp học CSCA.");
        }

        var isTrial = cls.IsTrial || cls.TuitionFee == 0;
        var totalStudents = cls.Students.Count;
        var paidStudents = isTrial ? 0 : cls.Students.Count(s => s.PaymentStatus == PaymentStatus.Paid);
        var actualRevenue = isTrial ? 0 : cls.Students.Sum(s => s.PaidAmount);
        var expectedRevenue = isTrial ? 0 : cls.Students.Sum(s => GetPayableTuition(cls.TuitionFee, s.DiscountAmount));
        var teacherCost = await GetClassTeacherCostAsync(cls, ct);

        var detail = new CscaClassDetailDto
        {
            Id = cls.Id,
            CourseId = cls.CourseId,
            CourseTitle = cls.Course?.Title ?? string.Empty,
            Code = cls.Code,
            Name = cls.Name,
            Batch = cls.Batch,
            Schedule = cls.Schedule,
            TuitionFee = cls.IsTrial ? 0 : cls.TuitionFee,
            IsTrial = cls.IsTrial,
            ClassType = cls.ClassType,
            MolySubjectCode = cls.MolySubjectCode,
            RecordingContentMode = cls.RecordingContentMode,
            SourceClassId = cls.SourceClassId,
            SourceClassCode = cls.SourceClass?.Code,
            SourceClassName = cls.SourceClass?.Name,
            CurriculumSourceClassId = cls.CurriculumSourceClassId,
            CurriculumSourceClassCode = cls.CurriculumSourceClass?.Code,
            CurriculumSourceClassName = cls.CurriculumSourceClass?.Name,
            CurriculumExcludedSessionIds = LmsRecordingCurriculumSync.ParseExcludedSessionIds(
                cls.CurriculumExcludedSessionIdsJson),
            StartDate = cls.StartDate,
            EndDate = cls.EndDate,
            Status = cls.Status,
            CreatedAt = cls.CreatedAt,
            Students = cls.Students.Select(s => new CscaStudentDto
            {
                Id = s.Id,
                ClassId = s.ClassId,
                StudentName = s.StudentName,
                Age = s.Age,
                Hometown = s.Hometown,
                Email = s.Email,
                PhoneNumber = s.PhoneNumber,
                DiscountAmount = s.DiscountAmount,
                DiscountNote = s.DiscountNote,
                PayableAmount = GetPayableTuition(cls.TuitionFee, s.DiscountAmount),
                PaidAmount = s.PaidAmount,
                PaymentStatus = s.PaymentStatus,
                DebtDueDate = s.DebtDueDate,
                JoinedAt = s.JoinedAt,
                Notes = s.Notes
            }).OrderBy(s => s.JoinedAt).ToList(),
            Staff = cls.Staff.Select(st => new CscaStaffDto
            {
                Id = st.Id,
                ClassId = st.ClassId,
                EmployeeId = st.EmployeeId,
                EmployeeName = st.Employee != null ? st.Employee.FullName : string.Empty,
                EmployeeCode = st.Employee?.EmployeeCode,
                RoleInClass = st.RoleInClass,
                CompensationRate = st.CompensationRate > 0m
                    ? st.CompensationRate
                    : (st.Employee?.PartTimeUnitRate ?? 0m),
                Notes = st.Notes
            }).ToList(),
            Schedules = cls.Schedules.OrderBy(s => s.DayOfWeek).ThenBy(s => s.StartTime)
                .Select(ToScheduleDto).ToList(),
            FinancialSummary = new ClassFinancialSummaryDto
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
            }
        };

        return Result<CscaClassDetailDto>.Success(detail);
    }

    public async Task<Result<string>> GetNextClassCodeAsync(CancellationToken ct)
    {
        var (companyId, _) = await GetContextAsync(ct);
        var nextCode = await GenerateNextClassCodeAsync(companyId, ct);
        return Result<string>.Success(nextCode);
    }

    private async Task<string> GenerateNextClassCodeAsync(Guid companyId, CancellationToken ct)
    {
        var currentYear = DateTime.UtcNow.Year;
        var yearStr = currentYear.ToString(CultureInfo.InvariantCulture);
        var prefix = $"CSCA-{yearStr}-";

        var existingClasses = await _db.CscaClasses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId)
            .Select(c => new { c.Code, c.CreatedAt })
            .ToListAsync(ct);

        var maxSeq = 0;
        foreach (var cls in existingClasses)
        {
            var rawCode = cls.Code?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(rawCode)) continue;

            if (rawCode.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var suffix = rawCode.Substring(prefix.Length).Trim();
                var digits = new string(suffix.Where(char.IsDigit).ToArray());
                if (int.TryParse(digits, out var seq) && seq > maxSeq)
                {
                    maxSeq = seq;
                }
            }
            else if (rawCode.StartsWith("CSCA-", StringComparison.OrdinalIgnoreCase))
            {
                var suffix = rawCode.Substring("CSCA-".Length).Trim();
                var digits = new string(suffix.Where(char.IsDigit).ToArray());
                if (int.TryParse(digits, out var seq) && seq > maxSeq)
                {
                    maxSeq = seq;
                }
            }
            else if (rawCode.All(char.IsDigit) && int.TryParse(rawCode, out var numSeq))
            {
                if (cls.CreatedAt.Year == currentYear && numSeq > maxSeq)
                {
                    maxSeq = numSeq;
                }
            }
        }

        var nextSeq = Math.Max(maxSeq + 1, 1);
        var candidate = $"{prefix}{nextSeq:D2}";

        while (await _db.CscaClasses.IgnoreQueryFilters()
            .AnyAsync(c => c.CompanyId == companyId && c.Code == candidate, ct))
        {
            nextSeq++;
            candidate = $"{prefix}{nextSeq:D2}";
        }

        return candidate;
    }

    public async Task<Result<CscaClassDto>> CreateClassAsync(CreateCscaClassRequest request, CancellationToken ct)
    {
        var (companyId, buId) = await GetContextAsync(ct);

        if (_quotaService is not null && companyId != Guid.Empty)
        {
            await _quotaService.EnsureWithinQuotaAsync(companyId, InternalManagement.Application.Features.Saas.DTOs.QuotaResource.Classes, ct: ct);
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return Result<CscaClassDto>.Failure("Tên lớp học là bắt buộc.");
        }
        if (request.StartDate.HasValue && request.EndDate.HasValue && request.EndDate.Value.Date < request.StartDate.Value.Date)
            return Result<CscaClassDto>.Failure("Ngày kết thúc lớp phải sau hoặc bằng ngày bắt đầu.");

        var codeUpper = !string.IsNullOrWhiteSpace(request.Code)
            ? request.Code.Trim().ToUpperInvariant()
            : await GenerateNextClassCodeAsync(companyId, ct);

        var exists = await _db.CscaClasses.IgnoreQueryFilters()
            .AnyAsync(c => c.CompanyId == companyId && c.Code == codeUpper, ct);
        if (exists)
        {
            return Result<CscaClassDto>.Failure($"Mã lớp '{codeUpper}' đã tồn tại hoặc từng được sử dụng. Hãy chọn mã lớp khác.");
        }

        var courseResult = await ResolveCourseAsync(request.CourseId, companyId, buId, ct);
        if (!courseResult.Succeeded)
            return Result<CscaClassDto>.Failure(courseResult.Errors.FirstOrDefault() ?? "Mỗi lớp học phải thuộc một khóa học.");

        var classTypeResult = await ValidateClassTypeAsync(
            request.ClassType, request.RecordingContentMode, request.SourceClassId, courseResult.Value!.Id, companyId, null,
            request.IsTrial, request.TuitionFee, ct);
        if (!classTypeResult.Succeeded)
            return Result<CscaClassDto>.Failure(classTypeResult.Errors.FirstOrDefault() ?? "Loại lớp học không hợp lệ.");

        var cls = new CscaClass
        {
            CompanyId = companyId,
            BusinessUnitId = buId,
            CourseId = courseResult.Value!.Id,
            Code = codeUpper,
            Name = request.Name.Trim(),
            Batch = request.Batch?.Trim() ?? string.Empty,
            Schedule = request.Schedule?.Trim() ?? string.Empty,
            TuitionFee = request.IsTrial ? 0 : request.TuitionFee,
            IsTrial = request.IsTrial,
            ClassType = classTypeResult.Value!.ClassType,
            RecordingContentMode = classTypeResult.Value.RecordingContentMode,
            SourceClassId = classTypeResult.Value.SourceClassId,
            StartDate = NormalizeClassDate(request.StartDate),
            EndDate = NormalizeClassDate(request.EndDate),
            Status = string.IsNullOrWhiteSpace(request.Status) ? "Active" : request.Status.Trim(),
            MolySubjectCode = MolySubjectClassifier.NormalizeSubjectCode(request.MolySubjectCode)
                ?? MolySubjectClassifier.InferSubjectCode(request.Name, courseResult.Value!.Title, codeUpper),
            CreatedAt = DateTime.UtcNow,
            CreatedBy = _currentUser.Username ?? "System"
        };

        _db.CscaClasses.Add(cls);
        var createSyncError = await QueueClassForWebAsync(cls, ct);
        if (createSyncError is not null)
            return Result<CscaClassDto>.Failure(createSyncError);
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation("Tạo lớp CSCA thành công: {ClassCode} ({ClassName})", cls.Code, cls.Name);

        var dto = new CscaClassDto
        {
            Id = cls.Id,
            CourseId = cls.CourseId,
            CourseTitle = courseResult.Value.Title,
            Code = cls.Code,
            Name = cls.Name,
            Batch = cls.Batch,
            Schedule = cls.Schedule,
            TuitionFee = cls.IsTrial ? 0 : cls.TuitionFee,
            IsTrial = cls.IsTrial,
            ClassType = cls.ClassType,
            MolySubjectCode = cls.MolySubjectCode,
            RecordingContentMode = cls.RecordingContentMode,
            SourceClassId = cls.SourceClassId,
            SourceClassCode = classTypeResult.Value.SourceClass?.Code,
            SourceClassName = classTypeResult.Value.SourceClass?.Name,
            CurriculumExcludedSessionIds = [],
            StartDate = cls.StartDate,
            EndDate = cls.EndDate,
            Status = cls.Status,
            StudentCount = 0,
            StaffCount = 0,
            ExpectedRevenue = 0,
            TotalDiscountAmount = 0,
            TotalRevenue = 0,
            TotalStaffExpense = 0,
            CreatedAt = cls.CreatedAt
        };

        return Result<CscaClassDto>.Success(dto);
    }

    public async Task<Result<CscaClassDto>> UpdateClassAsync(Guid id, UpdateCscaClassRequest request, CancellationToken ct)
    {
        if (!await IsClassInScopeAsync(id, ct))
            return Result<CscaClassDto>.Failure("Không tìm thấy lớp học CSCA cần cập nhật.");
        var cls = await _db.CscaClasses
            .AsSplitQuery()
            .Include(c => c.Course)
            .Include(c => c.Students)
            .Include(c => c.Staff)
            .Include(c => c.Schedules)
            .Include(c => c.LessonSessions)
            .Include(c => c.SourceClass)
            .Include(c => c.CurriculumSourceClass)
            .FirstOrDefaultAsync(c => c.Id == id && !c.IsDeleted, ct);

        if (cls == null)
        {
            return Result<CscaClassDto>.Failure("Không tìm thấy lớp học CSCA cần cập nhật.");
        }

        if (request.TuitionFee < 0)
            return Result<CscaClassDto>.Failure("Học phí phải là số không âm.");
        if (request.StartDate.HasValue && request.EndDate.HasValue && request.EndDate.Value.Date < request.StartDate.Value.Date)
            return Result<CscaClassDto>.Failure("Ngày kết thúc lớp phải sau hoặc bằng ngày bắt đầu.");
        if (cls.Students.Any(student => student.DiscountAmount > request.TuitionFee))
            return Result<CscaClassDto>.Failure("Học phí mới không được thấp hơn mức giảm giá đã áp dụng cho học viên.");

        var targetCourseId = cls.CourseId;
        if (request.CourseId.HasValue && request.CourseId.Value != cls.CourseId)
        {
            var courseResult = await ResolveCourseAsync(request.CourseId, cls.CompanyId, cls.BusinessUnitId, ct);
            if (!courseResult.Succeeded)
                return Result<CscaClassDto>.Failure(courseResult.Errors.FirstOrDefault() ?? "Khóa học không hợp lệ.");
            targetCourseId = courseResult.Value!.Id;
        }

        var classTypeResult = await ValidateClassTypeAsync(
            request.ClassType ?? cls.ClassType,
            request.RecordingContentMode ?? (request.ClassType is null ? cls.RecordingContentMode : null),
            request.SourceClassId ?? (request.ClassType is null ? cls.SourceClassId : null),
            targetCourseId, cls.CompanyId, cls.Id,
            request.IsTrial, request.TuitionFee, ct);
        if (!classTypeResult.Succeeded)
            return Result<CscaClassDto>.Failure(classTypeResult.Errors.FirstOrDefault() ?? "Loại lớp học không hợp lệ.");
        var classTypeSelection = classTypeResult.Value!;

        var classTypeChanged = !string.Equals(
            string.IsNullOrWhiteSpace(cls.ClassType) ? "LIVE" : cls.ClassType,
            classTypeSelection.ClassType,
            StringComparison.OrdinalIgnoreCase);
        var recordingModeChanged = !string.Equals(
            cls.RecordingContentMode,
            classTypeSelection.RecordingContentMode,
            StringComparison.OrdinalIgnoreCase);
        if ((classTypeChanged || recordingModeChanged) && cls.Students.Count > 0)
            return Result<CscaClassDto>.Failure("Không thể đổi hình thức Live/Record khi lớp đã có học viên.");
        if (cls.CurriculumSourceClassId.HasValue &&
            (classTypeSelection.ClassType != "RECORDING" ||
             !string.Equals(classTypeSelection.RecordingContentMode, "INDEPENDENT", StringComparison.OrdinalIgnoreCase)))
        {
            return Result<CscaClassDto>.Failure(
                "Lớp đang dùng bộ nội dung tham chiếu; không thể đổi khỏi chế độ Record INDEPENDENT.");
        }

        var hasRecordingAliases = await _db.CscaClasses.AsNoTracking().AnyAsync(recording =>
            recording.SourceClassId == cls.Id &&
            recording.ClassType == "RECORDING" &&
            recording.RecordingContentMode != "INDEPENDENT" &&
            !recording.IsDeleted, ct);
        if (hasRecordingAliases)
        {
            if (classTypeSelection.ClassType != "LIVE")
                return Result<CscaClassDto>.Failure("Không thể đổi lớp Live nguồn sang Record khi vẫn có lớp Record đang tham chiếu.");
            if (targetCourseId != cls.CourseId)
                return Result<CscaClassDto>.Failure("Không thể chuyển lớp Live nguồn sang khóa học khác khi vẫn có lớp Record đang tham chiếu.");
            if (string.Equals(request.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
                return Result<CscaClassDto>.Failure("Không thể hủy lớp Live nguồn khi vẫn có lớp Record đang tham chiếu.");
        }

        var hasCurriculumConsumers = await _db.CscaClasses.AsNoTracking().AnyAsync(recording =>
            recording.CurriculumSourceClassId == cls.Id &&
            recording.ClassType == "RECORDING" &&
            recording.RecordingContentMode == "INDEPENDENT" &&
            !recording.IsDeleted, ct);
        if (hasCurriculumConsumers)
        {
            if (classTypeSelection.ClassType != "LIVE")
                return Result<CscaClassDto>.Failure(
                    "Không thể đổi lớp Live sang Record khi bộ nội dung vẫn đang được khóa Record dùng lại.");
            if (string.Equals(request.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
                return Result<CscaClassDto>.Failure(
                    "Không thể hủy lớp Live khi bộ nội dung vẫn đang được khóa Record dùng lại.");
        }

        var changingLiveToRecording = !IsRecordingClass(cls) && classTypeSelection.ClassType == "RECORDING";
        if (changingLiveToRecording && (cls.Schedules.Count > 0 || cls.LessonSessions.Count > 0 || cls.Staff.Count > 0))
            return Result<CscaClassDto>.Failure("Không thể chuyển lớp Live đã có lịch học, buổi học hoặc giảng viên thành lớp Record.");

        cls.CourseId = targetCourseId;

        var calendarMetadataChanged = cls.StartDate != NormalizeClassDate(request.StartDate) ||
            cls.EndDate != NormalizeClassDate(request.EndDate) ||
            !string.Equals(cls.Name, request.Name.Trim(), StringComparison.Ordinal);
        cls.Name = request.Name.Trim();
        cls.Batch = request.Batch?.Trim() ?? string.Empty;
        // The structured weekly schedule is the source of truth as soon as the class has lesson slots.
        // Keep the legacy text only for existing classes that have not yet been migrated to detailed slots.
        cls.Schedule = cls.Schedules.Count == 0
            ? request.Schedule?.Trim() ?? string.Empty
            : FormatScheduleSummary(cls.Schedules);
        cls.IsTrial = request.IsTrial;
        cls.TuitionFee = request.IsTrial ? 0 : request.TuitionFee;
        cls.ClassType = classTypeSelection.ClassType;
        cls.RecordingContentMode = classTypeSelection.RecordingContentMode;
        cls.SourceClassId = classTypeSelection.SourceClassId;
        var normalizedStatus = NormalizeClassStatus(request.Status);
        if (normalizedStatus is null)
            return Result<CscaClassDto>.Failure("Trạng thái lớp phải là Draft, Planned, Active, Completed hoặc Cancelled.");

        cls.StartDate = NormalizeClassDate(request.StartDate);
        cls.EndDate = NormalizeClassDate(request.EndDate);
        cls.Status = normalizedStatus;
        var explicitSubject = MolySubjectClassifier.NormalizeSubjectCode(request.MolySubjectCode);
        if (!string.IsNullOrWhiteSpace(explicitSubject))
        {
            cls.MolySubjectCode = explicitSubject;
        }
        else if (string.IsNullOrWhiteSpace(cls.MolySubjectCode))
        {
            cls.MolySubjectCode = MolySubjectClassifier.InferSubjectCode(cls.Name, cls.Course?.Title, cls.Code);
        }
        cls.UpdatedAt = DateTime.UtcNow;
        cls.UpdatedBy = _currentUser.Username ?? "System";

        var classSyncError = await QueueClassForWebAsync(cls, ct);
        if (classSyncError is not null)
            return Result<CscaClassDto>.Failure(classSyncError);

        // A class date change alters the recurrence range on the teaching Web.
        // Keep its fixed slots in sync without requiring another course sync.
        if (calendarMetadataChanged && !IsRecordingClass(cls))
        foreach (var schedule in cls.Schedules)
        {
            var syncError = await QueueScheduleForWebAsync(cls, schedule,
                string.Equals(schedule.Status, "Archived", StringComparison.OrdinalIgnoreCase), ct);
            if (syncError is not null)
                return Result<CscaClassDto>.Failure(syncError);
        }
        await _db.SaveChangesAsync(ct);

        var teacherCost = await GetClassTeacherCostAsync(cls, ct);
        var isTrial = cls.IsTrial || cls.TuitionFee == 0;

        var dto = new CscaClassDto
        {
            Id = cls.Id,
            CourseId = cls.CourseId,
            CourseTitle = await _db.Courses.Where(c => c.Id == cls.CourseId).Select(c => c.Title).FirstOrDefaultAsync(ct) ?? string.Empty,
            Code = cls.Code,
            Name = cls.Name,
            Batch = cls.Batch,
            Schedule = cls.Schedule,
            TuitionFee = cls.IsTrial ? 0 : cls.TuitionFee,
            IsTrial = cls.IsTrial,
            ClassType = cls.ClassType,
            MolySubjectCode = cls.MolySubjectCode,
            RecordingContentMode = cls.RecordingContentMode,
            SourceClassId = cls.SourceClassId,
            SourceClassCode = classTypeSelection.SourceClass?.Code,
            SourceClassName = classTypeSelection.SourceClass?.Name,
            CurriculumSourceClassId = cls.CurriculumSourceClassId,
            CurriculumSourceClassCode = cls.CurriculumSourceClass?.Code,
            CurriculumSourceClassName = cls.CurriculumSourceClass?.Name,
            CurriculumExcludedSessionIds = LmsRecordingCurriculumSync.ParseExcludedSessionIds(
                cls.CurriculumExcludedSessionIdsJson),
            StartDate = cls.StartDate,
            EndDate = cls.EndDate,
            Status = cls.Status,
            StudentCount = cls.Students.Count,
            StaffCount = cls.Staff.Count,
            TotalDiscountAmount = isTrial ? 0 : cls.Students.Sum(s => s.DiscountAmount),
            ExpectedRevenue = isTrial ? 0 : cls.Students.Sum(s => GetPayableTuition(cls.TuitionFee, s.DiscountAmount)),
            TotalRevenue = isTrial ? 0 : cls.Students.Sum(s => s.PaidAmount),
            TotalStaffExpense = teacherCost.AccruedAmount,
            ProjectedStaffExpense = teacherCost.ProjectedAmount,
            StaffExpenseLastSyncedAt = teacherCost.LastSyncedAt,
            CreatedAt = cls.CreatedAt
        };

        return Result<CscaClassDto>.Success(dto);
    }

    private static string? NormalizeClassStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return "Active";
        return status.Trim().ToLowerInvariant() switch
        {
            "draft" => "Draft",
            "planned" => "Planned",
            "active" => "Active",
            "completed" => "Completed",
            "cancelled" or "canceled" => "Cancelled",
            _ => null
        };
    }

    private static DateTime? NormalizeClassDate(DateTime? value)
        => value.HasValue ? DateTime.SpecifyKind(value.Value.Date, DateTimeKind.Utc) : null;

    private async Task<Result<ClassTypeSelection>> ValidateClassTypeAsync(
        string? rawClassType,
        string? rawRecordingContentMode,
        Guid? sourceClassId,
        Guid courseId,
        Guid companyId,
        Guid? currentClassId,
        bool isTrial,
        decimal tuitionFee,
        CancellationToken ct)
    {
        var classType = string.IsNullOrWhiteSpace(rawClassType)
            ? "LIVE"
            : rawClassType.Trim().ToUpperInvariant();
        if (classType is not ("LIVE" or "RECORDING"))
            return Result<ClassTypeSelection>.Failure("Loại lớp chỉ có thể là LIVE hoặc RECORDING.");

        if (classType == "LIVE")
        {
            if (!string.IsNullOrWhiteSpace(rawRecordingContentMode))
                return Result<ClassTypeSelection>.Failure("Lớp Live không có chế độ nội dung Record.");
            if (sourceClassId.HasValue)
                return Result<ClassTypeSelection>.Failure("Lớp Live không được ánh xạ tới lớp nguồn.");
            return Result<ClassTypeSelection>.Success(new ClassTypeSelection(classType, null, null, null));
        }

        if (isTrial || tuitionFee <= 0)
            return Result<ClassTypeSelection>.Failure("Lớp Record là lớp có học phí; học phí phải lớn hơn 0 và không thể là lớp học thử.");
        var recordingContentMode = string.IsNullOrWhiteSpace(rawRecordingContentMode)
            ? "MIRROR"
            : rawRecordingContentMode.Trim().ToUpperInvariant();
        if (recordingContentMode is not ("MIRROR" or "INDEPENDENT"))
            return Result<ClassTypeSelection>.Failure("Chế độ nội dung Record chỉ có thể là MIRROR hoặc INDEPENDENT.");
        if (recordingContentMode == "INDEPENDENT")
        {
            if (sourceClassId.HasValue)
                return Result<ClassTypeSelection>.Failure("Khóa video độc lập không được ánh xạ tới lớp Live nguồn.");
            return Result<ClassTypeSelection>.Success(new ClassTypeSelection(classType, recordingContentMode, null, null));
        }
        if (!sourceClassId.HasValue)
            return Result<ClassTypeSelection>.Failure("Lớp Record kế thừa phải chọn một lớp Live nguồn.");
        if (sourceClassId == currentClassId)
            return Result<ClassTypeSelection>.Failure("Lớp Record không thể tự ánh xạ tới chính nó.");

        var sourceClass = await _db.CscaClasses.AsNoTracking().FirstOrDefaultAsync(source =>
            source.Id == sourceClassId.Value && source.CompanyId == companyId && !source.IsDeleted, ct);
        if (sourceClass is null)
            return Result<ClassTypeSelection>.Failure("Không tìm thấy lớp Live nguồn trong phạm vi quản lý hiện tại.");
        if (!string.Equals(sourceClass.ClassType, "LIVE", StringComparison.OrdinalIgnoreCase))
            return Result<ClassTypeSelection>.Failure("Lớp nguồn của lớp Record bắt buộc phải là lớp Live.");
        if (string.Equals(sourceClass.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
            return Result<ClassTypeSelection>.Failure("Lớp Live nguồn đã bị hủy nên không thể dùng cho lớp Record.");

        return Result<ClassTypeSelection>.Success(new ClassTypeSelection(classType, recordingContentMode, sourceClass.Id, sourceClass));
    }

    private static bool IsRecordingClass(CscaClass cls) =>
        string.Equals(cls.ClassType, "RECORDING", StringComparison.OrdinalIgnoreCase);

    private static bool IsMirrorRecordingClass(CscaClass cls) =>
        IsRecordingClass(cls) &&
        !string.Equals(cls.RecordingContentMode, "INDEPENDENT", StringComparison.OrdinalIgnoreCase);

    private Task<bool> IsRecordingClassAsync(Guid classId, CancellationToken ct) =>
        _db.CscaClasses.AsNoTracking().AnyAsync(cls => cls.Id == classId && cls.ClassType == "RECORDING", ct);

    private sealed record ClassTypeSelection(string ClassType, string? RecordingContentMode, Guid? SourceClassId, CscaClass? SourceClass);

    public async Task<Result<bool>> DeleteClassAsync(Guid id, CancellationToken ct)
    {
        if (!await IsClassInScopeAsync(id, ct))
            return Result<bool>.Failure("Không tìm thấy lớp học CSCA cần xóa.");
        var cls = await _db.CscaClasses
            .AsSplitQuery()
            .Include(c => c.Course)
            .Include(c => c.Staff)
                .ThenInclude(st => st.Employee)
            .Include(c => c.Students)
            .FirstOrDefaultAsync(c => c.Id == id && !c.IsDeleted, ct);
        if (cls == null)
        {
            return Result<bool>.Failure("Không tìm thấy lớp học CSCA cần xóa.");
        }

        var hasRecordingAliases = await _db.CscaClasses.AsNoTracking().AnyAsync(recording =>
            recording.SourceClassId == id &&
            recording.ClassType == "RECORDING" &&
            recording.RecordingContentMode != "INDEPENDENT" &&
            !recording.IsDeleted, ct);
        if (hasRecordingAliases)
            return Result<bool>.Failure("Không thể xóa lớp Live nguồn khi vẫn có lớp Record đang tham chiếu.");

        var hasCurriculumConsumers = await _db.CscaClasses.AsNoTracking().AnyAsync(recording =>
            recording.CurriculumSourceClassId == id &&
            recording.ClassType == "RECORDING" &&
            recording.RecordingContentMode == "INDEPENDENT" &&
            !recording.IsDeleted, ct);
        if (hasCurriculumConsumers)
            return Result<bool>.Failure(
                "Không thể xóa lớp Live khi bộ nội dung vẫn đang được khóa Record dùng lại.");

        if (cls.Students.Any(s => s.PaidAmount > 0 && s.PaymentStatus is PaymentStatus.Paid or PaymentStatus.Partial))
            return Result<bool>.Failure(
                "Không thể xóa lớp khi vẫn còn học viên đã đóng học phí. Hãy hoàn học phí hoặc chuyển lớp cho học viên trước.");

        var now = DateTime.UtcNow;
        var actor = _currentUser.Username ?? "System";
        foreach (var student in cls.Students.Where(s => s.PaymentStatus is not PaymentStatus.Cancelled and not PaymentStatus.Refunded))
        {
            student.PaymentStatus = PaymentStatus.Cancelled;
            student.UpdatedAt = now;
            student.UpdatedBy = actor;
            await QueueLmsAccessLifecycleAsync(student, cls, ct);
        }

        cls.Status = "Cancelled";
        cls.IsDeleted = true;
        cls.DeletedAt = now;
        cls.DeletedBy = actor;
        cls.UpdatedAt = now;
        cls.UpdatedBy = actor;

        var deleteSyncError = await QueueClassForWebAsync(cls, ct);
        if (deleteSyncError is not null)
            return Result<bool>.Failure(deleteSyncError);

        await _db.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }

}
