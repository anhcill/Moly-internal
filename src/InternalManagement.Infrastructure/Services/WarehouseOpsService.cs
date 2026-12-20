using System.Globalization;
using Microsoft.EntityFrameworkCore;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Fashion.DTOs;
using InternalManagement.Application.Features.Fashion.Services;
using InternalManagement.Domain.Entities.Fashion;
using InternalManagement.Domain.Entities.Finance;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Services;

public sealed partial class WarehouseOpsService : IWarehouseOpsService
{
    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public WarehouseOpsService(IApplicationDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    // ── Purchase Orders ──

    public async Task<Result<IReadOnlyList<PurchaseOrderDto>>> GetPurchaseOrdersAsync(
        string? status = null,
        Guid? supplierId = null,
        CancellationToken ct = default)
    {
        var companyId = await GetCompanyIdAsync(ct);
        if (companyId == Guid.Empty)
            return Result<IReadOnlyList<PurchaseOrderDto>>.Failure("Không xác định được doanh nghiệp hiện tại.");

        var query = _db.PurchaseOrders
            .AsNoTracking()
            .AsSplitQuery()
            .Include(po => po.Supplier)
            .Include(po => po.Warehouse)
            .Include(po => po.Items)
                .ThenInclude(i => i.ProductVariant)
                    .ThenInclude(v => v.Product)
            .Where(po => po.CompanyId == companyId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalizedStatus = status.Trim().ToLowerInvariant();
            query = query.Where(po => po.Status.ToLower() == normalizedStatus);
        }

        if (supplierId.HasValue && supplierId.Value != Guid.Empty)
            query = query.Where(po => po.SupplierId == supplierId.Value);

        var items = await query
            .OrderByDescending(po => po.OrderDate)
            .ThenByDescending(po => po.CreatedAt)
            .Take(200)
            .ToListAsync(ct);

        return Result<IReadOnlyList<PurchaseOrderDto>>.Success(items.Select(MapPurchaseOrder).ToList());
    }

    public async Task<Result<PurchaseOrderDto>> CreatePurchaseOrderAsync(
        CreatePurchaseOrderRequest req,
        CancellationToken ct = default)
    {
        var companyId = await GetCompanyIdAsync(ct);
        if (companyId == Guid.Empty)
            return Result<PurchaseOrderDto>.Failure("Không xác định được doanh nghiệp hiện tại.");

        if (req.Items is null || req.Items.Count == 0)
            return Result<PurchaseOrderDto>.Failure("Đơn đặt mua phải có ít nhất một mặt hàng.");

        if (req.Items.GroupBy(i => i.ProductVariantId).Any(g => g.Count() > 1))
            return Result<PurchaseOrderDto>.Failure("Mỗi biến thể SKU chỉ được xuất hiện một lần trong một đơn đặt mua.");

        var supplier = await _db.Suppliers
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == req.SupplierId && s.CompanyId == companyId, ct);
        if (supplier is null)
            return Result<PurchaseOrderDto>.Failure("Nhà cung cấp không tồn tại trong doanh nghiệp.");

        Warehouse? warehouse;
        if (req.WarehouseId.HasValue && req.WarehouseId.Value != Guid.Empty)
        {
            warehouse = await _db.Warehouses
                .AsNoTracking()
                .FirstOrDefaultAsync(w => w.Id == req.WarehouseId.Value && w.CompanyId == companyId && w.IsActive, ct);
            if (warehouse is null)
                return Result<PurchaseOrderDto>.Failure("Kho nhận hàng không tồn tại hoặc đã ngừng hoạt động.");
        }
        else
        {
            warehouse = await _db.Warehouses
                .AsNoTracking()
                .Where(w => w.CompanyId == companyId && w.IsActive)
                .OrderByDescending(w => w.IsDefault)
                .ThenBy(w => w.Code)
                .FirstOrDefaultAsync(ct);
            if (warehouse is null)
                return Result<PurchaseOrderDto>.Failure("Chưa có kho đang hoạt động để lập đơn đặt mua.");
        }

        var variantIds = req.Items.Select(i => i.ProductVariantId).Distinct().ToList();
        var variantsById = await _db.ProductVariants
            .AsNoTracking()
            .Include(v => v.Product)
            .Where(v => variantIds.Contains(v.Id)
                && v.Product.CompanyId == companyId
                && !v.Product.IsDeleted
                && v.IsActive)
            .ToDictionaryAsync(v => v.Id, ct);

        foreach (var itemReq in req.Items)
        {
            if (!variantsById.TryGetValue(itemReq.ProductVariantId, out var variant))
                return Result<PurchaseOrderDto>.Failure($"Biến thể sản phẩm {itemReq.ProductVariantId} không tồn tại hoặc đã ngừng kinh doanh.");
            if (itemReq.OrderedQuantity <= 0)
                return Result<PurchaseOrderDto>.Failure($"Số lượng đặt mua cho SKU {variant.Sku} phải lớn hơn 0.");
            if (itemReq.UnitPrice < 0m)
                return Result<PurchaseOrderDto>.Failure($"Đơn giá đặt mua cho SKU {variant.Sku} không được âm.");
        }

        var businessUnitId = warehouse.BusinessUnitId ?? supplier.BusinessUnitId ?? await GetFashionBusinessUnitIdAsync(companyId, ct);
        var now = DateTime.UtcNow;
        var actor = _currentUser.Username ?? "System";
        var orderNumber = await GenerateOrderNumberAsync(companyId, ct);

        var po = new PurchaseOrder
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            BusinessUnitId = businessUnitId,
            SupplierId = supplier.Id,
            WarehouseId = warehouse.Id,
            OrderNumber = orderNumber,
            OrderDate = now,
            ExpectedDate = NormalizeUtc(req.ExpectedDate),
            Status = "Draft",
            Notes = Truncate(req.Notes?.Trim(), 1000),
            CreatedAt = now,
            CreatedBy = actor,
            Items = new List<PurchaseOrderItem>()
        };

