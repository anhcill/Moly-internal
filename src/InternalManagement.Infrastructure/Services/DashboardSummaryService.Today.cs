using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Dashboard.DTOs;
using InternalManagement.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace InternalManagement.Infrastructure.Services;

public sealed partial class DashboardSummaryService
{
    public async Task<Result<DashboardTodayDto>> GetTodayAsync(string? scope, CancellationToken ct = default)
    {
        if (_currentUser.CompanyId is not Guid company || company == Guid.Empty)
            return Result<DashboardTodayDto>.Failure("Thiếu thông tin công ty.");
        var segment = NormalizeScope(scope);
        var now = _clock.GetUtcNow().UtcDateTime;
        var start = now.AddHours(7).Date.AddHours(-7);
        var end = start.AddDays(7);
        var units = await _db.BusinessUnits.AsNoTracking()
            .Where(b => b.CompanyId == company && !b.IsDeleted && b.IsActive)
            .Select(b => new BusinessUnitMeta(b.Id, b.Code.ToUpper())).ToListAsync(ct);
        var ids = ResolveScopedBusinessUnitIds(units, segment);
        var groups = new List<DashboardTodayGroupDto>();

        void Add(string key, string section, string label, string target, bool money,
            IEnumerable<DashboardTodayRowDto> rows) =>
            groups.Add(new(key, section, label, target, money, rows.ToArray()));

        var reports = _currentUser.HasPermission(Permissions.FinanceReportsView);
        var ledger = _currentUser.HasPermission(Permissions.FinanceTransactionsView);
        if (ledger)
        {
            var accounts = ids is null
                ? await _db.CashAccounts.AsNoTracking().Where(a => a.CompanyId == company)
                    .OrderBy(a => a.Code).Select(a => new DashboardTodayRowDto(
                        a.Id, a.Name, a.Code, null, a.CurrentBalance, a.Id)).ToListAsync(ct)
                : [];
            if (ids is null)
                Add("balance", "cash", "Số dư các quỹ", "Finance", true, accounts);

            var transactions = _db.FinanceTransactions.AsNoTracking()
                .Where(t => t.CompanyId == company && t.TransactionDate >= start && t.TransactionDate <= now);
            if (ids is not null)
                transactions = transactions.Where(t => t.BusinessUnitId.HasValue && ids.Contains(t.BusinessUnitId.Value));
            var today = await transactions.OrderByDescending(t => t.TransactionDate)
                .Select(t => new { t.Id, t.Description, t.TransactionDate, t.Amount, t.TransactionType,
                    t.ReferenceType, t.ReferenceId }).ToListAsync(ct);
            var rows = today.Where(t => t.ReferenceType is not ("CashAccountAdjustment" or "InternalTransfer" or "CashTransfer")
                    && t.TransactionType is TransactionType.Income or TransactionType.Expense)
                .Select(t =>
                {
                    var account = t.ReferenceType == "CashAccount" ? t.ReferenceId : null;
                    var source = accounts.FirstOrDefault(a => a.Id == account)?.Title ?? t.ReferenceType ?? "Sổ giao dịch";
                    return new DashboardTodayRowDto(t.Id, t.Description, source, t.TransactionDate,
                        t.TransactionType == TransactionType.Income ? t.Amount : -t.Amount, account);
                }).ToList();
            Add("in", "cash", "Thực thu", "Finance", true, rows.Where(r => r.Amount > 0));
            Add("out", "cash", "Thực chi", "Finance", true, rows.Where(r => r.Amount < 0)
                .Select(r => r with { Amount = -r.Amount }));
            Add("net", "cash", "Dòng tiền ròng", "Finance", true, rows);

            if (reports)
            {
                var differences = await (from t in transactions
                    join j in _db.JournalEntries.AsNoTracking() on t.Id equals j.ReferenceId
                    where j.CompanyId == company && j.ReferenceType == "FinanceTransaction" && j.Status == "Posted"
                        && (j.TotalCredit != t.Amount || j.TotalDebit != t.Amount)
                    select new { t.Id, t.Description, t.TransactionDate, t.Amount, j.EntryNumber, j.TotalDebit, j.TotalCredit })
                    .ToListAsync(ct);
                Add("mismatch", "tasks", "Lệch bút toán hôm nay", "Finance", false, differences.Select(d =>
                    new DashboardTodayRowDto(d.Id, d.Description,
                        $"{d.EntryNumber} · Nợ {d.TotalDebit:N0} · Có {d.TotalCredit:N0}", d.TransactionDate, d.Amount)));
            }
        }

        if (reports && ids is null)
        {
            var bank = await _db.SePayBankTransactions.AsNoTracking()
                .Where(b => b.CompanyId == company && b.MatchedEntityId == null && b.TransactionDateUtc <= now)
                .OrderBy(b => b.TransactionDateUtc)
                .Select(b => new DashboardTodayRowDto(b.Id, b.ReferenceCode, b.Gateway, b.TransactionDateUtc,
                    b.TransferType == "in" ? b.TransferAmount : -b.TransferAmount, null)).ToListAsync(ct);
            Add("bank", "tasks", "Sao kê chưa ghép", "Finance", false, bank);
        }

        if (reports && segment != FashionScope)
        {
            var debts = (await ReadOpenTuitionAsync(company, ids, ct)).Select(d =>
                new DashboardTodayRowDto(d.Id, d.Title, d.Detail, d.AtUtc, d.Amount));
            Add("overdue", "due", "Học phí quá hạn", "Debt", true, debts.Where(d => d.AtUtc < start));
            Add("due", "due", "Học phí trong 7 ngày", "Debt", true, debts.Where(d => d.AtUtc >= start && d.AtUtc < end));
            Add("undated", "due", "Chưa hẹn thu", "Debt", true, debts.Where(d => d.AtUtc == null));
        }

        if (reports)
        {
            var bills = _db.SupplierPayables.AsNoTracking().Where(p => p.CompanyId == company
                && p.DueDate < end && p.TotalAmount > p.PaidAmount && p.Status != "Cancelled");
            if (ids is not null)
                bills = bills.Where(p => p.BusinessUnitId.HasValue && ids.Contains(p.BusinessUnitId.Value));
            Add("bills", "due", "Phải trả NCC đến 7 ngày", "Finance", true,
                await bills.OrderBy(p => p.DueDate).Select(p => new DashboardTodayRowDto(
                    p.Id, p.Supplier.Name, p.BillNumber, p.DueDate, p.TotalAmount - p.PaidAmount, null)).ToListAsync(ct));
        }

        if (_currentUser.HasPermission(Permissions.PayrollViewAll))
        {
            var periods = _db.PayrollPeriods.AsNoTracking().Where(p => p.CompanyId == company
                && (p.Status == PayrollStatus.Reviewing || p.Status == PayrollStatus.Approved));
            if (ids is not null)
                periods = periods.Where(p => p.BusinessUnitId.HasValue && ids.Contains(p.BusinessUnitId.Value));
            var pending = await periods.OrderBy(p => p.EndDate).Select(p => new
                { p.Id, p.Name, p.StartDate, p.EndDate, p.Status, p.TotalNetAmount }).ToListAsync(ct);
            IEnumerable<DashboardTodayRowDto> Periods(PayrollStatus status) =>
                pending.Where(p => p.Status == status).Select(p => new DashboardTodayRowDto(
                    p.Id, p.Name, $"{p.StartDate:dd/MM/yyyy} – {p.EndDate:dd/MM/yyyy}", null, p.TotalNetAmount));
            Add("salary", "due", "Lương duyệt chưa trả", "Payroll", true, Periods(PayrollStatus.Approved));
            Add("review", "tasks", "Kỳ lương chờ duyệt", "Payroll", false, Periods(PayrollStatus.Reviewing));
        }

        if (segment != FashionScope && _currentUser.HasPermission(Permissions.CscaClassesView))
        {
            var local = now.AddHours(7);
            var date = DateOnly.FromDateTime(local);
            var time = local.TimeOfDay;
            // Npgsql maps legacy -infinity dates to DateOnly.MinValue. A missing date
            // cannot establish that a lesson has ended or be converted from UTC+7.
            var firstDatedDay = DateOnly.MinValue.AddDays(1);
            var dayLength = TimeSpan.FromDays(1);
            var lessons = _db.CscaLessonSessions.AsNoTracking().Where(s => s.Class.CompanyId == company
                && s.LessonDate >= firstDatedDay && s.StartTime >= TimeSpan.Zero && s.StartTime < dayLength
                && !s.Class.IsDeleted && s.Class.Status != "Cancelled" && s.Class.ClassType != "RECORDING"
                && s.Status != "Cancelled" && s.CancelledAt == null
                && (s.LessonDate < date || (s.LessonDate == date && s.EndTime <= time))
                && s.Class.Students.Any(st => st.PaymentStatus != PaymentStatus.Cancelled
                    && !s.Attendances.Any(a => a.StudentId == st.Id)));
            if (ids is not null)
                lessons = lessons.Where(s => s.Class.BusinessUnitId.HasValue && ids.Contains(s.Class.BusinessUnitId.Value));
            var missing = await lessons.OrderByDescending(s => s.LessonDate)
                .Select(s => new { s.Id, s.Class.Name, s.Class.Code, s.LessonDate, s.StartTime }).ToListAsync(ct);
            Add("lessons", "tasks", "Buổi thiếu điểm danh", "Classes", false, missing.Select(s =>
                new DashboardTodayRowDto(s.Id, s.Name, s.Code,
                    s.LessonDate.ToDateTime(TimeOnly.FromTimeSpan(s.StartTime), DateTimeKind.Utc).AddHours(-7))));
        }

        // Legacy dead letters are global to the MOLI connector, never expose them to another company.
        if (ids is null && _currentUser.HasPermission(Permissions.DeadLettersManage)
            && await _db.Companies.AnyAsync(c => c.Id == company && c.Code == "MOLI", ct))
        {
            Add("sync", "tasks", "Lỗi đồng bộ", "Sync", false, await _db.IntegrationDeadLetters.AsNoTracking()
                .Where(d => !d.Resolved).OrderBy(d => d.CreatedAt)
                .Select(d => new DashboardTodayRowDto(d.Id, d.SourceSystem, d.EntityType + " · " + d.SourceId,
                    d.CreatedAt, null, null)).ToListAsync(ct));
        }
        return Result<DashboardTodayDto>.Success(new(company, _currentUser.UserId, segment, now, groups));
    }

