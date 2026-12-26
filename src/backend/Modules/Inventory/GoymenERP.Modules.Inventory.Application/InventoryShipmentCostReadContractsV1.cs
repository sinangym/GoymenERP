using GoymenERP.Modules.Inventory.Domain.Stock;

namespace GoymenERP.Modules.Inventory.Application;

public enum InventoryShipmentCostReadOutcomeV1 { Available = 1, NotFound = 2, Unreadable = 3 }

/// <summary>
/// One actual definite-shipment stock exit and its immutable TL stamp. No current average, invoice price,
/// USD or later cost-generation effect is substituted for the original stamp. Quantity/position and the
/// loading-instruction identities come from Inventory's original movement and recorded shipment envelope.
/// </summary>
/// <param name="CostStatus">
/// One of <see cref="InventoryCostStatusV1"/>, as it is now: Provisional becomes Final with the invoice while the stamp stays; the
/// difference follows every kilogram of the purchase alike (ALS-D176), this shipment's part is <paramref name="LateDifferenceTl"/>. Null: not known.
/// </param>
/// <param name="AccountClass">As it is now, whatever was corrected or invoiced since the goods left.</param>
/// <param name="AccountClassAtShipment">The class the goods were averaged in when they left; null while nobody had chosen one. It never changes.</param>
/// <param name="ClassCorrection">The last time somebody changed the class of the goods that had left; null when nobody did.</param>
/// <param name="LateDifferenceTl">
/// ALS-D176: what later purchase invoices added to these goods (or took), less what went back with returns. It is not in <paramref name="Tl"/>:
/// the two together are what the goods cost. Null when there is none.
/// </param>
/// <param name="SubcontractService">Stands beside <paramref name="Tl"/> and is never in it (URT-D131); null when no subcontractor made the goods.</param>
public sealed record InventoryShipmentCostLineV1(int MovementLineNumber, Guid LoadingInstructionId,
    Guid LoadingInstructionLineId, Guid AllocationId, Guid LabelId, string LabelCode, Guid ProductId,
    string ProductVersion, StockPartyKind OwnerKind, Guid OwnerId, StockPartyKind CustodianKind,
    Guid CustodianId, Guid LocationId, BlockState Block, decimal QuantityKg, InventoryMovementCostStampV1 Tl,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? AccountClass = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    StockOriginV1? Origin = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? CostStatus = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? AccountClassAtShipment = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    InventoryAccountClassCorrectionV1? ClassCorrection = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    InventoryShipmentServiceCostV1? SubcontractService = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    InventoryExactCostRatioV1? LateDifferenceTl = null)
{
    /// <summary>URT-D127: codes of <see cref="InventoryCostComponentsV1"/>. Not empty: a sale less this cost is a difference against the material, not a profit.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? MissingCostComponents => InventoryCostComponentsV1.MissingFrom(AccountClass);
}

/// <param name="Status">One of <see cref="InventorySubcontractProcessingCostStatusesV1"/>.</param>
/// <param name="Tl">Of the kilograms of the shipment as they left; null while an invoice is awaited, which is not zero.</param>
public sealed record InventoryShipmentServiceCostV1(string Status, string? Tl);

/// <param name="From">Unknown when no class had been chosen before.</param>
/// <param name="IsFirstClass">Nobody had chosen a class before: this completes the shipment and corrects nothing.</param>
public sealed record InventoryAccountClassCorrectionV1(string From, string To, Guid CorrectionId, DateTimeOffset At, string By, string Reason, bool IsFirstClass);

/// <summary>
/// Available means the original physical identity/provenance was read successfully. It is NOT a claim that
/// TL is known: a legacy/missing/unavailable stamp remains explicitly Unavailable on the line. The consumer
/// must admit that cost status independently. This read neither triggers nor authorizes Accounting/SMM.
/// </summary>
public sealed record InventoryShipmentCostReadV1(InventoryShipmentCostReadOutcomeV1 Outcome, Guid CompanyId,
    Guid ShipmentId, Guid MovementId, IReadOnlyList<InventoryShipmentCostLineV1> Lines, string SourceVersion,
    string? Reason = null, InventoryShipmentCostLateCompletionV1? LateCompletion = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<InventoryShipmentCostCorrectionV1>? Corrections = null);

/// <summary>
/// The cost a shipment got after it had left without one. The line's original stamp stays Unavailable and
/// <c>SourceVersion</c> keeps describing that original evidence, so a consumer reads this value separately.
/// Null while it waits (SAT-D534: at the average of the day of the sale, once every part of that stock has its cost).
/// </summary>
/// <param name="CompletionId">
/// Stable, shared with the weighing difference. A shipment whose invoice was cancelled waits again and gets a new completion with a new
/// id (SAT-D544); the read gives the one in force, or none while it waits. <c>Corrections</c> lists what cancelled invoices took back.
/// </param>
/// <param name="UnitCostTl">Null when the exact ratio is no decimal.</param>
/// <param name="AverageAsOf">The moment whose stock gives the average: the shipment's.</param>
/// <param name="ShipmentValueTl">The whole shipment at that average, a weighing difference included. To show and reconcile, not to post.</param>
/// <param name="WeighingEntryValueTl">The weighing difference's part of it; 0 when there was none.</param>
/// <param name="CostOfSalesAdjustmentTl">
/// The only amount to post to the cost of sales, signed; the opposite sign goes to stock. The late invoice or production cost has
/// already announced its own share of this shipment, so posting <paramref name="ShipmentValueTl"/> would count that share twice.
/// </param>
/// <param name="CompletedBy">The user whose command brought the missing cost.</param>
public sealed record InventoryShipmentCostLateCompletionV1(Guid CompletionId, long Version, decimal? UnitCostTl,
    InventoryExactCostRatioV1 UnitCostRatio, DateTimeOffset AverageAsOf, DateTimeOffset CompletedAtUtc,
    InventoryExactCostRatioV1 ShipmentValueTl, InventoryExactCostRatioV1 WeighingEntryValueTl,
    InventoryExactCostRatioV1 CostOfSalesAdjustmentTl, string CompletedBy);

/// <summary>The consumer proves its real Logistics shipment/movement linkage and its own fresh authority.</summary>
public interface IInventoryShipmentCostReadPortV1
{
    Task<InventoryShipmentCostReadV1> GetAsync(Guid companyId, Guid shipmentId, Guid movementId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves the one original movement from Inventory's immutable shipment command/result and source identity,
    /// then validates the same outbox/line/stamp evidence as GetAsync. The caller supplies no guessed movement id.
    /// Unknown and foreign shipments are indistinguishable NotFound; inconsistent or ambiguous evidence is Unreadable.
    /// This adds neither authority nor an Accounting trigger; consumers retain their own fresh admission fences.
    /// </summary>
    Task<InventoryShipmentCostReadV1> GetByShipmentAsync(Guid companyId, Guid shipmentId,
        CancellationToken cancellationToken = default);
}
