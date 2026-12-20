using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Application.Features.Finance.Services;
using InternalManagement.Application.Features.MasterData.Services;
using InternalManagement.Domain.Entities.Documents;
using InternalManagement.Domain.Entities.Fashion;
using InternalManagement.Domain.Entities.Finance;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Services;

public sealed partial class FinanceLedgerService
{
    private async Task<Guid?> ResolveCompanyIdAsync(CancellationToken ct)
    {
        if (_currentUser?.CompanyId is { } currentCompanyId && currentCompanyId != Guid.Empty)
            return currentCompanyId;

        // Chỉ tự suy ra tenant khi database có đúng một công ty. Việc lấy công ty
        // đầu tiên khi có nhiều tenant có thể làm rò rỉ dữ liệu chéo công ty.
        var companyIds = await _db.Companies
            .AsNoTracking()
            .Select(x => x.Id)
            .Take(2)
            .ToListAsync(ct);
        return companyIds.Count == 1 ? companyIds[0] : null;
    }

    private static CashTotals SummarizeCashBuckets(IEnumerable<CashBucketRow> buckets)
    {
        decimal income = 0m;
        decimal expense = 0m;
        int count = 0;
        foreach (var bucket in buckets)
        {
            count += bucket.Count;
            if (bucket.TransactionType == TransactionType.Income)
                income += bucket.Total;
            else if (bucket.TransactionType == TransactionType.Expense)
                expense += bucket.Total;
        }

        return new CashTotals(income, expense, income - expense, count);
    }

    private static FinancialAreaSummaryDto CreateAreaSummary(
        string areaCode,
        string areaName,
        IReadOnlyList<string> businessUnitCodes,
        CashTotals cash,
        decimal confirmedProfit,
        decimal provisionalProfit,
        int confirmedSnapshotCount,
        int provisionalSnapshotCount,
        string profitSourceName)
    {
        var profitSnapshotCount = confirmedSnapshotCount + provisionalSnapshotCount;
        var hasProvisional = provisionalSnapshotCount > 0;
        var status = profitSnapshotCount == 0
            ? (Code: "NO_DATA", Name: "Chưa có dữ liệu lợi nhuận")
            : provisionalSnapshotCount == 0
                ? (Code: "ACTUAL", Name: "Đã chốt")
                : confirmedSnapshotCount == 0
                    ? (Code: "PROVISIONAL", Name: "Tạm tính")
                    : (Code: "MIXED", Name: "Một phần đã chốt, một phần tạm tính");

        return new FinancialAreaSummaryDto(
            areaCode,
            areaName,
            businessUnitCodes,
            cash.TotalIncome,
            cash.TotalExpense,
            cash.NetCashFlow,
            confirmedProfit + provisionalProfit,
            confirmedProfit,
            provisionalProfit,
            hasProvisional,
            status.Code,
            status.Name,
            profitSourceName,
            cash.TransactionCount,
            profitSnapshotCount);
    }

    private static FinancialAreaSummaryDto CreateCompanyTotal(
        IReadOnlyCollection<FinancialAreaSummaryDto> areas)
    {
        var confirmed = areas.Sum(x => x.ConfirmedProfit);
        var provisional = areas.Sum(x => x.ProvisionalProfit);
        var snapshotCount = areas.Sum(x => x.ProfitSnapshotCount);
        var hasProvisionalData = areas.Any(x => x.HasProvisionalData);
        var hasConfirmedData = areas.Any(x => x.ProfitDataStatus is "ACTUAL" or "MIXED");
        var cash = new CashTotals(
            areas.Sum(x => x.TotalIncome),
            areas.Sum(x => x.TotalExpense),
            areas.Sum(x => x.NetCashFlow),
            areas.Sum(x => x.CashTransactionCount));

        var total = CreateAreaSummary(
            "COMPANY_TOTAL",
            "Tổng toàn công ty",
            TechnologyEducationBusinessUnitCodes.Concat(FashionBusinessUnitCodes).ToArray(),
            cash,
            confirmed,
            provisional,
            hasConfirmedData ? 1 : 0,
            hasProvisionalData ? 1 : 0,
            "Tổng snapshot của hai mảng");
        return total with { ProfitSnapshotCount = snapshotCount };
    }

