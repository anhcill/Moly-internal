using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Integration.Interfaces;
using InternalManagement.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace InternalManagement.Infrastructure.Integration;

public sealed class SyncOperationsService(IApplicationDbContext db, ICurrentUserService user, IDateTimeProvider clock)
    : ISyncOperationsService
{
    private sealed record Receipt(string Type, Guid Id, decimal Amount, PaymentStatus Status);

    public async Task<SyncOperationsReport> GetAsync(CancellationToken ct)
    {
        // Pull runs and dead letters predate tenant scoping. Their only owner is the MOLI connector.
        if (user.CompanyId is not Guid company || !user.HasPermission(Permissions.SystemSyncView)
            || !user.HasPermission(Permissions.FinanceReportsView) || !user.HasPermission(Permissions.FinanceTransactionsView)
            || (user.BusinessUnitId != null && !user.HasPermission(Permissions.UsersManage))
            || !await db.Companies.AnyAsync(x => x.Id == company && x.Code == "MOLI", ct))
            throw new UnauthorizedAccessException();

        var now = clock.UtcNow;
        var since = now.AddDays(-30);
        var last = await db.IntegrationRuns.Where(x => x.Status == IntegrationStatus.Success && x.RecordsFailed == 0)
            .MaxAsync(x => x.CompletedAt, ct);
        var errors = await db.IntegrationDeadLetters.CountAsync(x => !x.Resolved, ct);
        var queue = db.IntegrationOutboxes.Where(x => x.CompanyId == company && x.SourceSystem == FinanceReportQueue.Source);
        var pending = queue.Where(x => x.Status != IntegrationStatus.Success);
        var oldest = await pending.MinAsync(x => (DateTime?)x.CreatedAt, ct);
        var bank = db.SePayBankTransactions.Where(x => x.CompanyId == company && x.TransactionDateUtc >= since && x.TransactionDateUtc <= now);
        var ledger = db.FinanceTransactions.AsNoTracking().Where(x => x.CompanyId == company);
        var receipts = await db.Payments.AsNoTracking().Where(p => p.CompanyId == company && p.PaidAt >= since && p.PaidAt <= now)
            .Select(p => new Receipt("Payment", p.Id, p.Amount, p.Status)).ToListAsync(ct);
        receipts.AddRange(await db.InterviewCustomers.AsNoTracking().Where(p => p.CompanyId == company &&
                (p.UpdatedAt ?? p.CreatedAt) >= since && (p.UpdatedAt ?? p.CreatedAt) <= now)
            .Select(p => new Receipt("InterviewCustomer", p.Id, p.PaidAmount, p.Status)).ToListAsync(ct));
        receipts.AddRange(await db.CscaClassStudents.AsNoTracking().Where(p => p.Class.CompanyId == company &&
                (p.UpdatedAt ?? p.JoinedAt) >= since && (p.UpdatedAt ?? p.JoinedAt) <= now)
            .Select(p => new Receipt("CscaClassStudent", p.Id, p.PaidAmount, p.PaymentStatus)).ToListAsync(ct));

        var active = receipts.Where(p => p.Amount > 0 && p.Status is PaymentStatus.Paid or PaymentStatus.Partial or PaymentStatus.Refunded).ToArray();
        var ids = active.Select(x => x.Id).ToArray();
        // Compare all postings for each selected receipt, including payments collected before a later profile edit.
        var postings = await ledger.Where(x => x.ReferenceId.HasValue && ids.Contains(x.ReferenceId.Value))
            .Select(x => new { x.Id, x.ReferenceType, x.ReferenceId, x.TransactionType, x.Amount,
                Entries = db.JournalEntries.Count(j => j.CompanyId == company && j.ReferenceType == "FinanceTransaction"
                    && j.ReferenceId == x.Id && j.Status == "Posted" && j.TotalDebit == x.Amount && j.TotalCredit == x.Amount) })
            .ToListAsync(ct);
        var byKey = postings.ToLookup(x => (x.ReferenceType, x.ReferenceId, x.TransactionType));
        var rows = new List<SyncDiscrepancy>();
        foreach (var receipt in active)
        {
            var type = receipt.Status == PaymentStatus.Refunded ? TransactionType.Expense : TransactionType.Income;
            var matches = byKey[(receipt.Type, receipt.Id, type)].ToArray();
            var amount = matches.Sum(x => x.Amount);
            var reason = matches.Length switch
            {
                0 => "Chưa ghi giao dịch",
                > 1 => "Trùng giao dịch",
                _ when amount != receipt.Amount => "Lệch số tiền",
                _ when matches[0].Entries != 1 => "Kiểm tra bút toán",
                _ => null
            };
            if (reason == null) continue;
            var source = receipt.Type switch { "Payment" => "Website", "InterviewCustomer" => "Mock Interview", _ => "Lớp CSCA" };
            rows.Add(new(source, receipt.Id, reason, receipt.Amount, amount));
        }
        var processed = await (from evt in queue where evt.Status == IntegrationStatus.Success && evt.PublishedAt >= since
            join item in db.IntegrationInboxes.Where(x => x.SourceSystem == FinanceReportQueue.Source && x.Status == IntegrationStatus.Success)
                on evt.EventId equals item.EventId select evt.Id).CountAsync(ct);
        return new(now, last, errors, await pending.CountAsync(ct), await bank.CountAsync(x => x.MatchedEntityId != null, ct),
            await bank.CountAsync(ct), await ledger.CountAsync(x => x.TransactionDate >= since && x.TransactionDate <= now && x.CategoryId == null, ct),
            active.Length, rows.Count, processed, oldest.HasValue ? (int)Math.Max(0, (now - oldest.Value).TotalSeconds) : null,
            rows.OrderByDescending(x => Math.Abs(x.Expected - x.Recorded)).ThenBy(x => x.Id).ToArray());
    }
}
