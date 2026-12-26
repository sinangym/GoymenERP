namespace GoymenERP.Modules.Inventory.Application;

/// <summary>The finalized invoice Purchasing is about to cancel; the finalized event names the cost Inventory took from it.</summary>
public sealed record InventoryPurchaseInvoiceCancellationRequestV1(Guid CompanyId, Guid CancellationId, Guid InvoiceId,
    long FinalizedInvoiceVersion, Guid FinalizedEventId, Guid AdmissionId, DateOnly CancelledOn, string Reason);

/// <summary>What the cancellation took back out of today's average of one product at one location.</summary>
public sealed record InventoryPurchaseInvoiceCancellationPositionV1(Guid ProductId, Guid LocationId,
    InventoryExactCostRatioV1 PoolValueEffect, decimal AverageCostPerKgBefore, decimal AverageCostPerKgAfter, long PoolVersion,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? CostClass = null);

public sealed record InventoryPurchaseInvoiceCancellationResultV1(Guid CompanyId, Guid CancellationId, Guid InvoiceId,
    Guid FinalizedEventId, IReadOnlyList<InventoryPurchaseInvoiceCancellationPositionV1> Positions, bool IsReplay,
    string OriginalCorrelationId, Guid? CostOfSalesEventId = null, IReadOnlyList<InventoryShipmentCostCorrectionV1>? Shipments = null);

/// <summary>
/// SAT-D544: one sold part whose cost the cancelled invoice had set. <c>UnitCostPerKg</c> null: the goods have no cost now and the
/// sale waits for the right one.
/// </summary>
/// <param name="Sequence">The corrections of one shipment in order; a cost that comes later is a further one.</param>
/// <param name="CostOfSalesAdjustment">Signed Turkish lira.</param>
public sealed record InventoryShipmentCostCorrectionV1(Guid CorrectionId, Guid ShipmentId, Guid MovementId, int Sequence, Guid ProductId,
    DateOnly SaleDate, string QuantityKg, decimal PreviousUnitCostPerKg, decimal? UnitCostPerKg,
    InventoryExactCostRatioV1 CostOfSalesAdjustment);

/// <summary>
/// The cost of a cancelled invoice left goods that were already sold. Only then is it announced; the whole effect on the cost of sales
/// is <c>ReversedCostDifferenceEffect</c> plus the adjustments of the shipments, which are different amounts.
/// </summary>
public static class InventoryPurchaseInvoiceCostReversedOutboxV1
{
    public const string EventType = "inventory.purchase-invoice-cost.reversed.v1";
    public const int SchemaVersion = 1;
    public const string AggregateType = InventoryPurchaseInvoiceCostDifferenceV1.AggregateType;
    public const string SourceOperation = "inventory.purchase-invoice-cost.reverse.v1";
}

/// <param name="InvoiceCostEventId">The finalized event of the cancelled invoice.</param>
/// <param name="StockValueEffect">Signed: what left the stock value.</param>
/// <param name="ReversedCostDifferenceEventId">
/// The <c>inventory.purchase-invoice-cost-difference.proposed.v1</c> event of the same invoice, when there was one; all of it is undone.
/// </param>
public sealed record InventoryPurchaseInvoiceCostReversedV1(Guid EventId, Guid CompanyId, Guid CancellationId, Guid InvoiceId,
    Guid InvoiceCostEventId, DateOnly CancelledOn, string CancelledBy, InventoryExactCostRatioV1 StockValueEffect,
    Guid? ReversedCostDifferenceEventId, InventoryExactCostRatioV1 ReversedCostDifferenceEffect,
    IReadOnlyList<InventoryShipmentCostCorrectionV1> Shipments);

/// <summary>
/// YOL-D253: Inventory's part of an invoice cancellation, in Purchasing's own open Serializable transaction. A refusal is thrown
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
    /// <summary>Goods without an order whose unit is not the kilogram have their only cost from this invoice.</summary>
    public const string FirstCost = "inventory_invoice_cancellation_first_cost";
    /// <summary>The goods were used, moved, counted, scrapped or came back; only a sale can be corrected.</summary>
    public const string GoodsLeft = "inventory_invoice_cancellation_goods_left";
    /// <summary>No longer thrown (SAT-D544): what went to sold goods is corrected there. Kept for stored answers.</summary>
    public const string DifferenceNotInStock = "inventory_invoice_cancellation_difference_not_in_stock";
    /// <summary>The average changed since in a way other than a receipt or another invoice.</summary>
    public const string StockCostChanged = "inventory_invoice_cancellation_stock_cost_changed";
    /// <summary>The goods lie with goods of another receipt or cost, or their source cannot be followed.</summary>
    public const string CostMixed = "inventory_invoice_cancellation_cost_mixed";
    public const string AlreadyCancelled = "inventory_invoice_cancellation_already_cancelled";
    public const string ConcurrentChange = "inventory_invoice_cancellation_concurrent_change";
    public const string Unavailable = "inventory_invoice_cancellation_unavailable";

    public static IReadOnlyDictionary<string, string> Messages { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [InvalidRequest] = "Fatura iptali isteği eksik veya hatalı.",
        [CostNotApplied] = "Bu faturanın maliyeti stoğa henüz işlenmedi. Biraz sonra yeniden deneyin.",
        [FirstCost] = "Bu siparişsiz malın tek maliyeti bu fatura. Fatura şimdilik iptal edilemez.",
        [GoodsLeft] = "Bu mal üretime verilmiş, taşınmış, sayılmış, hurdaya ayrılmış ya da iade gelmiş. Fatura şimdilik iptal edilemez.",
        [DifferenceNotInStock] = "Faturanın maliyet farkının bir kısmı satılan mala yazıldı. Fatura şimdilik iptal edilemez.",
        [StockCostChanged] = "Fatura işlendikten sonra stok maliyeti başka bir kayıtla değişti. Fatura şimdilik iptal edilemez.",
        [CostMixed] = "Bu mal başka maliyetli malla karışmış ya da kaynağı izlenemiyor. Fatura şimdilik iptal edilemez.",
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
