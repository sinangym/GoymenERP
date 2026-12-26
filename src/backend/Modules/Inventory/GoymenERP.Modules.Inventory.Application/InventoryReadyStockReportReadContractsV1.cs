namespace GoymenERP.Modules.Inventory.Application;

/// <summary>How the Inventory owner answered one ready-stock report read. Anything but <see cref="Found"/> is fail-closed.</summary>
public enum InventoryReadyStockReportOutcomeV1
{
    /// <summary>The owner cannot answer (store failure or a broken stored invariant): fail-closed, never a default.</summary>
    Unavailable = 0,

    /// <summary>No resolved company context, or the read names another company: nothing was read.</summary>
    Denied = 1,

    /// <summary>The company's whole stock-position list (an empty list is a recorded "no stock").</summary>
    Found = 2,

    /// <summary>
    /// The company has more stocked labels than <see cref="IInventoryReadyStockReportReadPortV1.MaximumLabels"/>: nothing is
    /// answered (a cut list is never presented as the whole).
    /// </summary>
    TooManyLabels = 3,
}

/// <summary>YOL-D144 (KLN-D119): the piece side of one label; see <see cref="InventoryReadyStockLabelV1"/>.</summary>
public static class InventoryReadyStockPieceStatesV1
{
    /// <summary>No balance of the label records pieces (a kg-only label): no piece figure.</summary>
    public const string NotTracked = "NotTracked";

    /// <summary>Every balance records pieces and every active allocation holds pieces: all four piece figures are known.</summary>
    public const string Tracked = "Tracked";

    /// <summary>
    /// Pieces are recorded only on some balances (no piece figure), or an active allocation holds no piece count (physical and
    /// blocked pieces known; allocated and available pieces unknown). Never guessed, never converted from kilograms.
    /// </summary>
    public const string Incomplete = "Incomplete";
}

/// <summary>
/// AG-038 (DEC-STK-001, URT-D22, KLN-D84): whose stock a ready-stock row is. Ownership is a mandatory axis of every stock row:
/// <see cref="Own"/> only when the owner is the context company itself (<c>Company</c> kind and the context company's id);
/// any other owner — a customer, a fason supplier or an emanet keeper (<c>Counterparty</c>), or another group company — is
/// <see cref="ThirdParty"/>. The two are totalled apart and never added together.
/// </summary>
public static class InventoryReadyStockOwnershipsV1
{
    public const string Own = "Own";

    public const string ThirdParty = "ThirdParty";
}

/// <summary>
/// One active physical allocation of the label: its remaining kilograms (and pieces when it holds them) and what it is held
/// for. <paramref name="SalesOrderId"/>/<paramref name="SalesOrderLineId"/> are set only for a sales order line allocation
/// (<see cref="InventoryAllocationDemandKindsV1.SalesOrderLine"/>); another demand keeps only its kind; a legacy allocation
/// without a demand has none.
/// </summary>
public sealed record InventoryReadyStockAllocationV1(
    Guid AllocationId,
    string RemainingKg,
    int? RemainingPieces,
    string? DemandKind,
    Guid? SalesOrderId,
    Guid? SalesOrderLineId);

/// <summary>
/// One stocked label: <paramref name="Position"/> is exactly the stock-position screen's row (the same capture and the same
/// component rule: physical = free + blocked, available = free − active allocations). The piece figures follow
/// <see cref="InventoryReadyStockPieceStatesV1"/>. The owner is the position's own <c>OwnerKind</c>/<c>OwnerId</c>;
/// <paramref name="Ownership"/> is <see cref="InventoryReadyStockOwnershipsV1"/> (AG-038).
/// </summary>
public sealed record InventoryReadyStockLabelV1(
    InventoryStockPositionV1 Position,
    string PieceState,
    int? PhysicalPieces,
    int? BlockedPieces,
    int? AllocatedPieces,
    int? AvailablePieces,
    IReadOnlyList<InventoryReadyStockAllocationV1> Allocations,
    string Ownership);

/// <summary>
/// The four ready-stock cards over every listed label (YOL-D144): kilograms over all labels; pieces over the
/// <see cref="InventoryReadyStockPieceStatesV1.Tracked"/> labels only (<paramref name="PieceTrackedLabels"/>), with the
/// <see cref="InventoryReadyStockPieceStatesV1.Incomplete"/> ones counted apart and never added.
/// </summary>
public sealed record InventoryReadyStockTotalsV1(
    string PhysicalKg,
    string BlockedKg,
    string AllocatedKg,
    string AvailableKg,
    int PieceTrackedLabels,
    int PieceIncompleteLabels,
    int PhysicalPieces,
    int BlockedPieces,
    int AllocatedPieces,
    int AvailablePieces);