        decimal totalAmount = 0m;
        foreach (var itemReq in req.Items)
        {
            po.Items.Add(new PurchaseOrderItem
            {
                Id = Guid.NewGuid(),
                PurchaseOrderId = po.Id,
                ProductVariantId = itemReq.ProductVariantId,
                OrderedQuantity = itemReq.OrderedQuantity,
                ReceivedQuantity = 0,
                UnitPrice = itemReq.UnitPrice
            });
            totalAmount += itemReq.OrderedQuantity * itemReq.UnitPrice;
        }

        po.TotalAmount = totalAmount;

        _db.PurchaseOrders.Add(po);
        await _db.SaveChangesAsync(ct);

        var dto = new PurchaseOrderDto(
            po.Id,
            supplier.Id,
            supplier.Name,
            warehouse.Id,
            warehouse.Name,
            po.OrderNumber,
            po.OrderDate,
            po.ExpectedDate,
            po.Status,
            po.TotalAmount,
            po.ApprovedBy,
            po.ApprovedAt,
            po.Notes,
            po.CreatedAt,
            po.Items.Select(i =>
            {
                var v = variantsById[i.ProductVariantId];
                return new PurchaseOrderItemDto(
                    i.Id,
                    i.ProductVariantId,
                    v.Sku,
                    v.Product.Name,
                    v.Color,
                    v.Size,
                    i.OrderedQuantity,
                    i.ReceivedQuantity,
                    Math.Max(0, i.OrderedQuantity - i.ReceivedQuantity),
                    i.UnitPrice,
                    i.TotalPrice);
            }).ToList());

