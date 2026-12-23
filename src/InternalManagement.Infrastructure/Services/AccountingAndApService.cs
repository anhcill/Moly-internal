using System.Globalization;
using Microsoft.EntityFrameworkCore;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Application.Features.Finance.Services;
using InternalManagement.Domain.Entities.Finance;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Services;

public sealed class AccountingAndApService : IAccountingService, ISupplierPayableService, IEInvoiceService
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly IEnumerable<IEInvoiceProvider> _eInvoiceProviders;

    private static readonly (string Code, string Name, string Type)[] DefaultTt133Accounts =
    [
        ("111", "Tiền mặt", "Asset"),
        ("112", "Tiền gửi ngân hàng", "Asset"),
        ("131", "Phải thu của khách hàng", "Asset"),
        ("152", "Nguyên liệu, vật liệu", "Asset"),
        ("156", "Hàng hóa", "Asset"),
        ("331", "Phải trả cho người bán", "Liability"),
        ("334", "Phải trả người lao động", "Liability"),
        ("511", "Doanh thu bán hàng và cung cấp dịch vụ", "Revenue"),
        ("632", "Giá vốn hàng bán", "Expense"),
        ("642", "Chi phí quản lý doanh nghiệp", "Expense")
    ];

    public AccountingAndApService(
        IApplicationDbContext context,
        ICurrentUserService currentUser,
        IEnumerable<IEInvoiceProvider> eInvoiceProviders)
    {
        _context = context;
        _currentUser = currentUser;
        _eInvoiceProviders = eInvoiceProviders;
    }

    // ── Double-Entry Accounting (TT133) ──

    public async Task EnsureDefaultChartOfAccountsAsync(Guid companyId, CancellationToken ct = default)
    {
        if (await StageDefaultAccountsAsync(companyId, ct))
            await _context.SaveChangesAsync(ct);
    }

    // Auto-posting must not flush other changes before the journal is complete.
    private async Task<bool> StageDefaultAccountsAsync(Guid companyId, CancellationToken ct)
    {
        var existingCodes = new HashSet<string>(
            await _context.ChartOfAccounts
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId)
                .Select(a => a.AccountCode)
                .ToListAsync(ct),
            StringComparer.OrdinalIgnoreCase);

        existingCodes.UnionWith(_context.ChartOfAccounts.Local.Where(a => a.CompanyId == companyId).Select(a => a.AccountCode));
        var added = false;
        foreach (var (code, name, type) in DefaultTt133Accounts)
        {
            if (existingCodes.Add(code))
            {
                _context.ChartOfAccounts.Add(new ChartOfAccount
                {
                    CompanyId = companyId,
                    AccountCode = code,
                    AccountName = name,
                    AccountType = type,
                    IsActive = true,
                    IsSystem = true,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = "system-tt133"
                });
                added = true;
            }
        }

        return added;
    }

    public async Task<Result<IReadOnlyList<ChartOfAccountDto>>> GetChartOfAccountsAsync(CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue) return Result<IReadOnlyList<ChartOfAccountDto>>.Failure("Không xác định được công ty.");

        await EnsureDefaultChartOfAccountsAsync(companyId.Value, ct);
        var items = await _context.ChartOfAccounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId.Value)
            .OrderBy(a => a.AccountCode)
            .Select(a => new ChartOfAccountDto(a.Id, a.AccountCode, a.AccountName, a.AccountType, a.ParentCode, a.IsActive, a.IsSystem))
            .ToListAsync(ct);

        return Result<IReadOnlyList<ChartOfAccountDto>>.Success(items);
    }

    public async Task<Result<ChartOfAccountDto>> CreateAccountAsync(CreateChartOfAccountRequest request, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue) return Result<ChartOfAccountDto>.Failure("Không xác định được công ty.");

        var code = request.AccountCode?.Trim() ?? string.Empty;
        var name = request.AccountName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
            return Result<ChartOfAccountDto>.Failure("Mã tài khoản và tên tài khoản là bắt buộc.");

        var exists = await _context.ChartOfAccounts.AnyAsync(a => a.CompanyId == companyId.Value && a.AccountCode == code, ct);
        if (exists)
            return Result<ChartOfAccountDto>.Failure($"Tài khoản kế toán '{code}' đã tồn tại.");

        var entity = new ChartOfAccount
        {
            CompanyId = companyId.Value,
            BusinessUnitId = _currentUser.BusinessUnitId,
            AccountCode = code,
            AccountName = name,
            AccountType = string.IsNullOrWhiteSpace(request.AccountType) ? "Expense" : request.AccountType.Trim(),
            ParentCode = string.IsNullOrWhiteSpace(request.ParentCode) ? null : request.ParentCode.Trim(),
            IsActive = true,
            IsSystem = false,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = _currentUser.Username ?? "System"
        };
        _context.ChartOfAccounts.Add(entity);
        await _context.SaveChangesAsync(ct);

        return Result<ChartOfAccountDto>.Success(new ChartOfAccountDto(
            entity.Id, entity.AccountCode, entity.AccountName, entity.AccountType, entity.ParentCode, entity.IsActive, entity.IsSystem));
    }

    public async Task<Result<PaginatedResult<JournalEntryDto>>> GetJournalEntriesAsync(
        DateTime? from = null,
        DateTime? to = null,
        string? referenceType = null,
        int pageIndex = 1,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue) return Result<PaginatedResult<JournalEntryDto>>.Failure("Không xác định được công ty.");

        pageIndex = Math.Max(1, pageIndex);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = _context.JournalEntries
            .AsNoTracking()
            .AsSplitQuery()
            .Include(j => j.Lines)
                .ThenInclude(l => l.Account)
            .Where(j => j.CompanyId == companyId.Value);

        if (from.HasValue) query = query.Where(j => j.EntryDate >= NormalizeUtc(from.Value));
        if (to.HasValue) query = query.Where(j => j.EntryDate <= NormalizeUtc(to.Value));
        if (!string.IsNullOrWhiteSpace(referenceType))
            query = query.Where(j => j.ReferenceType == referenceType.Trim());

        var total = await query.CountAsync(ct);
        var entries = await query
            .OrderByDescending(j => j.EntryDate)
            .ThenByDescending(j => j.CreatedAt)
            .Skip((pageIndex - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return Result<PaginatedResult<JournalEntryDto>>.Success(
            new PaginatedResult<JournalEntryDto>(entries.Select(MapJournal).ToList(), total, pageIndex, pageSize));
    }

    public async Task<Result<JournalEntryDto>> CreateManualJournalEntryAsync(CreateJournalEntryRequest request, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue) return Result<JournalEntryDto>.Failure("Không xác định được công ty.");

        var entryDateUtc = NormalizeUtc(request.EntryDate);
        var lockError = await CheckPeriodLockedAsync(companyId.Value, entryDateUtc, ct);
        if (lockError is not null)
            return Result<JournalEntryDto>.Failure(lockError);

        if (request.Lines is null || request.Lines.Count < 2)
            return Result<JournalEntryDto>.Failure("Bút toán kép phải có ít nhất 2 dòng Nợ / Có.");

        var totalDebit = request.Lines.Sum(l => Math.Max(0m, l.DebitAmount));
        var totalCredit = request.Lines.Sum(l => Math.Max(0m, l.CreditAmount));
        if (totalDebit <= 0m || totalDebit != totalCredit)
            return Result<JournalEntryDto>.Failure($"Bút toán không cân bằng: Tổng Nợ ({totalDebit:N0}) khác Tổng Có ({totalCredit:N0}).");

        await EnsureDefaultChartOfAccountsAsync(companyId.Value, ct);
        var accounts = await _context.ChartOfAccounts
            .Where(a => a.CompanyId == companyId.Value)
            .ToDictionaryAsync(a => a.AccountCode, StringComparer.OrdinalIgnoreCase, ct);

        var entry = new JournalEntry
        {
            CompanyId = companyId.Value,
            BusinessUnitId = _currentUser.BusinessUnitId,
            EntryNumber = await GenerateNextJournalNumberAsync(companyId.Value, ct),
            EntryDate = entryDateUtc,
            Description = string.IsNullOrWhiteSpace(request.Description) ? "Bút toán kế toán thủ công" : request.Description.Trim(),
            ReferenceType = string.IsNullOrWhiteSpace(request.ReferenceType) ? "Manual" : request.ReferenceType.Trim(),
            ReferenceId = request.ReferenceId,
            Status = "Posted",
            TotalDebit = totalDebit,
            TotalCredit = totalCredit,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = _currentUser.Username ?? "System"
        };

        foreach (var line in request.Lines)
        {
            var code = line.AccountCode?.Trim() ?? string.Empty;
            if (!accounts.TryGetValue(code, out var account))
                return Result<JournalEntryDto>.Failure($"Không tìm thấy tài khoản kế toán '{code}' trong hệ thống tài khoản.");

            entry.Lines.Add(new JournalLine
            {
                AccountId = account.Id,
                Account = account,
                AccountCode = account.AccountCode,
                Description = string.IsNullOrWhiteSpace(line.Description) ? entry.Description : line.Description.Trim(),
                DebitAmount = Math.Max(0m, line.DebitAmount),
                CreditAmount = Math.Max(0m, line.CreditAmount)
            });
        }

        _context.JournalEntries.Add(entry);
        await _context.SaveChangesAsync(ct);

        return Result<JournalEntryDto>.Success(MapJournal(entry));
    }

    public async Task<Result<JournalEntryDto>> PostAutoJournalForTransactionAsync(FinanceTransaction tx, CancellationToken ct = default)
    {
        if (tx.Amount <= 0m || tx.CompanyId == Guid.Empty)
            return Result<JournalEntryDto>.Failure("Giao dịch không hợp lệ để hạch toán.");

        var lockError = await CheckPeriodLockedAsync(tx.CompanyId, tx.TransactionDate, ct);
        if (lockError is not null)
            return Result<JournalEntryDto>.Failure(lockError);

        var matches = await _context.JournalEntries
            .Include(j => j.Lines).ThenInclude(l => l.Account)
            .Where(j => j.CompanyId == tx.CompanyId && j.ReferenceType == "FinanceTransaction" && j.ReferenceId == tx.Id)
            .Take(2).ToListAsync(ct);
        if (matches.Count > 1)
            return Result<JournalEntryDto>.Failure("Có nhiều bút toán cho cùng giao dịch. Cần đối soát trước khi sửa.");
        var existing = matches.SingleOrDefault();
        if (existing is not null)
        {
            var originalLock = await CheckPeriodLockedAsync(tx.CompanyId, existing.EntryDate, ct);
            if (originalLock is not null)
                return Result<JournalEntryDto>.Failure(originalLock);
            if (existing.Status != "Posted" || existing.Lines.Count != 2
                || existing.Lines.Count(l => l.DebitAmount > 0 && l.CreditAmount == 0) != 1
                || existing.Lines.Count(l => l.CreditAmount > 0 && l.DebitAmount == 0) != 1)
                return Result<JournalEntryDto>.Failure("Bút toán không thuộc mẫu tự động. Cần kiểm tra thủ công.");

            existing.EntryDate = NormalizeUtc(tx.TransactionDate);
            existing.BusinessUnitId = tx.BusinessUnitId;
            existing.Description = string.IsNullOrWhiteSpace(tx.Description) ? "Hạch toán tự động từ Sổ quỹ" : tx.Description.Trim();
            existing.TotalCredit = existing.TotalDebit = tx.Amount;
            foreach (var line in existing.Lines)
            {
                if (line.DebitAmount > 0) line.DebitAmount = tx.Amount;
                else line.CreditAmount = tx.Amount;
                line.Description = existing.Description;
            }
            return Result<JournalEntryDto>.Success(MapJournal(existing));
        }

        await StageDefaultAccountsAsync(tx.CompanyId, ct);
        await _context.ChartOfAccounts.Where(a => a.CompanyId == tx.CompanyId).LoadAsync(ct);
        var accounts = _context.ChartOfAccounts.Local.Where(a => a.CompanyId == tx.CompanyId)
            .ToDictionary(a => a.AccountCode, StringComparer.OrdinalIgnoreCase);

        string debitCode;
        string creditCode;
        if (tx.TransactionType == TransactionType.Income)
        {
            debitCode = "112";
            creditCode = "511";
        }
        else
        {
            var refType = tx.ReferenceType ?? string.Empty;
            if (refType.Contains("Payroll", StringComparison.OrdinalIgnoreCase) || refType.Contains("Teacher", StringComparison.OrdinalIgnoreCase))
                debitCode = "334";
            else if (refType.Contains("Purchase", StringComparison.OrdinalIgnoreCase))
                debitCode = "156";
            else if (refType.Contains("SupplierPayable", StringComparison.OrdinalIgnoreCase))
                debitCode = "331";
            else
                debitCode = "642";
            creditCode = "112";
        }

        if (!accounts.TryGetValue(debitCode, out var debitAcc) || !accounts.TryGetValue(creditCode, out var creditAcc))
            return Result<JournalEntryDto>.Failure("Thiếu tài khoản định khoản mặc định TT133.");

        var entry = new JournalEntry
        {
            CompanyId = tx.CompanyId,
            BusinessUnitId = tx.BusinessUnitId,
            EntryNumber = await GenerateNextJournalNumberAsync(tx.CompanyId, ct),
            EntryDate = NormalizeUtc(tx.TransactionDate),
            Description = string.IsNullOrWhiteSpace(tx.Description) ? "Hạch toán tự động từ Sổ quỹ" : tx.Description.Trim(),
            ReferenceType = "FinanceTransaction",
            ReferenceId = tx.Id,
            Status = "Posted",
            TotalDebit = tx.Amount,
            TotalCredit = tx.Amount,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = tx.CreatedBy ?? _currentUser.Username ?? "system-accounting"
        };

        entry.Lines.Add(new JournalLine
        {
            AccountId = debitAcc.Id,
            Account = debitAcc,
            AccountCode = debitAcc.AccountCode,
            Description = entry.Description,
            DebitAmount = tx.Amount,
            CreditAmount = 0m
        });
        entry.Lines.Add(new JournalLine
        {
            AccountId = creditAcc.Id,
            Account = creditAcc,
            AccountCode = creditAcc.AccountCode,
            Description = entry.Description,
            DebitAmount = 0m,
            CreditAmount = tx.Amount
        });

        _context.JournalEntries.Add(entry);
        return Result<JournalEntryDto>.Success(MapJournal(entry));
    }

    public async Task<Result<TrialBalanceDto>> GetTrialBalanceAsync(DateTime? from = null, DateTime? to = null, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue) return Result<TrialBalanceDto>.Failure("Không xác định được công ty.");

        await EnsureDefaultChartOfAccountsAsync(companyId.Value, ct);
        var accounts = await _context.ChartOfAccounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId.Value)
            .OrderBy(a => a.AccountCode)
            .ToListAsync(ct);

        var lineQuery = _context.JournalLines
            .AsNoTracking()
            .Include(l => l.JournalEntry)
            .Where(l => l.JournalEntry.CompanyId == companyId.Value && l.JournalEntry.Status == "Posted");

        if (from.HasValue) lineQuery = lineQuery.Where(l => l.JournalEntry.EntryDate >= NormalizeUtc(from.Value));
        if (to.HasValue) lineQuery = lineQuery.Where(l => l.JournalEntry.EntryDate <= NormalizeUtc(to.Value));

        var grouped = await lineQuery
            .GroupBy(l => l.AccountId)
            .Select(g => new
            {
                AccountId = g.Key,
                Debit = g.Sum(x => x.DebitAmount),
                Credit = g.Sum(x => x.CreditAmount)
            })
            .ToDictionaryAsync(x => x.AccountId, ct);

        var rows = new List<TrialBalanceRowDto>();
        foreach (var acc in accounts)
        {
            grouped.TryGetValue(acc.Id, out var sums);
            var totalDebit = sums?.Debit ?? 0m;
            var totalCredit = sums?.Credit ?? 0m;
            var diff = totalDebit - totalCredit;
            var endDebit = diff > 0 ? diff : 0m;
            var endCredit = diff < 0 ? -diff : 0m;

            rows.Add(new TrialBalanceRowDto(
                acc.AccountCode,
                acc.AccountName,
                acc.AccountType,
                totalDebit,
                totalCredit,
                endDebit,
                endCredit));
        }

        var grandDebit = rows.Sum(r => r.TotalDebit);
        var grandCredit = rows.Sum(r => r.TotalCredit);
        var grandEndDebit = rows.Sum(r => r.EndingDebit);
        var grandEndCredit = rows.Sum(r => r.EndingCredit);

        return Result<TrialBalanceDto>.Success(new TrialBalanceDto(
            from,
            to,
            grandDebit,
            grandCredit,
            grandEndDebit,
            grandEndCredit,
            grandDebit == grandCredit && grandEndDebit == grandEndCredit,
            rows));
    }

    public async Task<Result<PnlStatementDto>> GetPnlStatementAsync(int year, int? month = null, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue) return Result<PnlStatementDto>.Failure("Không xác định được công ty.");

        var activeYear = year is >= 2020 and <= 2100 ? year : DateTime.UtcNow.AddHours(7).Year;
        DateTime startUtc;
        DateTime endUtc;
        if (month is >= 1 and <= 12)
        {
            startUtc = new DateTime(activeYear, month.Value, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-7);
            endUtc = new DateTime(activeYear, month.Value, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1).AddHours(-7);
            var frozen = await _context.MonthlyClosings.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.Year == activeYear && x.Month == month
                    && x.BusinessUnitId == null && x.IsLocked && x.SnapshotJson != null)
                .Select(x => x.SnapshotJson).FirstOrDefaultAsync(ct);
            if (frozen != null)
                return Result<PnlStatementDto>.Success(System.Text.Json.JsonSerializer.Deserialize<MonthEndDto>(frozen)!.Pnl);
        }
        else
        {
            startUtc = new DateTime(activeYear, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-7);
            endUtc = new DateTime(activeYear + 1, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-7);
        }

        var grouped = await _context.JournalLines
            .AsNoTracking()
            .Where(l => l.JournalEntry.CompanyId == companyId.Value
                && l.JournalEntry.Status == "Posted"
                && l.JournalEntry.EntryDate >= startUtc
                && l.JournalEntry.EntryDate < endUtc
                && (l.AccountCode.StartsWith("511")
                    || l.AccountCode.StartsWith("632")
                    || l.AccountCode.StartsWith("642")))
            .GroupBy(l => l.AccountCode)
            .Select(g => new
            {
                AccountCode = g.Key,
                Debit = g.Sum(x => x.DebitAmount),
                Credit = g.Sum(x => x.CreditAmount)
            })
            .ToListAsync(ct);

        var revenue = grouped.Where(l => l.AccountCode.StartsWith("511", StringComparison.Ordinal)).Sum(l => l.Credit - l.Debit);
        var cogs = grouped.Where(l => l.AccountCode.StartsWith("632", StringComparison.Ordinal)).Sum(l => l.Debit - l.Credit);
        var opex = grouped.Where(l => l.AccountCode.StartsWith("642", StringComparison.Ordinal)).Sum(l => l.Debit - l.Credit);

        var grossProfit = revenue - cogs;
        var netProfit = grossProfit - opex;
        var grossMargin = revenue > 0 ? Math.Round(grossProfit * 100m / revenue, 1) : 0m;
        var netMargin = revenue > 0 ? Math.Round(netProfit * 100m / revenue, 1) : 0m;

        return Result<PnlStatementDto>.Success(new PnlStatementDto(
            activeYear, month, revenue, cogs, grossProfit, opex, netProfit, grossMargin, netMargin));
    }

    // ── Supplier Payables (AP Aging) ──

    public async Task<Result<SupplierPayablesSummaryDto>> GetSupplierPayablesAsync(
        Guid? supplierId = null,
        string? status = null,
        CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue) return Result<SupplierPayablesSummaryDto>.Failure("Không xác định được công ty.");

        var query = _context.SupplierPayables
            .AsNoTracking()
            .Include(p => p.Supplier)
            .Where(p => p.CompanyId == companyId.Value);

        if (supplierId.HasValue && supplierId.Value != Guid.Empty)
            query = query.Where(p => p.SupplierId == supplierId.Value);
        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(p => p.Status == status.Trim());

        var rows = await query.OrderBy(p => p.DueDate).Take(200).ToListAsync(ct);
        var vnToday = DateTime.UtcNow.AddHours(7).Date;

        var dtos = rows.Select(p => MapPayable(p, vnToday)).ToList();

        return Result<SupplierPayablesSummaryDto>.Success(new SupplierPayablesSummaryDto(
            TotalPayable: dtos.Sum(x => x.TotalAmount),
            TotalPaid: dtos.Sum(x => x.PaidAmount),
            TotalRemaining: dtos.Sum(x => x.RemainingAmount),
            NotDueAmount: dtos.Where(x => x.AgingBucket == "NotDue").Sum(x => x.RemainingAmount),
            Days1To30Amount: dtos.Where(x => x.AgingBucket == "1-30").Sum(x => x.RemainingAmount),
            Days31To60Amount: dtos.Where(x => x.AgingBucket == "31-60").Sum(x => x.RemainingAmount),
            Days61To90Amount: dtos.Where(x => x.AgingBucket == "61-90").Sum(x => x.RemainingAmount),
            Over90DaysAmount: dtos.Where(x => x.AgingBucket == "90+").Sum(x => x.RemainingAmount),
            Items: dtos));
    }

    public async Task<Result<SupplierPayableDto>> CreateSupplierPayableAsync(CreateSupplierPayableRequest request, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue) return Result<SupplierPayableDto>.Failure("Không xác định được công ty.");
        if (request.TotalAmount <= 0m) return Result<SupplierPayableDto>.Failure("Số tiền công nợ phải lớn hơn 0.");

        var supplier = await _context.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == request.SupplierId && s.CompanyId == companyId.Value, ct);
        if (supplier is null) return Result<SupplierPayableDto>.Failure("Không tìm thấy nhà cung cấp.");

        var billNo = string.IsNullOrWhiteSpace(request.BillNumber)
            ? $"AP-{DateTime.UtcNow.AddHours(7):yyMMdd}-{Random.Shared.Next(1000, 9999)}"
            : request.BillNumber.Trim().ToUpperInvariant();

        var payable = new SupplierPayable
        {
            CompanyId = companyId.Value,
            BusinessUnitId = _currentUser.BusinessUnitId,
            SupplierId = supplier.Id,
            PurchaseReceiptId = request.PurchaseReceiptId,
            PurchaseOrderId = request.PurchaseOrderId,
            BillNumber = billNo,
            BillDate = NormalizeUtc(request.BillDate),
            DueDate = NormalizeUtc(request.DueDate),
            TotalAmount = request.TotalAmount,
            PaidAmount = 0m,
            Status = "Unpaid",
            Notes = request.Notes?.Trim(),
            CreatedAt = DateTime.UtcNow,
            CreatedBy = _currentUser.Username ?? "System"
        };

        _context.SupplierPayables.Add(payable);
        await _context.SaveChangesAsync(ct);

        payable.Supplier = supplier;
        return Result<SupplierPayableDto>.Success(MapPayable(payable, DateTime.UtcNow.AddHours(7).Date));
    }

    public async Task<Result<SupplierPayableDto>> RecordPayablePaymentAsync(Guid id, RecordSupplierPaymentRequest request, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue) return Result<SupplierPayableDto>.Failure("Không xác định được công ty.");
        if (request.Amount <= 0m) return Result<SupplierPayableDto>.Failure("Số tiền thanh toán phải lớn hơn 0.");

        var payable = await _context.SupplierPayables
            .Include(p => p.Supplier)
            .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId.Value, ct);
        if (payable is null) return Result<SupplierPayableDto>.Failure("Không tìm thấy công nợ nhà cung cấp.");

        var remaining = payable.RemainingAmount;
        if (remaining <= 0m) return Result<SupplierPayableDto>.Failure("Khoản công nợ này đã thanh toán đủ.");

        var payAmount = Math.Min(request.Amount, remaining);
        var paidAtUtc = NormalizeUtc(request.PaidAt ?? DateTime.UtcNow);

        var lockError = await CheckPeriodLockedAsync(companyId.Value, paidAtUtc, ct);
        if (lockError is not null) return Result<SupplierPayableDto>.Failure(lockError);

        var paymentReference = string.IsNullOrWhiteSpace(request.PaymentReference)
            ? payable.PaymentReference : request.PaymentReference.Trim();
        var tx = new FinanceTransaction
        {
            CompanyId = companyId.Value,
            BusinessUnitId = payable.BusinessUnitId ?? _currentUser.BusinessUnitId,
            TransactionType = TransactionType.Expense,
            Amount = payAmount,
            TransactionDate = paidAtUtc,
            ReferenceType = "SupplierPayable",
            ReferenceId = payable.Id,
            Description = $"Thanh toán công nợ NCC {payable.Supplier.Name} ({payable.BillNumber})" +
                          (!string.IsNullOrWhiteSpace(paymentReference) ? $" · Ref: {paymentReference}" : string.Empty),
            CreatedAt = DateTime.UtcNow,
            CreatedBy = _currentUser.Username ?? "System"
        };
        var journal = await PostAutoJournalForTransactionAsync(tx, ct);
        if (!journal.Succeeded) return Result<SupplierPayableDto>.Failure(journal.Errors.First());
        _context.FinanceTransactions.Add(tx);
        payable.PaidAmount += payAmount;
        payable.Status = payable.PaidAmount >= payable.TotalAmount ? "Paid" : "Partial";
        payable.PaymentReference = paymentReference;
        payable.PaidAt = paidAtUtc;
        if (!string.IsNullOrWhiteSpace(request.Notes))
            payable.Notes = string.IsNullOrWhiteSpace(payable.Notes) ? request.Notes.Trim() : $"{payable.Notes} | {request.Notes.Trim()}";
        payable.UpdatedAt = DateTime.UtcNow;
        payable.UpdatedBy = _currentUser.Username ?? "System";

        await _context.SaveChangesAsync(ct);
        return Result<SupplierPayableDto>.Success(MapPayable(payable, DateTime.UtcNow.AddHours(7).Date));
    }

    // ── E-Invoice Adapter ──

    public async Task<Result<IReadOnlyList<EInvoiceDocumentDto>>> GetEInvoicesAsync(string? status = null, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue) return Result<IReadOnlyList<EInvoiceDocumentDto>>.Failure("Không xác định được công ty.");

        var query = _context.EInvoiceDocuments.AsNoTracking().Where(e => e.CompanyId == companyId.Value);
        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(e => e.Status == status.Trim());

        var list = await query.OrderByDescending(e => e.CreatedAt).Take(100).ToListAsync(ct);
        return Result<IReadOnlyList<EInvoiceDocumentDto>>.Success(list.Select(MapEInvoice).ToList());
    }

    public async Task<Result<EInvoiceDocumentDto>> CreateDraftAsync(CreateEInvoiceDraftRequest request, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue) return Result<EInvoiceDocumentDto>.Failure("Không xác định được công ty.");
        if (string.IsNullOrWhiteSpace(request.BuyerName)) return Result<EInvoiceDocumentDto>.Failure("Tên người mua không được để trống.");
        if (request.SubTotal <= 0m) return Result<EInvoiceDocumentDto>.Failure("Giá trị trước thuế phải lớn hơn 0.");

        var vatRate = Math.Clamp(request.VatRate, 0m, 20m);
        var vatAmount = Math.Round(request.SubTotal * vatRate / 100m, 0, MidpointRounding.AwayFromZero);

        var doc = new EInvoiceDocument
        {
            CompanyId = companyId.Value,
            BusinessUnitId = _currentUser.BusinessUnitId,
            ProviderName = string.IsNullOrWhiteSpace(request.ProviderName) ? "ViettelSInvoice" : request.ProviderName.Trim(),
            SourceEntityType = string.IsNullOrWhiteSpace(request.SourceEntityType) ? "Manual" : request.SourceEntityType.Trim(),
            SourceEntityId = request.SourceEntityId,
            InvoiceSerial = string.IsNullOrWhiteSpace(request.InvoiceSerial) ? "1C26TML" : request.InvoiceSerial.Trim().ToUpperInvariant(),
            InvoiceNo = string.Empty,
            BuyerName = request.BuyerName.Trim(),
            BuyerTaxCode = request.BuyerTaxCode?.Trim(),
            BuyerEmail = request.BuyerEmail?.Trim(),
            SubTotal = request.SubTotal,
            VatRate = vatRate,
            VatAmount = vatAmount,
            TotalAmount = request.SubTotal + vatAmount,
            Status = "Draft",
            CreatedAt = DateTime.UtcNow,
            CreatedBy = _currentUser.Username ?? "System"
        };

        _context.EInvoiceDocuments.Add(doc);
        await _context.SaveChangesAsync(ct);
        return Result<EInvoiceDocumentDto>.Success(MapEInvoice(doc));
    }

    public async Task<Result<EInvoiceDocumentDto>> IssueAsync(Guid id, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue) return Result<EInvoiceDocumentDto>.Failure("Không xác định được công ty.");

        var doc = await _context.EInvoiceDocuments.FirstOrDefaultAsync(e => e.Id == id && e.CompanyId == companyId.Value, ct);
        if (doc is null) return Result<EInvoiceDocumentDto>.Failure("Không tìm thấy hóa đơn điện tử.");
        if (doc.Status != "Draft") return Result<EInvoiceDocumentDto>.Failure("Chỉ hóa đơn ở trạng thái Nháp mới có thể phát hành.");

        var provider = _eInvoiceProviders.FirstOrDefault(p => p.ProviderName.Equals(doc.ProviderName, StringComparison.OrdinalIgnoreCase));
        if (provider is null) return Result<EInvoiceDocumentDto>.Failure("Chưa đăng ký nhà cung cấp hóa đơn điện tử.");

        var res = await provider.IssueAsync(doc, ct);
        if (!res.Succeeded) return Result<EInvoiceDocumentDto>.Failure(res.ErrorMessage ?? "Phát hành hóa đơn điện tử thất bại.");

        doc.InvoiceNo = res.InvoiceNo ?? doc.InvoiceNo;
        doc.LookupCode = res.LookupCode;
        doc.XmlUrl = res.XmlUrl;
        doc.PdfUrl = res.PdfUrl;
        doc.Status = "Issued";
        doc.IssuedAt = DateTime.UtcNow;
        doc.UpdatedAt = DateTime.UtcNow;
        doc.UpdatedBy = _currentUser.Username ?? "System";

        await _context.SaveChangesAsync(ct);
        return Result<EInvoiceDocumentDto>.Success(MapEInvoice(doc));
    }

    public async Task<Result<EInvoiceDocumentDto>> CancelAsync(Guid id, string reason, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue) return Result<EInvoiceDocumentDto>.Failure("Không xác định được công ty.");

        var doc = await _context.EInvoiceDocuments.FirstOrDefaultAsync(e => e.Id == id && e.CompanyId == companyId.Value, ct);
        if (doc is null) return Result<EInvoiceDocumentDto>.Failure("Không tìm thấy hóa đơn điện tử.");
        if (doc.Status == "Cancelled") return Result<EInvoiceDocumentDto>.Failure("Hóa đơn đã được hủy trước đó.");

        var provider = _eInvoiceProviders.FirstOrDefault(p => p.ProviderName.Equals(doc.ProviderName, StringComparison.OrdinalIgnoreCase));
        if (doc.Status == "Issued" && provider is null)
            return Result<EInvoiceDocumentDto>.Failure("Chưa đăng ký nhà cung cấp hóa đơn điện tử.");
        if (provider is not null && doc.Status == "Issued")
        {
            var res = await provider.CancelAsync(doc, reason, ct);
            if (!res.Succeeded) return Result<EInvoiceDocumentDto>.Failure(res.ErrorMessage ?? "Hủy hóa đơn trên cổng NCC thất bại.");
        }

        doc.Status = "Cancelled";
        doc.CancelledAt = DateTime.UtcNow;
        doc.CancelReason = string.IsNullOrWhiteSpace(reason) ? "Hủy theo yêu cầu kế toán" : reason.Trim();
        doc.UpdatedAt = DateTime.UtcNow;
        doc.UpdatedBy = _currentUser.Username ?? "System";

        await _context.SaveChangesAsync(ct);
        return Result<EInvoiceDocumentDto>.Success(MapEInvoice(doc));
    }

    // ── Helpers ──

    private async Task<string?> CheckPeriodLockedAsync(Guid companyId, DateTime entryDateUtc, CancellationToken ct)
    {
        var vnDate = entryDateUtc.AddHours(7);
        var isLocked = await _context.MonthlyClosings
            .AsNoTracking()
            .AnyAsync(c => c.CompanyId == companyId && c.Year == vnDate.Year && c.Month == vnDate.Month && c.IsLocked, ct);

        return isLocked
            ? $"Kỳ kế toán tháng {vnDate.Month:00}/{vnDate.Year} đã khóa sổ, không thể ghi hoặc sửa bút toán."
            : null;
    }

    private async Task<string> GenerateNextJournalNumberAsync(Guid companyId, CancellationToken ct)
    {
        var prefix = $"JE-{DateTime.UtcNow.AddHours(7):yyMM}-";
        var count = await _context.JournalEntries
            .IgnoreQueryFilters()
            .CountAsync(j => j.CompanyId == companyId && j.EntryNumber.StartsWith(prefix), ct);
        count += _context.JournalEntries.Local.Count(j => j.CompanyId == companyId && j.EntryNumber.StartsWith(prefix)
            && ((DbContext)_context).Entry(j).State == EntityState.Added);
        return $"{prefix}{(count + 1):0000}";
    }

    private static DateTime NormalizeUtc(DateTime dt) => dt.Kind switch
    {
        DateTimeKind.Utc => dt,
        DateTimeKind.Local => dt.ToUniversalTime(),
        _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
    };

    private static JournalEntryDto MapJournal(JournalEntry j) => new(
        j.Id,
        j.EntryNumber,
        j.EntryDate,
        j.Description,
        j.ReferenceType,
        j.ReferenceId,
        j.Status,
        j.TotalDebit,
        j.TotalCredit,
        j.CreatedAt,
        j.CreatedBy,
        j.Lines.Select(l => new JournalLineDto(
            l.Id,
            l.AccountId,
            l.AccountCode,
            l.Account?.AccountName ?? l.AccountCode,
            l.Description,
            l.DebitAmount,
            l.CreditAmount)).ToList());

    private static SupplierPayableDto MapPayable(SupplierPayable p, DateTime vnToday)
    {
        var remaining = p.RemainingAmount;
        var daysOverdue = remaining > 0m ? Math.Max(0, (vnToday - p.DueDate.AddHours(7).Date).Days) : 0;
        var bucket = remaining <= 0m ? "Paid"
            : daysOverdue <= 0 ? "NotDue"
            : daysOverdue <= 30 ? "1-30"
            : daysOverdue <= 60 ? "31-60"
            : daysOverdue <= 90 ? "61-90"
            : "90+";

        var displayStatus = remaining <= 0m ? "Paid" : (daysOverdue > 0 ? "Overdue" : p.Status);

        return new SupplierPayableDto(
            p.Id,
            p.SupplierId,
            p.Supplier?.Code ?? string.Empty,
            p.Supplier?.Name ?? string.Empty,
            p.Supplier?.BankAccounts,
            p.PurchaseReceiptId,
            p.PurchaseOrderId,
            p.BillNumber,
            p.BillDate,
            p.DueDate,
            p.TotalAmount,
            p.PaidAmount,
            remaining,
            displayStatus,
            daysOverdue,
            bucket,
            p.PaymentReference,
            p.PaidAt,
            p.Notes);
    }

    private static EInvoiceDocumentDto MapEInvoice(EInvoiceDocument e) => new(
        e.Id,
        e.ProviderName,
        e.SourceEntityType,
        e.SourceEntityId,
        e.InvoiceSerial,
        e.InvoiceNo,
        e.LookupCode,
        e.BuyerName,
        e.BuyerTaxCode,
        e.BuyerEmail,
        e.SubTotal,
        e.VatRate,
        e.VatAmount,
        e.TotalAmount,
        e.Status == "Issued" && e.LookupCode?.StartsWith("MLY", StringComparison.Ordinal) == true
            && e.ProviderName == "ViettelSInvoice" ? "Simulated" : e.Status,
        e.XmlUrl,
        e.PdfUrl,
        e.IssuedAt,
        e.CancelledAt,
        e.CancelReason,
        e.CreatedAt);
}
