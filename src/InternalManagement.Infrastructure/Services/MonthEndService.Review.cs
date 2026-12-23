using System.Security.Cryptography;
using System.Text.Json;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Domain.Enums;
using InternalManagement.Domain.Entities.Documents;
using Microsoft.EntityFrameworkCore;

namespace InternalManagement.Infrastructure.Services;

public sealed partial class MonthEndService
{
    private async Task<MonthEndDto> PreviewAsync(Guid company, int year, int month, CancellationToken ct)
    {
        var start = First(year, month).AddHours(-7);
        var end = First(year, month).AddMonths(1).AddHours(-7);
        var issues = new List<MonthIssueDto>();
        var pnl = Value(await accounting.GetPnlStatementAsync(year, month, ct));
        var movements = await db.FinanceTransactions.AsNoTracking()
            .Where(x => x.CompanyId == company && x.TransactionDate >= start && x.TransactionDate < end)
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.ReferenceType, x.ReferenceId, x.TransactionType,
                x.TransactionDate, x.Amount, x.BusinessDocumentId, x.Description }).ToListAsync(ct);
        var bySource = movements.ToLookup(x => (x.ReferenceType, x.ReferenceId, x.TransactionType));
        var movementIds = movements.Select(x => x.Id).ToArray();
        var knownIds = movementIds.ToHashSet();
        var journals = await db.JournalEntries.AsNoTracking()
            .Where(j => j.CompanyId == company && ((j.EntryDate >= start && j.EntryDate < end)
                || (j.ReferenceType == "FinanceTransaction" && j.ReferenceId.HasValue && movementIds.Contains(j.ReferenceId.Value))))
            .OrderBy(j => j.Id).Select(j => new { j.Id, j.EntryDate, j.ReferenceId, j.ReferenceType, j.Status,
                j.TotalCredit, j.TotalDebit, j.EntryNumber, Lines = j.Lines.OrderBy(l => l.Id)
                    .Select(l => new { l.AccountCode, l.DebitAmount, l.CreditAmount }).ToArray() }).ToListAsync(ct);
        var posted = journals.Where(j => j.ReferenceType == "FinanceTransaction").ToLookup(j => j.ReferenceId);
        foreach (var tx in movements)
        {
            var entries = posted[tx.Id].ToList();
            if (entries.Count == 0)
                issues.Add(new("missing-journal", "Thiếu bút toán", tx.Id, tx.Description,
                    "Kiểm tra chứng từ rồi lập bút toán cho giao dịch này.", tx.Amount));
            else if (entries.Count != 1 || entries[0].Status != "Posted" || entries[0].TotalDebit != tx.Amount ||
                entries[0].EntryDate < start || entries[0].EntryDate >= end)
                issues.Add(new("journal", "Lệch sổ", tx.Id, tx.Description, "Kiểm tra kỳ, trạng thái, số tiền và bút toán trùng.", tx.Amount));
        }
        foreach (var j in journals.Where(j => j.EntryDate >= start && j.EntryDate < end))
            if (j.Status != "Posted" || j.TotalCredit != j.TotalDebit || j.Lines.Sum(l => l.DebitAmount) != j.TotalDebit
                || j.Lines.Sum(l => l.CreditAmount) != j.TotalCredit ||
                (j.ReferenceType == "FinanceTransaction" && !knownIds.Contains(j.ReferenceId ?? Guid.Empty)))
                issues.Add(new("journal", "Lệch sổ", j.Id, j.EntryNumber, "Rà soát dòng Nợ, Có và giao dịch gốc.", j.TotalDebit));

        var payments = await db.Payments.AsNoTracking().Where(p => p.CompanyId == company && p.PaidAt >= start &&
            p.PaidAt < end && (p.Status == PaymentStatus.Paid || p.Status == PaymentStatus.Refunded || p.Status == PaymentStatus.Partial))
            .Select(p => new { p.Id, p.SourcePaymentId, p.Amount, p.Status }).ToListAsync(ct);
        void Match(string source, Guid id, string title, decimal amount, bool refund)
        {
            var tx = bySource[(source, id, refund ? TransactionType.Expense : TransactionType.Income)].ToList();
            if (amount > 0 && (tx.Count != 1 || tx[0].Amount != amount))
                issues.Add(new("payment", "Thu hoàn", id, title, "Thiếu giao dịch tài chính hoặc sai số tiền trong tháng.", amount));
        }
        foreach (var p in payments) Match("Payment", p.Id, p.SourcePaymentId, p.Amount, p.Status == PaymentStatus.Refunded);
        // Legacy education records contain the cumulative amount. A later edit can change UpdatedAt
        // without moving the original cash receipt, so check existence across all posting dates.
        var tuition = await db.CscaClassStudents.AsNoTracking()
            .Where(x => x.Class.CompanyId == company && x.PaidAmount > 0 &&
                (x.UpdatedAt ?? x.JoinedAt) >= start && (x.UpdatedAt ?? x.JoinedAt) < end &&
                (x.PaymentStatus == PaymentStatus.Paid || x.PaymentStatus == PaymentStatus.Partial || x.PaymentStatus == PaymentStatus.Refunded)
                && !db.FinanceTransactions.Any(t => t.CompanyId == company && t.ReferenceType == "CscaClassStudent"
                    && t.ReferenceId == x.Id && t.TransactionType == (x.PaymentStatus == PaymentStatus.Refunded ? TransactionType.Expense : TransactionType.Income)))
            .Select(x => new { x.Id, x.StudentName, x.PaidAmount }).ToListAsync(ct);
        foreach (var x in tuition)
            issues.Add(new("payment", "Thu hoàn", x.Id, x.StudentName, "Kiểm tra chứng từ học phí CSCA.", x.PaidAmount));
        var interviews = await db.InterviewCustomers.AsNoTracking()
            .Where(x => x.CompanyId == company && x.PaidAmount > 0 &&
                (x.UpdatedAt ?? x.CreatedAt) >= start && (x.UpdatedAt ?? x.CreatedAt) < end &&
                (x.Status == PaymentStatus.Paid || x.Status == PaymentStatus.Partial || x.Status == PaymentStatus.Refunded)
                && !db.FinanceTransactions.Any(t => t.CompanyId == company && t.ReferenceType == "InterviewCustomer"
                    && t.ReferenceId == x.Id && t.TransactionType == (x.Status == PaymentStatus.Refunded ? TransactionType.Expense : TransactionType.Income)))
            .Select(x => new { x.Id, x.FullName, x.PaidAmount }).ToListAsync(ct);
        foreach (var x in interviews)
            issues.Add(new("payment", "Thu hoàn", x.Id, x.FullName, "Kiểm tra chứng từ Mock Interview.", x.PaidAmount));
        var settlements = await db.SalesSettlements.AsNoTracking().Where(p => p.CompanyId == company &&
            p.Status == SalesSettlementStatus.Confirmed && p.OccurredAt >= start && p.OccurredAt < end)
            .Select(p => new { p.Id, p.PaymentReference, p.Amount, p.Kind }).ToListAsync(ct);
        foreach (var p in settlements) Match("SalesSettlement", p.Id, p.PaymentReference, p.Amount, p.Kind == SalesSettlementKind.CustomerRefund);

        var orders = movements.Where(x => x.TransactionType == TransactionType.Income && x.ReferenceType == "SalesOrder")
            .Select(x => x.ReferenceId).ToArray();
        var receipts = movements.Where(x => x.TransactionType == TransactionType.Income && x.ReferenceType == "SalesSettlement")
            .Select(x => x.ReferenceId).ToArray();
        var early = await db.SalesOrders.AsNoTracking().Where(o => o.CompanyId == company &&
            o.Status != SalesOrderStatus.Completed && o.Status != SalesOrderStatus.Returned &&
            (orders.Contains(o.Id) || db.SalesSettlements.Any(s => s.CompanyId == company && s.SalesOrderId == o.Id && receipts.Contains(s.Id))
            || db.OrderCostSnapshots.Any(s => s.CompanyId == company && s.SalesOrderId == o.Id && s.SnapshottedAt >= start &&
                s.SnapshottedAt < end && s.NetSalesAmount > 0)))
            .Select(o => new { o.Id, o.OrderNumber, o.TotalAmount }).ToListAsync(ct);
        foreach (var o in early)
            issues.Add(new("order", "Chưa giao", o.Id, o.OrderNumber, "Đơn đã ghi doanh thu. Kiểm tra trạng thái giao hàng.", o.TotalAmount));
        var costs = await db.OrderCostSnapshots.AsNoTracking().Where(s => s.CompanyId == company &&
            s.SnapshottedAt >= start && s.SnapshottedAt < end &&
            (s.CostStatus == CostStatus.Provisional || s.CostStatus == CostStatus.Estimated))
            .Select(s => new { s.SalesOrderId, s.SalesOrder.OrderNumber }).ToListAsync(ct);
        foreach (var s in costs)
            issues.Add(new("cost", "Giá vốn", s.SalesOrderId, s.OrderNumber, "Giá vốn tạm tính. Cập nhật chi phí thực tế.", null));
        var provisional = await db.ProductionOrders.AsNoTracking().Where(x => x.CompanyId == company &&
            (x.CompletedAt ?? x.ClosedAt) >= start && (x.CompletedAt ?? x.ClosedAt) < end &&
            (x.CostStatus == CostStatus.Provisional || x.CostStatus == CostStatus.Estimated))
            .Select(x => new { x.Id, x.OrderNumber }).ToListAsync(ct);
        foreach (var x in provisional)
            issues.Add(new("cost", "Giá vốn", x.Id, x.OrderNumber, "Chốt chi phí thực tế cho lệnh sản xuất.", null));
        var bank = await db.SePayBankTransactions.AsNoTracking().Where(x => x.CompanyId == company &&
            x.TransactionDateUtc >= start && x.TransactionDateUtc < end && x.MatchedEntityId == null)
            .Select(x => new { x.Id, x.ReferenceCode, x.TransferAmount }).ToListAsync(ct);
        foreach (var item in bank)
            issues.Add(new("bank", "Ngân hàng", item.Id, item.ReferenceCode, "Chưa ghép giao dịch SePay với chứng từ.", item.TransferAmount));

        var batches = new List<PayrollDisbursementDto>();
        var firstDay = new DateOnly(year, month, 1);
        var nextDay = firstDay.AddMonths(1);
        var linked = movements.Where(x => x.ReferenceType == "PayrollPeriod").Select(x => x.ReferenceId).ToArray();
        var periods = await db.PayrollPeriods.AsNoTracking()
            .Where(p => p.CompanyId == company && (linked.Contains(p.Id) || (p.PaidAt >= start && p.PaidAt < end) ||
                (p.PaidAt == null && (p.Approvals.Any(a => a.Status == PayrollStatus.Paid && a.ApprovedAt >= start && a.ApprovedAt < end)
                 || (p.Status == PayrollStatus.Paid && p.EndDate >= firstDay && p.EndDate < nextDay)))))
            .OrderBy(p => p.Id).Select(p => new { p.Id, p.Name, p.TotalNetAmount, p.BusinessDocumentId, p.Status,
                p.DisbursementTransactionId, Paid = p.PaidAt ?? p.Approvals.Where(a => a.Status == PayrollStatus.Paid)
                    .Max(a => (DateTime?)a.ApprovedAt),
                Slips = p.Payslips.OrderBy(s => s.Id).Select(s => new { s.Id, s.EmployeeId, s.Employee.FullName, s.NetSalary }).ToList()
            }).ToListAsync(ct);
        var documents = await db.BusinessDocuments.AsNoTracking()
            .Where(d => d.CompanyId == company && d.DocumentType == BusinessDocumentType.FinanceTransaction
                && d.Status == BusinessDocumentStatus.Settled && movementIds.Contains(d.SourceEntityId))
            .Select(d => new { d.Id, d.SourceEntityId }).ToListAsync(ct);
        var docIds = documents.Select(d => d.Id).ToArray();
        var links = await db.BusinessDocumentLinks.AsNoTracking().Where(l =>
            docIds.Contains(l.FromDocumentId) && l.LinkType == BusinessDocumentLinkType.Settlement)
            .Select(l => new { l.FromDocumentId, l.ToDocumentId, l.Amount }).ToListAsync(ct);
        foreach (var p in periods)
        {
            var tx = bySource[("PayrollPeriod", p.Id, TransactionType.Expense)].ToArray();
            if (tx.Length == 0 && (p.Paid < start || p.Paid >= end || p.TotalNetAmount == 0)) continue;
            if (tx.Length != 1 || tx[0].Amount != p.TotalNetAmount || tx[0].BusinessDocumentId is not Guid document ||
                !documents.Any(d => d.Id == document && d.SourceEntityId == tx[0].Id) ||
                (p.BusinessDocumentId != null && !links.Any(l => l.FromDocumentId == document &&
                    l.ToDocumentId == p.BusinessDocumentId && l.Amount == p.TotalNetAmount)) ||
                (p.DisbursementTransactionId != null && p.DisbursementTransactionId != tx[0].Id) ||
                p.Slips.Count == 0 || p.Slips.Sum(s => s.NetSalary) != p.TotalNetAmount ||
                p.Status is not (PayrollStatus.Paid or PayrollStatus.Published) || p.Paid < start || p.Paid >= end)
            {
                issues.Add(new("payroll", "Chi lương", p.Id, p.Name, "Đối chiếu kỳ lương, phiếu chi và tổng thực lĩnh.", p.TotalNetAmount));
                continue;
            }
            batches.Add(new(p.Id, p.Name, p.Paid ?? tx[0].TransactionDate, tx[0].Id, document, tx[0].Amount,
                p.Slips.Select(s => new DisbursementLineDto(s.Id, s.EmployeeId, s.FullName, s.NetSalary,
                    "Overhead", null, "Chi phí chung")).ToArray()));
        }
        foreach (var orphan in movements.Where(x => x.ReferenceType == "PayrollPeriod" &&
            !periods.Any(p => p.Id == x.ReferenceId)))
            issues.Add(new("payroll", "Chi lương", orphan.Id, orphan.Description, "Không tìm được kỳ lương gốc.", orphan.Amount));
        var targets = new List<CostTargetDto> { new("Overhead", null, "Chi phí chung") };
        if (batches.Count > 0)
        {
            targets.AddRange(await db.CscaClasses.Where(x => x.CompanyId == company).OrderBy(x => x.Id)
                .Select(x => new CostTargetDto("CSCA", x.Id, "CSCA · " + x.Code + " · " + x.Name)).ToListAsync(ct));
            targets.AddRange(await db.InterviewCustomers.Where(x => x.CompanyId == company).OrderBy(x => x.Id)
                .Select(x => new CostTargetDto("Interview", x.Id, "Mock Interview · " + x.FullName + " · " + x.SourceId)).ToListAsync(ct));
            targets.AddRange(await db.ProductionOrders.Where(x => x.CompanyId == company).OrderBy(x => x.Id)
                .Select(x => new CostTargetDto("Production", x.Id, "Sản xuất · " + x.OrderNumber)).ToListAsync(ct));
        }

        // A cash settlement debits 334. Only propose an expense for the portion not accrued this month.
        var accrued = journals.Where(j => j.EntryDate >= start && j.EntryDate < end && j.Status == "Posted")
            .SelectMany(j => j.Lines).Where(l => l.AccountCode.StartsWith("334", StringComparison.Ordinal)).Sum(l => l.CreditAmount);
        var ordered = issues.OrderBy(x => x.Code, StringComparer.Ordinal).ThenBy(x => x.SourceId).ToList();
        var revision = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { company, year, month, pnl, movements, journals, batches, targets, ordered })));
        return new(year, month, false, null, null, revision, pnl, ordered, batches,
            CanWrite && end <= clock.UtcNow && issues.Count == 0, false)
        {
            Targets = targets, PayrollToRecognize = Math.Max(0, batches.Sum(p => p.Amount) - accrued)
        };
    }
}