        return Result<PurchaseOrderDto>.Success(dto);
    }

    public async Task<Result<PurchaseOrderDto>> ApprovePurchaseOrderAsync(
        Guid id,
        CancellationToken ct = default)
    {
        var companyId = await GetCompanyIdAsync(ct);
        if (companyId == Guid.Empty)
            return Result<PurchaseOrderDto>.Failure("Không xác định được doanh nghiệp hiện tại.");

        var po = await _db.PurchaseOrders
            .Include(x => x.Supplier)
            .Include(x => x.Warehouse)
            .Include(x => x.Items)
                .ThenInclude(i => i.ProductVariant)
                    .ThenInclude(v => v.Product)
            .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);

        if (po is null)
            return Result<PurchaseOrderDto>.Failure("Không tìm thấy đơn đặt mua.");

        if (!string.Equals(po.Status, "Draft", StringComparison.OrdinalIgnoreCase))
            return Result<PurchaseOrderDto>.Failure($"Chỉ có thể duyệt đơn đặt mua ở trạng thái Draft (hiện tại: {po.Status}).");

        if (po.Items.Count == 0)
            return Result<PurchaseOrderDto>.Failure("Đơn đặt mua chưa có mặt hàng nào để duyệt.");

        var now = DateTime.UtcNow;
        var actor = _currentUser.Username ?? "System";

        po.Status = "Approved";
        po.ApprovedBy = Truncate(actor, 120);
        po.ApprovedAt = now;
        po.UpdatedAt = now;
        po.UpdatedBy = actor;

        await _db.SaveChangesAsync(ct);
        return Result<PurchaseOrderDto>.Success(MapPurchaseOrder(po));
    }

    public async Task<Result<ReceivePurchaseOrderResultDto>> ReceivePurchaseOrderAsync(
        Guid id,
        ReceivePurchaseOrderRequest req,
        CancellationToken ct = default)
    {
        var companyId = await GetCompanyIdAsync(ct);
        if (companyId == Guid.Empty)
            return Result<ReceivePurchaseOrderResultDto>.Failure("Không xác định được doanh nghiệp hiện tại.");

        if (req.Items is null || req.Items.Count == 0)
            return Result<ReceivePurchaseOrderResultDto>.Failure("Danh sách nhập kho phải có ít nhất một mặt hàng.");

        var po = await _db.PurchaseOrders
            .Include(x => x.Supplier)
            .Include(x => x.Warehouse)
            .Include(x => x.Items)
                .ThenInclude(i => i.ProductVariant)
                    .ThenInclude(v => v.Product)
            .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);

        if (po is null)
            return Result<ReceivePurchaseOrderResultDto>.Failure("Không tìm thấy đơn đặt mua.");

        if (!string.Equals(po.Status, "Approved", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(po.Status, "PartiallyReceived", StringComparison.OrdinalIgnoreCase))
        {
            return Result<ReceivePurchaseOrderResultDto>.Failure(
                $"Chỉ có thể nhập kho đơn đặt mua ở trạng thái Approved hoặc PartiallyReceived (hiện tại: {po.Status}).");
        }

        var validatedLines = new List<(PurchaseOrderItem PoItem, int ReceivedQty, decimal UnitPrice)>();
        var seenPoItemIds = new HashSet<Guid>();

        foreach (var itemReq in req.Items)
        {
            var poItem = itemReq.PurchaseOrderItemId.HasValue && itemReq.PurchaseOrderItemId.Value != Guid.Empty
                ? po.Items.FirstOrDefault(i => i.Id == itemReq.PurchaseOrderItemId.Value)
                : po.Items.FirstOrDefault(i => i.ProductVariantId == itemReq.ProductVariantId);

            if (poItem is null)
                return Result<ReceivePurchaseOrderResultDto>.Failure($"Biến thể {itemReq.ProductVariantId} không thuộc đơn đặt mua {po.OrderNumber}.");

            if (!seenPoItemIds.Add(poItem.Id))
                return Result<ReceivePurchaseOrderResultDto>.Failure($"Mặt hàng SKU {poItem.ProductVariant.Sku} bị trùng lặp trong cùng lần nhập kho.");

            if (itemReq.ReceivedQty <= 0)
                return Result<ReceivePurchaseOrderResultDto>.Failure($"Số lượng thực nhập cho SKU {poItem.ProductVariant.Sku} phải lớn hơn 0.");

            var remaining = poItem.OrderedQuantity - poItem.ReceivedQuantity;
            if (itemReq.ReceivedQty > remaining)
                return Result<ReceivePurchaseOrderResultDto>.Failure(
                    $"Số lượng thực nhập ({itemReq.ReceivedQty}) vượt quá số lượng còn lại ({remaining}) của SKU {poItem.ProductVariant.Sku}.");

            var unitPrice = itemReq.UnitPrice ?? poItem.UnitPrice;
            if (unitPrice < 0m)
                return Result<ReceivePurchaseOrderResultDto>.Failure($"Đơn giá nhập cho SKU {poItem.ProductVariant.Sku} không được âm.");

            validatedLines.Add((poItem, itemReq.ReceivedQty, unitPrice));
        }

        var businessUnitId = po.BusinessUnitId ?? po.Warehouse.BusinessUnitId ?? await GetFashionBusinessUnitIdAsync(companyId, ct);
        var now = DateTime.UtcNow;
        var actor = _currentUser.Username ?? "System";
        var receiptNumber = await GenerateReceiptNumberAsync(companyId, ct);

        var receipt = new PurchaseReceipt
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            BusinessUnitId = businessUnitId,
            WarehouseId = po.WarehouseId,
            SupplierId = po.SupplierId,
            ReceiptNumber = receiptNumber,
            Status = "Completed",
            ReceivedAt = now,
            Notes = Truncate(
                string.IsNullOrWhiteSpace(req.Notes)
                    ? $"Nhập kho theo đơn đặt mua {po.OrderNumber}"
                    : $"PO {po.OrderNumber}: {req.Notes.Trim()}",
                1000),
            CreatedAt = now,
            CreatedBy = actor,
            Items = new List<PurchaseReceiptItem>()
        };

        var receivedVariantIds = validatedLines.Select(x => x.PoItem.ProductVariantId).Distinct().ToList();
        var balancesByVariant = await _db.InventoryBalances
            .Where(b => b.CompanyId == companyId
                && b.WarehouseId == po.WarehouseId
                && receivedVariantIds.Contains(b.ProductVariantId))
            .ToDictionaryAsync(b => b.ProductVariantId, ct);

        decimal receivedTotal = 0m;

        foreach (var (poItem, receivedQty, unitPrice) in validatedLines)
        {
            receipt.Items.Add(new PurchaseReceiptItem
            {
                Id = Guid.NewGuid(),
                PurchaseReceiptId = receipt.Id,
                ProductVariantId = poItem.ProductVariantId,
                Quantity = receivedQty,
                UnitPrice = unitPrice
            });

            receivedTotal += receivedQty * unitPrice;

            var previousOnHand = 0;
            if (balancesByVariant.TryGetValue(poItem.ProductVariantId, out var balance))
            {
                previousOnHand = balance.OnHandQuantity;
                balance.OnHandQuantity += receivedQty;
                balance.LastUpdated = now;
            }
            else
            {
                balance = new InventoryBalance
                {
                    Id = Guid.NewGuid(),
                    CompanyId = companyId,
                    BusinessUnitId = businessUnitId,
                    WarehouseId = po.WarehouseId,
                    ProductVariantId = poItem.ProductVariantId,
                    OnHandQuantity = receivedQty,
                    ReservedQuantity = 0,
                    LastUpdated = now
                };
                _db.InventoryBalances.Add(balance);
                balancesByVariant[poItem.ProductVariantId] = balance;
            }

            if (previousOnHand <= 0)
            {
                poItem.ProductVariant.CostPrice = unitPrice;
            }
            else
            {
                var totalQtyAfter = previousOnHand + receivedQty;
                poItem.ProductVariant.CostPrice = Math.Round(
                    ((previousOnHand * poItem.ProductVariant.CostPrice) + (receivedQty * unitPrice)) / totalQtyAfter,
                    2,
                    MidpointRounding.AwayFromZero);
            }

            poItem.ProductVariant.CostStatus = CostStatus.Actual;
            poItem.ProductVariant.LastActualCostAt = now;

            _db.InventoryMovements.Add(new InventoryMovement
            {
                Id = Guid.NewGuid(),
                CompanyId = companyId,
                BusinessUnitId = businessUnitId,
                WarehouseId = po.WarehouseId,
                ProductVariantId = poItem.ProductVariantId,
                MovementType = InventoryMovementType.PurchaseReceipt,
                QuantityDelta = receivedQty,
                UnitCost = unitPrice,
                ReferenceType = "PurchaseReceipt",
                ReferenceId = receipt.Id,
                MovementDate = now,
                Notes = $"Nhập kho từ PO {po.OrderNumber} (Phiếu {receiptNumber})"
            });

            poItem.ReceivedQuantity += receivedQty;
        }

        receipt.TotalAmount = receivedTotal;
        _db.PurchaseReceipts.Add(receipt);

        var allReceived = po.Items.All(i => i.ReceivedQuantity >= i.OrderedQuantity);
        po.Status = allReceived ? "Received" : "PartiallyReceived";
        po.UpdatedAt = now;
        po.UpdatedBy = actor;

        var payableDueDate = NormalizeUtc(req.DueDate) ?? now.AddDays(30);
        var payableBillNumber = Truncate($"AP-{receiptNumber}", 64) ?? receiptNumber;
        var payable = new SupplierPayable
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            BusinessUnitId = businessUnitId,
            SupplierId = po.SupplierId,
            PurchaseReceiptId = receipt.Id,
            PurchaseOrderId = po.Id,
            BillNumber = payableBillNumber,
            BillDate = now,
            DueDate = payableDueDate,
            TotalAmount = receivedTotal,
            PaidAmount = 0m,
            Status = "Unpaid",
            Notes = Truncate($"Công nợ NCC tự động từ PO {po.OrderNumber} / Phiếu nhập {receiptNumber}", 1000),
            CreatedAt = now,
            CreatedBy = actor
        };
        _db.SupplierPayables.Add(payable);

        await _db.SaveChangesAsync(ct);

        return Result<ReceivePurchaseOrderResultDto>.Success(new ReceivePurchaseOrderResultDto(
            MapPurchaseOrder(po),
            receipt.Id,
            receipt.ReceiptNumber,
            payable.Id,
            payable.BillNumber,
            receivedTotal,
            receipt.ReceivedAt,
            payable.DueDate));
    }

    // ── Helpers ──

    private async Task<Guid> GetCompanyIdAsync(CancellationToken ct)
    {
        if (_currentUser.CompanyId.HasValue && _currentUser.CompanyId.Value != Guid.Empty)
            return _currentUser.CompanyId.Value;

        var company = await _db.Companies
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Code == "MOLI", ct);
        return company?.Id ?? Guid.Empty;
    }

    private async Task<Guid?> GetFashionBusinessUnitIdAsync(Guid companyId, CancellationToken ct)
    {
        var fashionBu = await _db.BusinessUnits
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.CompanyId == companyId && b.Code == "FASHION" && b.IsActive && !b.IsDeleted, ct);
        return fashionBu?.Id ?? _currentUser.BusinessUnitId;
    }

    private async Task<string> GenerateOrderNumberAsync(Guid companyId, CancellationToken ct)
    {
        var datePart = DateTime.UtcNow.AddHours(7).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var prefix = $"PO-{datePart}-";
        var count = await _db.PurchaseOrders
            .IgnoreQueryFilters()
            .CountAsync(x => x.CompanyId == companyId && x.OrderNumber.StartsWith(prefix), ct);
        var candidate = $"{prefix}{(count + 1):0000}";
        if (!await _db.PurchaseOrders.IgnoreQueryFilters().AnyAsync(x => x.CompanyId == companyId && x.OrderNumber == candidate, ct))
            return candidate;
        return $"{prefix}{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
    }

    private async Task<string> GenerateReceiptNumberAsync(Guid companyId, CancellationToken ct)
    {
        var datePart = DateTime.UtcNow.AddHours(7).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var prefix = $"PR-{datePart}-";
        var count = await _db.PurchaseReceipts
            .IgnoreQueryFilters()
            .CountAsync(x => x.CompanyId == companyId && x.ReceiptNumber.StartsWith(prefix), ct);
        var candidate = $"{prefix}{(count + 1):0000}";
        if (!await _db.PurchaseReceipts.IgnoreQueryFilters().AnyAsync(x => x.CompanyId == companyId && x.ReceiptNumber == candidate, ct))
            return candidate;
        return $"{prefix}{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
    }

    private async Task<string> GenerateTransferNumberAsync(Guid companyId, CancellationToken ct)
    {
        var datePart = DateTime.UtcNow.AddHours(7).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var prefix = $"ST-{datePart}-";
        var count = await _db.StockTransfers
            .IgnoreQueryFilters()
            .CountAsync(x => x.CompanyId == companyId && x.TransferNumber.StartsWith(prefix), ct);
        var candidate = $"{prefix}{(count + 1):0000}";
        if (!await _db.StockTransfers.IgnoreQueryFilters().AnyAsync(x => x.CompanyId == companyId && x.TransferNumber == candidate, ct))
            return candidate;
        return $"{prefix}{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
    }

    private async Task<string> GenerateStocktakeNumberAsync(Guid companyId, CancellationToken ct)
    {
        var datePart = DateTime.UtcNow.AddHours(7).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var prefix = $"KK-{datePart}-";
        var count = await _db.Stocktakes
            .IgnoreQueryFilters()
            .CountAsync(x => x.CompanyId == companyId && x.StocktakeNumber.StartsWith(prefix), ct);
        var candidate = $"{prefix}{(count + 1):0000}";
        if (!await _db.Stocktakes.IgnoreQueryFilters().AnyAsync(x => x.CompanyId == companyId && x.StocktakeNumber == candidate, ct))
            return candidate;
        return $"{prefix}{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
    }

    private static DateTime? NormalizeUtc(DateTime? dt)
    {
        if (!dt.HasValue) return null;
        return dt.Value.Kind switch
        {
            DateTimeKind.Utc => dt.Value,
            DateTimeKind.Local => dt.Value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt.Value, DateTimeKind.Utc)
        };
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private static PurchaseOrderDto MapPurchaseOrder(PurchaseOrder po) => new(
        po.Id,
        po.SupplierId,
        po.Supplier?.Name ?? string.Empty,
        po.WarehouseId,
        po.Warehouse?.Name ?? string.Empty,
        po.OrderNumber,
        po.OrderDate,
        po.ExpectedDate,
        po.Status,
        po.TotalAmount,
        po.ApprovedBy,
        po.ApprovedAt,
        po.Notes,
        po.CreatedAt,
        po.Items.Select(i => new PurchaseOrderItemDto(
            i.Id,
            i.ProductVariantId,
            i.ProductVariant?.Sku ?? string.Empty,
            i.ProductVariant?.Product?.Name ?? string.Empty,
            i.ProductVariant?.Color,
            i.ProductVariant?.Size,
            i.OrderedQuantity,
            i.ReceivedQuantity,
            Math.Max(0, i.OrderedQuantity - i.ReceivedQuantity),
            i.UnitPrice,
            i.TotalPrice)).ToList());

    private static StockTransferDto MapStockTransfer(StockTransfer t) => new(
        t.Id,
        t.TransferNumber,
        t.FromWarehouseId,
        t.FromWarehouse?.Name ?? string.Empty,
        t.ToWarehouseId,
        t.ToWarehouse?.Name ?? string.Empty,
        t.TransferDate,
        t.Status,
        t.Notes,
        t.Items.Sum(i => i.Quantity),
        t.CreatedAt,
        t.Items.Select(i => new StockTransferItemDto(
            i.Id,
            i.ProductVariantId,
            i.ProductVariant?.Sku ?? string.Empty,
            i.ProductVariant?.Product?.Name ?? string.Empty,
            i.ProductVariant?.Color,
            i.ProductVariant?.Size,
            i.Quantity)).ToList());

    private static StocktakeDto MapStocktake(Stocktake s) => new(
        s.Id,
        s.StocktakeNumber,
        s.WarehouseId,
        s.Warehouse?.Name ?? string.Empty,
        s.StocktakeDate,
        s.Status,
        s.TotalVarianceQuantity,
        s.Notes,
        s.CreatedAt,
        s.Items.Select(i => new StocktakeItemDto(
            i.Id,
            i.ProductVariantId,
            i.ProductVariant?.Sku ?? string.Empty,
            i.ProductVariant?.Product?.Name ?? string.Empty,
            i.ProductVariant?.Color,
            i.ProductVariant?.Size,
            i.SystemQuantity,
            i.CountedQuantity,
            i.VarianceQuantity,
            i.Note)).ToList());
}
