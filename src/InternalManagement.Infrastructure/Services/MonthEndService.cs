using System.Text.Json;
using InternalManagement.Application.Common.Exceptions;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Application.Features.Finance.Services;
using InternalManagement.Domain.Entities.Finance;
using Microsoft.EntityFrameworkCore;

namespace InternalManagement.Infrastructure.Services;

public sealed partial class MonthEndService(IApplicationDbContext db, ICurrentUserService user,
    IAccountingService accounting, IDateTimeProvider clock) : IMonthEndService
{
    private bool CanWrite => user.HasPermission(Permissions.FinanceMonthClose)
        && user.HasPermission(Permissions.FinanceTransactionsManage);

    private Guid Check(int year, int month, bool write = false)
    {
        if (user.CompanyId is not Guid company || company == Guid.Empty ||
            (user.BusinessUnitId != null && !user.HasPermission(Permissions.UsersManage)) ||
            !user.HasPermission(Permissions.FinanceReportsView) ||
            !user.HasPermission(Permissions.FinanceTransactionsView) ||
            !user.HasPermission(Permissions.PayrollViewAll) || (write && !CanWrite))
            throw new UnauthorizedAccessException();
        if (year is < 2020 or > 2100 || month is < 1 or > 12)
            throw new ArgumentException("Kỳ báo cáo không hợp lệ.");
        return company;
    }

    private static T Value<T>(Result<T> result) where T : class =>
        result.Value ?? throw new FinancePostingException(string.Join(" ", result.Errors));

    private static DateTime First(int year, int month) => new(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
    private static string AdjustmentKey(int year, int month) => $"Adjust:{year:D4}{month:D2}";

    public async Task<MonthEndDto> ReviewAsync(int year, int month, CancellationToken ct)
    {
        var company = Check(year, month);
        var closed = await db.MonthlyClosings.AsNoTracking().Where(x => x.CompanyId == company
                && x.Year == year && x.Month == month && x.IsLocked)
            .OrderByDescending(x => x.SnapshotJson != null).FirstOrDefaultAsync(ct);
        if (closed == null)
            return await PreviewAsync(company, year, month, ct);
        if (closed.SnapshotJson == null)
            throw new FinancePostingException("Kỳ đã khóa từ phiên bản cũ, chưa có bản lưu chi tiết.");

        var key = AdjustmentKey(year, month);
        var changes = await db.JournalEntries.AsNoTracking()
            .Where(x => x.CompanyId == company && x.ReferenceType == key && x.Status == "Posted")
            .OrderByDescending(x => x.EntryDate)
            .Select(x => new MonthAdjustmentDto(x.Id, x.EntryNumber, x.EntryDate, x.TotalDebit, x.Description))
            .ToListAsync(ct);
        return JsonSerializer.Deserialize<MonthEndDto>(closed.SnapshotJson)! with
        {
            CanClose = false, CanAdjust = CanWrite, Adjustments = changes
        };
    }

    // The interactive preview holds no locks. Recheck all inputs together during the short write.
    private async Task<T> WriteAsync<T>(Func<Task<T>> operation, CancellationToken ct)
    {
        var ef = (DbContext)db;
        if (!ef.Database.IsRelational()) return await operation();
        return await ef.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            ef.ChangeTracker.Clear();
            await using var tx = await ef.Database.BeginTransactionAsync(ct);
            if (ef.Database.IsNpgsql())
            {
                string Table<TEntity>(DbSet<TEntity> set) where TEntity : class =>
                    "\"" + set.EntityType.GetTableName()!.Replace("\"", "\"\"") + "\"";
                string[] tables = [
                    Table(db.BusinessDocuments), Table(db.BusinessDocumentLinks), Table(db.MonthlyClosings), Table(db.FinanceTransactions), Table(db.JournalEntries),
                    Table(db.JournalLines), Table(db.PayrollPeriods), Table(db.PayrollApprovals), Table(db.Payslips),
                    Table(db.Payments), Table(db.SalesSettlements), Table(db.SalesOrders), Table(db.OrderCostSnapshots),
                    Table(db.SePayBankTransactions), Table(db.ProductionOrders), Table(db.InterviewCustomers), Table(db.CscaClassStudents), Table(db.CscaClasses)
                ];
                var sql = "LOCK TABLE " + string.Join(", ", tables) + " IN SHARE ROW EXCLUSIVE MODE";
                await ef.Database.ExecuteSqlRawAsync(sql, ct);
            }
            var result = await operation();
            await tx.CommitAsync(ct);
            return result;
        });
    }

    public Task<MonthEndDto> CloseAsync(int year, int month, CloseMonthRequest request, CancellationToken ct)
    {
        var company = Check(year, month, true);
        return WriteAsync(async () =>
        {
            var view = await ReviewAsync(year, month, ct);
            if (view.Revision != request.Revision)
                throw new FinancePostingException("Số liệu đã thay đổi. Hãy tải lại và kiểm tra trước khi khóa.");
            if (view.Locked)
            {
                var previous = view.Disbursements.SelectMany(x => x.Lines).ToDictionary(x => x.PayslipId);
                var proposed = request.Assignments ?? [];
                var accrued = await db.JournalEntries.AnyAsync(x => x.CompanyId == company &&
                    x.ReferenceType == "MonthPayroll" && x.EntryDate >= First(year, month).AddHours(-7) &&
                    x.EntryDate < First(year, month).AddMonths(1).AddHours(-7), ct);
                if (accrued != request.RecognizePayroll || proposed.Any(x => x == null || !previous.TryGetValue(x.PayslipId, out var line)
                    || x.CostCenter != line.CostCenter || x.TargetId != line.TargetId) ||
                    previous.Values.Any(l => l.CostCenter != "Overhead" && !proposed.Any(x => x.PayslipId == l.PayslipId)))
                    throw new FinancePostingException("Tháng này đã được chốt với lựa chọn khác. Hãy tải lại.");
                return view;
            }
            if (!view.CanClose)
                throw new FinancePostingException("Chỉ được khóa tháng đã kết thúc và không còn lỗi đối soát.");

            var assigned = new Dictionary<Guid, CostTargetDto>();
            var targets = view.Targets.ToDictionary(t => (t.CostCenter, t.TargetId));
            var slips = view.Disbursements.SelectMany(p => p.Lines).Select(l => l.PayslipId).ToHashSet();
            foreach (var item in request.Assignments ?? [])
            {
                if (item == null || !slips.Contains(item.PayslipId) ||
                    !targets.TryGetValue((item.CostCenter, item.TargetId), out var target) ||
                    !assigned.TryAdd(item.PayslipId, target))
                    throw new ArgumentException("Mỗi phiếu lương chỉ được gắn một nơi nhận chi phí hợp lệ.");
            }
            var batches = view.Disbursements.Select(p => p with
            {
                Lines = p.Lines.Select(l => assigned.TryGetValue(l.PayslipId, out var t)
                    ? l with { CostCenter = t.CostCenter, TargetId = t.TargetId, Target = t.Label } : l).ToArray()
            }).ToArray();

            var row = await db.MonthlyClosings.FirstOrDefaultAsync(x => x.CompanyId == company &&
                x.Year == year && x.Month == month && x.BusinessUnitId == null, ct);
            if (row == null)
            {
                row = new MonthlyClosing { CompanyId = company, Year = year, Month = month };
                db.MonthlyClosings.Add(row);
            }
            var pnl = view.Pnl;
            if (request.RecognizePayroll)
            {
                var amount = view.PayrollToRecognize;
                if (amount <= 0) throw new FinancePostingException("Không còn lương cần ghi nhận.");
                Value(await accounting.CreateManualJournalEntryAsync(new(
                    First(year, month).AddMonths(1).AddHours(-7).AddSeconds(-1),
                    $"Chi phí lương thực chi {month:D2}/{year}",
                    [new("642", amount, 0), new("334", 0, amount)], "MonthPayroll", row.Id), ct));
                pnl = Value(await accounting.GetPnlStatementAsync(year, month, ct));
            }
            row.TotalIncome = pnl.Revenue;
            row.TotalExpense = pnl.CostOfGoodsSold + pnl.OperatingExpenses;
            row.IsLocked = true;
            row.ClosedBy = user.Username ?? user.UserId?.ToString() ?? "MOLY";
            row.ClosedAt = clock.UtcNow;
            var snapshot = view with
            {
                Locked = true, ClosedBy = row.ClosedBy, ClosedAt = row.ClosedAt, CanClose = false,
                Pnl = pnl, Disbursements = batches, Targets = [], PayrollToRecognize = 0
            };
            row.SnapshotJson = JsonSerializer.Serialize(snapshot);
            await db.SaveChangesAsync(ct);
            return snapshot with { CanAdjust = true };
        }, ct);
    }

    public Task<MonthEndDto> PostMissingAsync(int year, int month, Guid transactionId, CancellationToken ct)
    {
        var company = Check(year, month, true);
        return WriteAsync(async () =>
        {
            var view = await ReviewAsync(year, month, ct);
            if (view.Locked || !view.Issues.Any(i => i.Code == "missing-journal" && i.SourceId == transactionId))
                throw new FinancePostingException("Khoản này đã thay đổi. Hãy tải lại.");
            var movement = await db.FinanceTransactions.SingleAsync(x => x.Id == transactionId && x.CompanyId == company, ct);
            Value(await accounting.PostAutoJournalForTransactionAsync(movement, ct));
            await db.SaveChangesAsync(ct);
            return await ReviewAsync(year, month, ct);
        }, ct);
    }

    public Task<MonthAdjustmentDto> AdjustAsync(int year, int month, MonthAdjustmentRequest request, CancellationToken ct)
    {
        var company = Check(year, month, true);
        if (request.OperationId == Guid.Empty || request.Amount <= 0 || request.Amount != decimal.Round(request.Amount, 2)
            || request.Amount >= 10000000000000000m || string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 420
            || string.IsNullOrWhiteSpace(request.DebitAccount) || string.IsNullOrWhiteSpace(request.CreditAccount)
            || request.DebitAccount.Trim().Equals(request.CreditAccount.Trim(), StringComparison.OrdinalIgnoreCase)
            || request.PostingDate < DateOnly.FromDateTime(First(year, month).AddMonths(1))
            || request.PostingDate > DateOnly.FromDateTime(clock.UtcNow.AddHours(7)))
            throw new ArgumentException("Kiểm tra ngày ghi sổ thuộc kỳ sau đến hôm nay, số tiền, lý do và hai tài khoản khác nhau.");
        return WriteAsync(async () =>
        {
            var key = AdjustmentKey(year, month);
            var date = request.PostingDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-7);
            var description = $"Điều chỉnh {month:D2}/{year} · {request.Reason.Trim()}";
            if (!await db.MonthlyClosings.AnyAsync(x => x.CompanyId == company && x.Year == year && x.Month == month
                && x.IsLocked && x.SnapshotJson != null, ct))
                throw new FinancePostingException("Chỉ điều chỉnh kỳ đã khóa.");
            var old = await db.JournalEntries.AsNoTracking().Include(x => x.Lines)
                .FirstOrDefaultAsync(x => x.CompanyId == company && x.ReferenceType == key && x.ReferenceId == request.OperationId, ct);
            if (old != null)
            {
                if (old.EntryDate != date || old.Description != description ||
                    !old.Lines.Any(l => l.AccountCode == request.DebitAccount.Trim() && l.DebitAmount == request.Amount) ||
                    !old.Lines.Any(l => l.AccountCode == request.CreditAccount.Trim() && l.CreditAmount == request.Amount))
                    throw new FinancePostingException("Mã điều chỉnh đã được dùng cho nội dung khác.");
                return new MonthAdjustmentDto(old.Id, old.EntryNumber, date, old.TotalDebit, old.Description);
            }
            var posted = Value(await accounting.CreateManualJournalEntryAsync(new(date, description,
                [new(request.DebitAccount, request.Amount, 0), new(request.CreditAccount, 0, request.Amount)],
                key, request.OperationId), ct));
            return new MonthAdjustmentDto(posted.Id, posted.EntryNumber, date, posted.TotalDebit, description);
        }, ct);
    }
}
