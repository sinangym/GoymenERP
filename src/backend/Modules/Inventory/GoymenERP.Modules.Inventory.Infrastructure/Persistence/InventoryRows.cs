namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>A row of the server-resolved company (ADR-002): its company is set once and never changes.</summary>
internal interface IInventoryTenantRow
{
    Guid CompanyId { get; }
}

/// <summary>
/// A stored <see cref="Domain.Lots.MaterialLot"/> (DEC-PRD-003). Append-only in this slice: nothing
/// updates it, so its version stays 1; the version and row version are there for a later, decided
/// completion of its facts (Ö3). Every label of the company references it by (company, lot).
/// </summary>
internal sealed class LotRow : IInventoryTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid ProductId { get; set; }
    public string? HeatNumber { get; set; }
    public string? CoilNumber { get; set; }
    public long Version { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
}

/// <summary>
/// A stored <see cref="Domain.Labels.MaterialLabel"/>: its identity facts, and a version bumped by
/// every write that touches the label (its stock, prints or attachments). Two writes that read the
/// same version cannot both commit: that is the persistent race guard of one physical piece.
/// </summary>
internal sealed class LabelRow : IInventoryTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public Guid ProductId { get; set; }
    public int CostClass { get; set; }
    public string? ProductVersion { get; set; }
    public int StockQuantityKind { get; set; } = 1;
    public Guid? StockUnitId { get; set; }
    public Guid? StockUnitProfileId { get; set; }
    public long? StockUnitProfileVersion { get; set; }
    public int? StockQuantityScale { get; set; }
    public Guid LotId { get; set; }
    public string? HeatNumber { get; set; }
    public string? CoilNumber { get; set; }
    public int? Classification { get; set; }

    /// <summary>
    /// STK-S9 (BS-5): the label's production status (1 = UsableRemnant), written once when a Manufacturing output
    /// creates the label and never modified (it is not in the label's modifiable columns). Null for every other label.
    /// </summary>
    public int? ProductionStatus { get; set; }
    public string RequiredDocumentsJson { get; set; } = "[]";
    public long Version { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>One print of a label, in its sequence. Append-only.</summary>
internal sealed class LabelPrintRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid LabelId { get; set; }
    public int Sequence { get; set; }
    public DateTimeOffset PrintedAtUtc { get; set; }
    public string PrintedBy { get; set; } = string.Empty;
    public string? Reason { get; set; }
}

/// <summary>One document attached to a label, in its sequence. Append-only.</summary>
internal sealed class LabelDocumentRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid LabelId { get; set; }
    public int Sequence { get; set; }
    public string Kind { get; set; } = string.Empty;
    public DateTimeOffset AttachedAtUtc { get; set; }
    public string AttachedBy { get; set; } = string.Empty;
}

