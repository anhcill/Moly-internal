using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Application.Features.Integration.Models;
using Microsoft.EntityFrameworkCore;

namespace InternalManagement.Infrastructure.Services;

public sealed partial class FinanceWorkspaceService
{
    public async Task<Result<TeacherPayrollFullEditResultDto>> UpdateTeacherPayrollFullAsync(
        Guid employeeId,
        UpdateTeacherPayrollFullRequest request,
        CancellationToken ct)
    {
        var company = await CompanyAsync(ct);
        if (company is null)
            return Result<TeacherPayrollFullEditResultDto>.Failure("Không xác định được công ty hiện tại.");

        if (request.TeacherHourlyRate is < 0)
            return Result<TeacherPayrollFullEditResultDto>.Failure("Đơn giá giờ chuẩn của giáo viên không được âm.");
        if (request.BonusAmount is < 0 || request.DeductionAmount is < 0)
            return Result<TeacherPayrollFullEditResultDto>.Failure("Thưởng và khấu trừ phải lớn hơn hoặc bằng 0.");

        var employee = await db.Employees
            .FirstOrDefaultAsync(x => x.CompanyId == company.Value && x.Id == employeeId && !x.IsDeleted, ct);
        if (employee is null)
            return Result<TeacherPayrollFullEditResultDto>.Failure("Không tìm thấy giáo viên trong phạm vi công ty hiện tại.");

        var snapshotQuery = db.CscaTeacherCostSnapshots
            .Where(x => x.CompanyId == company.Value && x.SourceSystem == "CSCA_COURSE" && x.IsCurrent && x.EmployeeId == employeeId);
        if (currentUser?.BusinessUnitId is { } unitId)
            snapshotQuery = snapshotQuery.Where(x => x.BusinessUnitId == unitId || x.BusinessUnitId == null);

        var snapshots = await snapshotQuery.ToListAsync(ct);
        var activeSnapshots = snapshots
            .Where(x => !IsCancelledSession(x.Status))
            .ToList();

        var now = DateTime.UtcNow;
        var actor = currentUser?.Username ?? "System";

        if (request.TeacherHourlyRate.HasValue)
        {
            employee.PartTimeUnitRate = request.TeacherHourlyRate.Value;
            employee.UpdatedAt = now;
            employee.UpdatedBy = actor;
        }

        // Apply base hourly rate or class-level overrides onto matching snapshots before per-session overrides.
        var classRateByLmsId = (request.ClassOverrides ?? [])
            .GroupBy(x => x.ClassLmsId)
            .ToDictionary(g => g.Key, g => g.Last().HourlyRateOverride);

        foreach (var snap in activeSnapshots)
        {
            var effectiveRate = snap.EffectiveHourlyRate;
            if (classRateByLmsId.TryGetValue(snap.ClassLmsId, out var classOverride))
            {
                effectiveRate = classOverride ?? request.TeacherHourlyRate ?? employee.PartTimeUnitRate ?? effectiveRate;
                snap.EffectiveHourlyRate = Math.Max(0m, effectiveRate);
                if (!snap.CustomAmount.HasValue)
                    RecalculateSnapshotAmounts(snap);
            }
            else if (request.TeacherHourlyRate.HasValue && !snap.CustomAmount.HasValue && snap.EffectiveHourlyRate == 0m)
            {
                snap.EffectiveHourlyRate = request.TeacherHourlyRate.Value;
                RecalculateSnapshotAmounts(snap);
            }
        }

        foreach (var added in request.AddedSessions ?? [])
        {
            if (added.DurationHours is <= 0 or > 16)
                return Result<TeacherPayrollFullEditResultDto>.Failure("Thời lượng buổi dạy thêm mới phải từ 0,25 – 16 giờ.");
            if (added.HourlyRate < 0 || added.CustomAmount is < 0)
                return Result<TeacherPayrollFullEditResultDto>.Failure("Đơn giá hoặc tiền cố định buổi thêm mới không được âm.");
            if (added.EndTimeUtc <= added.StartTimeUtc)
                return Result<TeacherPayrollFullEditResultDto>.Failure("Giờ kết thúc buổi dạy thêm mới phải sau giờ bắt đầu.");

            var sampleSnap = activeSnapshots.FirstOrDefault(x => added.ClassLmsId > 0 && x.ClassLmsId == added.ClassLmsId)
                ?? activeSnapshots.FirstOrDefault();
            var manualId = Guid.NewGuid();
            var startUtc = DateTime.SpecifyKind(added.StartTimeUtc, DateTimeKind.Utc);
            var endUtc = DateTime.SpecifyKind(added.EndTimeUtc, DateTimeKind.Utc);
            var manualSnap = new Domain.Entities.HrPayroll.CscaTeacherCostSnapshot
            {
                Id = manualId,
                CompanyId = company.Value,
                BusinessUnitId = sampleSnap?.BusinessUnitId ?? currentUser?.BusinessUnitId ?? employee.BusinessUnitId,
                EmployeeId = employee.Id,
                SourceSystem = "CSCA_COURSE",
                SourceKey = $"manual:{manualId:N}",
                TeacherSourceId = sampleSnap?.TeacherSourceId ?? employee.Id.ToString("D"),
                TeacherLmsId = sampleSnap?.TeacherLmsId ?? 0,
                TeacherName = employee.FullName,
                TeacherUsername = sampleSnap?.TeacherUsername,
                CourseSourceId = sampleSnap?.CourseSourceId,
                CourseTitle = string.IsNullOrWhiteSpace(added.CourseTitle) ? sampleSnap?.CourseTitle : added.CourseTitle.Trim(),
                ClassSourceId = sampleSnap?.ClassSourceId ?? (added.ClassLmsId > 0 ? $"lms:{added.ClassLmsId}" : "manual-class"),
                ClassLmsId = added.ClassLmsId,
                ClassTitle = string.IsNullOrWhiteSpace(added.ClassTitle) ? "Buổi bổ sung / Ngoài lịch" : added.ClassTitle.Trim(),
                TeachingRole = string.IsNullOrWhiteSpace(added.TeachingRole) ? "lead" : added.TeachingRole.Trim(),
                SessionSourceId = $"manual:{manualId:N}",
                SessionLmsId = 0,
                SessionTitle = string.IsNullOrWhiteSpace(added.SessionTitle) ? "Buổi dạy bổ sung" : added.SessionTitle.Trim(),
                StartTime = startUtc,
                EndTime = endUtc,
                Status = "completed",
                IsCompleted = added.IsPayable,
                DurationHours = Math.Round(added.DurationHours, 2),
                EffectiveHourlyRate = Math.Max(0m, added.HourlyRate),
                CustomAmount = added.CustomAmount.HasValue ? Math.Round(added.CustomAmount.Value, 0) : null,
                IsPayable = added.IsPayable,
                SessionOverrideNote = string.IsNullOrWhiteSpace(added.Note) ? "Thêm thủ công trên bảng lương" : added.Note.Trim(),
                PaymentStatus = "pending",
                SourceCalculatedAt = now,
                SourceUpdatedAt = now,
                SyncedAt = now,
                IsCurrent = true,
                LocalSettlementVersion = 1
            };
            RecalculateSnapshotAmounts(manualSnap);
            db.CscaTeacherCostSnapshots.Add(manualSnap);
            activeSnapshots.Add(manualSnap);
        }

        var lmsSessionOverrides = new List<LmsTeacherSessionSalaryOverride>();
        foreach (var sEdit in request.SessionOverrides ?? [])
        {
            if (!sEdit.Delete && !sEdit.Reset)
            {
                if (sEdit.DurationHours is <= 0 or > 16)
                    return Result<TeacherPayrollFullEditResultDto>.Failure("Thời lượng buổi dạy phải nằm trong khoảng 0,25 – 16 giờ.");
                if (sEdit.HourlyRateOverride is < 0 || sEdit.CustomAmount is < 0)
                    return Result<TeacherPayrollFullEditResultDto>.Failure("Đơn giá hoặc thành tiền từng buổi không được âm.");
            }

            var snap = activeSnapshots.FirstOrDefault(x =>
                (sEdit.SnapshotId.HasValue && x.Id == sEdit.SnapshotId.Value) ||
                (sEdit.SessionLmsId > 0 && x.SessionLmsId == sEdit.SessionLmsId));

            if (snap is not null)
            {
                if (sEdit.Delete)
                {
                    if (snap.SourceKey.StartsWith("manual:", StringComparison.OrdinalIgnoreCase))
                    {
                        snap.IsCurrent = false;
                        snap.Status = "cancelled";
                    }
                    else
                    {
                        snap.Status = "cancelled";
                    }
                    snap.IsPayable = false;
                    snap.IsCompleted = false;
                    snap.AccruedAmount = 0m;
                    snap.ProjectedAmount = 0m;
                    snap.SessionOverrideNote = string.IsNullOrWhiteSpace(sEdit.Note) ? "Đã xóa khỏi bảng lương" : sEdit.Note.Trim();
                    snap.SourceUpdatedAt = now;
                    snap.LocalSettlementVersion++;
                    activeSnapshots.Remove(snap);

                    if (snap.SessionLmsId > 0)
                    {
                        lmsSessionOverrides.Add(new LmsTeacherSessionSalaryOverride(
                            snap.SessionLmsId,
                            IsPayable: false,
                            IsCompletedOverride: false,
                            Note: snap.SessionOverrideNote,
                            Reset: false));
                    }
                    continue;
                }
                if (sEdit.Reset)
                {
                    var fallbackDuration = snap.EndTime > snap.StartTime
                        ? Math.Clamp(Math.Round((decimal)(snap.EndTime - snap.StartTime).TotalHours, 2), 0.25m, 12m)
                        : snap.DurationHours;
                    var fallbackRate = classRateByLmsId.TryGetValue(snap.ClassLmsId, out var clsRate) && clsRate.HasValue
                        ? clsRate.Value
                        : (request.TeacherHourlyRate ?? employee.PartTimeUnitRate ?? snap.EffectiveHourlyRate);
                    snap.DurationHours = fallbackDuration;
                    snap.EffectiveHourlyRate = Math.Max(0m, fallbackRate);
                    snap.CustomAmount = null;
                    snap.IsPayable = true;
                    snap.SessionOverrideNote = null;
                    RecalculateSnapshotAmounts(snap);
                }
                else
                {
                    if (sEdit.StartTimeUtc.HasValue && sEdit.EndTimeUtc.HasValue && sEdit.EndTimeUtc.Value > sEdit.StartTimeUtc.Value)
                    {
                        snap.StartTime = DateTime.SpecifyKind(sEdit.StartTimeUtc.Value, DateTimeKind.Utc);
                        snap.EndTime = DateTime.SpecifyKind(sEdit.EndTimeUtc.Value, DateTimeKind.Utc);
                        if (!sEdit.DurationHours.HasValue)
                            snap.DurationHours = Math.Clamp(Math.Round((decimal)(snap.EndTime - snap.StartTime).TotalHours, 2), 0.25m, 16m);
                    }
                    if (sEdit.DurationHours.HasValue)
                    {
                        snap.DurationHours = Math.Round(sEdit.DurationHours.Value, 2);
                        if (!sEdit.EndTimeUtc.HasValue && snap.StartTime != default)
                            snap.EndTime = snap.StartTime.AddHours((double)snap.DurationHours);
                    }
                    if (sEdit.HourlyRateOverride.HasValue)
                        snap.EffectiveHourlyRate = Math.Max(0m, sEdit.HourlyRateOverride.Value);
                    if (sEdit.CustomAmount.HasValue)
                        snap.CustomAmount = Math.Round(sEdit.CustomAmount.Value, 0);
                    else if (sEdit.HourlyRateOverride.HasValue || sEdit.DurationHours.HasValue)
                        snap.CustomAmount = null;

                    if (sEdit.IsPayable.HasValue)
                        snap.IsPayable = sEdit.IsPayable.Value;
                    if (!snap.IsPayable)
                        snap.IsCompleted = false;
                    else if (sEdit.IsCompletedOverride.HasValue)
                        snap.IsCompleted = sEdit.IsCompletedOverride.Value;

                    snap.SessionOverrideNote = string.IsNullOrWhiteSpace(sEdit.Note) ? null : sEdit.Note.Trim();
                    RecalculateSnapshotAmounts(snap);
                }

                snap.SourceUpdatedAt = now;
                snap.LocalSettlementVersion++;

                if (snap.SessionLmsId > 0)
                {
                    lmsSessionOverrides.Add(new LmsTeacherSessionSalaryOverride(
                        snap.SessionLmsId,
                        sEdit.Reset ? null : sEdit.DurationHours,
                        sEdit.Reset ? null : sEdit.HourlyRateOverride,
                        sEdit.Reset ? null : sEdit.CustomAmount,
                        sEdit.Reset ? null : sEdit.IsPayable,
                        sEdit.Reset ? null : sEdit.IsCompletedOverride,
                        sEdit.Reset ? string.Empty : (sEdit.Note?.Trim() ?? string.Empty),
                        sEdit.Reset));
                }
            }
            else if (sEdit.SessionLmsId > 0)
            {
                lmsSessionOverrides.Add(new LmsTeacherSessionSalaryOverride(
                    sEdit.SessionLmsId,
                    sEdit.DurationHours,
                    sEdit.HourlyRateOverride,
                    sEdit.CustomAmount,
                    sEdit.IsPayable,
                    sEdit.IsCompletedOverride,
                    sEdit.Note?.Trim() ?? string.Empty,
                    sEdit.Reset));
            }
        }

        // Compute new overall totals and apply settlement adjustments across snapshots.
        var latestSnap = activeSnapshots
            .OrderByDescending(x => x.SourceUpdatedAt ?? x.SourceCalculatedAt)
            .FirstOrDefault();
        var effectiveBonus = request.BonusAmount ?? latestSnap?.BonusAmount ?? 0m;
        var effectiveDeduction = request.DeductionAmount ?? latestSnap?.DeductionAmount ?? 0m;
        var effectiveNotes = request.SettlementNotes is not null
            ? request.SettlementNotes.Trim()
            : (latestSnap?.SettlementNotes ?? string.Empty);

        var grossEarned = activeSnapshots.Sum(x => x.AccruedAmount);
        var netEarned = Math.Max(0m, grossEarned + effectiveBonus - effectiveDeduction);

        var payments = await Scope(db.TeacherPayments.AsNoTracking(), company.Value)
            .Where(x => x.EmployeeId == employeeId)
            .ToListAsync(ct);
        var advances = await Scope(db.TeacherAdvances.AsNoTracking(), company.Value)
            .Where(x => x.EmployeeId == employeeId && x.Status != "Cancelled")
            .ToListAsync(ct);
        var paidCash = payments.Sum(x => x.Amount);
        var explicitAdvanceApplied = payments.Sum(x => x.AdvanceAppliedAmount);
        var openAdvance = advances.Sum(x => x.Amount - x.ReturnedAmount - x.AppliedAmount);
        var settledBeforeOpenAdvance = Math.Min(netEarned, paidCash + explicitAdvanceApplied);
        var autoAdvance = Math.Min(openAdvance, Math.Max(0m, netEarned - settledBeforeOpenAdvance));
        var totalSettled = settledBeforeOpenAdvance + autoAdvance;
        var remainingAmount = Math.Max(0m, netEarned - totalSettled);

        var requestedStatus = string.IsNullOrWhiteSpace(request.PaymentStatus)
            ? null
            : request.PaymentStatus.Trim().ToLowerInvariant();
        var effectiveStatus = requestedStatus == "hold"
            ? "hold"
            : remainingAmount == 0m && (totalSettled > 0m || requestedStatus == "paid")
                ? "paid"
                : totalSettled > 0m && remainingAmount > 0m
                    ? "partial"
                    : requestedStatus is "processing" ? "processing" : "pending";

        foreach (var snap in activeSnapshots)
        {
            snap.BonusAmount = effectiveBonus;
            snap.DeductionAmount = effectiveDeduction;
            snap.SettlementNotes = string.IsNullOrWhiteSpace(effectiveNotes) ? null : effectiveNotes;
            if (request.SalaryVisibleToTeacher.HasValue)
                snap.SalaryVisibleToTeacher = request.SalaryVisibleToTeacher.Value;
            if (effectiveStatus is "partial" or "pending" or "hold" or "processing")
            {
                // Preserve individually settled snapshots when another class is still unpaid.
                var alreadyPaidSnapshot = IsSourcePaid(snap.PaymentStatus, snap.PaidAt) && totalSettled > 0m;
                if (!alreadyPaidSnapshot && (!snap.IsCompleted || remainingAmount > 0m))
                {
                    snap.PaymentStatus = effectiveStatus;
                    if (effectiveStatus == "pending" && totalSettled == 0m)
                        snap.PaidAt = null;
                }
            }
            else if (effectiveStatus == "paid" && snap.IsCompleted)
            {
                snap.PaymentStatus = "paid";
                snap.PaidAt ??= now;
            }
            snap.SourceUpdatedAt = now;
            snap.LocalSettlementVersion++;
        }

        await db.SaveChangesAsync(ct);

        var syncedToLms = false;
        string? lmsSyncWarning = null;
        var teacherLmsId = latestSnap?.TeacherLmsId is > 0 ? latestSnap.TeacherLmsId : (long?)null;
        var teacherSourceId = latestSnap?.TeacherSourceId ?? employee.Id.ToString("D");

        if (lmsClient is not null && (teacherLmsId.HasValue || !string.IsNullOrWhiteSpace(teacherSourceId)))
        {
            try
            {
                var lmsClassOverrides = (request.ClassOverrides ?? [])
                    .Where(x => x.ClassLmsId > 0)
                    .Select(x => new LmsTeacherClassRateOverride(x.ClassLmsId, x.HourlyRateOverride))
                    .ToList();

                var settlementUpdate = new LmsTeacherSettlementUpdate(
                    TeacherLmsId: teacherLmsId ?? 0,
                    BonusAmount: effectiveBonus,
                    DeductionAmount: effectiveDeduction,
                    PaymentStatus: effectiveStatus,
                    Notes: effectiveNotes,
                    PaidAt: effectiveStatus is "paid" or "partial"
                        ? (payments.OrderByDescending(p => p.PaidAt).Select(p => (DateTime?)p.PaidAt).FirstOrDefault() ?? now)
                        : null,
                    Period: "all",
                    PaidAmount: totalSettled,
                    AdvanceAppliedAmount: explicitAdvanceApplied + autoAdvance,
                    RemainingAmount: remainingAmount,
                    SourceSystem: "internal_management",
                    SourceUpdatedAt: now);

                var lmsRequest = new LmsTeacherPayrollFullEditRequest(
                    TeacherLmsId: teacherLmsId,
                    TeacherSourceId: teacherSourceId,
                    TeacherHourlyRate: request.TeacherHourlyRate,
                    SalaryVisibleToTeacher: request.SalaryVisibleToTeacher,
                    ClassOverrides: lmsClassOverrides,
                    SessionOverrides: lmsSessionOverrides,
                    Settlement: settlementUpdate);

                var correlationId = Guid.NewGuid().ToString("N");
                await lmsClient.ApplyTeacherPayrollFullEditAsync(
                    lmsRequest,
                    new LmsOutboundRequestContext($"teacher-payroll-edit:{employeeId:N}:{correlationId}", correlationId),
                    ct);
                syncedToLms = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lmsSyncWarning = $"Đã lưu bảng lương trên Internal, nhưng chưa đồng bộ được sang CSCA Course: {ex.Message}";
            }
        }
        else if (lmsClient is null)
        {
            lmsSyncWarning = "Đã lưu trên Internal (API chưa cấu hình kết nối CSCA Course LMS).";
        }

        var updatedTeacher = await Teacher(company.Value, employeeId, ct);
        return Result<TeacherPayrollFullEditResultDto>.Success(new TeacherPayrollFullEditResultDto(
            updatedTeacher,
            syncedToLms,
            lmsSyncWarning));
    }

    private static void RecalculateSnapshotAmounts(Domain.Entities.HrPayroll.CscaTeacherCostSnapshot snap)
    {
        if (!snap.IsPayable)
        {
            snap.AccruedAmount = 0m;
            snap.ProjectedAmount = 0m;
            return;
        }

        var baseAmount = snap.CustomAmount.HasValue
            ? Math.Max(0m, Math.Round(snap.CustomAmount.Value, 0))
            : Math.Max(0m, Math.Round(snap.DurationHours * snap.EffectiveHourlyRate, 0));
        snap.AccruedAmount = snap.IsCompleted ? baseAmount : 0m;
        snap.ProjectedAmount = baseAmount;
    }
}