    private async Task<string?> ValidateBusinessUnitAsync(
        Guid companyId,
        Guid? businessUnitId,
        CancellationToken ct)
    {
        if (!businessUnitId.HasValue)
            return null;

        var exists = await _db.BusinessUnits.AnyAsync(
            x => x.CompanyId == companyId && x.Id == businessUnitId.Value, ct);
        return exists ? null : "Business Unit không thuộc công ty hiện tại.";
    }

    private async Task<Result<FinanceCategory?>> ValidateCategoryAsync(
        Guid companyId,
        Guid? categoryId,
        TransactionType transactionType,
        CancellationToken ct)
    {
        if (!categoryId.HasValue)
            return Result<FinanceCategory?>.Success(null);

        var category = await _db.FinanceCategories.FirstOrDefaultAsync(
            x => x.CompanyId == companyId && x.Id == categoryId.Value && x.IsActive, ct);
        if (category == null)
            return Result<FinanceCategory?>.Failure("Khoản mục thu/chi không tồn tại hoặc đã bị khóa.");
        if (category.Type != transactionType)
            return Result<FinanceCategory?>.Failure("Loại giao dịch không khớp với loại của khoản mục.");

        return Result<FinanceCategory?>.Success(category);
    }

    private async Task<FinanceTransaction?> FindIdempotentTransactionAsync(
        Guid companyId,
        string? referenceType,
        Guid? referenceId,
        TransactionType transactionType,
        CancellationToken ct)
    {
        if (referenceType == null || !referenceId.HasValue)
            return null;

        return await _db.FinanceTransactions
            .Include(x => x.Category)
            .FirstOrDefaultAsync(x => x.CompanyId == companyId
                && x.ReferenceType == referenceType
                && x.ReferenceId == referenceId.Value
                && x.TransactionType == transactionType, ct);
    }

    private async Task<List<FinanceTransactionDto>> ToTransactionDtosAsync(
        IReadOnlyList<FinanceTransaction> transactions,
        Guid companyId,
        CancellationToken ct)
    {
        if (transactions.Count == 0)
            return [];

        var refsByType = new Dictionary<string, HashSet<Guid>>(StringComparer.Ordinal);
        var cashIds = new HashSet<Guid>();
        foreach (var tx in transactions)
        {
            if (tx.ReferenceType is null || !tx.ReferenceId.HasValue)
                continue;

            var normalized = NormalizeReferenceType(tx.ReferenceType);
            if (!refsByType.TryGetValue(normalized, out var set))
            {
                set = [];
                refsByType[normalized] = set;
            }
            set.Add(tx.ReferenceId.Value);

            if (IsCashReference(tx.ReferenceType))
                cashIds.Add(tx.ReferenceId.Value);
        }

        if (refsByType.TryGetValue("CashAccount", out var caIds))
            cashIds.UnionWith(caIds);
        if (refsByType.TryGetValue("CashAccountAdjustment", out var caAdjIds))
            cashIds.UnionWith(caAdjIds);

        var cashAccounts = cashIds.Count == 0
            ? new Dictionary<Guid, CashAccountRef>()
            : await _db.CashAccounts.AsNoTracking()
                .Where(x => x.CompanyId == companyId && cashIds.Contains(x.Id))
                .Select(x => new CashAccountRef(x.Id, x.Code, x.Name))
                .ToDictionaryAsync(x => x.Id, ct);

        var titleLookup = new Dictionary<(string Type, Guid Id), string>();
        foreach (var (id, acc) in cashAccounts)
        {
            var title = $"{acc.Code} - {acc.Name}";
            titleLookup[("CashAccount", id)] = title;
            titleLookup[("CashAccountAdjustment", id)] = title;
        }

        await LoadBatchReferenceTitlesAsync(companyId, refsByType, titleLookup, ct);

        var items = new List<FinanceTransactionDto>(transactions.Count);
        foreach (var tx in transactions)
        {
            CashAccountRef? cashAccount = null;
            if (tx.ReferenceId.HasValue && IsCashReference(tx.ReferenceType))
                cashAccounts.TryGetValue(tx.ReferenceId.Value, out cashAccount);

            string? referenceTitle = null;
            if (tx.ReferenceType is not null && tx.ReferenceId.HasValue)
            {
                var normalized = NormalizeReferenceType(tx.ReferenceType);
                referenceTitle = titleLookup.TryGetValue((normalized, tx.ReferenceId.Value), out var resolved)
                    ? resolved
                    : FormatMissingReferenceTitle(normalized, tx.ReferenceId.Value);
            }

            items.Add(new FinanceTransactionDto(
                tx.Id,
                tx.CompanyId,
                tx.BusinessUnitId,
                tx.CategoryId,
                tx.Category?.Code,
                tx.Category?.Name,
                TypeCode(tx.TransactionType),
                TypeName(tx.TransactionType),
                tx.Amount,
                tx.TransactionDate,
                tx.ReferenceType,
                tx.ReferenceId,
                referenceTitle,
                cashAccount?.Id,
                cashAccount?.Code,
                cashAccount?.Name,
                tx.Description,
                tx.CreatedAt));
        }

        return items;
    }

