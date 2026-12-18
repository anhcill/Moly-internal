using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Fashion.DTOs;
using InternalManagement.Application.Features.Fashion.Services;

namespace InternalManagement.Api.Controllers;

[Authorize]
[Route("api/v1/warehouse-ops")]
public sealed class WarehouseOpsController : BaseApiController
{
    private readonly IWarehouseOpsService _warehouseOpsService;

    public WarehouseOpsController(IWarehouseOpsService warehouseOpsService)
    {
        _warehouseOpsService = warehouseOpsService;
    }

    // ── Purchase Orders ──

    [HttpGet("purchase-orders")]
    [HasPermission(Permissions.InventoryView)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<PurchaseOrderDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPurchaseOrders(
        [FromQuery] string? status = null,
        [FromQuery] Guid? supplierId = null,
        CancellationToken ct = default)
    {
        var result = await _warehouseOpsService.GetPurchaseOrdersAsync(status, supplierId, ct);
        return result.Succeeded
            ? Ok(ApiResponse<IReadOnlyList<PurchaseOrderDto>>.Ok(result.Value!, "Lấy danh sách đơn đặt mua thành công."))
            : BadRequest(ApiResponse<IReadOnlyList<PurchaseOrderDto>>.Fail(result.Errors.FirstOrDefault() ?? "Lỗi tải danh sách đơn đặt mua."));
    }

    [HttpPost("purchase-orders")]
    [HasPermission(Permissions.InventoryReceipt)]
    [ProducesResponseType(typeof(ApiResponse<PurchaseOrderDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<PurchaseOrderDto>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreatePurchaseOrder(
        [FromBody] CreatePurchaseOrderRequest request,
        CancellationToken ct = default)
    {
        var result = await _warehouseOpsService.CreatePurchaseOrderAsync(request, ct);
        return result.Succeeded
            ? Ok(ApiResponse<PurchaseOrderDto>.Ok(result.Value!, "Đã tạo đơn đặt mua (PO)."))
            : BadRequest(ApiResponse<PurchaseOrderDto>.Fail(result.Errors.FirstOrDefault() ?? "Tạo đơn đặt mua thất bại."));
    }

    [HttpPost("purchase-orders/{id:guid}/approve")]
    [HasPermission(Permissions.InventoryReceipt)]
    [ProducesResponseType(typeof(ApiResponse<PurchaseOrderDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<PurchaseOrderDto>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ApprovePurchaseOrder(
        Guid id,
        CancellationToken ct = default)
    {
        var result = await _warehouseOpsService.ApprovePurchaseOrderAsync(id, ct);
        return result.Succeeded
            ? Ok(ApiResponse<PurchaseOrderDto>.Ok(result.Value!, "Đã duyệt đơn đặt mua (PO)."))
            : BadRequest(ApiResponse<PurchaseOrderDto>.Fail(result.Errors.FirstOrDefault() ?? "Duyệt đơn đặt mua thất bại."));
    }

    [HttpPost("purchase-orders/{id:guid}/receive")]
    [HasPermission(Permissions.InventoryReceipt)]
    [ProducesResponseType(typeof(ApiResponse<ReceivePurchaseOrderResultDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<ReceivePurchaseOrderResultDto>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ReceivePurchaseOrder(
        Guid id,
        [FromBody] ReceivePurchaseOrderRequest request,
        CancellationToken ct = default)
    {
        var result = await _warehouseOpsService.ReceivePurchaseOrderAsync(id, request, ct);
        return result.Succeeded
            ? Ok(ApiResponse<ReceivePurchaseOrderResultDto>.Ok(result.Value!, "Đã nhập kho và ghi nhận công nợ nhà cung cấp."))
            : BadRequest(ApiResponse<ReceivePurchaseOrderResultDto>.Fail(result.Errors.FirstOrDefault() ?? "Nhập kho theo đơn đặt mua thất bại."));
    }

    // ── Stock Transfers ──

    [HttpGet("stock-transfers")]
    [HasPermission(Permissions.InventoryView)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<StockTransferDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetStockTransfers(CancellationToken ct = default)
    {
        var result = await _warehouseOpsService.GetStockTransfersAsync(ct);
        return result.Succeeded
            ? Ok(ApiResponse<IReadOnlyList<StockTransferDto>>.Ok(result.Value!, "Lấy danh sách phiếu chuyển kho thành công."))
            : BadRequest(ApiResponse<IReadOnlyList<StockTransferDto>>.Fail(result.Errors.FirstOrDefault() ?? "Lỗi tải danh sách phiếu chuyển kho."));
    }

    [HttpPost("stock-transfers")]
    [HasPermission(Permissions.InventoryAdjust)]
    [ProducesResponseType(typeof(ApiResponse<StockTransferDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<StockTransferDto>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateStockTransfer(
        [FromBody] CreateStockTransferRequest request,
        CancellationToken ct = default)
    {
        var result = await _warehouseOpsService.CreateStockTransferAsync(request, ct);
        return result.Succeeded
            ? Ok(ApiResponse<StockTransferDto>.Ok(result.Value!, "Đã hoàn tất chuyển kho nội bộ."))
            : BadRequest(ApiResponse<StockTransferDto>.Fail(result.Errors.FirstOrDefault() ?? "Tạo phiếu chuyển kho thất bại."));
    }

    // ── Stocktakes ──

    [HttpGet("stocktakes")]
    [HasPermission(Permissions.InventoryView)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<StocktakeDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetStocktakes(CancellationToken ct = default)
    {
        var result = await _warehouseOpsService.GetStocktakesAsync(ct);
        return result.Succeeded
            ? Ok(ApiResponse<IReadOnlyList<StocktakeDto>>.Ok(result.Value!, "Lấy danh sách phiếu kiểm kê kho thành công."))
            : BadRequest(ApiResponse<IReadOnlyList<StocktakeDto>>.Fail(result.Errors.FirstOrDefault() ?? "Lỗi tải danh sách phiếu kiểm kê kho."));
    }

    [HttpPost("stocktakes")]
    [HasPermission(Permissions.InventoryAdjust)]
    [ProducesResponseType(typeof(ApiResponse<StocktakeDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<StocktakeDto>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateStocktake(
        [FromBody] CreateStocktakeRequest request,
        CancellationToken ct = default)
    {
        var result = await _warehouseOpsService.CreateStocktakeAsync(request, ct);
        return result.Succeeded
            ? Ok(ApiResponse<StocktakeDto>.Ok(result.Value!, "Đã khởi tạo phiếu kiểm kê kho."))
            : BadRequest(ApiResponse<StocktakeDto>.Fail(result.Errors.FirstOrDefault() ?? "Tạo phiếu kiểm kê kho thất bại."));
    }

    [HttpPost("stocktakes/{id:guid}/complete")]
    [HasPermission(Permissions.InventoryAdjust)]
    [ProducesResponseType(typeof(ApiResponse<StocktakeDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<StocktakeDto>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CompleteStocktake(
        Guid id,
        [FromBody] CompleteStocktakeRequest request,
        CancellationToken ct = default)
    {
        var result = await _warehouseOpsService.CompleteStocktakeAsync(id, request, ct);
        return result.Succeeded
            ? Ok(ApiResponse<StocktakeDto>.Ok(result.Value!, "Đã hoàn tất kiểm kê và tự động điều chỉnh tồn kho."))
            : BadRequest(ApiResponse<StocktakeDto>.Fail(result.Errors.FirstOrDefault() ?? "Hoàn tất kiểm kê kho thất bại."));
    }
}
