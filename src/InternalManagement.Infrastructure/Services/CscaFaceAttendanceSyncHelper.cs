using System.Globalization;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Domain.Entities.HrPayroll;
using Microsoft.EntityFrameworkCore;

namespace InternalManagement.Infrastructure.Services;

/// <summary>
/// Projects verified CSCA Course teacher Face ID check-in / check-out snapshots
/// into daily HR AttendanceRecords (Vietnam GMT+7), preserving manually entered HR records.
/// </summary>
public static class CscaFaceAttendanceSyncHelper
{
    public const string FaceAttendanceSource = "CSCA_FACE_ID";
    private const string FaceBatchPrefix = "CSCA-FACE-SYNC";
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public sealed record ProjectionSummary(int UpsertedDays, int SkippedManualDays);

    public static DateOnly ToVietnamDate(DateTime utcOrUnspecified)
    {
        var utc = utcOrUnspecified.Kind == DateTimeKind.Local
            ? utcOrUnspecified.ToUniversalTime()
            : DateTime.SpecifyKind(utcOrUnspecified, DateTimeKind.Utc);
        return DateOnly.FromDateTime(utc + VietnamOffset);
    }

    public static TimeOnly ToVietnamTime(DateTime utcOrUnspecified)
    {
        var utc = utcOrUnspecified.Kind == DateTimeKind.Local
            ? utcOrUnspecified.ToUniversalTime()
            : DateTime.SpecifyKind(utcOrUnspecified, DateTimeKind.Utc);
        return TimeOnly.FromDateTime(utc + VietnamOffset);
    }

    public static async Task<ProjectionSummary> ProjectDailyAttendanceAsync(
        IApplicationDbContext db,
        Guid companyId,
        IReadOnlyCollection<Guid>? employeeIds,
        DateTime? fromUtc,
        DateTime? toUtc,
        CancellationToken ct)
    {
        var snapshotQuery = db.CscaTeacherCostSnapshots
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId
                && s.SourceSystem == "CSCA_COURSE"
                && s.IsCurrent
                && s.EmployeeId.HasValue
                && s.Status != "cancelled"
                && s.Status != "canceled"
                && (s.CheckInAt != null || s.CheckOutAt != null || s.AdminOverrideStatus != null));

        if (employeeIds is { Count: > 0 })
        {
            var idList = employeeIds.Distinct().ToList();
            snapshotQuery = snapshotQuery.Where(s => idList.Contains(s.EmployeeId!.Value));
        }

        if (fromUtc.HasValue)
            snapshotQuery = snapshotQuery.Where(s => s.StartTime >= fromUtc.Value.AddDays(-3) || (s.CheckInAt != null && s.CheckInAt >= fromUtc.Value.AddDays(-1)));
        if (toUtc.HasValue)
            snapshotQuery = snapshotQuery.Where(s => s.StartTime <= toUtc.Value.AddDays(3) || (s.CheckInAt != null && s.CheckInAt <= toUtc.Value.AddDays(1)));

        var snapshots = await snapshotQuery.ToListAsync(ct);
        if (snapshots.Count == 0)
            return new ProjectionSummary(0, 0);