    private async Task LoadBatchReferenceTitlesAsync(
        Guid companyId,
        Dictionary<string, HashSet<Guid>> refsByType,
        Dictionary<(string Type, Guid Id), string> titleLookup,
        CancellationToken ct)
    {
        if (refsByType.TryGetValue("SalesOrder", out var orderIds) && orderIds.Count > 0)
        {
            var ids = orderIds.ToList();
            var rows = await _db.SalesOrders.AsNoTracking()
                .Where(x => x.CompanyId == companyId && ids.Contains(x.Id))
                .Select(x => new { x.Id, x.OrderNumber })
                .ToListAsync(ct);
            foreach (var r in rows) titleLookup[("SalesOrder", r.Id)] = $"Đơn hàng {r.OrderNumber}";
        }

        if (refsByType.TryGetValue("Return", out var returnIds) && returnIds.Count > 0)
        {
            var ids = returnIds.ToList();
            var rows = await _db.Returns.AsNoTracking()
                .Where(x => x.CompanyId == companyId && ids.Contains(x.Id))
                .Select(x => new { x.Id, x.ReturnNumber })
                .ToListAsync(ct);
            foreach (var r in rows) titleLookup[("Return", r.Id)] = $"Phiếu trả hàng {r.ReturnNumber}";
        }

        if (refsByType.TryGetValue("SalesSettlement", out var settlementIds) && settlementIds.Count > 0)
        {
            var ids = settlementIds.ToList();
            var rows = await _db.SalesSettlements.AsNoTracking()
                .Where(x => x.CompanyId == companyId && ids.Contains(x.Id))
                .Select(x => new { x.Id, x.Kind, x.PaymentReference, OrderNumber = x.SalesOrder.OrderNumber })
                .ToListAsync(ct);
            foreach (var r in rows) titleLookup[("SalesSettlement", r.Id)] = $"{r.Kind} {r.PaymentReference} - đơn {r.OrderNumber}";
        }

        if (refsByType.TryGetValue("ProductionOrder", out var prodIds) && prodIds.Count > 0)
        {
            var ids = prodIds.ToList();
            var rows = await _db.ProductionOrders.AsNoTracking()
                .Where(x => x.CompanyId == companyId && ids.Contains(x.Id))
                .Select(x => new { x.Id, x.OrderNumber })
                .ToListAsync(ct);
            foreach (var r in rows) titleLookup[("ProductionOrder", r.Id)] = $"Lệnh sản xuất {r.OrderNumber}";
        }

        if (refsByType.TryGetValue("CscaClass", out var classIds) && classIds.Count > 0)
        {
            var ids = classIds.ToList();
            var rows = await _db.CscaClasses.AsNoTracking()
                .Where(x => x.CompanyId == companyId && ids.Contains(x.Id))
                .Select(x => new { x.Id, x.Code, x.Name })
                .ToListAsync(ct);
            foreach (var r in rows) titleLookup[("CscaClass", r.Id)] = $"{r.Code} - {r.Name}";
        }

        if (refsByType.TryGetValue("Payment", out var paymentIds) && paymentIds.Count > 0)
        {
            var ids = paymentIds.ToList();
            var rows = await _db.Payments.AsNoTracking()
                .Where(x => x.CompanyId == companyId && ids.Contains(x.Id))
                .Select(x => new { x.Id, x.SourcePaymentId, CustomerName = x.Customer.FullName })
                .ToListAsync(ct);
            foreach (var r in rows) titleLookup[("Payment", r.Id)] = $"Thanh toán {r.SourcePaymentId} - {r.CustomerName}";
        }

        if (refsByType.TryGetValue("InterviewCustomer", out var interviewIds) && interviewIds.Count > 0)
        {
            var ids = interviewIds.ToList();
            var rows = await _db.InterviewCustomers.AsNoTracking()
                .Where(x => x.CompanyId == companyId && ids.Contains(x.Id))
                .Select(x => new { x.Id, x.FullName, x.PackageName })
                .ToListAsync(ct);
            foreach (var r in rows) titleLookup[("InterviewCustomer", r.Id)] = $"{r.FullName} ({r.PackageName})";
        }

        if (refsByType.TryGetValue("PayrollPeriod", out var periodIds) && periodIds.Count > 0)
        {
            var ids = periodIds.ToList();
            var rows = await _db.PayrollPeriods.AsNoTracking()
                .Where(x => x.CompanyId == companyId && ids.Contains(x.Id))
                .Select(x => new { x.Id, x.Name })
                .ToListAsync(ct);
            foreach (var r in rows) titleLookup[("PayrollPeriod", r.Id)] = r.Name;
        }

        if (refsByType.TryGetValue("FinanceCategory", out var catIds) && catIds.Count > 0)
        {
            var ids = catIds.ToList();
            var rows = await _db.FinanceCategories.AsNoTracking()
                .Where(x => x.CompanyId == companyId && ids.Contains(x.Id))
                .Select(x => new { x.Id, x.Code, x.Name })
                .ToListAsync(ct);
            foreach (var r in rows) titleLookup[("FinanceCategory", r.Id)] = $"{r.Code} - {r.Name}";
        }
    }

