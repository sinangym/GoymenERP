namespace GoymenERP.Modules.Inventory.Application;

/// <summary>The finalized invoice Purchasing is about to cancel; the finalized event names the cost Inventory took from it.</summary>
public sealed record InventoryPurchaseInvoiceCancellationRequestV1(Guid CompanyId, Guid CancellationId, Guid InvoiceId,
    long FinalizedInvoiceVersion, Guid FinalizedEventId, Guid AdmissionId, DateOnly CancelledOn, string Reason);

/// <summary>What the cancellation took back out of today's average of one product at one location.</summary>
public sealed record InventoryPurchaseInvoiceCancellationPositionV1(Guid ProductId, Guid LocationId,
    InventoryExactCostRatioV1 PoolValueEffect, decimal AverageCostPerKgBefore, decimal AverageCostPerKgAfter, long PoolVersion);

public sealed record InventoryPurchaseInvoiceCancellationResultV1(Guid CompanyId, Guid CancellationId, Guid InvoiceId,
    Guid FinalizedEventId, IReadOnlyList<InventoryPurchaseInvoiceCancellationPositionV1> Positions, bool IsReplay,
    string OriginalCorrelationId);

/// <summary>
/// YOL-D153: Inventory's part of an invoice cancellation, in Purchasing's own open Serializable transaction. A refusal is thrown
/// before anything is written, so Purchasing never completes a cancellation whose cost cannot be taken back.
/// </summary>
public interface IInventoryPurchaseInvoiceCancellationParticipantV1 : IAsyncDisposable
{
    Task<InventoryPurchaseInvoiceCancellationResultV1> StageAsync(InventoryPurchaseInvoiceCancellationRequestV1 request,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken = default);
}

public static class InventoryPurchaseInvoiceCancellationCodesV1
{
    public const string InvalidRequest = "inventory_invoice_cancellation_invalid_request";
    /// <summary>Inventory has not processed the finalized invoice yet; the same request succeeds later.</summary>
    public const string CostNotApplied = "inventory_invoice_cancellation_cost_not_applied";
    /// <summary>The goods have their only cost from this invoice; what they cost without it is an open decision.</summary>
    public const string FirstCost = "inventory_invoice_cancellation_first_cost";
    /// <summary>Goods left the location after the invoice changed the average.</summary>
    public const string GoodsLeft = "inventory_invoice_cancellation_goods_left";
    /// <summary>Part of the invoice's difference never entered the stock.</summary>
    public const string DifferenceNotInStock = "inventory_invoice_cancellation_difference_not_in_stock";
    /// <summary>The average changed since in a way other than a receipt or another invoice.</summary>
    public const string StockCostChanged = "inventory_invoice_cancellation_stock_cost_changed";
    public const string AlreadyCancelled = "inventory_invoice_cancellation_already_cancelled";
    public const string ConcurrentChange = "inventory_invoice_cancellation_concurrent_change";
    public const string Unavailable = "inventory_invoice_cancellation_unavailable";

    public static IReadOnlyDictionary<string, string> Messages { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [InvalidRequest] = "Fatura iptali isteği eksik veya hatalı.",
        [CostNotApplied] = "Bu faturanın maliyeti stoğa henüz işlenmedi. Biraz sonra yeniden deneyin.",
        [FirstCost] = "Bu malın maliyeti ilk kez bu faturadan geldi. Fatura şimdilik iptal edilemez.",
        [GoodsLeft] = "Fatura işlendikten sonra bu maldan stok çıkışı yapıldı. Fatura şimdilik iptal edilemez.",
        [DifferenceNotInStock] = "Faturanın maliyet farkının bir kısmı satılan mala yazıldı. Fatura şimdilik iptal edilemez.",
        [StockCostChanged] = "Fatura işlendikten sonra stok maliyeti başka bir kayıtla değişti. Fatura şimdilik iptal edilemez.",
        [AlreadyCancelled] = "Bu faturanın stok maliyeti daha önce geri alındı.",
        [ConcurrentChange] = "Stok maliyeti aynı anda değişti. Yeniden deneyin.",
        [Unavailable] = "Stok maliyeti şu anda okunamıyor. Yeniden deneyin.",
    };
}

public sealed class InventoryPurchaseInvoiceCancellationException(int status, string code, Exception? innerException = null)
    : Exception(InventoryPurchaseInvoiceCancellationCodesV1.Messages[code], innerException)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}
