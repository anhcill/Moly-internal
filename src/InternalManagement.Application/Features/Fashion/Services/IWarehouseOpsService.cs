using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Fashion.DTOs;

namespace InternalManagement.Application.Features.Fashion.Services;

public interface IWarehouseOpsService
{
    // Purchase Orders
    Task<Result<IReadOnlyList<PurchaseOrderDto>>> GetPurchaseOrdersAsync(
        string? status = null,
        Guid? supplierId = null,
        CancellationToken ct = default);

    Task<Result<PurchaseOrderDto>> CreatePurchaseOrderAsync(
        CreatePurchaseOrderRequest req,
        CancellationToken ct = default);

    Task<Result<PurchaseOrderDto>> ApprovePurchaseOrderAsync(
        Guid id,
        CancellationToken ct = default);

    Task<Result<ReceivePurchaseOrderResultDto>> ReceivePurchaseOrderAsync(
        Guid id,
        ReceivePurchaseOrderRequest req,
        CancellationToken ct = default);

    // Stock Transfers
    Task<Result<IReadOnlyList<StockTransferDto>>> GetStockTransfersAsync(
        CancellationToken ct = default);

    Task<Result<StockTransferDto>> CreateStockTransferAsync(
        CreateStockTransferRequest req,
        CancellationToken ct = default);

    // Stocktakes
    Task<Result<IReadOnlyList<StocktakeDto>>> GetStocktakesAsync(
        CancellationToken ct = default);

    Task<Result<StocktakeDto>> CreateStocktakeAsync(
        CreateStocktakeRequest req,
        CancellationToken ct = default);

    Task<Result<StocktakeDto>> CompleteStocktakeAsync(
        Guid id,
        CompleteStocktakeRequest req,
        CancellationToken ct = default);
}
