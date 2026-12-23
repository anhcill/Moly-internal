using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Application.Features.Integration.Models;
using Microsoft.EntityFrameworkCore;

namespace InternalManagement.Infrastructure.Services;

public sealed partial class FinanceWorkspaceService
{
    public async Task<Result<TeacherPayrollFullEditResultDto>> CreateTeacherPayrollAsync(
        CreateTeacherPayrollRequest request,
        CancellationToken ct)
    {
        if (request.EmployeeId == Guid.Empty)
            return Result<TeacherPayrollFullEditResultDto>.Failure("Vui lòng chọn giáo viên từ hệ thống.");
        if (request.TeacherHourlyRate is < 0)
            return Result<TeacherPayrollFullEditResultDto>.Failure("Đơn giá giờ chuẩn của giáo viên không được âm.");
        if (request.BonusAmount < 0 || request.DeductionAmount < 0)
            return Result<TeacherPayrollFullEditResultDto>.Failure("Thưởng và khấu trừ phải lớn hơn hoặc bằng 0.");

        foreach (var added in request.InitialSessions ?? [])
        {
            if (added.DurationHours is <= 0 or > 16)
                return Result<TeacherPayrollFullEditResultDto>.Failure("Thời lượng buổi dạy thêm mới phải từ 0,25 – 16 giờ.");
            if (added.HourlyRate < 0 || added.CustomAmount is < 0)
                return Result<TeacherPayrollFullEditResultDto>.Failure("Đơn giá hoặc tiền cố định buổi thêm mới không được âm.");
            if (added.EndTimeUtc <= added.StartTimeUtc)
                return Result<TeacherPayrollFullEditResultDto>.Failure("Giờ kết thúc buổi dạy thêm mới phải sau giờ bắt đầu.");
        }

        var company = await CompanyAsync(ct);
        if (company is null)
            return Result<TeacherPayrollFullEditResultDto>.Failure("Không xác định được công ty hiện tại.");

        var employee = await db.Employees
            .FirstOrDefaultAsync(x => x.CompanyId == company.Value && x.Id == request.EmployeeId && !x.IsDeleted, ct);
        if (employee is null)
            return Result<TeacherPayrollFullEditResultDto>.Failure("Không tìm thấy hồ sơ giáo viên/nhân sự trong công ty hiện tại.");

        var now = DateTime.UtcNow;
        var actor = currentUser?.Username ?? "System";
        var effectiveRate = request.TeacherHourlyRate ?? employee.PartTimeUnitRate ?? 0m;
        if (request.TeacherHourlyRate.HasValue)
        {
            employee.PartTimeUnitRate = request.TeacherHourlyRate.Value;
            employee.UpdatedAt = now;
            employee.UpdatedBy = actor;
        }

        // Upsert the manual payroll sheet marker so even a 0-session payroll persists cleanly in Finance Workspace
        // and survives LMS syncs (SourceKey starts with "manual:").
        var sheetKey = BuildManualSheetKey(employee.Id);
        var sheetMarker = await db.CscaTeacherCostSnapshots
            .FirstOrDefaultAsync(x => x.CompanyId == company.Value && x.SourceSystem == "CSCA_COURSE" && x.SourceKey == sheetKey, ct);
        if (sheetMarker is null)
        {
            sheetMarker = new Domain.Entities.HrPayroll.CscaTeacherCostSnapshot
            {
                Id = Guid.NewGuid(),
                CompanyId = company.Value,
                BusinessUnitId = currentUser?.BusinessUnitId ?? employee.BusinessUnitId,
                EmployeeId = employee.Id,
                SourceSystem = "CSCA_COURSE",
                SourceKey = sheetKey,
                TeacherSourceId = employee.Id.ToString("D"),
                TeacherLmsId = 0,
                TeacherName = employee.FullName,
                ClassSourceId = "manual-sheet",
                ClassLmsId = 0,
                ClassTitle = "Bảng lương thủ công",
                TeachingRole = "lead",
                SessionSourceId = sheetKey,
                SessionLmsId = 0,
                SessionTitle = "Khởi tạo bảng lương thủ công",
                StartTime = now,
                EndTime = now,
                Status = "cancelled",
                IsCompleted = false,
                IsPayable = false,
                DurationHours = 0m,
                EffectiveHourlyRate = Math.Max(0m, effectiveRate),
                AccruedAmount = 0m,
                ProjectedAmount = 0m,
                BonusAmount = request.BonusAmount,
                DeductionAmount = request.DeductionAmount,
                PaymentStatus = "pending",
                SettlementNotes = string.IsNullOrWhiteSpace(request.SettlementNotes) ? null : request.SettlementNotes.Trim(),
                SalaryVisibleToTeacher = request.SalaryVisibleToTeacher,
                SourceCalculatedAt = now,
                SourceUpdatedAt = now,
                SyncedAt = now,
                IsCurrent = true,
                LocalSettlementVersion = 1
            };
            db.CscaTeacherCostSnapshots.Add(sheetMarker);
        }
        else
        {
            var wasActive = sheetMarker.IsCurrent;
            sheetMarker.IsCurrent = true;
            sheetMarker.EmployeeId = employee.Id;
            sheetMarker.TeacherName = employee.FullName;
            sheetMarker.BusinessUnitId ??= currentUser?.BusinessUnitId ?? employee.BusinessUnitId;
            sheetMarker.EffectiveHourlyRate = Math.Max(0m, effectiveRate);
            if (!wasActive || request.BonusAmount > 0m)
                sheetMarker.BonusAmount = request.BonusAmount;
            if (!wasActive || request.DeductionAmount > 0m)
                sheetMarker.DeductionAmount = request.DeductionAmount;
            if (!wasActive || !string.IsNullOrWhiteSpace(request.SettlementNotes))
                sheetMarker.SettlementNotes = string.IsNullOrWhiteSpace(request.SettlementNotes) ? null : request.SettlementNotes.Trim();
            if (request.SalaryVisibleToTeacher.HasValue)
                sheetMarker.SalaryVisibleToTeacher = request.SalaryVisibleToTeacher.Value;
            sheetMarker.SourceUpdatedAt = now;
            sheetMarker.SyncedAt = now;
            sheetMarker.LocalSettlementVersion++;
        }

        await db.SaveChangesAsync(ct);

        // Reuse the full-edit pipeline to validate & persist any initial sessions and compute totals cleanly.
        var editRequest = new UpdateTeacherPayrollFullRequest(
            TeacherHourlyRate: request.TeacherHourlyRate,
            SalaryVisibleToTeacher: request.SalaryVisibleToTeacher,
            BonusAmount: request.BonusAmount > 0m ? request.BonusAmount : null,
            DeductionAmount: request.DeductionAmount > 0m ? request.DeductionAmount : null,
            SettlementNotes: request.SettlementNotes,
            AddedSessions: request.InitialSessions);

        return await UpdateTeacherPayrollFullAsync(employee.Id, editRequest, ct);
    }