    private static string FormatMissingReferenceTitle(string normalized, Guid referenceId) => normalized switch
    {
        "CashAccount" or "CashAccountAdjustment" => $"Tài khoản tiền {referenceId}",
        "SalesOrder" => $"Đơn hàng {referenceId}",
        "Return" => $"Phiếu trả hàng {referenceId}",
        "SalesSettlement" => $"Giao dịch Fashion {referenceId}",
        "ProductionOrder" => $"Lệnh sản xuất {referenceId}",
        "CscaClass" => $"Lớp CSCA {referenceId}",
        "Payment" => $"Thanh toán {referenceId}",
        "InterviewCustomer" => $"Khách Interview {referenceId}",
        "PayrollPeriod" => $"Kỳ lương {referenceId}",
        "FinanceCategory" => $"Khoản mục {referenceId}",
        _ => $"{normalized} - {referenceId}"
    };

    private async Task<FinanceTransactionDto> ToTransactionDtoAsync(
        FinanceTransaction transaction,
        CancellationToken ct)
    {
        var list = await ToTransactionDtosAsync([transaction], transaction.CompanyId, ct);
        return list[0];
    }

    private async Task<FinanceReferenceDto> ResolveReferenceInternalAsync(
        string referenceType,
        Guid referenceId,
        Guid companyId,
        CancellationToken ct)
    {
        var normalized = NormalizeReferenceType(referenceType);
        switch (normalized)
        {
            case "CashAccount":
            case "CashAccountAdjustment":
            {
                var account = await _db.CashAccounts.AsNoTracking().FirstOrDefaultAsync(
                    x => x.CompanyId == companyId && x.Id == referenceId, ct);
                return new FinanceReferenceDto(normalized, referenceId, account != null,
                    account == null ? $"Tài khoản tiền {referenceId}" : $"{account.Code} - {account.Name}");
            }
            case "SalesOrder":
            {
                var order = await _db.SalesOrders.AsNoTracking().FirstOrDefaultAsync(
                    x => x.CompanyId == companyId && x.Id == referenceId, ct);
                return new FinanceReferenceDto(normalized, referenceId, order != null,
                    order == null ? $"Đơn hàng {referenceId}" : $"Đơn hàng {order.OrderNumber}");
            }
            case "Return":
            {
                var item = await _db.Returns.AsNoTracking().FirstOrDefaultAsync(
                    x => x.CompanyId == companyId && x.Id == referenceId, ct);
                return new FinanceReferenceDto(normalized, referenceId, item != null,
                    item == null ? $"Phiếu trả hàng {referenceId}" : $"Phiếu trả hàng {item.ReturnNumber}");
            }
            case "SalesSettlement":
            {
                var settlement = await _db.SalesSettlements.AsNoTracking()
                    .Include(x => x.SalesOrder)
                    .FirstOrDefaultAsync(x => x.CompanyId == companyId && x.Id == referenceId, ct);
                return new FinanceReferenceDto(normalized, referenceId, settlement != null,
                    settlement == null
                        ? $"Giao dịch Fashion {referenceId}"
                        : $"{settlement.Kind} {settlement.PaymentReference} - đơn {settlement.SalesOrder.OrderNumber}");
            }
            case "ProductionOrder":
            {
                var order = await _db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(
                    x => x.CompanyId == companyId && x.Id == referenceId, ct);
                return new FinanceReferenceDto(normalized, referenceId, order != null,
                    order == null ? $"Lệnh sản xuất {referenceId}" : $"Lệnh sản xuất {order.OrderNumber}");
            }
            case "CscaClass":
            {
                var item = await _db.CscaClasses.AsNoTracking().FirstOrDefaultAsync(
                    x => x.CompanyId == companyId && x.Id == referenceId, ct);
                return new FinanceReferenceDto(normalized, referenceId, item != null,
                    item == null ? $"Lớp CSCA {referenceId}" : $"{item.Code} - {item.Name}");
            }
            case "Payment":
            {
                var payment = await _db.Payments.AsNoTracking()
                    .Include(x => x.Customer)
                    .FirstOrDefaultAsync(x => x.CompanyId == companyId && x.Id == referenceId, ct);
                return new FinanceReferenceDto(normalized, referenceId, payment != null,
                    payment == null
                        ? $"Thanh toán {referenceId}"
                        : $"Thanh toán {payment.SourcePaymentId} - {payment.Customer.FullName}");
            }
            case "InterviewCustomer":
            {
                var item = await _db.InterviewCustomers.AsNoTracking().FirstOrDefaultAsync(
                    x => x.CompanyId == companyId && x.Id == referenceId, ct);
                return new FinanceReferenceDto(normalized, referenceId, item != null,
                    item == null ? $"Khách Interview {referenceId}" : $"{item.FullName} ({item.PackageName})");
            }
            case "PayrollPeriod":
            {
                var item = await _db.PayrollPeriods.AsNoTracking().FirstOrDefaultAsync(
                    x => x.CompanyId == companyId && x.Id == referenceId, ct);
                return new FinanceReferenceDto(normalized, referenceId, item != null,
                    item == null ? $"Kỳ lương {referenceId}" : item.Name);
            }
            case "FinanceCategory":
            {
                var item = await _db.FinanceCategories.AsNoTracking().FirstOrDefaultAsync(
                    x => x.CompanyId == companyId && x.Id == referenceId, ct);
                return new FinanceReferenceDto(normalized, referenceId, item != null,
                    item == null ? $"Khoản mục {referenceId}" : $"{item.Code} - {item.Name}");
            }
            default:
                return new FinanceReferenceDto(normalized, referenceId, false, $"{normalized} - {referenceId}");
        }
    }

