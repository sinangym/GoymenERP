using GoymenERP.BuildingBlocks.Messaging;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>Purchasing's immutable invoice identity. A document proof is not a new invoice or a current-file lookup.</summary>
public sealed record InventoryPurchaseInvoiceOfficialDocumentV1(Guid DocumentId, long DocumentVersion, string Sha256, Guid Ettn);

/// <summary>Both quantities are frozen by the actual Purchasing owner in the same order unit. The Inventory owner
/// verifies the referenced receipt and its physical kg; no current Product conversion or inferred label is used.
/// AK-3b (ALS-D121): <c>MeasuredQuantityKg</c> is set for a piece-line share only — the kilograms Purchasing recorded as weighed
/// for the whole acceptance. Inventory requires its own immutable receipt to be that piece receipt with exactly those kilograms
/// before it applies kg = weighed × matched pieces ÷ accepted pieces.</summary>
public sealed record InventoryPurchaseInvoiceReceiptCostShareV1(Guid AcceptanceId, Guid OrderId, Guid OrderLineId,
    long OrderVersion, decimal MatchedQuantity, decimal AcceptedQuantity,
    IReadOnlyList<InventoryPurchaseInvoiceReceiptAdjustmentV1>? ReceiptAdjustments = null, decimal? MeasuredQuantityKg = null);

public sealed record InventoryPurchaseInvoiceReceiptAdjustmentV1(Guid AdjustmentId, decimal UndoQuantity, bool IsSupplierReturn);

public sealed record InventoryPurchaseInvoiceGoodsCostSourceV1(Guid ProductId, Guid UnitId, decimal InvoiceQuantity,
    IReadOnlyList<InventoryPurchaseInvoiceReceiptCostShareV1> Receipts);

/// <summary>Only official net cost enters Inventory. VAT/withholding, service and expense amounts are not stock cost.</summary>
public sealed record InventoryPurchaseInvoiceCostLineV1(Guid LineId, int LineNo, string? ItemType, string? LinePurpose,
    decimal? Net, decimal? FunctionalNet, InventoryPurchaseInvoiceGoodsCostSourceV1? GoodsCostSource = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    InventoryPurchaseInvoiceUnorderedGoodsCostSourceV1? UnorderedGoodsCostSource = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    InventoryPurchaseInvoiceFiscalQuantityProofV1? QuantityProof = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<InventoryPurchaseInvoiceUnorderedGoodsCostSourceV1>? UnorderedGoodsCostShares = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<InventoryPurchaseInvoiceSubcontractSourceV1>? SubcontractTaxSources = null);

/// <summary>The accepted subcontract service an invoice line charges for; the amounts stay the invoice's.</summary>
public sealed record InventoryPurchaseInvoiceSubcontractSourceV1(Guid OrderId, long OrderVersion, Guid AcceptanceId);

/// <summary>A service line in Turkish lira and the subcontract orders it charges for.</summary>
public sealed record InventoryPurchaseInvoiceSubcontractServiceV1(Guid InvoiceLineId, int InvoiceLineNo, decimal NetTl, IReadOnlyList<Guid> OrderIds);

public sealed record InventoryPurchaseInvoiceCostSourceV1(Guid CompanyId, Guid InvoiceId, long Version,
    Guid AdmissionId, Guid CurrencyId, decimal? Net, decimal? FunctionalNet, DateOnly InvoiceDate,
    string? FinalizedBy, IReadOnlyList<InventoryPurchaseInvoiceCostLineV1>? Lines,
    InventoryPurchaseInvoiceOfficialDocumentV1? OfficialDocument = null);

public static class InventoryPurchaseInvoiceCostInboxV1
{
    public const string SourceName = "purchasing";
    public const string EventType = "purchasing.invoice.finalized.v1";
    public const string ConsumerName = "inventory.purchase-invoice-cost";
    public static IReadOnlyList<WorkInboxSubscriptionV1> Subscriptions { get; } = [new(SourceName, EventType, 1)];

