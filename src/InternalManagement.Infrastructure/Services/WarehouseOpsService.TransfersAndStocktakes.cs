using Microsoft.EntityFrameworkCore;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Fashion.DTOs;
using InternalManagement.Domain.Entities.Fashion;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Services;

public sealed partial class WarehouseOpsService
{
    // ── Stock Transfers ──

    public async Task<Result<IReadOnlyList<StockTransferDto>>> GetStockTransfersAsync(
        CancellationToken ct = default)
    {
        var companyId = await GetCompanyIdAsync(ct);
        if (companyId == Guid.Empty)
            return Result<IReadOnlyList<StockTransferDto>>.Failure("Không xác định được doanh nghiệp hiện tại.");

        var transfers = await _db.StockTransfers
            .AsNoTracking()
            .AsSplitQuery()
            .Include(t => t.FromWarehouse)
            .Include(t => t.ToWarehouse)
            .Include(t => t.Items)
                .ThenInclude(i => i.ProductVariant)
                    .ThenInclude(v => v.Product)
            .Where(t => t.CompanyId == companyId)
            .OrderByDescending(t => t.TransferDate)
            .ThenByDescending(t => t.CreatedAt)
            .Take(200)
            .ToListAsync(ct);

        return Result<IReadOnlyList<StockTransferDto>>.Success(transfers.Select(MapStockTransfer).ToList());
    }

    public async Task<Result<StockTransferDto>> CreateStockTransferAsync(
        CreateStockTransferRequest req,
        CancellationToken ct = default)
    {
        var companyId = await GetCompanyIdAsync(ct);
        if (companyId == Guid.Empty)
            return Result<StockTransferDto>.Failure("Không xác định được doanh nghiệp hiện tại.");

        if (req.FromWarehouseId == Guid.Empty || req.ToWarehouseId == Guid.Empty)
            return Result<StockTransferDto>.Failure("Vui lòng chọn cả kho xuất và kho nhận.");

        if (req.FromWarehouseId == req.ToWarehouseId)
            return Result<StockTransferDto>.Failure("Kho xuất và kho nhận không được trùng nhau.");

        if (req.Items is null || req.Items.Count == 0)
            return Result<StockTransferDto>.Failure("Phiếu chuyển kho phải có ít nhất một mặt hàng.");

        if (req.Items.GroupBy(i => i.ProductVariantId).Any(g => g.Count() > 1))
            return Result<StockTransferDto>.Failure("Mỗi biến thể SKU chỉ được xuất hiện một lần trong một phiếu chuyển kho.");

        var fromWarehouse = await _db.Warehouses
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == req.FromWarehouseId && w.CompanyId == companyId && w.IsActive, ct);
        if (fromWarehouse is null)
            return Result<StockTransferDto>.Failure("Kho xuất không tồn tại hoặc đã ngừng hoạt động.");