    private static FinanceCategoryDto ToCategoryDto(FinanceCategory category) => new(
        category.Id,
        category.CompanyId,
        category.BusinessUnitId,
        category.Code,
        category.Name,
        TypeCode(category.Type),
        TypeName(category.Type),
        category.IsActive);

    private static CashAccountDto ToCashAccountDto(CashAccount account) => new(
        account.Id,
        account.CompanyId,
        account.Code,
        account.Name,
        account.AccountNumber,
        account.BankName,
        account.CurrentBalance,
        account.CreatedAt);

    private static void ApplyCashDelta(CashAccount account, TransactionType type, decimal amount)
    {
        account.CurrentBalance += type == TransactionType.Income ? amount : -amount;
    }

    private static bool IsCashReference(string? referenceType) =>
        string.Equals(referenceType, "CashAccount", StringComparison.OrdinalIgnoreCase)
        || string.Equals(referenceType, "CashAccountAdjustment", StringComparison.OrdinalIgnoreCase);

    private static string TypeCode(TransactionType type) =>
        type == TransactionType.Income ? "Income" : "Expense";

    private static string TypeName(TransactionType type) =>
        type == TransactionType.Income ? "Thu" : "Chi";

    private static bool TryParseTransactionType(string? value, out TransactionType type)
    {
        type = TransactionType.Expense;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        switch (value.Trim().ToLowerInvariant())
        {
            case "income":
            case "thu":
            case "thu nhập":
            case "thu_nhap":
            case "1":
                type = TransactionType.Income;
                return true;
            case "expense":
            case "chi":
            case "chi phí":
            case "chi_phi":
            case "0":
                type = TransactionType.Expense;
                return true;
            default:
                return false;
        }
    }