    private sealed record TuitionDue(Guid Id, string Title, string Detail, DateTime? AtUtc, decimal Amount, Guid ClassId);

    private async Task<List<TuitionDue>> ReadOpenTuitionAsync(Guid company, List<Guid>? ids, CancellationToken ct)
    {
        var students = _db.CscaClassStudents.AsNoTracking().Where(s => s.Class.CompanyId == company
            && !s.Class.IsDeleted && !s.Class.IsTrial && s.Class.Status != "Cancelled"
            && s.PaymentStatus != PaymentStatus.Cancelled);
        if (ids is not null)
            students = students.Where(s => s.Class.BusinessUnitId.HasValue && ids.Contains(s.Class.BusinessUnitId.Value));

        // Prefer the receivable after the first settlement. Legacy enrollments still hold their opening balance.
        var open = from s in students
            join r in _db.StudentReceivables.AsNoTracking().Where(x => x.CompanyId == company)
                on s.Id equals r.StudentId into matches
            from r in matches.DefaultIfEmpty()
            where r == null || r.Status != "Cancelled"
            let balance = r != null ? r.DueAmount - r.PaidAmount + r.RefundedAmount
                : s.Class.TuitionFee - s.DiscountAmount - (s.PaymentStatus == PaymentStatus.Refunded ? 0 : s.PaidAmount)
            where balance > 0
            let due = r == null ? s.DebtDueDate : r.DueDate
            orderby due, s.StudentName
            select new TuitionDue(s.Id, s.StudentName, s.Class.Code + " · " + s.Class.Name,
                due, balance, s.ClassId);
        return await open.ToListAsync(ct);
    }
}