    /// <summary>
    /// What the host subscribes to once it declares <see cref="InventoryOutboxContractV1.Publishes"/> for Inventory's source. Without the
    /// second one an invoice whose goods were on the way never reaches the average.
    /// </summary>
    public static IReadOnlyList<WorkInboxSubscriptionV1> SubscriptionsWithArrivals { get; } =
        [.. Subscriptions, new(InventoryOutboxContractV1.SourceName, InventoryArrivingInvoiceCostOutboxV1.DueEventType, InventoryArrivingInvoiceCostOutboxV1.SchemaVersion)];
}

/// <summary>One exact official invoice-line share. This proves neither initial cost recognition nor where a later
/// cost difference is absorbed: those require the actual Inventory receipt/stamp/pool under the owner transaction.</summary>
public sealed record InventoryPurchaseInvoiceCostReceiptV1(Guid InvoiceLineId, int InvoiceLineNo,
    Guid ProductId, Guid UnitId, Guid AcceptanceId, Guid OrderId, Guid OrderLineId, long OrderVersion,
    decimal MatchedQuantity, decimal AcceptedQuantity, InventoryExactCostRatioV1 TlNetShare,
    IReadOnlyList<InventoryPurchaseInvoiceReceiptAdjustmentV1>? ReceiptAdjustments = null, decimal? MeasuredQuantityKg = null);

public sealed record InventoryPurchaseInvoiceCostProjectionV1(Guid CompanyId, Guid InvoiceId, long InvoiceVersion,
    Guid AdmissionId, DateOnly InvoiceDate, string FinalizedBy, InventoryPurchaseInvoiceOfficialDocumentV1 OfficialDocument,
    IReadOnlyList<InventoryPurchaseInvoiceCostReceiptV1> Receipts,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<InventoryPurchaseInvoiceUnorderedReceiptCostV1>? UnorderedReceipts = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<InventoryPurchaseInvoiceSubcontractServiceV1>? SubcontractServices = null);

/// <summary>Distinct genuine NOPO identity; it never supplies a fabricated PO or kilogram share.</summary>
public sealed record InventoryPurchaseInvoiceUnorderedGoodsCostSourceV1(Guid ReviewId, string ReviewSha256, long SourceInvoiceVersion,
    Guid AcceptanceId, Guid AcceptanceLineId, long AcceptanceVersion, Guid ReceiptId, Guid MovementId, Guid LabelId,
    string LabelVersion, Guid ProductId, string ProductVersion, Guid UnitId, Guid UnitProfileId,
    long UnitProfileVersion, int QuantityScale, decimal MatchedQuantity,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    decimal? AcceptedQuantity = null);
public sealed record InventoryPurchaseInvoiceFiscalQuantityProofV1(Guid SourceLineId, Guid ProductId, Guid UnitId,
    decimal Quantity, Guid UnitProfileId, long UnitProfileVersion, int QuantityScale);
public sealed record InventoryPurchaseInvoiceUnorderedReceiptCostV1(Guid InvoiceLineId, int InvoiceLineNo,
    InventoryPurchaseInvoiceUnorderedGoodsCostSourceV1 Source, InventoryExactCostRatioV1 TlNetValue);
/// <summary>Initial full untouched base-unit receipt recognition, retained in the existing invoice-cost effect ledger.
/// This is not a historical movement stamp rewrite, SMM allocation or a late cost-difference proposal.</summary>
public sealed record InventoryUnorderedBaseUnitCostRecognitionV1(string RecognitionVersion, Guid CompanyId,
    Guid InvoiceId, long InvoiceVersion, Guid SourceEventId, Guid AdmissionId, Guid InvoiceLineId, int InvoiceLineNo,
    Guid AcceptanceId, Guid AcceptanceLineId, Guid ReceiptId, Guid MovementId, Guid LabelId, Guid ProductId, Guid LocationId,
    Guid UnitId, Guid UnitProfileId, long UnitProfileVersion, int QuantityScale, decimal Quantity,
    Guid CurrencyId, InventoryExactCostRatioV1 InvoiceValue, decimal AverageCostPerBaseUnit,
    InventoryExactCostRatioV1 RecordedPoolValue, InventoryExactCostRatioV1 AverageRoundingResidue,
    long PoolVersionBefore, long PoolVersionAfter, long LabelVersionBefore, long LabelVersionAfter,
    string PhysicalSourceJson, string PhysicalSourceSha256);
