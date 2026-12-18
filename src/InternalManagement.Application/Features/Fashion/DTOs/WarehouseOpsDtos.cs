namespace InternalManagement.Application.Features.Fashion.DTOs;

// ── Purchase Order DTOs ──

public sealed record PurchaseOrderItemDto(
    Guid Id,
    Guid ProductVariantId,
    string Sku,
    string ProductName,
    string? Color,
    string? Size,
    int OrderedQuantity,
    int ReceivedQuantity,
    int RemainingQuantity,
    decimal UnitPrice,
    decimal TotalPrice);

public sealed record PurchaseOrderDto(
    Guid Id,
    Guid SupplierId,
    string SupplierName,
    Guid WarehouseId,
    string WarehouseName,
    string OrderNumber,
    DateTime OrderDate,
    DateTime? ExpectedDate,
    string Status,
    decimal TotalAmount,
    string? ApprovedBy,
    DateTime? ApprovedAt,
    string? Notes,
    DateTime CreatedAt,
    IReadOnlyList<PurchaseOrderItemDto> Items);

public sealed record CreatePurchaseOrderItemRequest(
    Guid ProductVariantId,
    int OrderedQuantity,
    decimal UnitPrice);

public sealed record CreatePurchaseOrderRequest(
    Guid SupplierId,
    Guid? WarehouseId,
    IReadOnlyList<CreatePurchaseOrderItemRequest> Items,
    DateTime? ExpectedDate = null,
    string? Notes = null);

public sealed record ReceivePurchaseOrderItemRequest(
    Guid ProductVariantId,
    int ReceivedQty,
    decimal? UnitPrice = null,
    Guid? PurchaseOrderItemId = null);

public sealed record ReceivePurchaseOrderRequest(
    IReadOnlyList<ReceivePurchaseOrderItemRequest> Items,
    string? Notes = null,
    DateTime? DueDate = null);

public sealed record ReceivePurchaseOrderResultDto(
    PurchaseOrderDto PurchaseOrder,
    Guid PurchaseReceiptId,
    string ReceiptNumber,
    Guid SupplierPayableId,
    string PayableBillNumber,
    decimal ReceivedAmount,
    DateTime ReceivedAt,
    DateTime PayableDueDate);

// ── Stock Transfer DTOs ──

public sealed record StockTransferItemDto(
    Guid Id,
    Guid ProductVariantId,
    string Sku,
    string ProductName,
    string? Color,
    string? Size,
    int Quantity);

public sealed record StockTransferDto(
    Guid Id,
    string TransferNumber,
    Guid FromWarehouseId,
    string FromWarehouseName,
    Guid ToWarehouseId,
    string ToWarehouseName,
    DateTime TransferDate,
    string Status,
    string? Notes,
    int TotalQuantity,
    DateTime CreatedAt,
    IReadOnlyList<StockTransferItemDto> Items);

public sealed record CreateStockTransferItemRequest(
    Guid ProductVariantId,
    int Quantity);

public sealed record CreateStockTransferRequest(
    Guid FromWarehouseId,
    Guid ToWarehouseId,
    IReadOnlyList<CreateStockTransferItemRequest> Items,
    string? Notes = null);

// ── Stocktake DTOs ──

public sealed record StocktakeItemDto(
    Guid Id,
    Guid ProductVariantId,
    string Sku,
    string ProductName,
    string? Color,
    string? Size,
    int SystemQuantity,
    int CountedQuantity,
    int VarianceQuantity,
    string? Note);

public sealed record StocktakeDto(
    Guid Id,
    string StocktakeNumber,
    Guid WarehouseId,
    string WarehouseName,
    DateTime StocktakeDate,
    string Status,
    int TotalVarianceQuantity,
    string? Notes,
    DateTime CreatedAt,
    IReadOnlyList<StocktakeItemDto> Items);

public sealed record CreateStocktakeRequest(
    Guid WarehouseId,
    IReadOnlyList<Guid>? ProductVariantIds = null,
    string? Notes = null);

public sealed record CompleteStocktakeItemRequest(
    Guid ProductVariantId,
    int CountedQuantity,
    string? Note = null,
    Guid? StocktakeItemId = null);

public sealed record CompleteStocktakeRequest(
    IReadOnlyList<CompleteStocktakeItemRequest> Items,
    string? Notes = null);