    public async Task<Result<DeleteTeacherPayrollResultDto>> DeleteTeacherPayrollAsync(
        Guid employeeId,
        bool manualOnly,
        CancellationToken ct)
    {
        var company = await CompanyAsync(ct);
        if (company is null)
            return Result<DeleteTeacherPayrollResultDto>.Failure("Không xác định được công ty hiện tại.");

        var employee = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(x => x.CompanyId == company.Value && x.Id == employeeId && !x.IsDeleted, ct);
        if (employee is null)
            return Result<DeleteTeacherPayrollResultDto>.Failure("Không tìm thấy giáo viên trong phạm vi công ty hiện tại.");

        var snapshotQuery = db.CscaTeacherCostSnapshots
            .Where(x => x.CompanyId == company.Value && x.SourceSystem == "CSCA_COURSE" && x.IsCurrent && x.EmployeeId == employeeId);
        if (currentUser?.BusinessUnitId is { } unitId)
            snapshotQuery = snapshotQuery.Where(x => x.BusinessUnitId == unitId || x.BusinessUnitId == null);

        var snapshots = await snapshotQuery.ToListAsync(ct);
        var sheetMarkers = snapshots.Where(IsManualSheetMarker).ToList();
        var manualSessions = snapshots.Where(x => IsManualSessionSnapshot(x) && !IsCancelledSession(x.Status)).ToList();
        var lmsSessions = snapshots.Where(x => !IsManualKey(x.SourceKey) && !IsCancelledSession(x.Status)).ToList();

        var hasPayments = await Scope(db.TeacherPayments.AsNoTracking(), company.Value)
            .AnyAsync(x => x.EmployeeId == employeeId, ct);
        var hasAdvances = await Scope(db.TeacherAdvances.AsNoTracking(), company.Value)
            .AnyAsync(x => x.EmployeeId == employeeId && x.Status != "Cancelled", ct);

        if (!manualOnly)
        {
            if (hasPayments || hasAdvances)
                return Result<DeleteTeacherPayrollResultDto>.Failure(
                    "Giáo viên đã có lịch sử chuyển lương hoặc tạm ứng nên không thể xóa toàn bộ bảng lương để bảo toàn sổ quỹ. Bạn vẫn có thể xóa từng buổi chưa thanh toán trong Bảng lương Full.");
            if (lmsSessions.Count > 0)
                return Result<DeleteTeacherPayrollResultDto>.Failure(
                    $"Giáo viên này có {lmsSessions.Count} buổi đồng bộ từ CSCA Course LMS nên không thể xóa toàn bộ bảng lương. Bạn có thể chọn 'Chỉ xóa buổi thủ công' hoặc chỉnh trực tiếp trong Bảng lương Full.");
        }

        var manualSessionIds = manualSessions.Select(x => x.Id).ToList();
        var allocatedSnapshotIds = manualSessionIds.Count == 0
            ? new HashSet<Guid>()
            : (await Scope(db.TeacherPaymentAllocations.AsNoTracking(), company.Value)
                .Where(a => manualSessionIds.Contains(a.TeacherCostSnapshotId) && a.Amount > 0m)
                .Select(a => a.TeacherCostSnapshotId)
                .Distinct()
                .ToListAsync(ct)).ToHashSet();

        var removableManual = manualSessions
            .Where(x => !IsSourcePaid(x.PaymentStatus, x.PaidAt) && !allocatedSnapshotIds.Contains(x.Id))
            .ToList();

        if (removableManual.Count == 0 && sheetMarkers.Count == 0)
            return Result<DeleteTeacherPayrollResultDto>.Failure(
                "Không có buổi thủ công chưa thanh toán hoặc bảng lương thủ công nào để xóa.");

        var now = DateTime.UtcNow;
        foreach (var snap in removableManual)
        {
            snap.IsCurrent = false;
            snap.Status = "cancelled";
            snap.IsPayable = false;
            snap.IsCompleted = false;
            snap.AccruedAmount = 0m;
            snap.ProjectedAmount = 0m;
            snap.SessionOverrideNote = "Đã xóa bảng lương thủ công";
            snap.SourceUpdatedAt = now;
            snap.LocalSettlementVersion++;
        }

        var remainingPaidManual = manualSessions.Count - removableManual.Count;
        var shouldRemoveSheet = sheetMarkers.Count > 0 && (!manualOnly || (lmsSessions.Count == 0 && remainingPaidManual == 0 && !hasPayments && !hasAdvances));
        if (shouldRemoveSheet)
        {
            foreach (var marker in sheetMarkers)
            {
                marker.IsCurrent = false;
                marker.Status = "cancelled";
                marker.SourceUpdatedAt = now;
                marker.LocalSettlementVersion++;
            }
        }

        await db.SaveChangesAsync(ct);

        var msg = shouldRemoveSheet
            ? $"Đã xóa bảng lương thủ công của {employee.FullName} ({removableManual.Count} buổi thủ công)."
            : $"Đã xóa {removableManual.Count} buổi dạy thủ công chưa thanh toán của {employee.FullName}.";

        return Result<DeleteTeacherPayrollResultDto>.Success(new DeleteTeacherPayrollResultDto(
            employee.Id,
            employee.FullName,
            removableManual.Count,
            shouldRemoveSheet,
            msg));
    }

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
        var sheetMarker = snapshots.FirstOrDefault(IsManualSheetMarker);
        var activeSnapshots = snapshots
            .Where(x => !IsCancelledSession(x.Status) && !IsManualSheetMarker(x))
            .ToList();
        var hadLmsSnapshots = snapshots.Any(x => !IsManualKey(x.SourceKey) && !IsCancelledSession(x.Status));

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
                ?? activeSnapshots.FirstOrDefault(x => x.TeacherLmsId > 0)
                ?? activeSnapshots.FirstOrDefault()
                ?? sheetMarker;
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
                CourseSourceId = added.ClassLmsId > 0 ? sampleSnap?.CourseSourceId : null,
                CourseTitle = string.IsNullOrWhiteSpace(added.CourseTitle) ? (added.ClassLmsId > 0 ? sampleSnap?.CourseTitle : null) : added.CourseTitle.Trim(),
                ClassSourceId = added.ClassLmsId > 0 ? (sampleSnap?.ClassSourceId ?? $"lms:{added.ClassLmsId}") : "manual-class",
                ClassLmsId = added.ClassLmsId,
                ClassTitle = string.IsNullOrWhiteSpace(added.ClassTitle) ? "Buổi bổ sung / Ngoài lịch" : added.ClassTitle.Trim(),
                TeachingRole = string.IsNullOrWhiteSpace(added.TeachingRole) ? "lead" : added.TeachingRole.Trim(),
                SessionSourceId = $"manual:{manualId:N}",
                SessionLmsId = 0,
                SessionTitle = string.IsNullOrWhiteSpace(added.SessionTitle) ? "Buổi dạy bổ sung" : added.SessionTitle.Trim(),
                StartTime = startUtc,
                EndTime = endUtc,
                Status = added.IsPayable ? "completed" : "scheduled",
                IsCompleted = added.IsPayable,
                DurationHours = Math.Round(added.DurationHours, 2),
                EffectiveHourlyRate = Math.Max(0m, added.HourlyRate),
                CustomAmount = added.CustomAmount.HasValue ? Math.Round(added.CustomAmount.Value, 0) : null,
                IsPayable = true,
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
                    {
                        snap.IsCompleted = false;
                        if (IsManualSessionSnapshot(snap))
                            snap.Status = "scheduled";
                    }
                    else if (sEdit.IsCompletedOverride.HasValue)
                    {
                        snap.IsCompleted = sEdit.IsCompletedOverride.Value;
                        if (IsManualSessionSnapshot(snap))
                            snap.Status = snap.IsCompleted ? "completed" : "scheduled";
                    }

