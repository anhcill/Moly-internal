using System.Text.Json;
using InternalManagement.Domain.Entities.HrPayroll;
using InternalManagement.Domain.Entities.Integration;
using InternalManagement.Domain.Enums;
using InternalManagement.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace InternalManagement.Infrastructure.Integration;

public sealed partial class WebhookProcessor
{
    private sealed record CscaLmsTeacherAttendanceWebhookPayload(
        string? SourceSystem,
        string? EventType,
        string? Trigger,
        DateTime? OccurredAt,
        long TeacherLmsId,
        string? TeacherSourceId,
        string? TeacherCode,
        string? TeacherEmail,
        string? TeacherUsername,
        string? TeacherName,
        string? CourseSourceId,
        string? CourseTitle,
        long ClassLmsId,
        string? ClassSourceId,
        string? ClassTitle,
        long SessionLmsId,
        string? SessionSourceId,
        string? SessionTitle,
        DateTime? StartTime,
        DateTime? EndTime,
        string? Status,
        bool? IsPayable,
        decimal? DurationHours,
        decimal? EffectiveHourlyRate,
        int? ActualDurationMinutes,
        CscaLmsTeacherAttendancePayloadDetail? Attendance);

    private sealed record CscaLmsTeacherAttendancePayloadDetail(
        bool Required,
        string? FaceEnrollmentStatus,
        DateTime? CheckInAt,
        string? CheckInStatus,
        int? LateMinutes,
        decimal? CheckInLivenessScore,
        decimal? CheckInFaceSimilarity,
        string? CheckInProvider,
        DateTime? CheckOutAt,
        string? CheckOutStatus,
        int? EarlyLeaveMinutes,
        decimal? CheckOutLivenessScore,
        decimal? CheckOutFaceSimilarity,
        string? CheckOutProvider,
        bool PayrollEligible,
        string? AdminOverrideStatus,
        string? AdminOverrideNote,
        DateTime? UpdatedAt);