        var toWarehouse = await _db.Warehouses
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == req.ToWarehouseId && w.CompanyId == companyId && w.IsActive, ct);
        if (toWarehouse is null)
            return Result<StockTransferDto>.Failure("Kho nhận không tồn tại hoặc đã ngừng hoạt động.");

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
                return Result<StockTransferDto>.Failure($"Biến thể sản phẩm {itemReq.ProductVariantId} không tồn tại hoặc đã ngừng kinh doanh.");
            if (itemReq.Quantity <= 0)
                return Result<StockTransferDto>.Failure($"Số lượng chuyển cho SKU {variant.Sku} phải lớn hơn 0.");
        }

        var sourceBalances = await _db.InventoryBalances
            .Where(b => b.CompanyId == companyId
                && b.WarehouseId == fromWarehouse.Id
                && variantIds.Contains(b.ProductVariantId))
            .ToDictionaryAsync(b => b.ProductVariantId, ct);

        foreach (var itemReq in req.Items)
        {
            var variant = variantsById[itemReq.ProductVariantId];
            if (!sourceBalances.TryGetValue(itemReq.ProductVariantId, out var sourceBalance) ||
                sourceBalance.OnHandQuantity < itemReq.Quantity)
            {
                return Result<StockTransferDto>.Failure(
                    $"Kho xuất '{fromWarehouse.Name}' không đủ tồn kho cho SKU {variant.Sku} (tồn hiện tại: {sourceBalances.GetValueOrDefault(itemReq.ProductVariantId)?.OnHandQuantity ?? 0}, cần chuyển: {itemReq.Quantity}).");
            }

            if (sourceBalance.AvailableQuantity < itemReq.Quantity)
            {
                return Result<StockTransferDto>.Failure(
                    $"Kho xuất '{fromWarehouse.Name}' không đủ tồn khả dụng cho SKU {variant.Sku} (tồn: {sourceBalance.OnHandQuantity}, đang giữ: {sourceBalance.ReservedQuantity}, cần chuyển: {itemReq.Quantity}).");
            }
        }

        var destBalances = await _db.InventoryBalances
            .Where(b => b.CompanyId == companyId
                && b.WarehouseId == toWarehouse.Id
                && variantIds.Contains(b.ProductVariantId))
            .ToDictionaryAsync(b => b.ProductVariantId, ct);

        var defaultBuId = await GetFashionBusinessUnitIdAsync(companyId, ct);
        var fromBuId = fromWarehouse.BusinessUnitId ?? defaultBuId;
        var toBuId = toWarehouse.BusinessUnitId ?? defaultBuId;
        var now = DateTime.UtcNow;
        var actor = _currentUser.Username ?? "System";
        var transferNumber = await GenerateTransferNumberAsync(companyId, ct);

        var transfer = new StockTransfer
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            BusinessUnitId = fromBuId,
            TransferNumber = transferNumber,
            FromWarehouseId = fromWarehouse.Id,
            ToWarehouseId = toWarehouse.Id,
            TransferDate = now,
            Status = "Completed",
            Notes = Truncate(req.Notes?.Trim(), 1000),
            CreatedAt = now,
            CreatedBy = actor,
            Items = new List<StockTransferItem>()
        };

        foreach (var itemReq in req.Items)
        {
            var variant = variantsById[itemReq.ProductVariantId];

            transfer.Items.Add(new StockTransferItem
            {
                Id = Guid.NewGuid(),
                StockTransferId = transfer.Id,
                ProductVariantId = itemReq.ProductVariantId,
                Quantity = itemReq.Quantity
            });

            var sourceBalance = sourceBalances[itemReq.ProductVariantId];
            sourceBalance.OnHandQuantity -= itemReq.Quantity;
            sourceBalance.LastUpdated = now;

            if (destBalances.TryGetValue(itemReq.ProductVariantId, out var destBalance))
            {
                destBalance.OnHandQuantity += itemReq.Quantity;
                destBalance.LastUpdated = now;
            }
            else
            {
                destBalance = new InventoryBalance
                {
                    Id = Guid.NewGuid(),
                    CompanyId = companyId,
                    BusinessUnitId = toBuId,
                    WarehouseId = toWarehouse.Id,
                    ProductVariantId = itemReq.ProductVariantId,
                    OnHandQuantity = itemReq.Quantity,
                    ReservedQuantity = 0,
                    LastUpdated = now
                };
                _db.InventoryBalances.Add(destBalance);
                destBalances[itemReq.ProductVariantId] = destBalance;
            }

            _db.InventoryMovements.Add(new InventoryMovement
            {
                Id = Guid.NewGuid(),
                CompanyId = companyId,
                BusinessUnitId = fromBuId,
                WarehouseId = fromWarehouse.Id,
                ProductVariantId = itemReq.ProductVariantId,
                MovementType = InventoryMovementType.StockAdjustment,
                QuantityDelta = -itemReq.Quantity,
                UnitCost = variant.CostPrice,
                ReferenceType = "StockTransfer",
                ReferenceId = transfer.Id,
                MovementDate = now,
                Notes = $"Xuất chuyển kho {transferNumber}: {fromWarehouse.Name} → {toWarehouse.Name}"
            });

            _db.InventoryMovements.Add(new InventoryMovement
            {
                Id = Guid.NewGuid(),
                CompanyId = companyId,
                BusinessUnitId = toBuId,
                WarehouseId = toWarehouse.Id,
                ProductVariantId = itemReq.ProductVariantId,
                MovementType = InventoryMovementType.StockAdjustment,
                QuantityDelta = itemReq.Quantity,
                UnitCost = variant.CostPrice,
                ReferenceType = "StockTransfer",
                ReferenceId = transfer.Id,
                MovementDate = now,
                Notes = $"Nhập chuyển kho {transferNumber}: {fromWarehouse.Name} → {toWarehouse.Name}"
            });
        }

        _db.StockTransfers.Add(transfer);
        await _db.SaveChangesAsync(ct);

        var dto = new StockTransferDto(
            transfer.Id,
            transfer.TransferNumber,
            fromWarehouse.Id,
            fromWarehouse.Name,
            toWarehouse.Id,
            toWarehouse.Name,
            transfer.TransferDate,
            transfer.Status,
            transfer.Notes,
            transfer.Items.Sum(i => i.Quantity),
            transfer.CreatedAt,
            transfer.Items.Select(i =>
            {
                var v = variantsById[i.ProductVariantId];
                return new StockTransferItemDto(
                    i.Id,
                    i.ProductVariantId,
                    v.Sku,
                    v.Product.Name,
                    v.Color,
                    v.Size,
                    i.Quantity);
            }).ToList());

        return Result<StockTransferDto>.Success(dto);
    }

    // ── Stocktakes ──

    public async Task<Result<IReadOnlyList<StocktakeDto>>> GetStocktakesAsync(
        CancellationToken ct = default)
    {
        var companyId = await GetCompanyIdAsync(ct);
        if (companyId == Guid.Empty)
            return Result<IReadOnlyList<StocktakeDto>>.Failure("Không xác định được doanh nghiệp hiện tại.");

        var stocktakes = await _db.Stocktakes
            .AsNoTracking()
            .AsSplitQuery()
            .Include(s => s.Warehouse)
            .Include(s => s.Items)
                .ThenInclude(i => i.ProductVariant)
                    .ThenInclude(v => v.Product)
            .Where(s => s.CompanyId == companyId)
            .OrderByDescending(s => s.StocktakeDate)
            .ThenByDescending(s => s.CreatedAt)
            .Take(200)
            .ToListAsync(ct);

        return Result<IReadOnlyList<StocktakeDto>>.Success(stocktakes.Select(MapStocktake).ToList());
    }

    public async Task<Result<StocktakeDto>> CreateStocktakeAsync(
        CreateStocktakeRequest req,
        CancellationToken ct = default)
    {
        var companyId = await GetCompanyIdAsync(ct);
        if (companyId == Guid.Empty)
            return Result<StocktakeDto>.Failure("Không xác định được doanh nghiệp hiện tại.");

        if (req.WarehouseId == Guid.Empty)
            return Result<StocktakeDto>.Failure("Vui lòng chọn kho cần kiểm kê.");

        var warehouse = await _db.Warehouses
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == req.WarehouseId && w.CompanyId == companyId && w.IsActive, ct);
        if (warehouse is null)
            return Result<StocktakeDto>.Failure("Kho kiểm kê không tồn tại hoặc đã ngừng hoạt động.");

        var businessUnitId = warehouse.BusinessUnitId ?? await GetFashionBusinessUnitIdAsync(companyId, ct);
        var now = DateTime.UtcNow;
        var actor = _currentUser.Username ?? "System";
        var stocktakeNumber = await GenerateStocktakeNumberAsync(companyId, ct);

        var snapshots = new List<(ProductVariant Variant, int SystemQuantity)>();

        if (req.ProductVariantIds is { Count: > 0 })
        {
            var requestedIds = req.ProductVariantIds.Where(x => x != Guid.Empty).Distinct().ToList();
            if (requestedIds.Count == 0)
                return Result<StocktakeDto>.Failure("Danh sách biến thể cần kiểm kê không hợp lệ.");

            var variants = await _db.ProductVariants
                .AsNoTracking()
                .Include(v => v.Product)
                .Where(v => requestedIds.Contains(v.Id)
                    && v.Product.CompanyId == companyId
                    && !v.Product.IsDeleted)
                .OrderBy(v => v.Sku)
                .ToListAsync(ct);

            if (variants.Count != requestedIds.Count)
                return Result<StocktakeDto>.Failure("Một hoặc nhiều biến thể sản phẩm không tồn tại trong doanh nghiệp.");

            var balancesByVariant = await _db.InventoryBalances
                .AsNoTracking()
                .Where(b => b.CompanyId == companyId
                    && b.WarehouseId == warehouse.Id
                    && requestedIds.Contains(b.ProductVariantId))
                .ToDictionaryAsync(b => b.ProductVariantId, b => b.OnHandQuantity, ct);

            foreach (var variant in variants)
            {
                var sysQty = balancesByVariant.GetValueOrDefault(variant.Id, 0);
                snapshots.Add((variant, sysQty));
            }
        }
        else
        {
            var warehouseBalances = await _db.InventoryBalances
                .AsNoTracking()
                .Include(b => b.ProductVariant)
                    .ThenInclude(v => v.Product)
                .Where(b => b.CompanyId == companyId
                    && b.WarehouseId == warehouse.Id
                    && !b.ProductVariant.Product.IsDeleted)
                .OrderBy(b => b.ProductVariant.Sku)
                .ToListAsync(ct);

            if (warehouseBalances.Count > 0)
            {
                foreach (var balance in warehouseBalances)
                {
                    snapshots.Add((balance.ProductVariant, balance.OnHandQuantity));
                }
            }
            else
            {
                var companyVariants = await _db.ProductVariants
                    .AsNoTracking()
                    .Include(v => v.Product)
                    .Where(v => v.Product.CompanyId == companyId && !v.Product.IsDeleted && v.IsActive)
                    .OrderBy(v => v.Sku)
                    .Take(500)
                    .ToListAsync(ct);

                if (companyVariants.Count == 0)
                    return Result<StocktakeDto>.Failure("Kho chưa có số dư tồn kho hoặc biến thể sản phẩm nào để tạo phiếu kiểm kê.");

                foreach (var variant in companyVariants)
                {
                    snapshots.Add((variant, 0));
                }
            }
        }

        var stocktake = new Stocktake
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            BusinessUnitId = businessUnitId,
            StocktakeNumber = stocktakeNumber,
            WarehouseId = warehouse.Id,
            StocktakeDate = now,
            Status = "Draft",
            TotalVarianceQuantity = 0,
            Notes = Truncate(req.Notes?.Trim(), 1000),
            CreatedAt = now,
            CreatedBy = actor,
            Items = new List<StocktakeItem>()
        };

        var variantsLookup = new Dictionary<Guid, ProductVariant>();
        foreach (var (variant, systemQty) in snapshots)
        {
            variantsLookup[variant.Id] = variant;
            stocktake.Items.Add(new StocktakeItem
            {
                Id = Guid.NewGuid(),
                StocktakeId = stocktake.Id,
                ProductVariantId = variant.Id,
                SystemQuantity = systemQty,
                CountedQuantity = systemQty,
                VarianceQuantity = 0
            });
        }

        _db.Stocktakes.Add(stocktake);
        await _db.SaveChangesAsync(ct);

        var dto = new StocktakeDto(
            stocktake.Id,
            stocktake.StocktakeNumber,
            warehouse.Id,
            warehouse.Name,
            stocktake.StocktakeDate,
            stocktake.Status,
            stocktake.TotalVarianceQuantity,
            stocktake.Notes,
            stocktake.CreatedAt,
            stocktake.Items.Select(i =>
            {
                var v = variantsLookup[i.ProductVariantId];
                return new StocktakeItemDto(
                    i.Id,
                    i.ProductVariantId,
                    v.Sku,
                    v.Product.Name,
                    v.Color,
                    v.Size,
                    i.SystemQuantity,
                    i.CountedQuantity,
                    i.VarianceQuantity,
                    i.Note);
            }).ToList());

        return Result<StocktakeDto>.Success(dto);
    }

    public async Task<Result<StocktakeDto>> CompleteStocktakeAsync(
        Guid id,
        CompleteStocktakeRequest req,
        CancellationToken ct = default)
    {
        var companyId = await GetCompanyIdAsync(ct);
        if (companyId == Guid.Empty)
            return Result<StocktakeDto>.Failure("Không xác định được doanh nghiệp hiện tại.");

        if (req.Items is null)
            return Result<StocktakeDto>.Failure("Thiếu danh sách số lượng kiểm đếm thực tế.");

        var stocktake = await _db.Stocktakes
            .Include(s => s.Warehouse)
            .Include(s => s.Items)
                .ThenInclude(i => i.ProductVariant)
                    .ThenInclude(v => v.Product)
            .FirstOrDefaultAsync(s => s.Id == id && s.CompanyId == companyId, ct);

        if (stocktake is null)
            return Result<StocktakeDto>.Failure("Không tìm thấy phiếu kiểm kê kho.");

        if (!string.Equals(stocktake.Status, "Draft", StringComparison.OrdinalIgnoreCase))
            return Result<StocktakeDto>.Failure($"Chỉ có thể hoàn tất phiếu kiểm kê ở trạng thái Draft (hiện tại: {stocktake.Status}).");

        var seenKeys = new HashSet<Guid>();
        foreach (var itemReq in req.Items)
        {
            if (itemReq.CountedQuantity < 0)
                return Result<StocktakeDto>.Failure("Số lượng kiểm đếm thực tế không được âm.");

            var dedupeKey = itemReq.StocktakeItemId.HasValue && itemReq.StocktakeItemId.Value != Guid.Empty
                ? itemReq.StocktakeItemId.Value
                : itemReq.ProductVariantId;

            if (dedupeKey == Guid.Empty)
                return Result<StocktakeDto>.Failure("Thiếu thông tin sản phẩm trong dòng kiểm kê.");

            if (!seenKeys.Add(dedupeKey))
                return Result<StocktakeDto>.Failure("Có mặt hàng bị trùng lặp trong dữ liệu hoàn tất kiểm kê.");
        }

        var existingVariantIds = stocktake.Items.Select(i => i.ProductVariantId).ToHashSet();
        var missingVariantIds = req.Items
            .Where(r => !r.StocktakeItemId.HasValue && !existingVariantIds.Contains(r.ProductVariantId))
            .Select(r => r.ProductVariantId)
            .Distinct()
            .ToList();

        var extraVariantsById = new Dictionary<Guid, ProductVariant>();
        if (missingVariantIds.Count > 0)
        {
            extraVariantsById = await _db.ProductVariants
                .Include(v => v.Product)
                .Where(v => missingVariantIds.Contains(v.Id)
                    && v.Product.CompanyId == companyId
                    && !v.Product.IsDeleted)
                .ToDictionaryAsync(v => v.Id, ct);

            if (extraVariantsById.Count != missingVariantIds.Count)
                return Result<StocktakeDto>.Failure("Một hoặc nhiều biến thể sản phẩm trong danh sách kiểm đếm không tồn tại.");
        }

        var allVariantIds = existingVariantIds
            .Union(missingVariantIds)
            .ToList();

        var balancesByVariant = await _db.InventoryBalances
            .Where(b => b.CompanyId == companyId
                && b.WarehouseId == stocktake.WarehouseId
                && allVariantIds.Contains(b.ProductVariantId))
            .ToDictionaryAsync(b => b.ProductVariantId, ct);

        foreach (var itemReq in req.Items)
        {
            var item = itemReq.StocktakeItemId.HasValue && itemReq.StocktakeItemId.Value != Guid.Empty
                ? stocktake.Items.FirstOrDefault(i => i.Id == itemReq.StocktakeItemId.Value)
                : stocktake.Items.FirstOrDefault(i => i.ProductVariantId == itemReq.ProductVariantId);

            if (item is null)
            {
                if (itemReq.StocktakeItemId.HasValue && itemReq.StocktakeItemId.Value != Guid.Empty)
                    return Result<StocktakeDto>.Failure($"Không tìm thấy dòng kiểm kê {itemReq.StocktakeItemId.Value}.");

                var variant = extraVariantsById[itemReq.ProductVariantId];
                var systemQty = balancesByVariant.TryGetValue(variant.Id, out var currentBal)
                    ? currentBal.OnHandQuantity
                    : 0;

                item = new StocktakeItem
                {
                    Id = Guid.NewGuid(),
                    StocktakeId = stocktake.Id,
                    ProductVariantId = variant.Id,
                    ProductVariant = variant,
                    SystemQuantity = systemQty,
                    CountedQuantity = itemReq.CountedQuantity,
                    VarianceQuantity = itemReq.CountedQuantity - systemQty,
                    Note = Truncate(itemReq.Note?.Trim(), 500)
                };
                stocktake.Items.Add(item);
                _db.StocktakeItems.Add(item);
            }
            else
            {
                item.CountedQuantity = itemReq.CountedQuantity;
                item.VarianceQuantity = item.CountedQuantity - item.SystemQuantity;
                if (itemReq.Note is not null)
                    item.Note = Truncate(itemReq.Note.Trim(), 500);
            }
        }

        var businessUnitId = stocktake.BusinessUnitId ?? stocktake.Warehouse.BusinessUnitId ?? await GetFashionBusinessUnitIdAsync(companyId, ct);
        var now = DateTime.UtcNow;
        var actor = _currentUser.Username ?? "System";

        foreach (var item in stocktake.Items)
        {
            item.VarianceQuantity = item.CountedQuantity - item.SystemQuantity;
            if (item.VarianceQuantity == 0)
                continue;

            if (balancesByVariant.TryGetValue(item.ProductVariantId, out var balance))
            {
                balance.OnHandQuantity = item.CountedQuantity;
                balance.LastUpdated = now;
            }
            else
            {
                balance = new InventoryBalance
                {
                    Id = Guid.NewGuid(),
                    CompanyId = companyId,
                    BusinessUnitId = businessUnitId,
                    WarehouseId = stocktake.WarehouseId,
                    ProductVariantId = item.ProductVariantId,
                    OnHandQuantity = item.CountedQuantity,
                    ReservedQuantity = 0,
                    LastUpdated = now
                };
                _db.InventoryBalances.Add(balance);
                balancesByVariant[item.ProductVariantId] = balance;
            }

            _db.InventoryMovements.Add(new InventoryMovement
            {
                Id = Guid.NewGuid(),
                CompanyId = companyId,
                BusinessUnitId = businessUnitId,
                WarehouseId = stocktake.WarehouseId,
                ProductVariantId = item.ProductVariantId,
                MovementType = InventoryMovementType.StockAdjustment,
                QuantityDelta = item.VarianceQuantity,
                UnitCost = item.ProductVariant?.CostPrice ?? 0m,
                ReferenceType = "Stocktake",
                ReferenceId = stocktake.Id,
                MovementDate = now,
                Notes = string.IsNullOrWhiteSpace(item.Note)
                    ? $"Điều chỉnh kiểm kê kho {stocktake.StocktakeNumber} (Hệ thống: {item.SystemQuantity}, Thực tế: {item.CountedQuantity})"
                    : $"Kiểm kê {stocktake.StocktakeNumber}: {item.Note}"
            });
        }

        stocktake.TotalVarianceQuantity = stocktake.Items.Sum(i => i.VarianceQuantity);
        stocktake.Status = "Completed";
        if (!string.IsNullOrWhiteSpace(req.Notes))
            stocktake.Notes = Truncate(req.Notes.Trim(), 1000);
        stocktake.UpdatedAt = now;
        stocktake.UpdatedBy = actor;

        await _db.SaveChangesAsync(ct);
        return Result<StocktakeDto>.Success(MapStocktake(stocktake));
    }
}
