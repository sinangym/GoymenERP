using GoymenERP.BuildingBlocks.Messaging;

namespace GoymenERP.Modules.Inventory.Application;

public interface IInventoryPurchaseInvoiceCostStoreV1
{
    Task ApplyAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken = default);
}

/// <summary>The owner store repeats validation and deduplicates its committed effects before Work acknowledges delivery.</summary>
public sealed class InventoryPurchaseInvoiceCostInboxConsumerV1(IInventoryPurchaseInvoiceCostStoreV1 store) : IWorkInboxConsumerV1
{
    public Task HandleAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken) => store.ApplyAsync(envelope, cancellationToken);
}

public static class InventoryPurchaseInvoiceCostDifferenceV1
{
    public const string EventType = "inventory.purchase-invoice-cost-difference.proposed.v1";
    public const string AggregateType = "Inventory.PurchaseInvoiceCost";
}

/// <summary>Immutable valuation only. No physical movement, historical issue stamp or journal is rewritten.</summary>
public sealed record InventoryPurchaseInvoiceCostReceiptResultV1(Guid InvoiceLineId, int InvoiceLineNo, Guid AcceptanceId,
    Guid MovementId, int MovementLineNumber, Guid LabelId, Guid ProductId, Guid LocationId,
    decimal MatchedQuantity, decimal AcceptedQuantity, InventoryExactCostRatioV1 InvoicedKg,
    InventoryExactCostRatioV1 InvoiceTlValue, InventoryExactCostRatioV1 PreviouslyRecognizedTlValue,
    InventoryExactCostRatioV1 SourceDifference, long ReceiptCostStampVersion);

/// <summary>All source differences for one original receipt position are applied together; invoice line ordering
/// cannot introduce intermediate-average rounding or allocate a capped residual to an arbitrary line.</summary>
public sealed record InventoryPurchaseInvoiceCostPositionResultV1(Guid ProductId, Guid LocationId,
    InventoryExactCostRatioV1 SourceDifference, InventoryExactCostRatioV1 AbsorbedDifference,
    InventoryExactCostRatioV1 UnabsorbedDifference, InventoryExactCostRatioV1 RecordedPoolValueEffect,
    InventoryExactCostRatioV1 AverageRoundingDifference, long PoolVersion);

/// <summary>The exact residual belongs to Accounting's separate SMM suggestion. It is not rounded by an event adapter.</summary>
public sealed record InventoryPurchaseInvoiceCostApplicationResultV1(Guid CompanyId, Guid InvoiceId, long InvoiceVersion,
    Guid SourceEventId, Guid AdmissionId, DateOnly InvoiceDate, InventoryPurchaseInvoiceOfficialDocumentV1 OfficialDocument,
    string SourceSha256, IReadOnlyList<InventoryPurchaseInvoiceCostReceiptResultV1> Receipts,
    IReadOnlyList<InventoryPurchaseInvoiceCostPositionResultV1> Positions, Guid? CostDifferenceEventId,
    InventoryExactCostRatioV1 UnabsorbedTlDifference,
    IReadOnlyList<InventoryPurchaseFirstCostRecognitionV1>? InitialRecognitions = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<InventoryUnorderedBaseUnitCostRecognitionV1>? UnorderedBaseUnitRecognitions = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<InventoryUnorderedBaseUnitInvoiceShareV1>? UnorderedBaseUnitInvoiceShares = null);

/// <summary>GOV-D17/URN-D27: only this actual invoiced base-unit share has a proven cost. Uninvoiced quantity
/// remains pending; the whole physical pool is not a known average until its complete quantity is valued.</summary>
public sealed record InventoryUnorderedBaseUnitInvoiceShareV1(string ShareVersion, Guid CompanyId, Guid InvoiceId,
    long InvoiceVersion, Guid SourceEventId, Guid AdmissionId, Guid InvoiceLineId, int InvoiceLineNo,
    InventoryPurchaseInvoiceUnorderedGoodsCostSourceV1 Source, decimal AcceptedQuantity, decimal MatchedQuantity,
    InventoryExactCostRatioV1 InvoiceValue, InventoryExactCostRatioV1 CumulativeQuantity,
    InventoryExactCostRatioV1 CumulativeInvoiceValue, string PhysicalSourceJson, string PhysicalSourceSha256,
    bool PoolRecognized, InventoryUnorderedBaseUnitCostRecognitionV1? Recognition);

/// <summary>BS-1 first recognition, distinct from a late difference against a known receipt stamp.
/// Exact physical/profile evidence is retained; uninvoiced material stays pending.</summary>
public sealed record InventoryPurchaseFirstCostRecognitionV1(string AllocationVersion,
    Guid InvoiceLineId, int InvoiceLineNo, Guid ProductId,
    InventoryExactCostRatioV1 InvoicedPhysicalKg, InventoryExactCostRatioV1 InvoiceTlValue,
    InventoryExactCostRatioV1 ConsumedQuantityKg, decimal ConsumedTlAmount,
    InventoryExactCostRatioV1 ConsumedExactTlAmount, InventoryExactCostRatioV1 ConsumedRoundingResidue,
    Guid CurrencyId, Guid MoneyProfileId, long MoneyProfileVersion, int MoneyScale, DateOnly MoneyEffectiveOn,
    IReadOnlyList<InventoryPurchaseFirstCostReceiptV1> Receipts,
    IReadOnlyList<InventoryPurchaseFirstCostPositionV1> Positions);

/// <summary>Actual receipt fractions beneath a single invoice-line rounding component.
/// No receipt is assigned a separately rounded SMM amount or a fictitious production identity.</summary>
public sealed record InventoryPurchaseFirstCostReceiptV1(Guid AcceptanceId, Guid ReceiptMovementId,
    Guid RootLabelId, Guid ReceiptLocationId, decimal MatchedQuantity, decimal AcceptedQuantity,
    InventoryExactCostRatioV1 AcceptedPhysicalKg, InventoryExactCostRatioV1 InvoicedPhysicalKg,
    InventoryExactCostRatioV1 InvoiceTlValue, InventoryExactCostRatioV1 ConsumedQuantityKg,
    InventoryExactCostRatioV1 ConsumedExactTlAmount, string PhysicalSourceJson, string PhysicalSourceSha256);

public sealed record InventoryPurchaseFirstCostPositionV1(Guid LocationId, string LocationCode,
    InventoryExactCostRatioV1 InvoicedQuantityKg, InventoryExactCostRatioV1 TlValue,
    InventoryExactCostRatioV1 RecordedPoolValueEffect, InventoryExactCostRatioV1 AverageRoundingResidue,
    long PoolVersion, bool IncludedInCompanyPool);