                    if (IsManualSessionSnapshot(snap))
                    {
                        if (!string.IsNullOrWhiteSpace(sEdit.ClassTitle))
                            snap.ClassTitle = sEdit.ClassTitle.Trim();
                        if (!string.IsNullOrWhiteSpace(sEdit.SessionTitle))
                            snap.SessionTitle = sEdit.SessionTitle.Trim();
                        if (!string.IsNullOrWhiteSpace(sEdit.TeachingRole))
                            snap.TeachingRole = sEdit.TeachingRole.Trim();
                    }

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
            .Concat(sheetMarker is not null ? new[] { sheetMarker } : Array.Empty<Domain.Entities.HrPayroll.CscaTeacherCostSnapshot>())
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

        if (sheetMarker is not null)
        {
            if (request.TeacherHourlyRate.HasValue)
                sheetMarker.EffectiveHourlyRate = Math.Max(0m, request.TeacherHourlyRate.Value);
            sheetMarker.BonusAmount = effectiveBonus;
            sheetMarker.DeductionAmount = effectiveDeduction;
            sheetMarker.SettlementNotes = string.IsNullOrWhiteSpace(effectiveNotes) ? null : effectiveNotes;
            if (request.SalaryVisibleToTeacher.HasValue)
                sheetMarker.SalaryVisibleToTeacher = request.SalaryVisibleToTeacher.Value;
            sheetMarker.PaymentStatus = effectiveStatus;
            sheetMarker.SourceUpdatedAt = now;
            sheetMarker.LocalSettlementVersion++;
        }

        await db.SaveChangesAsync(ct);

        var syncedToLms = false;
        string? lmsSyncWarning = null;
        var teacherLmsId = activeSnapshots.Where(x => x.TeacherLmsId > 0).Select(x => (long?)x.TeacherLmsId).FirstOrDefault()
            ?? (latestSnap?.TeacherLmsId is > 0 ? latestSnap.TeacherLmsId : (long?)null);
        var teacherSourceId = activeSnapshots.FirstOrDefault(x => !IsManualKey(x.SourceKey))?.TeacherSourceId
            ?? latestSnap?.TeacherSourceId
            ?? employee.Id.ToString("D");
        var isLmsLinkedTeacher = hadLmsSnapshots || teacherLmsId.HasValue || lmsSessionOverrides.Count > 0;

        if (lmsClient is not null && isLmsLinkedTeacher)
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
        else if (lmsClient is null && isLmsLinkedTeacher)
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
