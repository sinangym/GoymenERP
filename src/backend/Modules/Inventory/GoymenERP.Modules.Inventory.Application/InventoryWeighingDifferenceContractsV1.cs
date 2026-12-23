using GoymenERP.Modules.Inventory.Domain.Movements;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// SAT-D322 / S04: the kilograms a definite shipment weighed above the live stock of its label ("kantar farkı"). They enter as
/// one <see cref="StockMovementKind.WeighingDifferenceEntry"/> in the shipment's own transaction, so stock never goes below zero
/// and the customer is billed what the scale read. Persisting an envelope is not publication.
/// </summary>
public static class InventoryWeighingDifferenceOutboxV1
{
    /// <summary>The entry's value is known. Not written while the average cost is unreadable: the kilograms wait for their value.</summary>
    public const string ValuedEventType = "inventory.weighing-difference-entry.valued.v1";

    /// <summary>The cancelled shipment took its entry back. Written only for an entry whose value was announced.</summary>
    public const string ReversedEventType = "inventory.weighing-difference-entry.reversed.v1";

    public const int SchemaVersion = 1;

    /// <summary>The aggregate is the entry movement: its valued event is version 1 and its reversal version 2.</summary>
    public const string AggregateType = "Inventory.WeighingDifferenceEntry";
}

/// <summary>
/// The value of one entry in Turkish lira. The ratios are the exact authority; the decimal texts are null when the exact value has
/// no decimal form.
/// </summary>
/// <param name="RecordedBy">The user who recorded the shipment, also when the value came later.</param>
/// <param name="CompletedBy">With <paramref name="CompletionId"/>: the user whose command brought the missing cost; otherwise null.</param>
/// <param name="CompletedOn">With <paramref name="CompletionId"/>: the Istanbul day the missing cost came, next to <paramref name="SaleDate"/>.</param>
public sealed record InventoryWeighingDifferenceEntryValuedV1(
    Guid EventId,
    Guid CompanyId,
    Guid EntryMovementId,
    int EntryMovementLineNumber,
    long EntryVersion,
    Guid ShipmentId,
    Guid ProductId,
    Guid LabelId,
    string QuantityKg,
    Guid CurrencyId,
    InventoryExactCostRatioV1 UnitCostRatio,
    InventoryExactCostRatioV1 AmountRatio,
    decimal? UnitCostTl,
    decimal? AmountTl,
    DateTimeOffset AverageAsOf,
    long AverageLedgerVersion,
    DateOnly SaleDate,
    Guid? CompletionId,
    string RecordedBy,
    string? CompletedBy = null,
    DateOnly? CompletedOn = null);

public sealed record InventoryWeighingDifferenceEntryReversedV1(
    Guid EventId,
    Guid CompanyId,
    Guid EntryMovementId,
    int EntryMovementLineNumber,
    long EntryVersion,
    Guid OriginalEventId,
    Guid ReversalMovementId,
    Guid ShipmentId,
    string QuantityKg,
    Guid CurrencyId,
    InventoryExactCostRatioV1 AmountRatio,
    decimal? AmountTl,
    DateOnly ReversedOn,
    string ReversedBy);