/// <summary>
/// One active allocation of a base-unit label, in the label's own unit (<see cref="InventoryReadyStockBaseUnitLabelV1.UnitId"/>):
/// its remaining quantity and what it is held for, as <see cref="InventoryReadyStockAllocationV1"/>.
/// </summary>
public sealed record InventoryReadyStockBaseUnitAllocationV1(
    Guid AllocationId,
    string RemainingQuantity,
    string? DemandKind,
    Guid? SalesOrderId,
    Guid? SalesOrderLineId);

/// <summary>
/// YOL-D144 ("birimi olan ailelerde adet/metre"): one stocked label held in a base unit (pieces, metres…), in its own recorded
/// unit only — never converted to kilograms and never added to another unit. The components follow the label detail's
/// base-unit physical rule (physical = free + blocked over the label's one physical place) and the base-unit allocation
/// writer's rule (allocated = the remaining quantity of the active allocations on the free position; available = free −
/// allocated). <paramref name="UnitCode"/> is Settings' unit identity code (e.g. <c>m</c>, <c>adet</c>). The owner is the label's
/// one physical place's owner; <paramref name="Ownership"/> is <see cref="InventoryReadyStockOwnershipsV1"/> (AG-038).
/// </summary>
public sealed record InventoryReadyStockBaseUnitLabelV1(
    Guid CompanyId,
    Guid LabelId,
    string LabelVersion,
    string LabelCode,
    Guid ProductId,
    Guid LocationId,
    Guid UnitId,
    string UnitCode,
    string Physical,
    string Blocked,
    string Allocated,
    string Available,
    IReadOnlyList<InventoryReadyStockBaseUnitAllocationV1> Allocations,
    string OwnerKind,
    Guid OwnerId,
    string Ownership);

/// <summary>The four cards of one base unit: sums over the listed labels of that unit only (units are never added together).</summary>
public sealed record InventoryReadyStockBaseUnitTotalsV1(
    Guid UnitId,
    string UnitCode,
    int Labels,
    string Physical,
    string Blocked,
    string Allocated,
    string Available);

/// <param name="BaseUnitLabels">
/// Labels whose stock is held in a base unit (pieces, metres…), each in its own unit (YOL-D144); <paramref name="BaseUnitTotals"/>
/// are their cards per unit, in unit-code order. Empty on a non-Found answer.
/// </param>
/// <param name="Totals">AG-038: the cards over the company's OWN labels only (<see cref="InventoryReadyStockOwnershipsV1.Own"/>).</param>
/// <param name="ThirdPartyTotals">
/// AG-038: the same cards over the third-party labels only (customer, fason, emanet); never added to <paramref name="Totals"/>.
/// </param>
/// <param name="ThirdPartyBaseUnitTotals">AG-038: the per-unit cards of the third-party base-unit labels, apart from the own ones.</param>
public sealed record InventoryReadyStockReportV1(
    InventoryReadyStockReportOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<InventoryReadyStockLabelV1> Labels,
    InventoryReadyStockTotalsV1? Totals,
    IReadOnlyList<InventoryReadyStockBaseUnitLabelV1> BaseUnitLabels,
    IReadOnlyList<InventoryReadyStockBaseUnitTotalsV1> BaseUnitTotals,
    InventoryReadyStockTotalsV1? ThirdPartyTotals,
    IReadOnlyList<InventoryReadyStockBaseUnitTotalsV1> ThirdPartyBaseUnitTotals);

/// <summary>
/// YOL-D144: the Inventory-owned read behind the report centre's "Hazır stok" report. Every stocked label
/// of the context company (labels without a non-zero balance are not listed, KLN-D146): kilogram labels with the stock-position
/// screen's own components, their piece counts where recorded and their active allocations; base-unit labels (pieces,
/// metres…) in their own unit with their active allocations. The owner answers from its own company-filtered
/// tables only; it carries NO authority (the consumer measures its own permissions before and after asking) and it CREATES
/// NOTHING. Labels are in label-code order.
/// </summary>
public interface IInventoryReadyStockReportReadPortV1
{
    /// <summary>
    /// ASSUMPTION-INV-READY-STOCK-LABELS (technical, reversible): the most stocked labels (kilogram and base-unit together) one
    /// report run reads. More is
    /// answered <see cref="InventoryReadyStockReportOutcomeV1.TooManyLabels"/> (refused, never cut).
    /// </summary>
    const int MaximumLabels = 5000;

    Task<InventoryReadyStockReportV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default);
}
