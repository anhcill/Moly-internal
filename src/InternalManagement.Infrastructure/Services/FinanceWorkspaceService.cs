using Microsoft.EntityFrameworkCore;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Application.Features.Finance.Services;
using InternalManagement.Application.Features.Integration.Interfaces;
using InternalManagement.Application.Features.Integration.Models;
using InternalManagement.Domain.Common;
using InternalManagement.Domain.Entities.CscaInterview;
using InternalManagement.Domain.Entities.Finance;
using InternalManagement.Domain.Entities.Documents;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Services;

/// <summary>Money facts and their source records commit together in one SaveChanges.</summary>
public sealed partial class FinanceWorkspaceService(
    IFinanceDbContext db,
    ICurrentUserService? currentUser = null,
    ILmsAccessLifecycleService? lmsAccess = null,
    ICscaCourseLmsClient? lmsClient = null,
    IFileStorageService? fileStorage = null) : IFinanceWorkspaceService
{
    private async Task<Guid?> CompanyAsync(CancellationToken ct)
    {
        if (currentUser?.CompanyId is { } id && id != Guid.Empty) return id;
        var ids = await db.Companies.AsNoTracking().Select(x => x.Id).Take(2).ToListAsync(ct);
        return ids.Count == 1 ? ids[0] : null;
    }

    private IQueryable<T> Scope<T>(IQueryable<T> query, Guid company) where T : class, ITenantScoped
    {
        query = query.Where(x => x.CompanyId == company);
        return currentUser?.BusinessUnitId is { } unit ? query.Where(x => x.BusinessUnitId == unit) : query;
    }

    private async Task<bool> ValidUnit(Guid company, Guid? unit, CancellationToken ct)
    {
        if (currentUser?.BusinessUnitId is { } scopedUnit && unit != scopedUnit) return false;
        return !unit.HasValue || await db.BusinessUnits.AnyAsync(x => x.Id == unit && x.CompanyId == company, ct);
    }

    private static bool Type(string? value, out TransactionType type)
    {
        type = TransactionType.Income;
        if (string.Equals(value, "Income", StringComparison.OrdinalIgnoreCase) || string.Equals(value, "Thu", StringComparison.OrdinalIgnoreCase)) return true;
        type = TransactionType.Expense;
        return string.Equals(value, "Expense", StringComparison.OrdinalIgnoreCase) || string.Equals(value, "Chi", StringComparison.OrdinalIgnoreCase);
    }

    private static string? Key(string? key) => string.IsNullOrWhiteSpace(key) ? null : key.Trim();
    private static bool ValidKey(string? key) => Key(key) is { Length: > 0 and <= 128 };
    private static DateTime Utc(DateTime? date) => date.HasValue ? DateTime.SpecifyKind(date.Value, DateTimeKind.Utc) : DateTime.UtcNow;
    private static decimal NetPaid(StudentReceivable row) => row.PaidAmount - row.RefundedAmount;
    private static string Text(string? text, string fallback) => string.IsNullOrWhiteSpace(text) ? fallback : text.Trim();
    private static bool SameCashRequest(decimal storedAmount, decimal amount, DateTime storedDate, DateTime? date, string storedDescription, string? description) =>
        storedAmount == amount && (!date.HasValue || storedDate == Utc(date))
        && (string.IsNullOrWhiteSpace(description) || storedDescription == description.Trim());

    private FinanceTransaction Post(Guid company, Guid? unit, TransactionType type, decimal amount, DateTime at, string source, Guid sourceId, string description)
    {
        var tx = new FinanceTransaction { CompanyId = company, BusinessUnitId = unit, TransactionType = type, Amount = amount, TransactionDate = at, ReferenceType = source, ReferenceId = sourceId, Description = description };
        var document = new BusinessDocument { CompanyId = company, BusinessUnitId = unit, DocumentType = BusinessDocumentType.FinanceTransaction, Status = BusinessDocumentStatus.Settled, SourceEntityType = nameof(FinanceTransaction), SourceEntityId = tx.Id, DocumentNumber = $"FIN-{tx.Id:N}", TotalAmount = amount, IssuedAt = at };
        db.BusinessDocuments.Add(document);
        tx.BusinessDocumentId = document.Id;
        db.FinanceTransactions.Add(tx);
        return tx;
    }

    public async Task<Result<IReadOnlyList<StudentReceivableDto>>> GetReceivablesAsync(CancellationToken ct)
    {
        var c = await CompanyAsync(ct);
        return c is null ? Result<IReadOnlyList<StudentReceivableDto>>.Failure("Không xác định được công ty hiện tại.") : Result<IReadOnlyList<StudentReceivableDto>>.Success(await GetReceivablesForCompany(c.Value, ct));
    }

    private IQueryable<CscaClassStudent> Students(Guid company)
    {
        var query = db.CscaClassStudents.Where(x => x.Class.CompanyId == company && !x.Class.IsDeleted && x.Class.Status != "Cancelled");
        return currentUser?.BusinessUnitId is { } unit ? query.Where(x => x.Class.BusinessUnitId == unit) : query;
    }

    private static StudentReceivable OpeningReceivable(CscaClassStudent student) => new()
    {
        Id = student.Id, CompanyId = student.Class.CompanyId, BusinessUnitId = student.Class.BusinessUnitId,
        StudentId = student.Id, ClassId = student.ClassId,
        DueAmount = Math.Max(0, student.Class.TuitionFee - student.DiscountAmount),
        PaidAmount = student.PaidAmount,
        RefundedAmount = student.PaymentStatus == PaymentStatus.Refunded ? student.PaidAmount : 0,
        DueDate = student.DebtDueDate,
        Status = student.PaymentStatus == PaymentStatus.Cancelled ? "Cancelled" : "Open"
    };

    private static StudentReceivableDto ReceivableDto(StudentReceivable row, CscaClassStudent student)
    {
        var outstanding = row.Status == "Cancelled" ? 0 : Math.Max(0, row.DueAmount - NetPaid(row));
        var status = row.Status == "Cancelled" ? "Cancelled" : outstanding == 0 ? "Paid" : "Open";
        return new(row.Id, row.StudentId, row.ClassId, student.StudentName, student.Class.Name,
            row.DueAmount, NetPaid(row), row.RefundedAmount, outstanding, row.DueDate, status,
            status == "Cancelled" ? "Đã hủy" : outstanding == 0 ? "Đã thu đủ" : "Chưa thu đủ");
    }

    private async Task<List<StudentReceivableDto>> GetReceivablesForCompany(Guid company, CancellationToken ct)
    {
        var students = await Students(company)
            .AsNoTracking()
            .Where(x => x.PaymentStatus != PaymentStatus.Cancelled)
            .Select(x => new
            {
                x.Id,
                x.ClassId,
                x.StudentName,
                x.PaidAmount,
                x.PaymentStatus,
                x.DiscountAmount,
                x.DebtDueDate,
                ClassName = x.Class.Name,
                ClassTuitionFee = x.Class.TuitionFee
            })
            .ToListAsync(ct);

        var rows = await Scope(db.StudentReceivables.AsNoTracking(), company)
            .Select(r => new
            {
                r.Id,
                r.StudentId,
                r.ClassId,
                r.DueAmount,
                r.PaidAmount,
                r.RefundedAmount,
                r.DueDate,
                r.Status
            })
            .ToListAsync(ct);
        var byStudent = rows.ToDictionary(x => x.StudentId);

        // Older enrollments remain a read-only projection until the first receipt/refund.
        // Their legacy aggregate finance posting is never re-posted by this service.
        return students
            .Select(s =>
            {
                if (byStudent.TryGetValue(s.Id, out var row))
                {
                    var netPaid = row.PaidAmount - row.RefundedAmount;
                    var outstanding = row.Status == "Cancelled" ? 0 : Math.Max(0, row.DueAmount - netPaid);
                    var status = row.Status == "Cancelled" ? "Cancelled" : outstanding == 0 ? "Paid" : "Open";
                    return new StudentReceivableDto(row.Id, row.StudentId, row.ClassId, s.StudentName, s.ClassName,
                        row.DueAmount, netPaid, row.RefundedAmount, outstanding, row.DueDate, status,
                        status == "Cancelled" ? "Đã hủy" : outstanding == 0 ? "Đã thu đủ" : "Chưa thu đủ");
                }

                var dueAmount = Math.Max(0, s.ClassTuitionFee - s.DiscountAmount);
                var refunded = s.PaymentStatus == PaymentStatus.Refunded ? s.PaidAmount : 0m;
                var openNetPaid = s.PaidAmount - refunded;
                var openOutstanding = Math.Max(0, dueAmount - openNetPaid);
                var openStatus = openOutstanding == 0 ? "Paid" : "Open";
                return new StudentReceivableDto(s.Id, s.Id, s.ClassId, s.StudentName, s.ClassName,
                    dueAmount, openNetPaid, refunded, openOutstanding, s.DebtDueDate, openStatus,
                    openOutstanding == 0 ? "Đã thu đủ" : "Chưa thu đủ");
            })
            .OrderBy(x => x.DueDate).ThenBy(x => x.StudentName).ToList();
    }

    private async Task<(StudentReceivable? Row, CscaClassStudent? Student)> FindReceivable(Guid company, Guid id, CancellationToken ct)
    {
        var row = await Scope(db.StudentReceivables, company).FirstOrDefaultAsync(x => x.Id == id, ct);
        var studentId = row?.StudentId ?? id;
        var student = await Students(company).Include(x => x.Class).ThenInclude(x => x.Course).FirstOrDefaultAsync(x => x.Id == studentId, ct);
        if (student is null || student.PaymentStatus == PaymentStatus.Cancelled) return (null, null);
        row ??= OpeningReceivable(student);
        return (row, student);
    }

    private async Task UpdateStudent(StudentReceivable row, CscaClassStudent student, CancellationToken ct)
    {
        student.PaidAmount = NetPaid(row);
        student.PaymentStatus = student.PaidAmount >= row.DueAmount ? PaymentStatus.Paid : student.PaidAmount > 0 ? PaymentStatus.Partial : row.RefundedAmount > 0 ? PaymentStatus.Refunded : PaymentStatus.Pending;
        row.Status = student.PaymentStatus == PaymentStatus.Paid ? "Paid" : "Open";
        var allocation = await db.ProfitAllocations.FirstOrDefaultAsync(x => x.CompanyId == row.CompanyId && x.ReferenceType == nameof(CscaClass) && x.ReferenceId == row.ClassId, ct);
        if (allocation is not null)
        {
            var otherRevenue = await Students(row.CompanyId).Where(x => x.ClassId == row.ClassId && x.Id != student.Id).SumAsync(x => x.PaidAmount, ct);
            allocation.IncomeAmount = otherRevenue + student.PaidAmount;
            // Expense is owned by the LMS teaching-cost projection.
            allocation.AllocatedAt = DateTime.UtcNow;
        }
        if (lmsAccess is not null)
            await lmsAccess.ReconcileStudentAccessAsync(new LmsAccessEvaluationRequest(row.CompanyId, row.BusinessUnitId, student.Id, student.PartyId, row.ClassId, student.Class.CourseId, student.Class.Course.CourseSourceId, student.StudentName, student.Email, student.PhoneNumber, student.PaidAmount, row.DueAmount, student.PaymentStatus, DateTime.UtcNow, row.Id.ToString("N"), student.StudentCode, student.Class.Code, student.Class.ClassType), ct);
    }

    public async Task<Result<StudentReceivableDto>> RecordReceiptAsync(Guid receivableId, RecordStudentReceiptRequest request, CancellationToken ct)
    {
        if (request.Amount <= 0 || !ValidKey(request.IdempotencyKey)) return Result<StudentReceivableDto>.Failure("Cần số tiền thu dương và IdempotencyKey (tối đa 128 ký tự).");
        var c = await CompanyAsync(ct); if (c is null) return Result<StudentReceivableDto>.Failure("Không xác định được công ty hiện tại.");
        var (row, student) = await FindReceivable(c.Value, receivableId, ct);
        if (row is null || student is null || row.Status == "Cancelled") return Result<StudentReceivableDto>.Failure("Không tìm thấy công nợ học viên trong phạm vi được phép.");
        var existing = await Scope(db.StudentReceipts, c.Value).FirstOrDefaultAsync(x => x.IdempotencyKey == Key(request.IdempotencyKey), ct);
        if (existing is not null) return existing.StudentReceivableId == row.Id && SameCashRequest(existing.Amount, request.Amount, existing.ReceivedAt, request.ReceivedAt, existing.Description, request.Description) ? Result<StudentReceivableDto>.Success(ReceivableDto(row, student)) : Result<StudentReceivableDto>.Failure("IdempotencyKey đã dùng cho giao dịch khác.");
        if (request.Amount > row.DueAmount - NetPaid(row)) return Result<StudentReceivableDto>.Failure("Số tiền thu vượt công nợ còn lại.");
        if (!await db.StudentReceivables.AnyAsync(x => x.Id == row.Id, ct)) db.StudentReceivables.Add(row);
        var receipt = new StudentReceipt { CompanyId = c.Value, BusinessUnitId = row.BusinessUnitId, StudentReceivableId = row.Id, Amount = request.Amount, ReceivedAt = Utc(request.ReceivedAt), Description = Text(request.Description, $"Thu học phí {student.StudentName}"), IdempotencyKey = Key(request.IdempotencyKey) };
        receipt.FinanceTransactionId = Post(c.Value, row.BusinessUnitId, TransactionType.Income, receipt.Amount, receipt.ReceivedAt, nameof(StudentReceipt), receipt.Id, receipt.Description).Id;
        db.StudentReceipts.Add(receipt); row.PaidAmount += receipt.Amount;
        await UpdateStudent(row, student, ct);
        await db.SaveChangesAsync(ct);
        return Result<StudentReceivableDto>.Success(ReceivableDto(row, student));
    }

    public async Task<Result<StudentReceivableDto>> RecordRefundAsync(Guid receivableId, RecordStudentRefundRequest request, CancellationToken ct)
    {
        if (request.Amount <= 0 || !ValidKey(request.IdempotencyKey)) return Result<StudentReceivableDto>.Failure("Cần số tiền hoàn dương và IdempotencyKey (tối đa 128 ký tự).");
        var c = await CompanyAsync(ct); if (c is null) return Result<StudentReceivableDto>.Failure("Không xác định được công ty hiện tại.");
        var (row, student) = await FindReceivable(c.Value, receivableId, ct);
        if (row is null || student is null || row.Status == "Cancelled") return Result<StudentReceivableDto>.Failure("Không tìm thấy công nợ học viên trong phạm vi được phép.");
        var existing = await Scope(db.StudentRefunds, c.Value).FirstOrDefaultAsync(x => x.IdempotencyKey == Key(request.IdempotencyKey), ct);
        if (existing is not null) return existing.StudentReceivableId == row.Id && SameCashRequest(existing.Amount, request.Amount, existing.RefundedAt, request.RefundedAt, existing.Description, request.Description) ? Result<StudentReceivableDto>.Success(ReceivableDto(row, student)) : Result<StudentReceivableDto>.Failure("IdempotencyKey đã dùng cho giao dịch khác.");
        if (request.Amount > NetPaid(row)) return Result<StudentReceivableDto>.Failure("Số tiền hoàn vượt số tiền học viên đã nộp.");
        if (!await db.StudentReceivables.AnyAsync(x => x.Id == row.Id, ct)) db.StudentReceivables.Add(row);
        var refund = new StudentRefund { CompanyId = c.Value, BusinessUnitId = row.BusinessUnitId, StudentReceivableId = row.Id, Amount = request.Amount, RefundedAt = Utc(request.RefundedAt), Description = Text(request.Description, $"Hoàn học phí {student.StudentName}"), IdempotencyKey = Key(request.IdempotencyKey) };
        refund.FinanceTransactionId = Post(c.Value, row.BusinessUnitId, TransactionType.Expense, refund.Amount, refund.RefundedAt, nameof(StudentRefund), refund.Id, refund.Description).Id;
        db.StudentRefunds.Add(refund); row.RefundedAmount += refund.Amount;
        await UpdateStudent(row, student, ct);
        await db.SaveChangesAsync(ct);
        return Result<StudentReceivableDto>.Success(ReceivableDto(row, student));
    }

    public async Task<Result<IReadOnlyList<TeacherCostWorkspaceDto>>> GetTeacherCostsAsync(CancellationToken ct)
    {
        var c = await CompanyAsync(ct);
        return c is null ? Result<IReadOnlyList<TeacherCostWorkspaceDto>>.Failure("Không xác định được công ty hiện tại.") : Result<IReadOnlyList<TeacherCostWorkspaceDto>>.Success(await GetTeacherCostsForCompany(c.Value, ct));
    }

    public async Task<Result<StudentReceivableDto>> UpdateReceivableAsync(Guid receivableId, UpdateStudentReceivableRequest request, CancellationToken ct)
    {
        var company = await CompanyAsync(ct);
        if (company is null) return Result<StudentReceivableDto>.Failure("Không xác định được công ty hiện tại.");
        var (row, student) = await FindReceivable(company.Value, receivableId, ct);
        if (row is null || student is null) return Result<StudentReceivableDto>.Failure("Không tìm thấy công nợ học viên.");
        if (row.Status == "Cancelled") return Result<StudentReceivableDto>.Failure("Công nợ đã hủy không thể thay đổi.");
        if (request.Cancelled && NetPaid(row) > 0) return Result<StudentReceivableDto>.Failure("Hãy hoàn hết tiền đã nhận trước khi hủy công nợ.");
        if (!await db.StudentReceivables.AnyAsync(x => x.Id == row.Id, ct)) db.StudentReceivables.Add(row);
        row.DueDate = request.DueDate.HasValue ? Utc(request.DueDate) : null;
        student.DebtDueDate = row.DueDate;
        if (request.Cancelled)
        {
            row.Status = "Cancelled";
            student.PaymentStatus = PaymentStatus.Cancelled;
            if (lmsAccess is not null)
                await lmsAccess.ReconcileStudentAccessAsync(new LmsAccessEvaluationRequest(row.CompanyId, row.BusinessUnitId, student.Id, student.PartyId, row.ClassId, student.Class.CourseId, student.Class.Course.CourseSourceId, student.StudentName, student.Email, student.PhoneNumber, student.PaidAmount, row.DueAmount, student.PaymentStatus, DateTime.UtcNow, row.Id.ToString("N"), student.StudentCode, student.Class.Code, student.Class.ClassType), ct);
        }
        await db.SaveChangesAsync(ct);
        return Result<StudentReceivableDto>.Success(ReceivableDto(row, student));
    }

    private sealed record TeacherEmployeeSummary(
        Guid Id,
        string FullName,
        string EmployeeCode,
        string Email,
        string? Phone,
        string? Position,
        string? BankName,
        string? BankAccountNumber,
        string? BankAccountHolder,
        decimal? PartTimeUnitRate);

    private sealed record TeacherWorkspaceDataset(
        List<Domain.Entities.HrPayroll.CscaTeacherCostSnapshot> AllSnapshots,
        List<TeacherAdvance> Advances,
        List<TeacherPayment> Payments,
        Dictionary<Guid, decimal> AllocationSumsBySnapshot,
        List<TeacherSettlementLinkDto> Links,
        Dictionary<Guid, TeacherEmployeeSummary> Employees);

    private async Task<TeacherWorkspaceDataset> LoadTeacherWorkspaceDatasetAsync(
        Guid company,
        bool includeUnmappedSnapshots,
        CancellationToken ct)
    {
        var snapshotQuery = db.CscaTeacherCostSnapshots.AsNoTracking()
            .Where(x => x.CompanyId == company && x.SourceSystem == "CSCA_COURSE" && x.IsCurrent);
        if (!includeUnmappedSnapshots)
            snapshotQuery = snapshotQuery.Where(x => x.EmployeeId != null);
        if (currentUser?.BusinessUnitId is { } snapshotUnit)
            snapshotQuery = snapshotQuery.Where(x => x.BusinessUnitId == snapshotUnit || x.BusinessUnitId == null);

        var allSnapshots = await snapshotQuery.ToListAsync(ct);
        var advances = await Scope(db.TeacherAdvances.AsNoTracking(), company).ToListAsync(ct);
        var payments = await Scope(db.TeacherPayments.AsNoTracking(), company).ToListAsync(ct);
        var links = await Scope(db.TeacherPaymentAllocations.AsNoTracking(), company)
            .Select(a => new TeacherSettlementLinkDto(a.TeacherPaymentId, a.TeacherCostSnapshotId, a.Amount))
            .ToListAsync(ct);
        var allocationSums = links.GroupBy(a => a.SnapshotId).ToDictionary(g => g.Key, g => g.Sum(a => a.Amount));

        var ids = allSnapshots
            .Where(x => x.EmployeeId.HasValue)
            .Select(x => x.EmployeeId!.Value)
            .Concat(advances.Select(x => x.EmployeeId))
            .Concat(payments.Select(x => x.EmployeeId))
            .Distinct()
            .ToList();

        // Snapshot scope is authoritative for imported CSCA teaching costs; a
        // legacy employee may not yet carry the same business-unit assignment.
        var employees = ids.Count == 0
            ? new Dictionary<Guid, TeacherEmployeeSummary>()
            : await db.Employees.AsNoTracking()
                .Where(x => x.CompanyId == company && ids.Contains(x.Id) && !x.IsDeleted)
                .Select(x => new TeacherEmployeeSummary(
                    x.Id,
                    x.FullName,
                    x.EmployeeCode,
                    x.Email,
                    x.Phone,
                    x.Position,
                    x.BankName,
                    x.BankAccountNumber,
                    x.BankAccountHolder,
                    x.PartTimeUnitRate))
                .ToDictionaryAsync(x => x.Id, ct);

        return new TeacherWorkspaceDataset(allSnapshots, advances, payments, allocationSums, links, employees);
    }

    private async Task<List<TeacherCostWorkspaceDto>> GetTeacherCostsForCompany(
        Guid company,
        CancellationToken ct,
        DateTime? periodStart = null,
        DateTime? periodEnd = null)
    {
        var dataset = await LoadTeacherWorkspaceDatasetAsync(company, includeUnmappedSnapshots: false, ct);
        return BuildTeacherCostsFromDataset(dataset, periodStart, periodEnd);
    }

    private const string ManualSheetKeyPrefix = "manual:sheet:";
    private static bool IsManualKey(string? sourceKey) =>
        !string.IsNullOrWhiteSpace(sourceKey) && sourceKey.StartsWith("manual:", StringComparison.OrdinalIgnoreCase);
    private static bool IsManualSheetMarker(Domain.Entities.HrPayroll.CscaTeacherCostSnapshot snap) =>
        snap.SourceKey.StartsWith(ManualSheetKeyPrefix, StringComparison.OrdinalIgnoreCase);
    private static bool IsManualSessionSnapshot(Domain.Entities.HrPayroll.CscaTeacherCostSnapshot snap) =>
        IsManualKey(snap.SourceKey) && !IsManualSheetMarker(snap);
    private static string BuildManualSheetKey(Guid employeeId) => $"{ManualSheetKeyPrefix}{employeeId:N}";

    private static List<TeacherCostWorkspaceDto> BuildTeacherCostsFromDataset(
        TeacherWorkspaceDataset dataset,
        DateTime? periodStart = null,
        DateTime? periodEnd = null)
    {
        var manualSheetsByEmployee = dataset.AllSnapshots
            .Where(x => x.EmployeeId.HasValue && IsManualSheetMarker(x))
            .GroupBy(x => x.EmployeeId!.Value)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(row => row.SourceUpdatedAt ?? row.SourceCalculatedAt).First());

        var snapshots = dataset.AllSnapshots
            .Where(x => x.EmployeeId.HasValue
                && !IsManualSheetMarker(x)
                && !string.Equals(x.Status, "cancelled", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(x.Status, "canceled", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var snapshotsByEmployee = snapshots.ToLookup(x => x.EmployeeId!.Value);
        var issuedAdvancesByEmployee = dataset.Advances
            .Where(x => x.Status != "Cancelled")
            .ToLookup(x => x.EmployeeId);
        var paymentsByEmployee = dataset.Payments.ToLookup(x => x.EmployeeId);

        var ids = snapshots.Select(x => x.EmployeeId!.Value)
            .Concat(manualSheetsByEmployee.Keys)
            .Concat(dataset.Advances.Select(x => x.EmployeeId))
            .Concat(dataset.Payments.Select(x => x.EmployeeId))
            .Distinct()
            .ToList();

        var snapshotNames = snapshotsByEmployee.ToDictionary(
            g => g.Key,
            g => g.OrderByDescending(row => row.SourceUpdatedAt ?? row.SourceCalculatedAt).First().TeacherName);
        foreach (var kv in manualSheetsByEmployee)
            snapshotNames.TryAdd(kv.Key, kv.Value.TeacherName);

        var employees = dataset.Employees;
        var allocationSums = dataset.AllocationSumsBySnapshot;

        return ids.Where(id => employees.ContainsKey(id) || snapshotNames.ContainsKey(id)).Select(id =>
        {
            var facts = snapshotsByEmployee[id].ToList();
            manualSheetsByEmployee.TryGetValue(id, out var sheetMarker);
            var issued = issuedAdvancesByEmployee[id].ToList();
            var teacherPayments = paymentsByEmployee[id].ToList();
            var latest = facts
                .Concat(sheetMarker is not null ? new[] { sheetMarker } : Array.Empty<Domain.Entities.HrPayroll.CscaTeacherCostSnapshot>())
                .OrderByDescending(x => x.SourceUpdatedAt ?? x.SourceCalculatedAt)
                .FirstOrDefault();
            var grossEarned = facts.Sum(x => x.AccruedAmount);
            var bonus = latest?.BonusAmount ?? 0;
            var deduction = latest?.DeductionAmount ?? 0;
            var earned = Math.Max(0, grossEarned + bonus - deduction);
            var teachingSettled = facts.Sum(x => Math.Max(
                IsSourcePaid(x.PaymentStatus, x.PaidAt) ? x.AccruedAmount : 0m,
                allocationSums.GetValueOrDefault(x.Id)));
            var allCompletedFactsPaid = facts.Any(x => x.IsCompleted) && facts.Where(x => x.IsCompleted).All(x => IsSourcePaid(x.PaymentStatus, x.PaidAt));
            var sourceSettled = allCompletedFactsPaid ? earned : 0;
            var localPayments = teacherPayments.Sum(x => x.Amount + x.AdvanceAppliedAmount);
            var settledBeforeOpenAdvance = Math.Min(earned, Math.Max(sourceSettled, Math.Max(teachingSettled, localPayments)));
            var rawRemainingAdvance = issued.Sum(x => x.Amount - x.ReturnedAmount - x.AppliedAmount);
            var automaticAdvanceOffset = Math.Min(rawRemainingAdvance, Math.Max(0, earned - settledBeforeOpenAdvance));
            var settled = settledBeforeOpenAdvance + automaticAdvanceOffset;
            var remainingAdvance = rawRemainingAdvance - automaticAdvanceOffset;
            var unpaidEarned = Math.Max(0, earned - settled);
            var totalProjected = facts.Sum(x => x.ProjectedAmount ?? x.AccruedAmount);
            var offsetToDistribute = automaticAdvanceOffset;
            var advanceRows = issued.OrderBy(x => x.IssuedAt).ThenBy(x => x.Id).Select(x =>
            {
                var available = x.Amount - x.ReturnedAmount - x.AppliedAmount;
                var automaticApplied = Math.Min(offsetToDistribute, available);
                offsetToDistribute -= automaticApplied;
                return new TeacherAdvanceDto(x.Id, x.Amount, x.ReturnedAmount, x.AppliedAmount + automaticApplied,
                    available - automaticApplied, x.IssuedAt, x.Description);
            }).ToList();
            var orderedPayments = teacherPayments
                .OrderByDescending(x => x.PaidAt)
                .ThenByDescending(x => x.CreatedAt)
                .ToList();
            var paymentHistory = orderedPayments
                .Select(x => new TeacherPaymentHistoryDto(x.Id, x.Amount, x.AdvanceAppliedAmount, x.PaidAt, x.Description)
                {
                    ReceiptCode = x.ReceiptCode,
                    PeriodLabel = x.PeriodLabel,
                    PaymentMethod = x.PaymentMethod,
                    TransferReference = x.TransferReference,
                    RemainingAfterThis = x.RemainingAfterThis,
                    SettlementStatusAfter = x.SettlementStatusAfter,
                    ProofDocumentId = x.ProofDocumentId,
                    ProofUrl = x.ProofUrl,
                    ProofFileName = x.ProofFileName,
                    LmsSyncStatus = x.LmsSyncStatus,
                    LmsSyncError = x.LmsSyncError,
                    LmsSyncedAt = x.LmsSyncedAt
                })
                .ToList();
            var latestPayment = orderedPayments.FirstOrDefault();
            var derivedPaymentStatus = string.Equals(latest?.PaymentStatus, "hold", StringComparison.OrdinalIgnoreCase)
                ? "hold"
                : unpaidEarned == 0 && (settled > 0 || string.Equals(latest?.PaymentStatus, "paid", StringComparison.OrdinalIgnoreCase))
                    ? "paid"
                    : settled > 0 && unpaidEarned > 0
                        ? "partial"
                        : (latest?.PaymentStatus ?? "pending");
            var periodFacts = periodStart.HasValue && periodEnd.HasValue
                ? facts.Where(x => x.StartTime >= periodStart.Value && x.StartTime < periodEnd.Value).ToList()
                : facts;
            var hasEmployee = employees.TryGetValue(id, out var employee);
            var teacherName = hasEmployee ? employee!.FullName : snapshotNames[id];
            var teacherLmsId = facts.Where(x => x.TeacherLmsId > 0).Select(x => (long?)x.TeacherLmsId).FirstOrDefault()
                ?? (latest?.TeacherLmsId is > 0 ? latest.TeacherLmsId : null);
            var hasManualSessions = facts.Any(IsManualSessionSnapshot);
            var hasLmsSessions = facts.Any(x => !IsManualKey(x.SourceKey));
            return new TeacherCostWorkspaceDto(id, teacherName, earned, Math.Max(0, totalProjected - grossEarned), settled,
                issued.Sum(x => x.Amount), issued.Sum(x => x.ReturnedAmount), remainingAdvance, unpaidEarned,
                advanceRows, issued.Sum(x => x.AppliedAmount) + automaticAdvanceOffset)
            {
                GrossEarnedAmount = grossEarned,
                FutureProjectedAmount = Math.Max(0, totalProjected - grossEarned),
                BonusAmount = bonus,
                DeductionAmount = deduction,
                PaymentStatus = derivedPaymentStatus,
                PaymentNotes = latestPayment?.Description,
                PaidAt = latestPayment?.PaidAt ?? latest?.PaidAt,
                ProofUrl = orderedPayments.Select(x => x.ProofUrl).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u)),
                ProofFileName = orderedPayments.Select(x => x.ProofFileName).FirstOrDefault(f => !string.IsNullOrWhiteSpace(f)),
                LatestPaymentId = latestPayment?.Id,
                TeacherLmsId = teacherLmsId,
                HourlyRate = employee?.PartTimeUnitRate is > 0m
                    ? employee.PartTimeUnitRate
                    : facts.Where(x => x.EffectiveHourlyRate > 0m).Select(x => (decimal?)x.EffectiveHourlyRate).FirstOrDefault()
                        ?? (sheetMarker?.EffectiveHourlyRate is > 0m ? sheetMarker.EffectiveHourlyRate : null),
                SalaryVisibleToTeacher = facts.Select(x => x.SalaryVisibleToTeacher).FirstOrDefault(v => v.HasValue)
                    ?? sheetMarker?.SalaryVisibleToTeacher,
                SettlementNotes = latest?.SettlementNotes,
                EmployeeCode = employee?.EmployeeCode,
                TeacherUsername = facts.Select(x => x.TeacherUsername).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u))
                    ?? latest?.TeacherUsername,
                Email = employee?.Email,
                Phone = employee?.Phone,
                Position = employee?.Position,
                BankName = employee?.BankName,
                BankAccountNumber = employee?.BankAccountNumber,
                BankAccountHolder = employee?.BankAccountHolder,
                CompletedSessionCount = facts.Count(x => x.IsCompleted),
                TotalSessionCount = facts.Count,
                CompletedHours = facts.Where(x => x.IsCompleted).Sum(x => x.DurationHours),
                ProjectedTotalHours = facts.Sum(x => x.DurationHours),
                PeriodSessionCount = periodFacts.Count,
                PeriodCompletedSessionCount = periodFacts.Count(x => x.IsCompleted),
                PeriodCompletedHours = periodFacts.Where(x => x.IsCompleted).Sum(x => x.DurationHours),
                PeriodEarnedAmount = periodFacts.Sum(x => x.AccruedAmount),
                PeriodProjectedAmount = periodFacts.Sum(x => Math.Max(0, (x.ProjectedAmount ?? x.AccruedAmount) - x.AccruedAmount)),
                HasManualSessions = hasManualSessions,
                HasLmsSessions = hasLmsSessions,
                Payments = paymentHistory
            };
        }).OrderBy(x => x.TeacherName).ToList();
    }

    private async Task<TeacherCostWorkspaceDto> Teacher(Guid company, Guid employee, CancellationToken ct)
    {
        var found = (await GetTeacherCostsForCompany(company, ct)).FirstOrDefault(x => x.EmployeeId == employee);
        if (found is not null)
            return found;

        var emp = await db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == company && x.Id == employee, ct);
        return new TeacherCostWorkspaceDto(employee, emp?.FullName ?? "Giáo viên", 0m, 0m, 0m, 0m, 0m, 0m, 0m, [])
        {
            EmployeeCode = emp?.EmployeeCode,
            Email = emp?.Email,
            Phone = emp?.Phone,
            Position = emp?.Position,
            BankName = emp?.BankName,
            BankAccountNumber = emp?.BankAccountNumber,
            BankAccountHolder = emp?.BankAccountHolder,
            PaymentStatus = "pending"
        };
    }

    private static bool IsSourcePaid(string? status, DateTime? paidAt) =>
        string.Equals(status, "paid", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, "settled", StringComparison.OrdinalIgnoreCase) ||
        (string.IsNullOrWhiteSpace(status) && paidAt.HasValue);

    public async Task<Result<TeacherCostWorkspaceDto>> IssueAdvanceAsync(IssueTeacherAdvanceRequest request, CancellationToken ct)
    {
        if (request.Amount <= 0 || !ValidKey(request.IdempotencyKey)) return Result<TeacherCostWorkspaceDto>.Failure("Cần số tiền ứng dương và IdempotencyKey.");
        var company = await CompanyAsync(ct); if (company is null) return Result<TeacherCostWorkspaceDto>.Failure("Không xác định được công ty hiện tại.");
        var employee = await db.Employees.FirstOrDefaultAsync(x => x.CompanyId == company.Value && x.Id == request.EmployeeId && !x.IsDeleted, ct);
        var unit = request.BusinessUnitId ?? currentUser?.BusinessUnitId ?? employee?.BusinessUnitId;
        if (employee is null || !await ValidUnit(company.Value, unit, ct)) return Result<TeacherCostWorkspaceDto>.Failure("Giáo viên/đơn vị không thuộc phạm vi được phép.");
        var existing = await Scope(db.TeacherAdvances, company.Value).FirstOrDefaultAsync(x => x.IdempotencyKey == Key(request.IdempotencyKey), ct);
        if (existing is not null) return existing.EmployeeId == request.EmployeeId && existing.BusinessUnitId == unit && SameCashRequest(existing.Amount, request.Amount, existing.IssuedAt, request.IssuedAt, existing.Description, request.Description) ? Result<TeacherCostWorkspaceDto>.Success(await Teacher(company.Value, employee.Id, ct)) : Result<TeacherCostWorkspaceDto>.Failure("IdempotencyKey đã dùng cho giao dịch khác.");
        var advance = new TeacherAdvance { CompanyId = company.Value, BusinessUnitId = unit, EmployeeId = employee.Id, Amount = request.Amount, IssuedAt = Utc(request.IssuedAt), Description = Text(request.Description, $"Ứng tiền giáo viên {employee.FullName}"), IdempotencyKey = Key(request.IdempotencyKey) };
        db.TeacherAdvances.Add(advance);
        Post(company.Value, unit, TransactionType.Expense, advance.Amount, advance.IssuedAt, nameof(TeacherAdvance), advance.Id, advance.Description);
        await db.SaveChangesAsync(ct);
        return Result<TeacherCostWorkspaceDto>.Success(await Teacher(company.Value, employee.Id, ct));
    }

    public async Task<Result<TeacherCostWorkspaceDto>> ReturnAdvanceAsync(Guid advanceId, ReturnTeacherAdvanceRequest request, CancellationToken ct)
    {
        if (request.Amount <= 0 || !ValidKey(request.IdempotencyKey)) return Result<TeacherCostWorkspaceDto>.Failure("Cần số tiền hoàn ứng dương và IdempotencyKey.");
        var company = await CompanyAsync(ct); if (company is null) return Result<TeacherCostWorkspaceDto>.Failure("Không xác định được công ty hiện tại.");
        var advance = await Scope(db.TeacherAdvances, company.Value).FirstOrDefaultAsync(x => x.Id == advanceId && x.Status != "Cancelled", ct);
        if (advance is null) return Result<TeacherCostWorkspaceDto>.Failure("Không tìm thấy khoản ứng trong phạm vi được phép.");
        var existing = await Scope(db.TeacherAdvanceReturns, company.Value).FirstOrDefaultAsync(x => x.IdempotencyKey == Key(request.IdempotencyKey), ct);
        if (existing is not null) return existing.TeacherAdvanceId == advanceId && SameCashRequest(existing.Amount, request.Amount, existing.ReturnedAt, request.ReturnedAt, existing.Description, request.Description) ? Result<TeacherCostWorkspaceDto>.Success(await Teacher(company.Value, advance.EmployeeId, ct)) : Result<TeacherCostWorkspaceDto>.Failure("IdempotencyKey đã dùng cho giao dịch khác.");
        var effectiveAdvance = (await GetTeacherCostsForCompany(company.Value, ct))
            .FirstOrDefault(x => x.EmployeeId == advance.EmployeeId)?.Advances?
            .FirstOrDefault(x => x.Id == advanceId);
        if (effectiveAdvance is null || request.Amount > effectiveAdvance.RemainingAmount)
            return Result<TeacherCostWorkspaceDto>.Failure("Số tiền hoàn vượt phần ứng còn lại sau khi đã tự động cấn công thực tế.");
        var returned = new TeacherAdvanceReturn { CompanyId = company.Value, BusinessUnitId = advance.BusinessUnitId, TeacherAdvanceId = advanceId, Amount = request.Amount, ReturnedAt = Utc(request.ReturnedAt), Description = Text(request.Description, "Hoàn ứng giáo viên"), IdempotencyKey = Key(request.IdempotencyKey) };
        returned.FinanceTransactionId = Post(company.Value, advance.BusinessUnitId, TransactionType.Income, returned.Amount, returned.ReturnedAt, nameof(TeacherAdvanceReturn), returned.Id, returned.Description).Id;
        db.TeacherAdvanceReturns.Add(returned); advance.ReturnedAmount += request.Amount;
        advance.Status = advance.Amount == advance.ReturnedAmount + advance.AppliedAmount ? "Settled" : "Open";
        await db.SaveChangesAsync(ct);
        return Result<TeacherCostWorkspaceDto>.Success(await Teacher(company.Value, advance.EmployeeId, ct));
    }

    public async Task<Result<TeacherCostWorkspaceDto>> PayTeacherAsync(PayTeacherRequest request, CancellationToken ct)
    {
        if (request.Amount < 0 || request.ApplyAdvanceAmount < 0 || !ValidKey(request.IdempotencyKey))
            return Result<TeacherCostWorkspaceDto>.Failure("Cần số tiền thanh toán/khấu trừ ứng hợp lệ và IdempotencyKey.");
        if (request.BonusAmount is < 0 || request.DeductionAmount is < 0)
            return Result<TeacherCostWorkspaceDto>.Failure("Tiền thưởng và khấu trừ không được âm.");
        var company = await CompanyAsync(ct); if (company is null) return Result<TeacherCostWorkspaceDto>.Failure("Không xác định được công ty hiện tại.");
        var employee = await db.Employees.FirstOrDefaultAsync(x => x.CompanyId == company.Value && x.Id == request.EmployeeId && !x.IsDeleted, ct);
        var unit = request.BusinessUnitId ?? currentUser?.BusinessUnitId ?? employee?.BusinessUnitId;
        if (employee is null || !await ValidUnit(company.Value, unit, ct)) return Result<TeacherCostWorkspaceDto>.Failure("Giáo viên/đơn vị không thuộc phạm vi được phép.");
        var existing = await Scope(db.TeacherPayments, company.Value).FirstOrDefaultAsync(x => x.IdempotencyKey == Key(request.IdempotencyKey), ct);
        if (existing is not null)
        {
            var advanceMatches = existing.AdvanceAppliedAmount == request.ApplyAdvanceAmount
                || (request.ApplyAdvanceAmount == 0m && existing.AdvanceAppliedAmount > 0m);
            return existing.EmployeeId == request.EmployeeId && existing.BusinessUnitId == unit
                && SameCashRequest(existing.Amount, request.Amount, existing.PaidAt, request.PaidAt, existing.Description, request.Description)
                && advanceMatches
                ? Result<TeacherCostWorkspaceDto>.Success(await Teacher(company.Value, employee.Id, ct))
                : Result<TeacherCostWorkspaceDto>.Failure("IdempotencyKey đã dùng cho giao dịch khác.");
        }
        // The same bank event can be delivered again with a different client operation key.
        if (request.Amount > 0 && !string.IsNullOrWhiteSpace(request.TransferReference))
        {
            var reference = request.TransferReference.Trim().ToUpperInvariant();
            if (await db.TeacherPayments.AsNoTracking().AnyAsync(p => p.CompanyId == company.Value
                && p.TransferReference != null && p.TransferReference.Trim().ToUpper() == reference, ct))
                return Result<TeacherCostWorkspaceDto>.Failure("Mã giao dịch ngân hàng đã được ghi nhận. Kiểm tra lịch sử chuyển lương.");
        }
        var costs = (await GetTeacherCostsForCompany(company.Value, ct)).FirstOrDefault(x => x.EmployeeId == employee.Id);
        if (costs is null) return Result<TeacherCostWorkspaceDto>.Failure("Chưa có dữ liệu công giảng dạy cho giáo viên này.");

        var factsQuery = db.CscaTeacherCostSnapshots
            .Where(x => x.CompanyId == company.Value && x.SourceSystem == "CSCA_COURSE" && x.IsCurrent && x.EmployeeId == employee.Id);
        if (currentUser?.BusinessUnitId is { } snapshotUnit)
            factsQuery = factsQuery.Where(x => x.BusinessUnitId == snapshotUnit || x.BusinessUnitId == null);
        var facts = (await factsQuery.OrderBy(x => x.StartTime).ThenBy(x => x.Id).ToListAsync(ct))
            .Where(x => !string.Equals(x.Status, "cancelled", StringComparison.OrdinalIgnoreCase) && !string.Equals(x.Status, "canceled", StringComparison.OrdinalIgnoreCase)).ToList();

        // Guard against double-paying snapshots already included in an Approved/Paid/Published payroll period
        // BEFORE mutating any tracked entities (snapshots or advances).
        if (facts.Count > 0)
        {
            var paidOrApprovedPeriods = await db.PayrollPeriods.AsNoTracking()
                .Where(p => p.CompanyId == company.Value &&
                    (p.Status == PayrollStatus.Approved || p.Status == PayrollStatus.Paid || p.Status == PayrollStatus.Published) &&
                    db.Payslips.Any(ps => ps.PayrollPeriodId == p.Id && ps.EmployeeId == employee.Id))
                .Select(p => new { p.Name, p.StartDate, p.EndDate })
                .ToListAsync(ct);

            var overlappingPeriod = paidOrApprovedPeriods.FirstOrDefault(p =>
            {
                var startUtc = p.StartDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
                var endUtc = p.EndDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
                return facts.Any(f => f.IsCompleted && !IsSourcePaid(f.PaymentStatus, f.PaidAt) && f.StartTime >= startUtc && f.StartTime < endUtc);
            });
            if (overlappingPeriod is not null)
            {
                return Result<TeacherCostWorkspaceDto>.Failure(
                    $"Công giảng dạy của giáo viên này đã nằm trong kỳ lương '{overlappingPeriod.Name}' đã duyệt/chi. Không thể thanh toán trùng tại Finance Workspace.");
            }
        }

        var effectiveBonus = request.BonusAmount ?? costs.BonusAmount;
        var effectiveDeduction = request.DeductionAmount ?? costs.DeductionAmount;

        var oldAllocations = await Scope(db.TeacherPaymentAllocations, company.Value).ToListAsync(ct);
        var priorPayments = await Scope(db.TeacherPayments.AsNoTracking(), company.Value)
            .Where(x => x.EmployeeId == employee.Id)
            .ToListAsync(ct);
        var advances = (await Scope(db.TeacherAdvances, company.Value)
            .Where(x => x.EmployeeId == employee.Id && x.Status != "Cancelled")
            .OrderBy(x => x.IssuedAt).ThenBy(x => x.Id)
            .ToListAsync(ct))
            .Where(x => x.Amount > x.ReturnedAmount + x.AppliedAmount)
            .ToList();

        var adjustedNetEarned = Math.Max(0m, costs.GrossEarnedAmount + effectiveBonus - effectiveDeduction);
        var teachingSettled = facts.Sum(x => Math.Max(
            IsSourcePaid(x.PaymentStatus, x.PaidAt) ? x.AccruedAmount : 0m,
            oldAllocations.Where(a => a.TeacherCostSnapshotId == x.Id).Sum(a => a.Amount)));
        var allCompletedFactsPaid = facts.Any(x => x.IsCompleted) && facts.Where(x => x.IsCompleted).All(x => IsSourcePaid(x.PaymentStatus, x.PaidAt));
        var sourceSettled = allCompletedFactsPaid ? adjustedNetEarned : 0m;
        var localPayments = priorPayments.Sum(x => x.Amount + x.AdvanceAppliedAmount);
        var settledBeforeOpenAdvance = Math.Min(adjustedNetEarned, Math.Max(sourceSettled, Math.Max(teachingSettled, localPayments)));
        var rawOpenAdvance = advances.Sum(x => x.Amount - x.ReturnedAmount - x.AppliedAmount);
        var autoAdvanceToPersist = Math.Min(rawOpenAdvance, Math.Max(0m, adjustedNetEarned - settledBeforeOpenAdvance));
        var effectiveUnpaidEarned = Math.Max(0m, adjustedNetEarned - settledBeforeOpenAdvance - autoAdvanceToPersist);
        var remainingAdvanceAfterAuto = rawOpenAdvance - autoAdvanceToPersist;

        var targetClassIds = request.TargetClassLmsIds?
            .Where(id => id > 0)
            .Distinct()
            .ToHashSet();
        var hasClassFilter = targetClassIds is { Count: > 0 };
        var allocationFacts = hasClassFilter
            ? facts.Where(f => targetClassIds!.Contains(f.ClassLmsId)).ToList()
            : facts;
        if (hasClassFilter && allocationFacts.Count == 0)
            return Result<TeacherCostWorkspaceDto>.Failure("Không tìm thấy buổi dạy nào thuộc các khóa/lớp đã chọn để thanh toán.");

        if (request.Amount + request.ApplyAdvanceAmount + autoAdvanceToPersist <= 0m)
            return Result<TeacherCostWorkspaceDto>.Failure("Cần số tiền thanh toán/khấu trừ ứng hợp lệ và IdempotencyKey.");
        if (request.Amount > effectiveUnpaidEarned) return Result<TeacherCostWorkspaceDto>.Failure("Tiền thanh toán vượt số tiền mặt còn phải trả sau khi trừ ứng.");
        if (request.ApplyAdvanceAmount > remainingAdvanceAfterAuto) return Result<TeacherCostWorkspaceDto>.Failure("Phần trừ ứng vượt số ứng còn lại sau khi tự động cấn công đã dạy.");
        if (request.Amount + request.ApplyAdvanceAmount > effectiveUnpaidEarned) return Result<TeacherCostWorkspaceDto>.Failure("Tổng tiền và phần trừ ứng vượt công giáo viên còn phải trả.");

        if (hasClassFilter)
        {
            var selectedUnpaidTeaching = allocationFacts.Sum(f =>
            {
                var already = Math.Max(
                    IsSourcePaid(f.PaymentStatus, f.PaidAt) ? f.AccruedAmount : 0m,
                    oldAllocations.Where(a => a.TeacherCostSnapshotId == f.Id).Sum(a => a.Amount));
                return Math.Max(0m, f.AccruedAmount - already);
            });
            var netBonusAdjustment = Math.Max(0m, effectiveBonus - effectiveDeduction);
            var maxForSelectedScope = Math.Min(effectiveUnpaidEarned, selectedUnpaidTeaching + netBonusAdjustment);
            if (request.Amount + request.ApplyAdvanceAmount > maxForSelectedScope)
                return Result<TeacherCostWorkspaceDto>.Failure(
                    $"Số tiền thanh toán ({request.Amount + request.ApplyAdvanceAmount:N0} đ) vượt quá phần công nợ còn lại của các khóa/lớp đã chọn ({maxForSelectedScope:N0} đ).");
        }

        if (facts.Count > 0 && (request.BonusAmount.HasValue || request.DeductionAmount.HasValue))
        {
            foreach (var fact in facts)
            {
                fact.BonusAmount = effectiveBonus;
                fact.DeductionAmount = effectiveDeduction;
                fact.SourceUpdatedAt = DateTime.UtcNow;
                fact.LocalSettlementVersion++;
            }
        }

        // Persist both auto-consumed open advances and any explicit advance offset FIFO so
        // TeacherAdvances.AppliedAmount and PayrollService stay 100% consistent with Finance Workspace.
        var totalAdvanceAppliedNow = autoAdvanceToPersist + request.ApplyAdvanceAmount;
        var toApply = totalAdvanceAppliedNow;
        foreach (var advance in advances)
        {
            if (toApply <= 0m) break;
            var available = advance.Amount - advance.ReturnedAmount - advance.AppliedAmount;
            var applied = Math.Min(toApply, available);
            advance.AppliedAmount += applied;
            toApply -= applied;
            advance.Status = advance.Amount <= advance.ReturnedAmount + advance.AppliedAmount ? "Settled" : "Open";
        }

        var paidAtUtc = Utc(request.PaidAt);
        var remainingAfterThis = Math.Max(0m, effectiveUnpaidEarned - request.Amount - request.ApplyAdvanceAmount);
        var settlementStatusAfter = remainingAfterThis == 0m ? "paid" : "partial";
        var paymentMethod = !string.IsNullOrWhiteSpace(request.PaymentMethod)
            ? request.PaymentMethod.Trim()
            : (request.Amount == 0m && totalAdvanceAppliedNow > 0m ? "AdvanceOffset" : "BankTransfer");
        var periodLabel = !string.IsNullOrWhiteSpace(request.PeriodLabel)
            ? request.PeriodLabel.Trim()
            : $"T{paidAtUtc.AddHours(7):MM/yyyy}";
        var payment = new TeacherPayment
        {
            CompanyId = company.Value,
            BusinessUnitId = unit,
            EmployeeId = employee.Id,
            Amount = request.Amount,
            AdvanceAppliedAmount = totalAdvanceAppliedNow,
            GrossEarnedSnapshot = costs.GrossEarnedAmount,
            BonusSnapshot = effectiveBonus,
            DeductionSnapshot = effectiveDeduction,
            NetPayableSnapshot = adjustedNetEarned,
            SettledBeforeThis = settledBeforeOpenAdvance,
            RemainingAfterThis = remainingAfterThis,
            SettlementStatusAfter = settlementStatusAfter,
            PeriodLabel = periodLabel,
            PaymentMethod = paymentMethod,
            BankNameSnapshot = employee.BankName,
            BankAccountNumberSnapshot = employee.BankAccountNumber,
            BankAccountHolderSnapshot = employee.BankAccountHolder,
            TransferReference = string.IsNullOrWhiteSpace(request.TransferReference) ? null : request.TransferReference.Trim(),
            PaidAt = paidAtUtc,
            Description = Text(request.Description, request.Amount == 0m && totalAdvanceAppliedNow > 0m
                ? $"Cấn trừ tạm ứng lương giáo viên {employee.FullName}"
                : $"Thanh toán lương giáo viên {employee.FullName}"),
            IdempotencyKey = Key(request.IdempotencyKey),
            LmsSyncStatus = costs.TeacherLmsId is > 0 ? "Pending" : "NotLinked",
            CreatedBy = currentUser?.Username ?? "System"
        };
        payment.ReceiptCode = $"CL-{paidAtUtc.AddHours(7):yyyyMMdd}-{payment.Id.ToString("N")[..6].ToUpperInvariant()}";

        var toAllocate = request.Amount + totalAdvanceAppliedNow;
        void AllocateToSnapshots(IEnumerable<Domain.Entities.HrPayroll.CscaTeacherCostSnapshot> targetFacts, ref decimal budget)
        {
            foreach (var fact in targetFacts)
            {
                if (budget <= 0m) break;
                var alreadySettled = Math.Max(IsSourcePaid(fact.PaymentStatus, fact.PaidAt) ? fact.AccruedAmount : 0, oldAllocations.Where(x => x.TeacherCostSnapshotId == fact.Id).Sum(x => x.Amount));
                var allocated = Math.Min(budget, Math.Max(0, fact.AccruedAmount - alreadySettled));
                if (allocated == 0) continue;
                db.TeacherPaymentAllocations.Add(new TeacherPaymentAllocation { CompanyId = company.Value, BusinessUnitId = fact.BusinessUnitId, TeacherPaymentId = payment.Id, TeacherCostSnapshotId = fact.Id, Amount = allocated });
                fact.LocalSettlementVersion++;
                if (alreadySettled + allocated >= fact.AccruedAmount && fact.AccruedAmount > 0)
                {
                    fact.PaymentStatus = "paid";
                    fact.PaidAt = payment.PaidAt;
                }
                else if (alreadySettled + allocated > 0 && remainingAfterThis > 0)
                {
                    fact.PaymentStatus = "partial";
                }
                budget -= allocated;
            }
        }

        AllocateToSnapshots(allocationFacts, ref toAllocate);
        if (hasClassFilter && toAllocate > 0m && autoAdvanceToPersist > 0m)
        {
            var autoExcessBudget = Math.Min(toAllocate, autoAdvanceToPersist);
            var remainingFacts = facts.Where(f => !targetClassIds!.Contains(f.ClassLmsId));
            AllocateToSnapshots(remainingFacts, ref autoExcessBudget);
        }
        if (remainingAfterThis > 0m && !hasClassFilter)
        {
            foreach (var unpaidFact in facts.Where(x => x.IsCompleted && !IsSourcePaid(x.PaymentStatus, x.PaidAt)))
            {
                unpaidFact.PaymentStatus = "partial";
            }
        }
        // Bonus/penalty adjustments belong to the teacher settlement rather than
        // a specific lesson, so only the teaching-cost portion receives session allocations.
        if (payment.Amount > 0) payment.FinanceTransactionId = Post(company.Value, unit, TransactionType.Expense, payment.Amount, payment.PaidAt, nameof(TeacherPayment), payment.Id, payment.Description).Id;
        db.TeacherPayments.Add(payment);
        await db.SaveChangesAsync(ct);

        var updatedWorkspace = await Teacher(company.Value, employee.Id, ct);
        await TryPushPaymentSettlementToLmsAsync(payment, updatedWorkspace, ct);
        updatedWorkspace = await Teacher(company.Value, employee.Id, ct);
        return Result<TeacherCostWorkspaceDto>.Success(updatedWorkspace);
    }

    public async Task<Result<IReadOnlyList<PlannedCashMovementDto>>> GetPlannedMovementsAsync(CancellationToken ct)
    {
        var company = await CompanyAsync(ct);
        return company is null ? Result<IReadOnlyList<PlannedCashMovementDto>>.Failure("Không xác định được công ty hiện tại.") : Result<IReadOnlyList<PlannedCashMovementDto>>.Success((await Scope(db.PlannedCashMovements.AsNoTracking(), company.Value).OrderBy(x => x.PlannedDate).ToListAsync(ct)).Select(ToDto).ToList());
    }

    public async Task<Result<PlannedCashMovementDto>> CreatePlannedMovementAsync(CreatePlannedCashMovementRequest request, CancellationToken ct)
    {
        if (!Type(request.TransactionType, out var type) || request.Amount <= 0 || string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > 300 || !ValidKey(request.IdempotencyKey)) return Result<PlannedCashMovementDto>.Failure("Cần loại Thu/Chi, số tiền dương, nội dung và IdempotencyKey hợp lệ.");
        if (request.Recurrence is not ("None" or "Monthly") || request.RecurrenceCount < 1 || request.RecurrenceCount > 24 || (request.Recurrence == "None" && request.RecurrenceCount != 1)) return Result<PlannedCashMovementDto>.Failure("Lặp lại chỉ hỗ trợ None hoặc Monthly, từ 1 đến 24 lần.");
        var company = await CompanyAsync(ct); if (company is null) return Result<PlannedCashMovementDto>.Failure("Không xác định được công ty hiện tại.");
        var unit = request.BusinessUnitId ?? currentUser?.BusinessUnitId;
        if (!await ValidUnit(company.Value, unit, ct)) return Result<PlannedCashMovementDto>.Failure("Đơn vị không thuộc phạm vi được phép.");
        var key = Key(request.IdempotencyKey)!;
        var existing = await Scope(db.PlannedCashMovements, company.Value).FirstOrDefaultAsync(x => x.IdempotencyKey == key, ct);
        if (existing is not null)
        {
            var count = await Scope(db.PlannedCashMovements, company.Value).CountAsync(x => x.IdempotencyKey == key || (x.IdempotencyKey != null && x.IdempotencyKey.StartsWith(key + ":")), ct);
            return existing.Amount == request.Amount && existing.Title == request.Title.Trim() && existing.PlannedDate == Utc(request.PlannedDate) && existing.TransactionType == type && existing.Recurrence == request.Recurrence && count == request.RecurrenceCount ? Result<PlannedCashMovementDto>.Success(ToDto(existing)) : Result<PlannedCashMovementDto>.Failure("IdempotencyKey đã dùng cho kế hoạch khác.");
        }
        PlannedCashMovement? first = null;
        for (var i = 0; i < request.RecurrenceCount; i++)
        {
            var row = new PlannedCashMovement { CompanyId = company.Value, BusinessUnitId = unit, PlannedDate = Utc(request.PlannedDate).AddMonths(i), TransactionType = type, Amount = request.Amount, Title = request.Title.Trim(), Notes = request.Notes, Recurrence = request.Recurrence, IdempotencyKey = i == 0 ? key : $"{key}:{i}" };
            db.PlannedCashMovements.Add(row); first ??= row;
        }
        await db.SaveChangesAsync(ct);
        return Result<PlannedCashMovementDto>.Success(ToDto(first!));
    }

    public Task<Result<PlannedCashMovementDto>> SettlePlannedMovementAsync(Guid id, CancellationToken ct) => SetPlan(id, "Settled", ct);
    public Task<Result<PlannedCashMovementDto>> CancelPlannedMovementAsync(Guid id, CancellationToken ct) => SetPlan(id, "Cancelled", ct);

    private async Task<Result<PlannedCashMovementDto>> SetPlan(Guid id, string status, CancellationToken ct)
    {
        var company = await CompanyAsync(ct); if (company is null) return Result<PlannedCashMovementDto>.Failure("Không xác định được công ty hiện tại.");
        var plan = await Scope(db.PlannedCashMovements, company.Value).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (plan is null) return Result<PlannedCashMovementDto>.Failure("Không tìm thấy kế hoạch trong phạm vi được phép.");
        if (plan.Status == status) return Result<PlannedCashMovementDto>.Success(ToDto(plan));
        if (plan.Status != "Planned") return Result<PlannedCashMovementDto>.Failure("Kế hoạch đã quyết toán/hủy không thể đổi trạng thái.");
        if (status == "Settled")
        {
            plan.SettledAt = DateTime.UtcNow;
            plan.SettledTransactionId = Post(company.Value, plan.BusinessUnitId, plan.TransactionType, plan.Amount, plan.SettledAt.Value, nameof(PlannedCashMovement), plan.Id, plan.Title).Id;
        }
        plan.Status = status;
        await db.SaveChangesAsync(ct);
        return Result<PlannedCashMovementDto>.Success(ToDto(plan));
    }

    private static PlannedCashMovementDto ToDto(PlannedCashMovement row) => new(row.Id, row.PlannedDate, row.TransactionType == TransactionType.Income ? "Income" : "Expense", row.Amount, row.Title, row.Notes, row.Recurrence, row.Status, row.SettledTransactionId);
}