    private static string NormalizeReferenceType(string value)
    {
        var normalized = value.Trim().Replace(" ", string.Empty).Replace("_", string.Empty);
        return normalized.ToLowerInvariant() switch
        {
            "cashaccount" => "CashAccount",
            "cashaccountadjustment" => "CashAccountAdjustment",
            "salesorder" => "SalesOrder",
            "return" => "Return",
            "salessettlement" => "SalesSettlement",
            "productionorder" => "ProductionOrder",
            "cscaclass" => "CscaClass",
            "payment" => "Payment",
            "interviewcustomer" => "InterviewCustomer",
            "payrollperiod" => "PayrollPeriod",
            "financecategory" => "FinanceCategory",
            _ => value.Trim()
        };
    }

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static DateTime NormalizeDate(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static DateRange NormalizeRange(DateTime? from, DateTime? to)
    {
        var fromValue = NormalizeDate(from ?? DateTime.UtcNow.Date.AddDays(-30));
        var rawTo = to ?? DateTime.UtcNow;
        // Query UI thường gửi ngày kết thúc ở 00:00. Xem đó là toàn bộ ngày để
        // giao dịch phát sinh buổi trưa/tối không bị mất khỏi báo cáo.
        if (to.HasValue && rawTo.TimeOfDay == TimeSpan.Zero && rawTo.Date < DateTime.MaxValue.Date)
            rawTo = rawTo.Date.AddDays(1).AddTicks(-1);
        var toValue = NormalizeDate(rawTo);
        return new DateRange(fromValue, toValue, toValue >= fromValue);
    }

    private static string GetCostStatusName(CostStatus status) => status switch
    {
        CostStatus.Actual => "Đã chốt",
        CostStatus.Standard => "Theo định mức",
        CostStatus.Estimated => "Tạm tính",
        CostStatus.Provisional => "Tạm thời",
        _ => status.ToString()
    };

    private static CostStatus GetRepresentativeCostStatus(IEnumerable<ProfitLine> lines)
    {
        var statuses = lines.Select(x => x.CostStatus).ToHashSet();
        if (statuses.Contains(CostStatus.Provisional))
            return CostStatus.Provisional;
        if (statuses.Contains(CostStatus.Estimated))
            return CostStatus.Estimated;
        if (statuses.Contains(CostStatus.Actual))
            return CostStatus.Actual;
        return CostStatus.Standard;
    }

    private sealed record DateRange(DateTime From, DateTime To, bool IsValid);

    private sealed record CashBucketRow(
        Guid? BusinessUnitId,
        TransactionType TransactionType,
        decimal Total,
        int Count);

    private sealed record CashAccountRef(Guid Id, string Code, string Name);

    private sealed record CashTotals(
        decimal TotalIncome,
        decimal TotalExpense,
        decimal NetCashFlow,
        int TransactionCount);

    private sealed record ProfitLine(
        Guid SnapshotId,
        Guid? BusinessUnitId,
        string BusinessUnitCode,
        string BusinessUnitName,
        string Channel,
        Guid? ProductId,
        string? ProductName,
        Guid ProductVariantId,
        string? Sku,
        string? Size,
        string? ProductionBatchCode,
        decimal GrossSales,
        decimal DiscountAmount,
        decimal RefundAmount,
        decimal NetSales,
        decimal Cogs,
        decimal PlatformFee,
        decimal AffiliateFee,
        decimal PaymentFee,
        decimal AdvertisingCost,
        decimal PackagingCost,
        decimal OtherSellingExpense,
        decimal ShippingSubsidy,
        decimal TaxAmount,
        decimal Profit,
        bool HasProvisionalCost,
        CostStatus CostStatus);
}