/// <summary>One immutable same-company split or merge event (DEC-LBL-002/003).</summary>
internal sealed class LabelTransformationRow : IInventoryTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public int Kind { get; set; }
    public DateTimeOffset OccurredAtUtc { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>A source-label edge captured before its whole balance is consumed.</summary>
internal sealed class LabelTransformationInputRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid TransformationId { get; set; }
    public int Sequence { get; set; }
    public Guid LabelId { get; set; }
    public long LabelVersion { get; set; }
    public int QuantityKind { get; set; } = 1;
    public decimal? StoredQuantityKg { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public decimal QuantityKg { get => QuantityKind == 1 && StoredQuantityKg is { } value ? value : throw new InvalidOperationException("A base-unit genealogy edge is not kilograms."); set => StoredQuantityKg = value; }
    public decimal? BaseQuantity { get; set; }
    public Guid? UnitId { get; set; }
    public Guid? UnitProfileId { get; set; }
    public long? UnitProfileVersion { get; set; }
    public int? QuantityScale { get; set; }
    /// <summary>KLN-D119 (AK-2): the piece count; null on a label that does not track pieces.</summary>
    public int? PieceCount { get; set; }
}

/// <summary>An output-label edge captured when its new physical identity is created.</summary>
internal sealed class LabelTransformationOutputRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid TransformationId { get; set; }
    public int Sequence { get; set; }
    public Guid LabelId { get; set; }
    public long LabelVersion { get; set; }
    public int QuantityKind { get; set; } = 1;
    public decimal? StoredQuantityKg { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public decimal QuantityKg { get => QuantityKind == 1 && StoredQuantityKg is { } value ? value : throw new InvalidOperationException("A base-unit genealogy edge is not kilograms."); set => StoredQuantityKg = value; }
    public decimal? BaseQuantity { get; set; }
    public Guid? UnitId { get; set; }
    public Guid? UnitProfileId { get; set; }
    public long? UnitProfileVersion { get; set; }
    public int? QuantityScale { get; set; }
    /// <summary>KLN-D119 (AK-2): the piece count; null on a label that does not track pieces.</summary>
    public int? PieceCount { get; set; }
}

/// <summary>
/// A stored <see cref="Domain.Movements.StockMovement"/>. Append-only: a wrong movement is corrected
/// by a new linked movement (T13), never by editing this one. <see cref="PayloadHash"/> is the
/// canonical content, so the same id offered again is either the same movement (a replay) or a
/// conflict.
/// </summary>
internal sealed class MovementRow : IInventoryTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public int Kind { get; set; }
    public DateTimeOffset OccurredAtUtc { get; set; }
    public string SourceKind { get; set; } = string.Empty;
    public Guid SourceId { get; set; }
    public Guid? SourceLineId { get; set; }
    public int SourceGrain { get; set; }
    public int CostStatus { get; set; }
    public decimal? CostAmount { get; set; }
    public Guid? CostCurrencyId { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// The grain one source is answered at for one movement kind: whole or line by line (#293 ORG
/// P3-1). Written with the source's first movement, never changed; every movement references it by
/// (company, kind, source kind, source, grain), so SQL itself refuses a whole movement of a source
/// answered by lines and the other way round. Append-only.
/// </summary>
internal sealed class SourceGrainRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public int Kind { get; set; }
    public string SourceKind { get; set; } = string.Empty;
    public Guid SourceId { get; set; }
    public int Grain { get; set; }
}

/// <summary>One line of a stored movement: a position and a kilogram amount. Append-only.</summary>
internal abstract class MovementLineStorageRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid MovementId { get; set; }
    public int LineNumber { get; set; }
    public int Direction { get; set; }
    public int OwnerKind { get; set; }
    public Guid OwnerId { get; set; }
    public int CustodianKind { get; set; }
    public Guid CustodianId { get; set; }
    public Guid LocationId { get; set; }
    public Guid LabelId { get; set; }
    public Guid ProductId { get; set; }
    public int Block { get; set; }
    public int QuantityKind { get; set; } = 1;
}

internal sealed class MovementLineRow : MovementLineStorageRow
{
    public decimal QuantityKg { get; set; }
    public int? PieceCount { get; set; }
}

internal sealed class BaseUnitMovementLineRow : MovementLineStorageRow
{
    public BaseUnitMovementLineRow() { QuantityKind = 2; }
    public decimal BaseQuantity { get; set; }
    public Guid UnitId { get; set; }
    public Guid UnitProfileId { get; set; }
    public long UnitProfileVersion { get; set; }
    public int QuantityScale { get; set; }
}

/// <summary>
/// The current quantity of one physical position (§5's four facts + label, product and block).
/// Only its quantity ever changes, and only together with the movement that changes it.
/// </summary>
internal abstract class BalanceStorageRow : IInventoryTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public int OwnerKind { get; set; }
    public Guid OwnerId { get; set; }
    public int CustodianKind { get; set; }
    public Guid CustodianId { get; set; }
    public Guid LocationId { get; set; }
    public Guid LabelId { get; set; }
    public Guid ProductId { get; set; }
    public int Block { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public int QuantityKind { get; set; } = 1;
}

internal sealed class BalanceRow : BalanceStorageRow
{
    public decimal QuantityKg { get; set; }
    public int? PieceCount { get; set; }
}

internal sealed class BaseUnitBalanceRow : BalanceStorageRow
{
    public BaseUnitBalanceRow() { QuantityKind = 2; }
    public decimal BaseQuantity { get; set; }
    public Guid UnitId { get; set; }
    public Guid UnitProfileId { get; set; }
    public long UnitProfileVersion { get; set; }
    public int QuantityScale { get; set; }
}