        var empIds = snapshots.Select(s => s.EmployeeId!.Value).Distinct().ToList();
        var employeeBusinessUnits = await db.Employees
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId && !e.IsDeleted && empIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.BusinessUnitId, ct);

        var grouped = snapshots
            .Where(s => employeeBusinessUnits.ContainsKey(s.EmployeeId!.Value))
            .GroupBy(s => new
            {
                EmployeeId = s.EmployeeId!.Value,
                Date = ToVietnamDate(s.CheckInAt ?? s.StartTime)
            })
            .ToList();

        if (grouped.Count == 0)
            return new ProjectionSummary(0, 0);

        var minDate = grouped.Min(g => g.Key.Date);
        var maxDate = grouped.Max(g => g.Key.Date);

        var existingRecords = await db.AttendanceRecords
            .Where(a => a.CompanyId == companyId
                && empIds.Contains(a.EmployeeId)
                && a.Date >= minDate
                && a.Date <= maxDate)
            .ToListAsync(ct);

        var existingByKey = existingRecords.ToDictionary(a => (a.EmployeeId, a.Date));
        var nowUtc = DateTime.UtcNow;
        var batchId = $"{FaceBatchPrefix}-{nowUtc.AddHours(7):yyyyMMdd}";
        var upserted = 0;
        var skippedManual = 0;

        foreach (var dayGroup in grouped)
        {
            var key = (dayGroup.Key.EmployeeId, dayGroup.Key.Date);
            var sessions = dayGroup.OrderBy(s => s.StartTime).ToList();

            var checkIns = sessions.Where(s => s.CheckInAt.HasValue).Select(s => s.CheckInAt!.Value).ToList();
            var checkOuts = sessions.Where(s => s.CheckOutAt.HasValue).Select(s => s.CheckOutAt!.Value).ToList();

            TimeOnly? earliestCheckIn = checkIns.Count > 0 ? ToVietnamTime(checkIns.Min()) : null;
            TimeOnly? latestCheckOut = checkOuts.Count > 0 ? ToVietnamTime(checkOuts.Max()) : null;

            var totalLate = sessions.Sum(s => Math.Max(0, s.LateMinutes ?? 0));
            var totalEarly = sessions.Sum(s => Math.Max(0, s.EarlyLeaveMinutes ?? 0));

            var totalActualMinutes = 0;
            var hasAnyActualMinutes = false;
            decimal totalWorkHours = 0m;
            var eligibleSessions = 0;
            var pendingReviewSessions = 0;
            var rejectedSessions = 0;

            foreach (var s in sessions)
            {
                var isRejected = string.Equals(s.AdminOverrideStatus, "rejected", StringComparison.OrdinalIgnoreCase);
                var isApprovedOverride = string.Equals(s.AdminOverrideStatus, "approved", StringComparison.OrdinalIgnoreCase);
                var isEligible = s.PayrollEligible == true || isApprovedOverride;

                if (isRejected)
                {
                    rejectedSessions++;
                    continue;
                }

                if (isEligible) eligibleSessions++;
                else if (string.Equals(s.CheckInStatus, "manual_review", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(s.CheckOutStatus, "manual_review", StringComparison.OrdinalIgnoreCase)
                         || (s.CheckInAt.HasValue && !s.CheckOutAt.HasValue))
                {
                    pendingReviewSessions++;
                }

                var hasRealCheckInOut = s.CheckInAt.HasValue && s.CheckOutAt.HasValue && s.CheckOutAt.Value >= s.CheckInAt.Value;
                if (hasRealCheckInOut)
                {
                    var realSpan = s.CheckOutAt!.Value - s.CheckInAt!.Value;
                    var sessionActualMins = Math.Max(0, (int)Math.Round(realSpan.TotalMinutes));
                    totalActualMinutes += sessionActualMins;
                    hasAnyActualMinutes = true;
                    totalWorkHours += Math.Round((decimal)realSpan.TotalHours, 2, MidpointRounding.AwayFromZero);
                }
                else if (s.ActualDurationMinutes is > 0)
                {
                    totalActualMinutes += s.ActualDurationMinutes.Value;
                    hasAnyActualMinutes = true;
                    totalWorkHours += Math.Round(s.ActualDurationMinutes.Value / 60m, 2, MidpointRounding.AwayFromZero);
                }
                else if (isApprovedOverride)
                {
                    totalWorkHours += Math.Max(0m, s.DurationHours);
                }
            }

            totalWorkHours = Math.Clamp(Math.Round(totalWorkHours, 2, MidpointRounding.AwayFromZero), 0m, 24m);

            var status = rejectedSessions == sessions.Count
                ? "Absent"
                : totalLate > 0 || sessions.Any(s => string.Equals(s.CheckInStatus, "late", StringComparison.OrdinalIgnoreCase))
                    ? "Late"
                    : "Present";

            var scores = sessions
                .SelectMany(s => new[]
                {
                    s.CheckInFaceSimilarity,
                    s.CheckOutFaceSimilarity,
                    s.CheckInLivenessScore,
                    s.CheckOutLivenessScore
                })
                .Where(v => v.HasValue && v.Value > 0m)
                .Select(v => v!.Value)
                .ToList();
            decimal? confidenceScore = scores.Count > 0
                ? Math.Round(scores.Average(), 2, MidpointRounding.AwayFromZero)
                : null;

            var provider = sessions
                .Select(s => s.CheckInProvider ?? s.CheckOutProvider)
                .FirstOrDefault(p => !string.IsNullOrWhiteSpace(p));

            var noteParts = new List<string>
            {
                $"CSCA FaceID · {sessions.Count} buổi ({eligibleSessions}/{sessions.Count} đủ ĐK lương)"
            };
            if (totalLate > 0) noteParts.Add($"Trễ {totalLate}p");
            if (totalEarly > 0) noteParts.Add($"Về sớm {totalEarly}p");
            if (pendingReviewSessions > 0) noteParts.Add($"Chờ duyệt {pendingReviewSessions} buổi");
            if (rejectedSessions > 0) noteParts.Add($"Từ chối {rejectedSessions} buổi");
            var notes = string.Join(" · ", noteParts);
            if (notes.Length > 500) notes = notes[..500];

            if (existingByKey.TryGetValue(key, out var record))
            {
                var isFaceManaged = string.Equals(record.Source, FaceAttendanceSource, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrWhiteSpace(record.ImportBatchId)
                        && record.ImportBatchId.StartsWith(FaceBatchPrefix, StringComparison.OrdinalIgnoreCase));
                if (!isFaceManaged)
                {
                    skippedManual++;
                    continue;
                }

                record.CheckInTime = earliestCheckIn;
                record.CheckOutTime = latestCheckOut;
                record.WorkHours = totalWorkHours;
                record.Status = status;
                record.Source = FaceAttendanceSource;
                record.ImportBatchId = batchId;
                record.LateMinutes = totalLate;
                record.EarlyLeaveMinutes = totalEarly;
                record.ActualDurationMinutes = hasAnyActualMinutes ? totalActualMinutes : null;
                record.FaceConfidenceScore = confidenceScore;
                record.VerificationProvider = provider;
                record.SessionCount = sessions.Count;
                record.Notes = notes;
                record.SyncedAt = nowUtc;
                upserted++;
            }
            else
            {
                var newRecord = new AttendanceRecord
                {
                    CompanyId = companyId,
                    BusinessUnitId = employeeBusinessUnits.GetValueOrDefault(dayGroup.Key.EmployeeId),
                    EmployeeId = dayGroup.Key.EmployeeId,
                    Date = dayGroup.Key.Date,
                    CheckInTime = earliestCheckIn,
                    CheckOutTime = latestCheckOut,
                    WorkHours = totalWorkHours,
                    Status = status,
                    Source = FaceAttendanceSource,
                    ImportBatchId = batchId,
                    LateMinutes = totalLate,
                    EarlyLeaveMinutes = totalEarly,
                    ActualDurationMinutes = hasAnyActualMinutes ? totalActualMinutes : null,
                    FaceConfidenceScore = confidenceScore,
                    VerificationProvider = provider,
                    SessionCount = sessions.Count,
                    Notes = notes,
                    SyncedAt = nowUtc
                };
                db.AttendanceRecords.Add(newRecord);
                existingByKey[key] = newRecord;
                upserted++;
            }
        }

        if (upserted > 0)
            await db.SaveChangesAsync(ct);

        return new ProjectionSummary(upserted, skippedManual);
    }
}
