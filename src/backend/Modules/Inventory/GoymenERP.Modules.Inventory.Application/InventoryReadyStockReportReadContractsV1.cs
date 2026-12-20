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
/// <see cref="InventoryReadyStockPieceStatesV1"/>.
/// </summary>
public sealed record InventoryReadyStockLabelV1(
    InventoryStockPositionV1 Position,
    string PieceState,
    int? PhysicalPieces,
    int? BlockedPieces,
    int? AllocatedPieces,
    int? AvailablePieces,
    IReadOnlyList<InventoryReadyStockAllocationV1> Allocations);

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

/// <param name="BaseUnitLabelsNotListed">
/// Labels whose stock is held in a base unit (pieces, metres…, not kilograms). The stock-position rule covers kilogram stock
/// only, so they are not listed and not converted; the owner names how many it left out (YOL-D45 precedent). Zero on a
/// non-Found answer.
/// </param>
public sealed record InventoryReadyStockReportV1(
    InventoryReadyStockReportOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<InventoryReadyStockLabelV1> Labels,
    InventoryReadyStockTotalsV1? Totals,
    int BaseUnitLabelsNotListed);

/// <summary>
/// YOL-D144 (Sinan, S-18 / E-23): the Inventory-owned read behind the report centre's "Hazır stok" report. Every stocked label
/// of the context company (labels without a non-zero balance are not listed, KLN-D146) with the stock-position screen's own
/// components, its piece counts where recorded and its active allocations. The owner answers from its own company-filtered
/// tables only; it carries NO authority (the consumer measures its own permissions before and after asking) and it CREATES
/// NOTHING. Labels are in label-code order.
/// </summary>
public interface IInventoryReadyStockReportReadPortV1
{
    /// <summary>
    /// ASSUMPTION-INV-READY-STOCK-LABELS (technical, reversible): the most stocked labels one report run reads. More is
    /// answered <see cref="InventoryReadyStockReportOutcomeV1.TooManyLabels"/> (refused, never cut).
    /// </summary>
    const int MaximumLabels = 5000;

    Task<InventoryReadyStockReportV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default);
}
