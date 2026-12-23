using InternalManagement.Application.Features.Finance.Services;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Domain.Entities.Finance;
using Microsoft.EntityFrameworkCore;

namespace InternalManagement.Infrastructure.Services;

public sealed partial class FinanceWorkspaceService
{
    // The reconciliation service owns the single SaveChanges call.
    internal async Task<string?> StageBankReceiptAsync(Guid studentId, FinanceTransaction tx, IAccountingService accounting, CancellationToken ct)
    {
        var student = await Students(tx.CompanyId).Include(s => s.Class).ThenInclude(c => c.Course)
            .SingleOrDefaultAsync(s => s.Id == studentId, ct);
        if (student is null || student.PaymentStatus == Domain.Enums.PaymentStatus.Cancelled)
            return "Không tìm thấy ghi danh đang hoạt động trong phạm vi cho phép.";
        var existing = await Scope(db.StudentReceivables, tx.CompanyId)
            .SingleOrDefaultAsync(r => r.StudentId == studentId, ct);
        var row = existing ?? OpeningReceivable(student);
        if (row.Status == "Cancelled" || tx.Amount > row.DueAmount - NetPaid(row))
            return "Khoản thu vượt công nợ còn lại hoặc công nợ đã hủy.";
        var journal = await accounting.PostAutoJournalForTransactionAsync(tx, ct);
        if (!journal.Succeeded) return journal.Errors.First();
        if (existing is null) db.StudentReceivables.Add(row);
        db.StudentReceipts.Add(new StudentReceipt
        {
            CompanyId = tx.CompanyId, BusinessUnitId = row.BusinessUnitId, StudentReceivableId = row.Id,
            Amount = tx.Amount, ReceivedAt = tx.TransactionDate, Description = tx.Description,
            FinanceTransactionId = tx.Id, IdempotencyKey = $"bank:{tx.ReferenceId:N}", CreatedBy = tx.CreatedBy
        });
        row.PaidAmount += tx.Amount;
        student.UpdatedAt = DateTime.UtcNow;
        student.UpdatedBy = tx.CreatedBy;
        await UpdateStudent(row, student, ct);
        return null;
    }

    public async Task<Result<TuitionReviewDto>> GetTuitionReviewAsync(CancellationToken ct)
    {
        if (currentUser?.CompanyId is not Guid company || company == Guid.Empty)
            return Result<TuitionReviewDto>.Failure("Không xác định được công ty.");
        var now = DateTime.UtcNow;
        var local = now.AddHours(7);
        var date = DateOnly.FromDateTime(local);
        var time = local.TimeOfDay;
        var classes = db.CscaClasses.AsNoTracking().Where(c => c.CompanyId == company
            && !c.IsDeleted && !c.IsTrial && c.Status != "Cancelled");
        if (currentUser.BusinessUnitId is Guid unit)
            classes = classes.Where(c => c.BusinessUnitId == unit);
        var classList = await classes.OrderBy(c => c.Code).Select(c => new TuitionClassDto(
            c.Id, c.Code, c.Name, c.EndDate,
            c.LessonSessions.Count(s => s.Status != "Cancelled" && s.Status != "Completed" && s.CancelledAt == null
                && (s.LessonDate > date || (s.LessonDate == date && s.EndTime > time))),
            c.LessonSessions.Any())).ToListAsync(ct);

        var balances = (await GetReceivablesForCompany(company, ct)).ToDictionary(r => r.StudentId);
        var students = await Students(company).AsNoTracking()
            .Where(s => !s.Class.IsTrial && s.PaymentStatus != Domain.Enums.PaymentStatus.Cancelled)
            .Select(s => new { s.Id, s.PartyId, s.StudentCode, s.StudentName, s.Email, s.PhoneNumber,
                s.Class.TuitionFee, s.DiscountAmount }).ToListAsync(ct);

        // Only PartyId establishes identity. Shared names or contacts are prompts for review, never merge keys.
        var candidates = new Dictionary<string, HashSet<Guid>>(StringComparer.OrdinalIgnoreCase);
        var keys = students.ToDictionary(s => s.Id, s => new[]
        {
            "name:" + s.StudentName.Trim(),
            "email:" + CscaService.NormalizeStudentEmail(s.Email),
            "phone:" + CscaService.NormalizeStudentPhone(s.PhoneNumber),
            "code:" + s.StudentCode?.Trim()
        }.Where(k => !k.EndsWith(':')).ToArray());
        foreach (var student in students)
        {
            foreach (var key in keys[student.Id])
            {
                if (!candidates.TryGetValue(key, out var ids)) candidates[key] = ids = [];
                ids.Add(student.PartyId ?? student.Id);
            }
        }

        var receipts = await Scope(db.StudentReceipts.AsNoTracking(), company)
            .Select(r => new { r.StudentReceivableId, r.FinanceTransactionId, At = r.ReceivedAt, r.Description, r.Amount })
            .ToListAsync(ct);
        var refunds = await Scope(db.StudentRefunds.AsNoTracking(), company)
            .Select(r => new { r.StudentReceivableId, r.FinanceTransactionId, At = r.RefundedAt, r.Description, Amount = -r.Amount })
            .ToListAsync(ct);
        var ledger = receipts.Concat(refunds).ToLookup(r => r.StudentReceivableId);
        var result = new List<TuitionEnrollmentDto>();
        foreach (var student in students)
        {
            if (!balances.TryGetValue(student.Id, out var balance) || balance.Status == "Cancelled") continue;
            var entries = ledger[balance.Id].OrderBy(x => x.At).ThenBy(x => x.FinanceTransactionId)
                .Select(x => new TuitionEntryDto(x.FinanceTransactionId, x.At, x.Description, x.Amount)).ToList();
            // PaidAmount on the workspace DTO is already net. Do not subtract refunds twice.
            var opening = balance.PaidAmount - entries.Sum(e => e.Amount);
            if (opening != 0)
                entries.Insert(0, new(null, null, "Số dư chuyển sang · chưa có phiếu chi tiết", opening));
            result.Add(new(student.PartyId ?? student.Id, student.PartyId.HasValue,
                keys[student.Id].Any(k => candidates[k].Count > 1), student.StudentCode,
                student.TuitionFee, student.DiscountAmount, balance, entries));
        }

        return Result<TuitionReviewDto>.Success(new(company, currentUser.UserId, now, result, classList));
    }
}