    private async Task<(bool Accepted, string Message)> ProjectCscaTeacherFaceAttendanceAsync(
        IntegrationInbox inbox,
        CancellationToken ct)
    {
        try
        {
            var payload = ParseTeacherAttendancePayload(inbox.PayloadJson);
            await UpsertTeacherFaceAttendanceSnapshotAndRecordAsync(payload, ct);

            inbox.Status = IntegrationStatus.Success;
            inbox.ErrorMessage = null;
            inbox.ProcessedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);

            _logger.LogInformation(
                "CSCA LMS teacher face attendance projected: {EventId} (teacher={TeacherLmsId}, session={SessionLmsId}, trigger={Trigger})",
                inbox.EventId,
                payload.TeacherLmsId,
                payload.SessionLmsId,
                payload.Trigger);
            return (true, "Chấm công khuôn mặt giảng viên đã được đồng bộ vào bảng chấm công và bảng lương.");
        }
        catch (CscaLmsValidationException ex)
        {
            inbox.Status = IntegrationStatus.Failed;
            inbox.ErrorMessage = TruncateError(ex.Message);
            inbox.ProcessedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            _logger.LogWarning("CSCA LMS teacher attendance webhook rejected: {EventId}. {Message}", inbox.EventId, ex.Message);
            return (false, ex.Message);
        }
    }

    private static CscaLmsTeacherAttendanceWebhookPayload ParseTeacherAttendancePayload(string payloadJson)
    {
        try
        {
            var parsed = JsonSerializer.Deserialize<CscaLmsTeacherAttendanceWebhookPayload>(payloadJson, JsonOptions);
            if (parsed is null || parsed.TeacherLmsId <= 0 || parsed.SessionLmsId <= 0 || parsed.ClassLmsId <= 0)
                throw new CscaLmsValidationException("Payload chấm công khuôn mặt thiếu teacherLmsId, classLmsId hoặc sessionLmsId.");
            if (!parsed.StartTime.HasValue || !parsed.EndTime.HasValue)
                throw new CscaLmsValidationException("Payload chấm công khuôn mặt thiếu startTime hoặc endTime.");
            return parsed;
        }
        catch (JsonException)
        {
            throw new CscaLmsValidationException("Payload chấm công khuôn mặt không phải JSON hợp lệ.");
        }
    }

    private async Task UpsertTeacherFaceAttendanceSnapshotAndRecordAsync(
        CscaLmsTeacherAttendanceWebhookPayload payload,
        CancellationToken ct)
    {
        var companyId = await _db.Companies.AsNoTracking()
            .OrderBy(c => c.Code == "MOLI" ? 0 : 1)
            .Select(c => c.Id)
            .FirstOrDefaultAsync(ct);
        if (companyId == Guid.Empty)
            throw new CscaLmsValidationException("Không tìm thấy doanh nghiệp mặc định để lưu chấm công.");

        var employeeId = await ResolveTeacherEmployeeIdAsync(companyId, payload, ct);
        var cscaBuId = await _db.BusinessUnits.AsNoTracking()
            .Where(b => b.CompanyId == companyId && b.Code == "CSCA" && b.IsActive)
            .Select(b => (Guid?)b.Id)
            .FirstOrDefaultAsync(ct);

        var sourceKey = $"{payload.TeacherLmsId}:{payload.ClassLmsId}:{payload.SessionLmsId}";
        var nowUtc = DateTime.UtcNow;
        var snapshot = await _db.CscaTeacherCostSnapshots
            .FirstOrDefaultAsync(x => x.CompanyId == companyId && x.SourceSystem == "CSCA_COURSE" && x.SourceKey == sourceKey, ct);

        if (snapshot is null)
        {
            snapshot = new CscaTeacherCostSnapshot
            {
                Id = Guid.NewGuid(),
                CompanyId = companyId,
                BusinessUnitId = cscaBuId,
                SourceSystem = "CSCA_COURSE",
                SourceKey = sourceKey,
                TeacherLmsId = payload.TeacherLmsId,
                ClassLmsId = payload.ClassLmsId,
                SessionLmsId = payload.SessionLmsId,
                ClassSourceId = string.IsNullOrWhiteSpace(payload.ClassSourceId) ? $"LIVE-{payload.ClassLmsId}" : payload.ClassSourceId.Trim(),
                ClassTitle = string.IsNullOrWhiteSpace(payload.ClassTitle) ? $"Lớp #{payload.ClassLmsId}" : payload.ClassTitle.Trim(),
                SessionSourceId = string.IsNullOrWhiteSpace(payload.SessionSourceId) ? $"SESSION-{payload.SessionLmsId}" : payload.SessionSourceId.Trim(),
                PaymentStatus = "pending",
                TeachingRole = "lead",
                IsCurrent = true,
                SourceCalculatedAt = nowUtc
            };
            _db.CscaTeacherCostSnapshots.Add(snapshot);
        }

        if (employeeId.HasValue) snapshot.EmployeeId = employeeId.Value;
        if (!string.IsNullOrWhiteSpace(payload.TeacherSourceId)) snapshot.TeacherSourceId = payload.TeacherSourceId.Trim();
        if (!string.IsNullOrWhiteSpace(payload.TeacherName)) snapshot.TeacherName = payload.TeacherName.Trim();
        if (!string.IsNullOrWhiteSpace(payload.TeacherUsername)) snapshot.TeacherUsername = payload.TeacherUsername.Trim();
        if (!string.IsNullOrWhiteSpace(payload.CourseSourceId)) snapshot.CourseSourceId = payload.CourseSourceId.Trim();
        if (!string.IsNullOrWhiteSpace(payload.CourseTitle)) snapshot.CourseTitle = payload.CourseTitle.Trim();
        if (!string.IsNullOrWhiteSpace(payload.ClassSourceId)) snapshot.ClassSourceId = payload.ClassSourceId.Trim();
        if (!string.IsNullOrWhiteSpace(payload.ClassTitle)) snapshot.ClassTitle = payload.ClassTitle.Trim();
        if (!string.IsNullOrWhiteSpace(payload.SessionSourceId)) snapshot.SessionSourceId = payload.SessionSourceId.Trim();
        if (!string.IsNullOrWhiteSpace(payload.SessionTitle)) snapshot.SessionTitle = payload.SessionTitle.Trim();

        snapshot.StartTime = payload.StartTime!.Value;
        snapshot.EndTime = payload.EndTime!.Value;
        snapshot.Status = string.IsNullOrWhiteSpace(payload.Status) ? snapshot.Status : payload.Status.Trim();
        snapshot.IsPayable = payload.IsPayable ?? snapshot.IsPayable;
        if (payload.DurationHours.HasValue && payload.DurationHours.Value > 0)
            snapshot.DurationHours = payload.DurationHours.Value;
        if (payload.EffectiveHourlyRate.HasValue && payload.EffectiveHourlyRate.Value >= 0)
            snapshot.EffectiveHourlyRate = payload.EffectiveHourlyRate.Value;
        snapshot.ActualDurationMinutes = payload.ActualDurationMinutes;
        snapshot.IsCurrent = true;
        snapshot.SyncedAt = nowUtc;
        snapshot.SourceUpdatedAt = payload.Attendance?.UpdatedAt ?? payload.OccurredAt ?? nowUtc;

        if (payload.Attendance is { } att)
        {
            snapshot.AttendanceRequired = att.Required;
            snapshot.CheckInAt = att.CheckInAt;
            snapshot.CheckInStatus = string.IsNullOrWhiteSpace(att.CheckInStatus) ? null : att.CheckInStatus.Trim();
            snapshot.LateMinutes = att.LateMinutes;
            snapshot.CheckInLivenessScore = att.CheckInLivenessScore;
            snapshot.CheckInFaceSimilarity = att.CheckInFaceSimilarity;
            snapshot.CheckInProvider = string.IsNullOrWhiteSpace(att.CheckInProvider) ? null : att.CheckInProvider.Trim();
            snapshot.CheckOutAt = att.CheckOutAt;
            snapshot.CheckOutStatus = string.IsNullOrWhiteSpace(att.CheckOutStatus) ? null : att.CheckOutStatus.Trim();
            snapshot.EarlyLeaveMinutes = att.EarlyLeaveMinutes;
            snapshot.CheckOutLivenessScore = att.CheckOutLivenessScore;
            snapshot.CheckOutFaceSimilarity = att.CheckOutFaceSimilarity;
            snapshot.CheckOutProvider = string.IsNullOrWhiteSpace(att.CheckOutProvider) ? null : att.CheckOutProvider.Trim();
            snapshot.PayrollEligible = att.PayrollEligible;
            snapshot.AdminOverrideStatus = string.IsNullOrWhiteSpace(att.AdminOverrideStatus) ? null : att.AdminOverrideStatus.Trim();
            snapshot.AdminOverrideNote = string.IsNullOrWhiteSpace(att.AdminOverrideNote) ? null : att.AdminOverrideNote.Trim();

            var isCancelled = string.Equals(snapshot.Status, "cancelled", StringComparison.OrdinalIgnoreCase);
            var isRejected = string.Equals(att.AdminOverrideStatus, "rejected", StringComparison.OrdinalIgnoreCase);
            var isApproved = string.Equals(att.AdminOverrideStatus, "approved", StringComparison.OrdinalIgnoreCase);
            var timeEnded = snapshot.EndTime <= nowUtc || string.Equals(snapshot.Status, "ended", StringComparison.OrdinalIgnoreCase);

            var eligibleForPay = !isCancelled && snapshot.IsPayable && !isRejected
                && (isApproved || att.PayrollEligible || (!att.Required && timeEnded));
            snapshot.IsCompleted = eligibleForPay;
            if (eligibleForPay && snapshot.CustomAmount is null && snapshot.DurationHours > 0 && snapshot.EffectiveHourlyRate > 0)
            {
                snapshot.AccruedAmount = Math.Round(snapshot.DurationHours * snapshot.EffectiveHourlyRate, 0, MidpointRounding.AwayFromZero);
            }
            else if (!eligibleForPay)
            {
                snapshot.AccruedAmount = 0m;
            }
        }

        await _db.SaveChangesAsync(ct);

        if (snapshot.EmployeeId.HasValue)
        {
            await CscaFaceAttendanceSyncHelper.ProjectDailyAttendanceAsync(
                _db,
                companyId,
                [snapshot.EmployeeId.Value],
                snapshot.StartTime.AddDays(-1),
                snapshot.EndTime.AddDays(1),
                ct);
        }
    }

    private async Task<Guid?> ResolveTeacherEmployeeIdAsync(
        Guid companyId,
        CscaLmsTeacherAttendanceWebhookPayload payload,
        CancellationToken ct)
    {
        if (Guid.TryParse(payload.TeacherSourceId, out var parsedId))
        {
            var exists = await _db.Employees.AsNoTracking()
                .AnyAsync(e => e.CompanyId == companyId && !e.IsDeleted && e.Id == parsedId, ct);
            if (exists) return parsedId;
        }

        var candidates = new[]
        {
            payload.TeacherCode?.Trim(),
            payload.TeacherSourceId?.Trim(),
            payload.TeacherEmail?.Trim(),
            payload.TeacherUsername?.Trim()
        }
        .Where(v => !string.IsNullOrWhiteSpace(v))
        .Select(v => v!.ToLowerInvariant())
        .Distinct()
        .ToList();

        if (candidates.Count == 0) return null;

        var match = await _db.Employees.AsNoTracking()
            .Where(e => e.CompanyId == companyId && !e.IsDeleted && (
                (e.EmployeeCode != null && candidates.Contains(e.EmployeeCode.ToLower())) ||
                (e.Email != null && candidates.Contains(e.Email.ToLower())) ||
                (e.User != null && candidates.Contains(e.User.Username.ToLower()))))
            .Select(e => (Guid?)e.Id)
            .FirstOrDefaultAsync(ct);

        return match;
    }
}
