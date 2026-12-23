using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Dashboard.DTOs;
using InternalManagement.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace InternalManagement.Infrastructure.Services;

public sealed partial class DashboardSummaryService
{
    public async Task<Result<CashForecastDto>> ForecastAsync(CashForecastRequest request, CancellationToken ct = default)
    {
        if (_currentUser.CompanyId is not Guid company || company == Guid.Empty
            || !_currentUser.HasPermission(Permissions.FinanceReportsView))
            return Result<CashForecastDto>.Failure("Không có quyền xem dự báo.");
        const decimal limit = 9_000_000_000_000_000m;
        if (request.Scope is not (CompanyScope or EducationScope or FashionScope) || request.Threshold < 0
            || request.Threshold > limit || request.OpeningBalance > limit || request.OpeningBalance < -limit)
            return Result<CashForecastDto>.Failure("Phạm vi hoặc số tiền không hợp lệ.");

        var now = _clock.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now.AddHours(7));
        var end = today.AddDays(30);
        var cutoff = now.AddHours(7).Date.AddDays(30).AddHours(-7);
        if (request.PayrollDate < today || request.PayrollDate >= end)
            return Result<CashForecastDto>.Failure("Ngày giả định trả lương phải nằm trong 30 ngày tới.");

        var units = await _db.BusinessUnits.AsNoTracking()
            .Where(b => b.CompanyId == company && !b.IsDeleted && b.IsActive)
            .Select(b => new BusinessUnitMeta(b.Id, b.Code.ToUpper())).ToListAsync(ct);
        var ids = ResolveScopedBusinessUnitIds(units, request.Scope);
        var notices = new List<string>();
        var opening = request.OpeningBalance;
        if (opening == null && ids == null && _currentUser.HasPermission(Permissions.FinanceTransactionsView))
        {
            var amounts = await _db.CashAccounts.AsNoTracking().Where(x => x.CompanyId == company)
                .Select(x => x.CurrentBalance).ToListAsync(ct);
            if (amounts.Count > 0) opening = amounts.Sum();
        }
        if (opening == null) notices.Add("Chưa có số dư quỹ cho phạm vi này. Nhập số dư giả định để xem hai kịch bản.");

        var entries = new List<ForecastItem>();
        static DateOnly Local(DateTime value) => DateOnly.FromDateTime(value.AddHours(7));
        if (request.Scope != FashionScope)
        {
            foreach (var debt in await ReadOpenTuitionAsync(company, ids, ct))
                if (debt.AtUtc == null || debt.AtUtc < cutoff)
                    entries.Add(new(debt.Id, "tuition", debt.Title, debt.Detail, debt.Amount,
                        debt.AtUtc is DateTime due ? Local(due) : null, debt.ClassId));
        }

        var bills = _db.SupplierPayables.AsNoTracking().Where(b => b.CompanyId == company && b.DueDate < cutoff
            && b.TotalAmount > b.PaidAmount && b.Status != "Paid" && b.Status != "Cancelled");
        var plans = _db.PlannedCashMovements.AsNoTracking().Where(p => p.CompanyId == company && p.Status == "Planned"
            && p.SettledTransactionId == null && p.SettledAt == null && p.Amount > 0 && p.PlannedDate < cutoff
            && (p.TransactionType == TransactionType.Income || p.TransactionType == TransactionType.Expense));
        if (ids != null)
        {
            bills = bills.Where(b => b.BusinessUnitId.HasValue && ids.Contains(b.BusinessUnitId.Value));
            plans = plans.Where(p => p.BusinessUnitId.HasValue && ids.Contains(p.BusinessUnitId.Value));
        }
        foreach (var b in await bills.Select(b => new { b.Id, b.BillNumber, b.Supplier.Name,
                     b.TotalAmount, b.PaidAmount, b.DueDate }).ToListAsync(ct))
            entries.Add(new(b.Id, "supplier", b.Name, b.BillNumber, b.PaidAmount - b.TotalAmount, Local(b.DueDate)));
        foreach (var p in await plans.ToListAsync(ct))
            entries.Add(new(p.Id, "plan", p.Title, "Kế hoạch", p.TransactionType == TransactionType.Income
                ? p.Amount : -p.Amount, Local(p.PlannedDate)));

        if (_currentUser.HasPermission(Permissions.PayrollViewAll))
        {
            var periods = _db.PayrollPeriods.AsNoTracking().Where(p => p.CompanyId == company
                && p.Status == PayrollStatus.Approved && p.TotalNetAmount > 0);
            if (ids != null)
                periods = periods.Where(p => p.BusinessUnitId.HasValue && ids.Contains(p.BusinessUnitId.Value));
            foreach (var period in await periods.Select(p => new { p.Id, p.Name, p.TotalNetAmount }).ToListAsync(ct))
                entries.Add(new(period.Id, "payroll", period.Name, request.PayrollDate == null
                    ? "Lương đã duyệt" : "Ngày chi giả định", -period.TotalNetAmount, request.PayrollDate));
        }
        else notices.Add("Thiếu quyền xem lương. Dự báo chưa gồm các kỳ lương.");

        // Overdue obligations are immediately payable. Overdue receipts need a new collection date.
        var scheduled = entries.ToLookup(e => e.DueDate < today ? (e.Amount < 0 ? (DateOnly?)today : null) : e.DueDate);
        var days = new List<ForecastDay>(30);
        decimal? conservative = opening, expected = opening;
        for (var date = today; date < end; date = date.AddDays(1))
        {
            var items = scheduled[date].OrderBy(i => i.Amount).ThenBy(i => i.Id).ToArray();
            var income = items.Where(i => i.Amount > 0).Sum(i => i.Amount);
            var expense = -items.Where(i => i.Amount < 0).Sum(i => i.Amount);
            conservative -= expense;
            expected += income - expense;
            days.Add(new(date, income, expense, conservative, expected, items));
        }
        return Result<CashForecastDto>.Success(new(request.Scope, now, opening, request.OpeningBalance.HasValue,
            request.Threshold, days.FirstOrDefault(d => d.Expected < request.Threshold)?.Date,
            days.FirstOrDefault(d => d.Conservative < request.Threshold)?.Date, days,
            scheduled[null].OrderBy(i => i.DueDate).ThenBy(i => i.Id).ToArray(), notices));
    }
}