/// <summary>
/// One physical-stock allocation. Its immutable position identifies the exact free balance the
/// allocation protects. Only remaining kg, status and version change when a definite shipment
/// consumes it; allocation creation/release policies are outside this predecessor.
/// </summary>
internal abstract class AllocationStorageRow : IInventoryTenantRow
{
    public int QuantityKind { get; set; } = 1;
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public int OwnerKind { get; set; }
    public Guid OwnerId { get; set; }
    public int CustodianKind { get; set; }
    public Guid CustodianId { get; set; }
    public Guid LocationId { get; set; }
    public Guid LabelId { get; set; }
    public int Block { get; set; }
    public string? DemandKind { get; set; }
    public Guid? DemandId { get; set; }
    public Guid? DemandLineId { get; set; }
    public Guid? DemandProductId { get; set; }
    public string? DemandProductVersion { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset? ReservedUntilUtc { get; set; }

    public int Status { get; set; }
    public long Version { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public DateTimeOffset? ReleasedAtUtc { get; set; }
    public string? ReleaseReason { get; set; }


    /// <summary>
    /// KLN-D39: a sales allocation whose label is of another, similar product ("muadil") than the demand product. Only a
    /// sales order line allocation can carry it; it is fixed at create and never changes.
    /// </summary>
    public bool IsSubstitute { get; set; }
}

internal sealed class AllocationRow : AllocationStorageRow
{
    public decimal AllocatedKg { get; set; }
    public decimal RemainingKg { get; set; }
    public decimal? ReleasedKg { get; set; }
    public int? AllocatedPieces { get; set; }
    public int? RemainingPieces { get; set; }
}

internal sealed class BaseUnitAllocationRow : AllocationStorageRow
{
    public BaseUnitAllocationRow() { QuantityKind = 2; }
    public decimal AllocatedBaseQuantity { get; set; }
    public decimal RemainingBaseQuantity { get; set; }
    public Guid UnitId { get; set; }
    public Guid UnitProfileId { get; set; }
    public long UnitProfileVersion { get; set; }
    public int QuantityScale { get; set; }
}

/// <summary>
/// INV-AL-1 change: one append-only history fact of an allocation change. A resize names the same allocation as
/// source and target (its version moved from <see cref="SourceVersion"/> to <see cref="SourceVersion"/> + 1); a move
/// names the released source and the new target allocation (version 1). Kilograms are the remaining kilograms before
/// (source) and after (target). One change per source version: (company, source allocation, source version) is unique.
/// </summary>
internal abstract class AllocationChangeStorageRow : IInventoryTenantRow
{
    public int QuantityKind { get; set; } = 1;
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public int Kind { get; set; }
    public Guid SourceAllocationId { get; set; }
    public long SourceVersion { get; set; }
    public Guid SourceLabelId { get; set; }
    public Guid TargetAllocationId { get; set; }
    public Guid TargetLabelId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string ChangedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset ChangedAtUtc { get; set; }
}

internal sealed class AllocationChangeRow : AllocationChangeStorageRow
{
    public decimal SourceRemainingKg { get; set; }
    public decimal TargetRemainingKg { get; set; }
}

internal sealed class BaseUnitAllocationChangeRow : AllocationChangeStorageRow
{
    public BaseUnitAllocationChangeRow() { QuantityKind = 2; }
    public decimal SourceRemainingBaseQuantity { get; set; }
    public decimal TargetRemainingBaseQuantity { get; set; }
    public Guid UnitId { get; set; }
    public Guid UnitProfileId { get; set; }
    public long UnitProfileVersion { get; set; }
    public int QuantityScale { get; set; }
}

/// <summary>
/// The moving-average purchase cost ledger of one (company, location, product) position (SAT-D262). One current-state row;
/// its Version is the expected-version fence and RowVersion the concurrency token. A known row holds the weighted kg and
/// the 4-decimal average per stock kg; an unreadable row holds a reason and neither number (unknown is never zero). No row
/// reads as NoSource. Only Inventory writes it; Sales reads the figure through the versioned port.
/// </summary>
internal sealed class AverageCostLedgerRow : IInventoryTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid LocationId { get; set; }
    public Guid ProductId { get; set; }
    public int CostClass { get; set; }
    public int Status { get; set; }
    public int? UnreadableReason { get; set; }
    public decimal? QuantityKg { get; set; }
    public decimal? AverageCostPerKg { get; set; }
    public long Version { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// One unpublished Inventory-owned event stored in the producer transaction. This slice has no
/// dispatcher and never mutates publication state; the row is append-only.
/// </summary>
internal sealed class InventoryOutboxRow : IInventoryTenantRow
{
    public ulong Position { get; set; }
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public int SchemaVersion { get; set; }
    public string SourceOperation { get; set; } = string.Empty;
    public string AggregateType { get; set; } = string.Empty;
    public Guid AggregateId { get; set; }
    public long AggregateVersion { get; set; }
    public long Sequence { get; set; }
    public string PayloadJson { get; set; } = string.Empty;
    public DateTimeOffset OccurredAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public string? CausationId { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }
}

/// <summary>Organization's company, referenced by identity only (the table is Organization's, not migrated here).</summary>
internal sealed class OrganizationCompanyReference
{
    public Guid Id { get; set; }
}

/// <summary>
/// Organization's location, referenced by (company, id) so a row can never point at another
/// company's location (ADR-002 composite key; the table is Organization's, not migrated here).
/// </summary>
internal sealed class OrganizationLocationReference
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
}

/// <summary>
/// A stored opening count (INV-OPEN-1): the count document every opening receipt comes from. Company,
/// location, counted-on date and the physical sheet's reference; no personal name (the recorder is in the
/// audit). <see cref="ContentHash"/> is the canonical content, so the same id again is a replay or a
/// conflict. Append-only.
/// </summary>
internal sealed class OpeningCountRow : IInventoryTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid LocationId { get; set; }
    public DateOnly CountedOn { get; set; }
    public string SheetReference { get; set; } = string.Empty;
    public string ContentHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// One counted piece of an opening count, in its order. The line id is also the id of its one receipt
/// movement, which the schema requires to exist (a line is never without its posted receipt). Append-only.
/// </summary>
internal sealed class OpeningCountLineRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid CountId { get; set; }
    public int LineNumber { get; set; }
    public Guid LineId { get; set; }
    public Guid LabelId { get; set; }
    public Guid LotId { get; set; }
    public decimal QuantityKg { get; set; }

    /// <summary>KIM-D128 (B5): the counted pieces of a long product's label; null = the label does not track pieces.</summary>
    public int? PieceCount { get; set; }
}

/// <summary>
/// One ADR-011 command of the company (INV-OPEN-1 part 2): the key is (company, command, SHA-256 of the
/// trimmed Idempotency-Key, uppercase hex); the actor and the canonical payload hash decide replay versus
/// conflict; <see cref="ResultJson"/> is the answer a replay repeats — a success or an authorized terminal
/// refusal (§7) — with the first <see cref="CorrelationId"/>. Append-only.
/// </summary>
internal sealed class InventoryCommandRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public Guid? TargetId { get; set; }
    public string ResultJson { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

/// <summary>
/// ST-05 / AT-037: one physical count of one stocked label (DEC-STK-007). The counted position, the label version
/// and book kg the counter saw, the counted kg and the mandatory reason are kept exactly as recorded; a count
/// changes no stock. <see cref="PayloadHash"/> is the canonical request, so the same id again is a replay or a
/// conflict. The recorder is kept for the fail-closed maker≠checker rule and the audit. Append-only.
/// </summary>
internal sealed class StockCountRow : IInventoryTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid LabelId { get; set; }
    public long LabelVersion { get; set; }
    public int OwnerKind { get; set; }
    public Guid OwnerId { get; set; }
    public int CustodianKind { get; set; }
    public Guid CustodianId { get; set; }
    public Guid LocationId { get; set; }
    public Guid ProductId { get; set; }
    public int Block { get; set; }
    public decimal BookKg { get; set; }
    public decimal CountedKg { get; set; }
    /// <summary>KLN-D119 (AK-2): the book and counted pieces of a piece-tracking label; both null on a kg-only label.</summary>
    public int? BookPieceCount { get; set; }
    public int? CountedPieceCount { get; set; }
    public DateTimeOffset CountedAtUtc { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// The one decision on a count difference: approved with the adjustment movement it posted (the schema requires
/// that movement), or rejected with none. The key (company, count) allows exactly one decision. Append-only.
/// </summary>
internal sealed class StockCountDecisionRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid CountId { get; set; }
    public int Decision { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Guid? MovementId { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset DecidedAtUtc { get; set; }
    public string DecidedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// ST-02 scrap write-off: part or all of one stocked label recorded as scrap. The scrapped position, the label
/// version and book kg the recorder saw, the scrap kg and the mandatory reason are kept exactly as recorded; a
/// recorded scrap changes no stock. <see cref="PayloadHash"/> is the canonical request, so the same id again is a
/// replay or a conflict. The recorder is kept for the fail-closed maker≠checker rule and the audit. Append-only.
/// </summary>
internal sealed class StockScrapRow : IInventoryTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid LabelId { get; set; }
    public long LabelVersion { get; set; }
    public int OwnerKind { get; set; }
    public Guid OwnerId { get; set; }
    public int CustodianKind { get; set; }
    public Guid CustodianId { get; set; }
    public Guid LocationId { get; set; }
    public Guid ProductId { get; set; }
    public int Block { get; set; }
    public int QuantityKind { get; set; } = 1;
    public decimal? BookKg { get; set; }
    public decimal? ScrapKg { get; set; }
    public decimal? BookBaseQuantity { get; set; }
    public decimal? ScrapBaseQuantity { get; set; }
    public Guid? UnitId { get; set; }
    public Guid? UnitProfileId { get; set; }
    public long? UnitProfileVersion { get; set; }
    public int? QuantityScale { get; set; }
    /// <summary>KLN-D119 (AK-2b): the book and scrapped pieces of a piece-tracking label; both null on a kg-only label.</summary>
    public int? BookPieceCount { get; set; }
    public int? ScrapPieceCount { get; set; }
    public DateTimeOffset ScrappedAtUtc { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// URT-D38 (AG-042): the receipt document of a customer's own goods. The document number/date and the weighing ticket are
/// nullable columns; whether they may be missing is the domain's evidence rule, not the schema's. Append-only.
/// </summary>
internal sealed class CustomerGoodsReceiptRow : IInventoryTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid OwnerPartyId { get; set; }
    public Guid OwnerCompanyAccountId { get; set; }
    /// <summary>The party and account versions the eligibility was measured at.</summary>
    public string OwnerPartyVersion { get; set; } = string.Empty;
    public string OwnerAccountVersion { get; set; } = string.Empty;
    public Guid LocationId { get; set; }
    public DateOnly ReceivedOn { get; set; }
    public string DocumentNumber { get; set; } = string.Empty;
    public DateOnly DocumentDate { get; set; }
    public string WeighingTicketNumber { get; set; } = string.Empty;
    public string? Note { get; set; }
    /// <summary>The waiting record this receipt completed; at most one receipt names it, for the same owner.</summary>
    public Guid? ArrivalId { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// Customer goods waiting for their document or weighing (Q-20261222-11 = A). Not stock: nothing but the receipt that completes
/// it refers to this row. Whether it still waits is derived from that receipt. Append-only.
/// </summary>
internal sealed class CustomerGoodsArrivalRow : IInventoryTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid OwnerPartyId { get; set; }
    public Guid OwnerCompanyAccountId { get; set; }
    public string OwnerPartyVersion { get; set; } = string.Empty;
    public string OwnerAccountVersion { get; set; } = string.Empty;
    public Guid LocationId { get; set; }
    public DateTimeOffset ArrivedAtUtc { get; set; }
    public string TemporaryReference { get; set; } = string.Empty;
    public bool DocumentMissing { get; set; }
    public bool WeighingMissing { get; set; }
    public string ResponsiblePerson { get; set; } = string.Empty;
    /// <summary>What the customer declared; never a stock quantity.</summary>
    public decimal? DeclaredKg { get; set; }
    public string? Note { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>One received piece. The line id is also the id of its one receipt movement, which the schema requires. Append-only.</summary>
internal sealed class CustomerGoodsReceiptLineRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid LineId { get; set; }
    public Guid ReceiptId { get; set; }
    public int LineNumber { get; set; }
    public Guid LabelId { get; set; }
    public string ProductCode { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public decimal QuantityKg { get; set; }
    public int? PieceCount { get; set; }
}

/// <summary>The one undo of a received line with the reverse movement it posted. The key (company, line) allows one. Append-only.</summary>
internal sealed class CustomerGoodsReceiptReversalRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid LineId { get; set; }
    public Guid MovementId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset ReversedAtUtc { get; set; }
    public string ReversedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// The one decision on a scrap: approved with the scrap movement it posted (the schema requires that movement), or
/// rejected with none. The key (company, scrap) allows exactly one decision. Append-only.
/// </summary>
internal sealed class StockScrapDecisionRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid ScrapId { get; set; }
    public int Decision { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Guid? MovementId { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset DecidedAtUtc { get; set; }
    public string DecidedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// SAT-D304 opening-stock cost submission: the manually entered base-currency unit cost per stock kilogram of one
/// (location, product) position, with its mandatory reason. A submission changes no cost ledger.
/// <see cref="PayloadHash"/> is the canonical request, so the same id again is a replay or a conflict. The submitter is
/// kept for the maker≠checker rule and the audit. Append-only.
/// </summary>
internal sealed class OpeningCostRow : IInventoryTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid LocationId { get; set; }
    public Guid ProductId { get; set; }
    public int CostClass { get; set; }
    public decimal UnitCostPerKg { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// The one decision on an opening-cost submission: approved with the company's own stock on hand it costed (the schema
/// requires a positive figure), or rejected with none. The key (company, submission) allows exactly one decision.
/// Append-only.
/// </summary>
internal sealed class OpeningCostDecisionRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid OpeningCostId { get; set; }
    public int Decision { get; set; }
    public string Reason { get; set; } = string.Empty;
    public decimal? CostedStockKg { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset DecidedAtUtc { get; set; }
    public string DecidedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>INV-R20 same-company transfer header. Only lifecycle status/version/update time may advance.</summary>
internal sealed class InventoryTransferRow : IInventoryTenantRow
{
    public int QuantityKind { get; set; } = 1;
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public long Version { get; set; }
    public int Status { get; set; }
    public Guid SourceLocationId { get; set; }
    public int SourceCustodianKind { get; set; }
    public Guid SourceCustodianId { get; set; }
    public Guid DestinationLocationId { get; set; }
    public int DestinationCustodianKind { get; set; }
    public Guid DestinationCustodianId { get; set; }
    public DateTimeOffset PlannedAtUtc { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public byte[] RowVersion { get; set; } = [];
}

/// <summary>One immutable planned whole-label line.</summary>
internal sealed class InventoryTransferLineRow : IInventoryTenantRow
{
    public int QuantityKind { get; set; } = 1;
    public Guid CompanyId { get; set; }
    public Guid TransferId { get; set; }
    public Guid LineId { get; set; }
    public int Sequence { get; set; }
    public Guid LabelId { get; set; }
    public long ExpectedLabelVersion { get; set; }
    public decimal? StoredPlannedKg { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public decimal PlannedKg { get => QuantityKind == 1 && StoredPlannedKg is { } value ? value : throw new InvalidOperationException("Base transfer quantity cannot be read as kilograms."); set => StoredPlannedKg = value; }
    public decimal? PlannedBaseQuantity { get; set; }
    public Guid? UnitId { get; set; }
    public Guid? UnitProfileId { get; set; }
    public long? UnitProfileVersion { get; set; }
    public int? QuantityScale { get; set; }
}

/// <summary>The one immutable dispatch of all planned lines, linked to its one physical movement.</summary>
internal sealed class InventoryTransferDispatchRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid TransferId { get; set; }
    public Guid MovementId { get; set; }
    public string DocumentKind { get; set; } = string.Empty;
    public Guid DocumentId { get; set; }
    public Guid? DocumentLineId { get; set; }

    /// <summary>
    /// B-22a: the exact Logistics outgoing-document version the dispatch was proved against. Null only on dispatches
    /// recorded before the proof binding existed.
    /// </summary>
    public int? DocumentVersion { get; set; }

    /// <summary>The subcontract order the goods left on; null for a dispatch to an own warehouse or one recorded before the gate.</summary>
    public Guid? SubcontractOrderId { get; set; }
    public DateTimeOffset DispatchedAtUtc { get; set; }

    /// <summary>
    /// KLN-D25 (7)(f): the source warehouse "kantardan geçer" value read at dispatch
    /// (<see cref="Domain.Transfers.InventoryTransferSourceScaleSetting"/>). Dispatches recorded before the setting
    /// existed carry Off (KLN-D27 (7)).
    /// </summary>
    public int SourceScaleSettingAtDispatch { get; set; } = (int)Domain.Transfers.InventoryTransferSourceScaleSetting.Off;
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// KLN-D27 (5): the moment and basis at which the dispatch-cancel window of one dispatch closed. Insert-only and final:
/// a later owner reading (for example a late e-İrsaliye link) never reopens or moves it.
/// </summary>
internal sealed class InventoryTransferDispatchCancelClosureRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid TransferId { get; set; }
    public int Basis { get; set; }
    public DateTimeOffset ClosedAtUtc { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// KLN-D20: the one immutable cancellation of a whole dispatch, linked to its reverse movement, with the owner
/// confirmation versions the window required (null when that confirmation was not required).
/// </summary>
internal sealed class InventoryTransferDispatchCancellationRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid TransferId { get; set; }
    public Guid MovementId { get; set; }
    public DateTimeOffset CancelledAtUtc { get; set; }
    public string Reason { get; set; } = string.Empty;
    public long? LogisticsConfirmationVersion { get; set; }
    public long? EDispatchConfirmationVersion { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>Actual whole-label kilograms at dispatch and their signed planned difference.</summary>
internal sealed class InventoryTransferDispatchLineRow : IInventoryTenantRow
{
    public int QuantityKind { get; set; } = 1;
    public Guid CompanyId { get; set; }
    public Guid TransferId { get; set; }
    public Guid LineId { get; set; }
    // Null on every historical command; a physical split never rewrites its inert parent plan.
    public Guid? PhysicalLabelId { get; set; }
    public long? PhysicalExpectedLabelVersion { get; set; }
    public Guid? SplitTransformationId { get; set; }
    public long LabelVersionAfterDispatch { get; set; }
    public decimal? StoredActualKg { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public decimal ActualKg { get => QuantityKind == 1 && StoredActualKg is { } value ? value : throw new InvalidOperationException("Base transfer quantity cannot be read as kilograms."); set => StoredActualKg = value; }
    public decimal? ActualBaseQuantity { get; set; }
    public Guid? UnitId { get; set; }
    public Guid? UnitProfileId { get; set; }
    public long? UnitProfileVersion { get; set; }
    public int? QuantityScale { get; set; }
    public decimal? StoredDifferenceKg { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public decimal DifferenceKg { get => QuantityKind == 1 && StoredDifferenceKg is { } value ? value : throw new InvalidOperationException("Base transfer difference cannot be read as kilograms."); set => StoredDifferenceKg = value; }
    public decimal? DifferenceBaseQuantity { get; set; }
}

/// <summary>One lossless Free/Blocked bucket captured by dispatch and reused by acceptance.</summary>
internal sealed class InventoryTransferBucketRow : IInventoryTenantRow
{
    public int QuantityKind { get; set; } = 1;
    public Guid CompanyId { get; set; }
    public Guid TransferId { get; set; }
    public Guid LineId { get; set; }
    public int Sequence { get; set; }
    public int OwnerKind { get; set; }
    public Guid OwnerId { get; set; }
    public int CustodianKind { get; set; }
    public Guid CustodianId { get; set; }
    public Guid LocationId { get; set; }
    public Guid LabelId { get; set; }
    public Guid ProductId { get; set; }
    public int Block { get; set; }
    public decimal? StoredQuantityKg { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public decimal QuantityKg { get => QuantityKind == 1 && StoredQuantityKg is { } value ? value : throw new InvalidOperationException("Base transfer quantity cannot be read as kilograms."); set => StoredQuantityKg = value; }
    public decimal? BaseQuantity { get; set; }
    public Guid? UnitId { get; set; }
    public Guid? UnitProfileId { get; set; }
    public long? UnitProfileVersion { get; set; }
    public int? QuantityScale { get; set; }
    /// <summary>KLN-D119 (AK-2b): the bucket's dispatched pieces; null on a label that does not track pieces.</summary>
    public int? PieceCount { get; set; }
}

/// <summary>One immutable whole-line target acceptance and its physical movement.</summary>
internal sealed class InventoryTransferAcceptanceRow : IInventoryTenantRow
{
    public int QuantityKind { get; set; } = 1;
    public Guid? UnitId { get; set; }
    public Guid? UnitProfileId { get; set; }
    public long? UnitProfileVersion { get; set; }
    public int? QuantityScale { get; set; }

    public int Sequence { get; set; } = 1;
    public decimal? AcceptedBaseQuantity { get; set; }
    public string? AcceptedBucketsJson { get; set; }
    public long? LabelVersionAfterAcceptance { get; set; }

    public Guid CompanyId { get; set; }
    public Guid TransferId { get; set; }
    public Guid LineId { get; set; }
    public Guid MovementId { get; set; }
    public string DocumentKind { get; set; } = string.Empty;
    public Guid DocumentId { get; set; }
    public Guid? DocumentLineId { get; set; }
    public DateTimeOffset AcceptedAtUtc { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// B-22c receipt of one accepted line (KLN-D21/KLN-D24). Immutable: the receiver's weighed kilograms, the derived
/// shortage (moved out at once as an automatic fire) or excess (pending a different person's decision) and the label
/// version right after the receipt, which an excess approval must still find.
/// </summary>
internal sealed class InventoryTransferReceiptRow : IInventoryTenantRow
{
    public int AcceptanceSequence { get; set; } = 1;
    public Guid CompanyId { get; set; }
    public Guid TransferId { get; set; }
    public Guid LineId { get; set; }
    public decimal DispatchedKg { get; set; }
    public decimal ReceivedKg { get; set; }
    public decimal ShortageKg { get; set; }
    public decimal OverageKg { get; set; }
    /// <summary>KLN-D119 (AK-2b): dispatched/received/shortage/excess pieces of a piece-tracking label; all null otherwise.</summary>
    public int? DispatchedPieceCount { get; set; }
    public int? ReceivedPieceCount { get; set; }
    public int? ShortagePieceCount { get; set; }
    public int? OveragePieceCount { get; set; }
    public Guid? ShortageMovementId { get; set; }
    public long LabelVersionAfterReceipt { get; set; }
    public string? OverageReason { get; set; }
    public DateTimeOffset ReceivedAtUtc { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// KLN-D24: the one immutable decision on one numbered receipt-excess request (1 approve with movement, 2 reject). KLN-D107:
/// request 1 is the receipt's own declared excess; a corrected re-request after a rejection takes the next number (see
/// <see cref="InventoryTransferOverageRenewalRow"/>). A line has at most one approval.
/// </summary>
internal sealed class InventoryTransferOverageDecisionRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid TransferId { get; set; }
    public Guid LineId { get; set; }
    public int RequestNumber { get; set; } = 1;
    public int Decision { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Guid? MovementId { get; set; }
    public DateTimeOffset DecidedAtUtc { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string DecidedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// KLN-D107: one immutable corrected re-request of a rejected receipt excess, numbered from 2 (request 1 is the receipt's
/// own declared excess). Its quantity never exceeds the receipt's first declared excess; it is decided under the overage
/// approval like the first request.
/// </summary>
internal sealed class InventoryTransferOverageRenewalRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid TransferId { get; set; }
    public Guid LineId { get; set; }
    public int RequestNumber { get; set; }
    public decimal OverageKg { get; set; }
    /// <summary>KLN-D119 (AK-2b): the re-requested excess pieces of a piece-tracking label; null otherwise.</summary>
    public int? OveragePieceCount { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTimeOffset RequestedAtUtc { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// KLN-D108: the one immutable withdrawal of an undecided numbered loss request. A withdrawn request is never decided and
/// no longer blocks dispatch cancellation (KLN-D98).
/// </summary>
internal sealed class InventoryTransferLossWithdrawalRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid TransferId { get; set; }
    public Guid LineId { get; set; }
    public int RequestNumber { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTimeOffset WithdrawnAtUtc { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string WithdrawnBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// KLN-D23 (c): one immutable loss request of a pending line, with its explanation. KLN-D97: requests are numbered per
/// line from 1; a rejected request stays as it was and a new one takes the next number.
/// </summary>
internal sealed class InventoryTransferLossRequestRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid TransferId { get; set; }
    public Guid LineId { get; set; }
    public int RequestNumber { get; set; }
    public string Explanation { get; set; } = string.Empty;
    public DateTimeOffset RequestedAtUtc { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// KLN-D23 (c): the one immutable decision on one numbered loss request (1 approve with movement, 2 reject); a line
/// has at most one approval.
/// </summary>
internal sealed class InventoryTransferLossDecisionRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid TransferId { get; set; }
    public Guid LineId { get; set; }
    public int RequestNumber { get; set; }
    public int Decision { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Guid? MovementId { get; set; }
    public DateTimeOffset DecidedAtUtc { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string DecidedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// KLN-D22: the immutable link of one reverse transfer (a new transfer in the opposite direction) to the accepted
/// transfer it undoes, with the mandatory reason. One link per reverse transfer.
/// </summary>
internal sealed class InventoryTransferReversalRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid TransferId { get; set; }
    public Guid OriginalTransferId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>KLN-D22: one reverse transfer line and the accepted original line it brings back. Immutable.</summary>
internal sealed class InventoryTransferReversalLineRow : IInventoryTenantRow
{
    public int AcceptanceSequence { get; set; } = 1;
    public Guid CompanyId { get; set; }
    public Guid TransferId { get; set; }
    public Guid LineId { get; set; }
    public Guid OriginalTransferId { get; set; }
    public Guid OriginalLineId { get; set; }
}
