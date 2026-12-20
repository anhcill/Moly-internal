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
    public async Task<Result<CashFlowReportDto>> GetCashFlowReportAsync(
        DateTime? from,
        DateTime? to,
        Guid? businessUnitId,
        CancellationToken ct)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        if (!companyId.HasValue)
            return Result<CashFlowReportDto>.Failure("Chưa xác định được công ty hiện tại.");

        var range = NormalizeRange(from, to);
        if (!range.IsValid)
            return Result<CashFlowReportDto>.Failure("Khoảng thời gian không hợp lệ.");

        var selectedBusinessUnitId = businessUnitId ?? _currentUser?.BusinessUnitId;
        var query = _db.FinanceTransactions
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId.Value
                && x.TransactionDate >= range.From
                && x.TransactionDate <= range.To);

        if (selectedBusinessUnitId.HasValue)
            query = query.Where(x => x.BusinessUnitId == selectedBusinessUnitId.Value);

        var aggregated = await query
            .GroupBy(x => new { x.TransactionDate.Date, x.TransactionType })
            .Select(g => new
            {
                g.Key.Date,
                g.Key.TransactionType,
                Total = g.Sum(x => x.Amount)
            })
            .ToListAsync(ct);

        var byDay = aggregated
            .GroupBy(x => x.Date)
            .Select(group =>
            {
                var income = group.Where(x => x.TransactionType == TransactionType.Income).Sum(x => x.Total);
                var expense = group.Where(x => x.TransactionType == TransactionType.Expense).Sum(x => x.Total);
                return new CashFlowDayDto(group.Key, income, expense, income - expense);
            })
            .OrderBy(x => x.Date)
            .ToList();

        var totalIncome = aggregated
            .Where(x => x.TransactionType == TransactionType.Income)
            .Sum(x => x.Total);
        var totalExpense = aggregated
            .Where(x => x.TransactionType == TransactionType.Expense)
            .Sum(x => x.Total);

        return Result<CashFlowReportDto>.Success(new CashFlowReportDto(
            range.From,
            range.To,
            totalIncome,
            totalExpense,
            totalIncome - totalExpense,
            byDay));
    }

    public async Task<Result<CompanyFinancialOverviewDto>> GetCompanyFinancialOverviewAsync(
        DateTime? from,
        DateTime? to,
        CancellationToken ct)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        if (!companyId.HasValue)
            return Result<CompanyFinancialOverviewDto>.Failure(
                "Chưa xác định được công ty hiện tại; không thể lập bảng tổng an toàn giữa các tenant.");

        var range = NormalizeRange(from, to);
        if (!range.IsValid)
            return Result<CompanyFinancialOverviewDto>.Failure("Khoảng thời gian không hợp lệ.");

        var recognizedCodes = TechnologyEducationBusinessUnitCodes
            .Concat(FashionBusinessUnitCodes)
            .ToArray();
        var businessUnits = await _db.BusinessUnits
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId.Value && recognizedCodes.Contains(x.Code.ToUpper()))
            .Select(x => new { x.Id, Code = x.Code.ToUpper() })
            .ToListAsync(ct);

        var technologyEducationIds = businessUnits
            .Where(x => TechnologyEducationBusinessUnitCodes.Contains(x.Code))
            .Select(x => x.Id)
            .ToHashSet();
        var fashionIds = businessUnits
            .Where(x => FashionBusinessUnitCodes.Contains(x.Code))
            .Select(x => x.Id)
            .ToHashSet();
        var recognizedIds = technologyEducationIds.Concat(fashionIds).ToHashSet();

        // FinanceTransaction là nguồn duy nhất cho thu, chi và dòng tiền.
        // Push aggregation to SQL instead of loading all transaction rows into memory.
        var cashBuckets = await _db.FinanceTransactions
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId.Value
                && x.TransactionDate >= range.From
                && x.TransactionDate <= range.To)
            .GroupBy(x => new { x.BusinessUnitId, x.TransactionType })
            .Select(g => new CashBucketRow(
                g.Key.BusinessUnitId,
                g.Key.TransactionType,
                g.Sum(x => x.Amount),
                g.Count()))
            .ToListAsync(ct);

        var technologyEducationCash = SummarizeCashBuckets(
            cashBuckets.Where(x => x.BusinessUnitId.HasValue
                && technologyEducationIds.Contains(x.BusinessUnitId.Value)));
        var fashionCash = SummarizeCashBuckets(
            cashBuckets.Where(x => x.BusinessUnitId.HasValue
                && fashionIds.Contains(x.BusinessUnitId.Value)));
        var unclassifiedCash = SummarizeCashBuckets(
            cashBuckets.Where(x => !x.BusinessUnitId.HasValue
                || !recognizedIds.Contains(x.BusinessUnitId.Value)));

        // ProfitAllocation là snapshot lợi nhuận của EDTECH/CSCA/INTERVIEW.
        // Chọn bản mới nhất cho mỗi chứng từ để dữ liệu lịch sử/trùng không bị cộng hai lần.
        var techBuIdList = technologyEducationIds.ToList();
        var technologyEducationAllocations = techBuIdList.Count == 0
            ? []
            : await _db.ProfitAllocations
                .AsNoTracking()
                .Where(x => x.CompanyId == companyId.Value
                    && x.BusinessUnitId.HasValue
                    && techBuIdList.Contains(x.BusinessUnitId.Value)
                    && x.AllocatedAt >= range.From
                    && x.AllocatedAt <= range.To)
                .Select(x => new
                {
                    x.Id,
                    x.BusinessUnitId,
                    x.ReferenceType,
                    x.ReferenceId,
                    x.AllocatedAt,
                    NetAmount = x.IncomeAmount - x.ExpenseAmount
                })
                .ToListAsync(ct);
        var latestAllocations = technologyEducationAllocations
            .GroupBy(x => new { x.BusinessUnitId, x.ReferenceType, x.ReferenceId })
            .Select(x => x.OrderByDescending(y => y.AllocatedAt).ThenByDescending(y => y.Id).First())
            .ToList();
        var technologyEducationConfirmedProfit = latestAllocations.Sum(x => x.NetAmount);

        // OrderCostSnapshot là nguồn duy nhất cho lợi nhuận Fashion. Một đơn có thể
        // được snapshot nhiều lần; chỉ snapshot mới nhất trong kỳ được sử dụng.
        var fashionBuIdList = fashionIds.ToList();
        var fashionSnapshots = fashionBuIdList.Count == 0
            ? []
            : await _db.OrderCostSnapshots
                .AsNoTracking()
                .Where(x => x.CompanyId == companyId.Value
                    && x.BusinessUnitId.HasValue
                    && fashionBuIdList.Contains(x.BusinessUnitId.Value)
                    && x.SnapshottedAt >= range.From
                    && x.SnapshottedAt <= range.To)
                .Select(x => new
                {
                    x.Id,
                    x.SalesOrderId,
                    x.SnapshottedAt,
                    x.CostStatus,
                    x.Profit
                })
                .ToListAsync(ct);
        var latestFashionSnapshots = fashionSnapshots
            .GroupBy(x => x.SalesOrderId)
            .Select(x => x.OrderByDescending(y => y.SnapshottedAt).ThenByDescending(y => y.Id).First())
            .ToList();
        var fashionConfirmedProfit = latestFashionSnapshots
            .Where(x => x.CostStatus == CostStatus.Actual)
            .Sum(x => x.Profit);
        var fashionProvisionalProfit = latestFashionSnapshots
            .Where(x => x.CostStatus != CostStatus.Actual)
            .Sum(x => x.Profit);

        var technologyEducation = CreateAreaSummary(
            TechnologyEducationAreaCode,
            "Công nghệ - Giáo dục",
            TechnologyEducationBusinessUnitCodes,
            technologyEducationCash,
            technologyEducationConfirmedProfit,
            0,
            latestAllocations.Count,
            0,
            "Phân bổ lợi nhuận EDTECH/CSCA/INTERVIEW");
        var fashion = CreateAreaSummary(
            FashionAreaCode,
            "Thời trang",
            FashionBusinessUnitCodes,
            fashionCash,
            fashionConfirmedProfit,
            fashionProvisionalProfit,
            latestFashionSnapshots.Count(x => x.CostStatus == CostStatus.Actual),
            latestFashionSnapshots.Count(x => x.CostStatus != CostStatus.Actual),
            "Snapshot giá vốn và lợi nhuận đơn hàng thời trang");
        var areas = new[] { technologyEducation, fashion };
        var companyTotal = CreateCompanyTotal(areas);

        return Result<CompanyFinancialOverviewDto>.Success(new CompanyFinancialOverviewDto(
            range.From,
            range.To,
            areas,
            companyTotal,
            new UnclassifiedCashFlowDto(
                unclassifiedCash.TotalIncome,
                unclassifiedCash.TotalExpense,
                unclassifiedCash.NetCashFlow,
                unclassifiedCash.TransactionCount),
            unclassifiedCash.TransactionCount > 0,
            "Thu/chi và dòng tiền ròng lấy duy nhất từ sổ giao dịch. Lợi nhuận lấy duy nhất từ snapshot nghiệp vụ mới nhất của mỗi chứng từ/đơn hàng; chỉ giá vốn Actual được xem là đã chốt."));
    }

    public async Task<Result<FinanceProfitReportDto>> GetProfitReportAsync(
        DateTime? from,
        DateTime? to,
        Guid? businessUnitId,
        string? channel,
        Guid? productId,
        Guid? productVariantId,
        string? size,
        string? productionBatchCode,
        CancellationToken ct)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        if (!companyId.HasValue)
            return Result<FinanceProfitReportDto>.Failure("Chưa xác định được công ty hiện tại.");

        var range = NormalizeRange(from, to);
        if (!range.IsValid)
            return Result<FinanceProfitReportDto>.Failure("Khoảng thời gian không hợp lệ.");

        var selectedBusinessUnitId = businessUnitId ?? _currentUser?.BusinessUnitId;
        var snapshotsQuery = _db.OrderCostSnapshots
            .AsNoTracking()
            .Include(x => x.Items)
                .ThenInclude(x => x.ProductVariant)
                    .ThenInclude(x => x.Product)
            .Where(x => x.CompanyId == companyId.Value
                && x.SnapshottedAt >= range.From
                && x.SnapshottedAt <= range.To);

        if (selectedBusinessUnitId.HasValue)
            snapshotsQuery = snapshotsQuery.Where(x => x.BusinessUnitId == selectedBusinessUnitId.Value);
        if (!string.IsNullOrWhiteSpace(channel))
        {
            var normalizedChannel = channel.Trim().ToUpperInvariant();
            snapshotsQuery = snapshotsQuery.Where(x => x.Channel != null && x.Channel.ToUpper() == normalizedChannel);
        }
        if (productVariantId.HasValue)
            snapshotsQuery = snapshotsQuery.Where(x => x.Items.Any(i => i.ProductVariantId == productVariantId.Value));
        if (productId.HasValue)
            snapshotsQuery = snapshotsQuery.Where(x => x.Items.Any(i => i.ProductVariant != null && i.ProductVariant.ProductId == productId.Value));
        if (!string.IsNullOrWhiteSpace(size))
        {
            var normalizedSize = size.Trim().ToUpperInvariant();
            snapshotsQuery = snapshotsQuery.Where(x => x.Items.Any(i => i.ProductVariant != null && i.ProductVariant.Size != null && i.ProductVariant.Size.ToUpper() == normalizedSize));
        }

        var snapshots = await snapshotsQuery.ToListAsync(ct);
        var variantIds = snapshots
            .SelectMany(x => x.Items)
            .Select(x => x.ProductVariantId)
            .Distinct()
            .ToList();

        var batches = await _db.ProductionOrderOutputs
            .AsNoTracking()
            .Where(x => x.ProductionOrder.CompanyId == companyId.Value
                && variantIds.Contains(x.ProductVariantId))
            .Select(x => new
            {
                x.ProductVariantId,
                BatchCode = x.ProductionOrder.OrderNumber,
                x.ProductionOrder.CreatedAt
            })
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync(ct);
        var batchByVariant = batches
            .GroupBy(x => x.ProductVariantId)
            .ToDictionary(x => x.Key, x => x.First().BatchCode);

        var businessUnitIds = snapshots
            .Where(x => x.BusinessUnitId.HasValue)
            .Select(x => x.BusinessUnitId!.Value)
            .Distinct()
            .ToList();
        var businessUnits = await _db.BusinessUnits
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId.Value && businessUnitIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, ct);

        var lines = new List<ProfitLine>();
        foreach (var snapshot in snapshots)
        {
            if (!string.IsNullOrWhiteSpace(channel)
                && !string.Equals(snapshot.Channel, channel.Trim(), StringComparison.OrdinalIgnoreCase))
                continue;

            var items = snapshot.Items.ToList();
            if (items.Count == 0)
                continue;

            var totalItemGross = items.Sum(x => Math.Max(0, x.Quantity) * x.UnitSellingPrice);
            foreach (var item in items)
            {
                var variant = item.ProductVariant;
                var itemGross = Math.Max(0, item.Quantity) * item.UnitSellingPrice;
                var ratio = totalItemGross > 0
                    ? itemGross / totalItemGross
                    : 1m / items.Count;
                var batchCode = batchByVariant.GetValueOrDefault(item.ProductVariantId);

                if (productVariantId.HasValue && item.ProductVariantId != productVariantId.Value)
                    continue;
                if (productId.HasValue && (variant == null || variant.ProductId != productId.Value))
                    continue;
                if (!string.IsNullOrWhiteSpace(size)
                    && !string.Equals(variant?.Size, size.Trim(), StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.IsNullOrWhiteSpace(productionBatchCode)
                    && !string.Equals(batchCode, productionBatchCode.Trim(), StringComparison.OrdinalIgnoreCase))
                    continue;

                var isProvisional = snapshot.CostStatus is CostStatus.Estimated or CostStatus.Provisional
                    || item.CostStatus is CostStatus.Estimated or CostStatus.Provisional;
                var costStatus = isProvisional
                    ? (snapshot.CostStatus is CostStatus.Estimated or CostStatus.Provisional
                        ? snapshot.CostStatus
                        : item.CostStatus)
                    : snapshot.CostStatus;
                var cogs = item.TotalCogs != 0
                    ? item.TotalCogs
                    : snapshot.ActualCogs * ratio;

                lines.Add(new ProfitLine(
                    snapshot.Id,
                    snapshot.BusinessUnitId,
                    businessUnits.GetValueOrDefault(snapshot.BusinessUnitId ?? Guid.Empty)?.Code ?? "CHUA_PHAN_BO",
                    businessUnits.GetValueOrDefault(snapshot.BusinessUnitId ?? Guid.Empty)?.Name ?? "Chưa phân bổ",
                    string.IsNullOrWhiteSpace(snapshot.Channel) ? "Khác" : snapshot.Channel,
                    variant?.ProductId,
                    variant?.Product?.Name,
                    item.ProductVariantId,
                    variant?.Sku,
                    variant?.Size,
                    batchCode,
                    snapshot.GrossAmount * ratio,
                    snapshot.DiscountAmount * ratio,
                    snapshot.RefundAmount * ratio,
                    snapshot.NetSalesAmount * ratio,
                    cogs,
                    snapshot.PlatformFee * ratio,
                    snapshot.AffiliateFee * ratio,
                    snapshot.PaymentFee * ratio,
                    snapshot.AdvertisingCost * ratio,
                    snapshot.PackagingCost * ratio,
                    snapshot.OtherSellingExpense * ratio,
                    snapshot.ShippingSubsidy * ratio,
                    snapshot.TaxAmount * ratio,
                    snapshot.Profit * ratio,
                    isProvisional,
                    costStatus));
            }
        }

        var reportItems = lines
            .GroupBy(x => new
            {
                x.BusinessUnitId,
                x.BusinessUnitCode,
                x.BusinessUnitName,
                x.Channel,
                x.ProductId,
                x.ProductName,
                x.ProductVariantId,
                x.Sku,
                x.Size,
                x.ProductionBatchCode
            })
            .Select(group => new FinanceProfitReportItemDto(
                group.Key.BusinessUnitId,
                group.Key.BusinessUnitCode,
                group.Key.BusinessUnitName,
                group.Key.Channel,
                group.Key.ProductId,
                group.Key.ProductName,
                group.Key.ProductVariantId,
                group.Key.Sku,
                group.Key.Size,
                group.Key.ProductionBatchCode,
                group.Select(x => x.SnapshotId).Distinct().Count(),
                group.Sum(x => x.GrossSales),
                group.Sum(x => x.DiscountAmount),
                group.Sum(x => x.RefundAmount),
                group.Sum(x => x.NetSales),
                group.Sum(x => x.Cogs),
                group.Sum(x => x.PlatformFee),
                group.Sum(x => x.AffiliateFee),
                group.Sum(x => x.PaymentFee),
                group.Sum(x => x.AdvertisingCost),
                group.Sum(x => x.PackagingCost),
                group.Sum(x => x.OtherSellingExpense),
                group.Sum(x => x.ShippingSubsidy),
                group.Sum(x => x.TaxAmount),
                group.Where(x => !x.HasProvisionalCost).Sum(x => x.Profit),
                group.Where(x => x.HasProvisionalCost).Sum(x => x.Profit),
                group.Any(x => x.HasProvisionalCost),
                GetRepresentativeCostStatus(group).ToString(),
                GetCostStatusName(GetRepresentativeCostStatus(group))))
            .OrderBy(x => x.BusinessUnitCode)
            .ThenBy(x => x.Channel)
            .ThenBy(x => x.ProductName)
            .ThenBy(x => x.Size)
            .ToList();

        return Result<FinanceProfitReportDto>.Success(new FinanceProfitReportDto(
            range.From,
            range.To,
            reportItems,
            reportItems.Sum(x => x.GrossSales),
            reportItems.Sum(x => x.NetSales),
            reportItems.Sum(x => x.Cogs),
            reportItems.Sum(x => x.ConfirmedProfit),
            reportItems.Sum(x => x.ProvisionalProfit),
            reportItems.Any(x => x.HasProvisionalCost)));
    }

    public async Task<Result<IReadOnlyList<FinanceAuditEntryDto>>> GetAuditTrailAsync(
        DateTime? from,
        DateTime? to,
        string? search,
        int take = 200,
        CancellationToken ct = default)
    {
        var companyId = await ResolveCompanyIdAsync(ct);
        if (!companyId.HasValue)
            return Result<IReadOnlyList<FinanceAuditEntryDto>>.Failure("Chưa xác định được công ty hiện tại.");

        DateTime? fromUtc = from.HasValue ? NormalizeDate(from.Value) : null;
        DateTime? toUtc = null;
        if (to.HasValue)
        {
            var rawTo = to.Value;
            if (rawTo.TimeOfDay == TimeSpan.Zero && rawTo.Date < DateTime.MaxValue.Date)
                rawTo = rawTo.Date.AddDays(1).AddTicks(-1);
            toUtc = NormalizeDate(rawTo);
        }

        if (fromUtc.HasValue && toUtc.HasValue && toUtc.Value < fromUtc.Value)
            return Result<IReadOnlyList<FinanceAuditEntryDto>>.Failure("Khoảng thời gian không hợp lệ.");

        var clampedTake = Math.Clamp(take, 1, 500);
        var hasSearch = !string.IsNullOrWhiteSpace(search);

        var txQuery = _db.FinanceTransactions
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId.Value
                && (x.ReferenceType == null
                    || (x.ReferenceType != nameof(TeacherPayment) && x.ReferenceType != nameof(TeacherAdvance))));
        if (fromUtc.HasValue)
            txQuery = txQuery.Where(x => x.TransactionDate >= fromUtc.Value);
        if (toUtc.HasValue)
            txQuery = txQuery.Where(x => x.TransactionDate <= toUtc.Value);

        var advanceQuery = _db.TeacherAdvances
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId.Value && x.Status != "Cancelled");
        if (fromUtc.HasValue)
            advanceQuery = advanceQuery.Where(x => x.IssuedAt >= fromUtc.Value);
        if (toUtc.HasValue)
            advanceQuery = advanceQuery.Where(x => x.IssuedAt <= toUtc.Value);

        var paymentQuery = _db.TeacherPayments
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId.Value);
        if (fromUtc.HasValue)
            paymentQuery = paymentQuery.Where(x => x.PaidAt >= fromUtc.Value);
        if (toUtc.HasValue)
            paymentQuery = paymentQuery.Where(x => x.PaidAt <= toUtc.Value);

        var txProjected = txQuery
            .OrderByDescending(x => x.TransactionDate)
            .ThenByDescending(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.TransactionDate,
                x.CreatedBy,
                x.TransactionType,
                x.Amount,
                x.Description,
                x.ReferenceType
            });
        var advanceProjected = advanceQuery
            .OrderByDescending(x => x.IssuedAt)
            .ThenByDescending(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.EmployeeId,
                x.IssuedAt,
                x.CreatedBy,
                x.Amount,
                x.Description
            });
        var paymentProjected = paymentQuery
            .OrderByDescending(x => x.PaidAt)
            .ThenByDescending(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.EmployeeId,
                x.PaidAt,
                x.CreatedBy,
                x.Amount,
                x.Description,
                x.FinanceTransactionId
            });

        var transactions = hasSearch
            ? await txProjected.ToListAsync(ct)
            : await txProjected.Take(clampedTake).ToListAsync(ct);
        var advances = hasSearch
            ? await advanceProjected.ToListAsync(ct)
            : await advanceProjected.Take(clampedTake).ToListAsync(ct);
        var payments = hasSearch
            ? await paymentProjected.ToListAsync(ct)
            : await paymentProjected.Take(clampedTake).ToListAsync(ct);

        var employeeIds = advances.Select(x => x.EmployeeId)
            .Concat(payments.Select(x => x.EmployeeId))
            .Distinct()
            .ToList();

        var employeeNames = employeeIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Employees
                .AsNoTracking()
                .Where(x => x.CompanyId == companyId.Value && employeeIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.FullName, ct);

        var postedTeacherTxIds = payments
            .Where(x => x.FinanceTransactionId.HasValue)
            .Select(x => x.FinanceTransactionId!.Value)
            .ToHashSet();

        var entries = new List<FinanceAuditEntryDto>(transactions.Count + advances.Count + payments.Count);

        foreach (var tx in transactions)
        {
            if (postedTeacherTxIds.Contains(tx.Id))
                continue;
            if (string.Equals(tx.ReferenceType, nameof(TeacherPayment), StringComparison.OrdinalIgnoreCase)
                || string.Equals(tx.ReferenceType, nameof(TeacherAdvance), StringComparison.OrdinalIgnoreCase))
                continue;

            var isIncome = tx.TransactionType == TransactionType.Income;
            entries.Add(new FinanceAuditEntryDto(
                tx.Id,
                tx.TransactionDate,
                FormatAuditActor(tx.CreatedBy),
                isIncome ? "Income" : "Expense",
                isIncome ? "Phiếu Thu" : "Phiếu Chi",
                isIncome ? "Inflow" : "Outflow",
                tx.Amount,
                tx.Description,
                string.IsNullOrWhiteSpace(tx.ReferenceType) ? "Sổ quỹ" : tx.ReferenceType.Trim()));
        }

        foreach (var adv in advances)
        {
            var employeeName = employeeNames.TryGetValue(adv.EmployeeId, out var name) && !string.IsNullOrWhiteSpace(name)
                ? name
                : "Tạm ứng GV";

            entries.Add(new FinanceAuditEntryDto(
                adv.Id,
                adv.IssuedAt,
                FormatAuditActor(adv.CreatedBy),
                nameof(TeacherAdvance),
                "Ứng lương GV",
                "Outflow",
                adv.Amount,
                adv.Description,
                employeeName));
        }

        foreach (var pay in payments)
        {
            var employeeName = employeeNames.TryGetValue(pay.EmployeeId, out var name) && !string.IsNullOrWhiteSpace(name)
                ? name
                : "Thanh toán GV";

            entries.Add(new FinanceAuditEntryDto(
                pay.Id,
                pay.PaidAt,
                FormatAuditActor(pay.CreatedBy),
                nameof(TeacherPayment),
                "Chuyển lương GV",
                "Outflow",
                pay.Amount,
                pay.Description,
                employeeName));
        }

        IEnumerable<FinanceAuditEntryDto> filtered = entries;
        if (!string.IsNullOrWhiteSpace(search))
        {
            var keyword = search.Trim();
            filtered = filtered.Where(e =>
                e.Actor.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || e.ActionLabel.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || e.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || e.ReferenceLabel.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        var result = filtered
            .OrderByDescending(e => e.OccurredAt)
            .ThenByDescending(e => e.Id)
            .Take(clampedTake)
            .ToList();

        return Result<IReadOnlyList<FinanceAuditEntryDto>>.Success(result);
    }

    private static string FormatAuditActor(string? createdBy) =>
        string.IsNullOrWhiteSpace(createdBy) ? "Hệ thống" : createdBy.Trim();

}
