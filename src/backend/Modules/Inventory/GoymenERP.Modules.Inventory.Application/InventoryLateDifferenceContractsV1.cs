using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>Where a part of a late purchase price difference is (ALS-D176).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InventoryLateDifferencePlaceV1>))]
public enum InventoryLateDifferencePlaceV1
{
    /// <summary>In the average of the location.</summary>
    InStock = 1,
    /// <summary>With goods that were sold; also what a lower price takes from goods that are worth less than it by now (SAT-D413).</summary>
    Sold = 2,
    /// <summary>In an order that has no cost yet. It goes on to the order's goods once that is there.</summary>
    InProduction = 3,
    /// <summary>With goods of ours at a subcontractor or an outside store (URT-D129).</summary>
    Outside = 4,
    Scrapped = 5,
    /// <summary>Not here and in no sale, order or scrap: a count or a loss on the way took it.</summary>
    Lost = 6,
    /// <summary>The goods cannot be followed: the part is on no stock and no sale until somebody looks at it.</summary>
    UnderReview = 7,
}

public static class InventoryLateDifferenceOutboxV1
{
    public const string EventType = "inventory.purchase-invoice-difference.placed.v1";
    public const int SchemaVersion = 1;
    public const string SourceOperation = "inventory.purchase-invoice-difference.place.v1";
    public const string AggregateType = "Inventory.PurchaseInvoiceDifference";
}

/// <param name="FromReceipt">The bought goods themselves; false for goods an order made of them.</param>
/// <param name="CostClass">150, 151, 152 or 153; null when nobody chose it.</param>
/// <param name="MovementId">The sale, the issue to production or the scrap that took the goods.</param>
/// <param name="CauseMovementId">The return that brought the part here; null for a part placed with an invoice or an order's cost.</param>
public sealed record InventoryLateDifferenceEntryV1(int Number, InventoryLateDifferencePlaceV1 Place, bool FromReceipt, Guid ProductId, Guid LabelId,
    Guid? LocationId, string? CostClass, Guid? MovementId, Guid? OrderId, InventoryExactCostRatioV1 QuantityKg, InventoryExactCostRatioV1 TlAmount,
    Guid? CauseMovementId = null);

/// <summary>
/// The parts of one invoice's difference that one transaction placed or moved. What an entry takes from one place it gives to another, so all
/// entries of an invoice add up to its difference, and to nothing once it is cancelled. The bought goods' own sold, scrapped and lost parts are also
/// the unabsorbed difference of <see cref="InventoryPurchaseInvoiceCostDifferenceV1"/>: they are one amount, not two.
/// </summary>
/// <param name="Revision">Counts the messages of one invoice from 1.</param>
public sealed record InventoryLateDifferencePlacedV1(Guid EventId, Guid CompanyId, Guid SourceEventId, Guid InvoiceId, long Revision,
    IReadOnlyList<InventoryLateDifferenceEntryV1> Entries, DateTimeOffset OccurredAtUtc, string RecordedBy, string CorrelationId);
