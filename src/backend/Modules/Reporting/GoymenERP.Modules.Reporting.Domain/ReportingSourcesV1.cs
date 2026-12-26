namespace GoymenERP.Modules.Reporting.Domain;

/// <summary>
/// How an owner answered a report source read. Only <see cref="Found"/> carries rows; everything else is fail-closed and never
/// shown as an empty report. <see cref="NotConnected"/> is a source no owner answers yet (the report exists, its numbers do not).
/// </summary>
public enum ReportingSourceOutcomeV1
{
    Unavailable = 0,
    Denied = 1,
    Found = 2,
    NotConnected = 3,
    NotFound = 4,
}

/// <summary>
/// The report centre's source ports. Each is declared here and answered by the OWNER module through a host adapter that calls
/// the owner's own read port: Reporting never reads another module's tables. A port carries no authority (the centre measures
/// the report's required permissions before and after asking) and creates nothing.
/// </summary>
public interface IReportingStockAgingSourceV1
{
    Task<ReportingStockAgingSourcePageV1> ReadAsync(Guid companyId, int page, int pageSize, Guid? productId, Guid? locationId,
        CancellationToken cancellationToken = default);
}

public sealed record ReportingStockAgingSourceRowV1(
    Guid LabelId,
    string LabelCode,
    Guid ProductId,
    Guid LocationId,
    string? HeatNumber,
    string? CoilNumber,
    string PhysicalKg,
    DateTimeOffset? EntryAtUtc,
    bool EntryInherited);

/// <param name="BaseUnitPositionsNotAged">YOL-D45: base-unit positions the owner left out of the kilogram aging (never zero-filled).</param>
public sealed record ReportingStockAgingSourcePageV1(
    ReportingSourceOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<ReportingStockAgingSourceRowV1> Items,
    bool HasMore,
    int BaseUnitPositionsNotAged = 0);

/// <summary>OTIF lines whose promised delivery day is in [from, to]; dated shipments in the line's own unit.</summary>
public interface IReportingOtifSourceV1
{
    Task<ReportingOtifSourcePageV1> ReadAsync(Guid companyId, DateOnly from, DateOnly to, int page, int pageSize,
        CancellationToken cancellationToken = default);
}

public sealed record ReportingOtifSourceLineV1(
    Guid OrderId,
    string OrderNumber,
    int LineNumber,
    Guid CustomerId,
    string UnitCode,
    DateOnly PromisedDate,
    decimal OrderedQuantity,
    IReadOnlyList<ReportingOtifShipmentV1> Shipments);

/// <summary><paramref name="UnmeasuredLines"/>: promised lines the owner could not name a quantity for (counted, never guessed).</summary>
public sealed record ReportingOtifSourcePageV1(
    ReportingSourceOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<ReportingOtifSourceLineV1> Lines,
    bool HasMore,
    int UnmeasuredLines = 0);

/// <summary>
/// KLN-D126 (#1189 7657376509 item 6): the company's customer returns whose CUSTOMER document date is in [from, to], every state,
/// as Sales lists them (customer document date, customer document number, id). Sales is the only source of these numbers: the
/// line total is Sales' exact text, never recomputed here. The report is read-only (a return is started only from its invoice).
/// </summary>
public interface IReportingCustomerReturnSourceV1
{
    Task<ReportingCustomerReturnSourcePageV1> ReadAsync(Guid companyId, DateOnly from, DateOnly to, int page, int pageSize,
        CancellationToken cancellationToken = default);
}

/// <param name="State">The Sales wire state name (e.g. <c>Draft</c>, <c>PendingApproval</c>, <c>Finalized</c>).</param>
public sealed record ReportingCustomerReturnSourceRowV1(
    Guid CustomerReturnId,
    string CustomerDocumentNo,
    DateOnly CustomerDocumentDate,
    string OriginalDocumentNo,
    Guid PartyId,
    string State,
    Guid CurrencyId,
    string LineTotalAmount,
    bool IsShipmentLinked,
    bool NeedsReview,
    int LineCount,
    DateTimeOffset CreatedAtUtc);

public sealed record ReportingCustomerReturnSourcePageV1(
    ReportingSourceOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<ReportingCustomerReturnSourceRowV1> Rows,
    bool HasMore);

/// <summary>
/// YOL-D143: every party (cari) account of the company — with or without movements — and, per currency,
/// the Finance party ledger's all-time totals (Toplam borç / Toplam alacak / Bakiye and its side) with the balance's informational
/// TL equivalent. Counterparty names the accounts, Finance answers the numbers with its own summary rule and TL calculator; the
/// report centre only checks and lays out the owner's exact texts (never recomputed, never added across currencies).
/// </summary>
public interface IReportingPartyBalanceSourceV1
{
    Task<ReportingPartyBalanceSourceV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default);
}

/// <summary>
/// One row: one account in one currency. An account with no recorded fact is ONE row with no currency and zero amounts; an
/// account Finance could not sum (more facts than its technical bound) is ONE row with <paramref name="Calculated"/> false and no
/// currency or amount. <paramref name="BalanceSide"/> and <paramref name="TryEquivalentSide"/> are <c>Debit</c>, <c>Credit</c> or
/// <c>Zero</c>; <paramref name="TryEquivalentState"/> is <c>Calculated</c> (the amount is given) or <c>Unavailable</c> (no rate of
/// the day: the amount is empty, never guessed).
/// </summary>
public sealed record ReportingPartyBalanceSourceRowV1(
    Guid PartyId,
    Guid CompanyAccountId,
    string PartyCode,
    string PartyName,
    bool Calculated,
    Guid? CurrencyId,
    string? DebitTotal,
    string? CreditTotal,
    string? Balance,
    string? BalanceSide,
    string? TryEquivalent,
    string? TryEquivalentSide,
    string? TryEquivalentState,
    DateOnly? TryRateDay);

/// <summary><paramref name="WindowFull"/>: the company has more accounts than one run may read; the centre refuses (never a cut list).</summary>
public sealed record ReportingPartyBalanceSourceV1(
    ReportingSourceOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<ReportingPartyBalanceSourceRowV1> Rows,
    bool WindowFull);

/// <summary>
/// YOL-D144: "Hazır stok" — every stocked label of the company (finished labels are not listed, KLN-D146)
/// with the stock-position screen's own components, its recorded piece counts and its active allocations (with the sales order
/// they belong to), the base-unit labels (pieces, metres…) in their own unit, and the four cards over them (kilograms, pieces,
/// and per base unit). Inventory answers all of it with its own rule; the report centre only checks
/// the owner's figures and lays them out (never recomputed).
/// </summary>
public interface IReportingReadyStockSourceV1
{
    Task<ReportingReadyStockSourceV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default);
}

/// <summary>
/// One active allocation of a label. <paramref name="SalesOrderId"/>/<paramref name="SalesOrderLineId"/> are set only for a
/// sales order line allocation (<c>sales.order-line</c>); <paramref name="DemandKind"/> is the owner's wire kind (null for a
/// legacy allocation without a demand).
/// </summary>
public sealed record ReportingReadyStockSourceAllocationV1(
    Guid AllocationId,
    string RemainingKg,
    int? RemainingPieces,
    string? DemandKind,
    Guid? SalesOrderId,
    Guid? SalesOrderLineId);

/// <summary>
/// One stocked label: kilograms as the stock-position screen shows them (physical = free + blocked; available = free − allocated)
/// and the piece side by <paramref name="PieceState"/> (<c>NotTracked</c>: none; <c>Tracked</c>: all four; <c>Incomplete</c>:
/// physical and blocked at most, never guessed). AG-038 (DEC-STK-001): the owner (<paramref name="OwnerKind"/> <c>Company</c> or
/// <c>Counterparty</c>, <paramref name="OwnerId"/>) and <paramref name="Ownership"/> (<c>Own</c>: the context company's own goods;
/// <c>ThirdParty</c>: customer, fason, emanet or another company's goods). <paramref name="OwnerCode"/>/<paramref name="OwnerName"/>
/// are Counterparty's display of a <c>Counterparty</c> owner when the actor may read it, both or neither — never guessed.
/// </summary>
public sealed record ReportingReadyStockSourceLabelV1(
    Guid LabelId,
    string LabelCode,
    Guid ProductId,
    Guid LocationId,
    string PhysicalKg,
    string BlockedKg,
    string AllocatedKg,
    string AvailableKg,
    string PieceState,
    int? PhysicalPieces,
    int? BlockedPieces,
    int? AllocatedPieces,
    int? AvailablePieces,
    IReadOnlyList<ReportingReadyStockSourceAllocationV1> Allocations,
    string OwnerKind,
    Guid OwnerId,
    string Ownership,
    string? OwnerCode,
    string? OwnerName);

/// <summary>The owner's four cards: kilograms over every label, pieces over the <c>Tracked</c> labels only.</summary>
public sealed record ReportingReadyStockTotalsV1(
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

/// <summary>One active allocation of a base-unit label, in the label's own unit (see <see cref="ReportingReadyStockSourceAllocationV1"/>).</summary>
public sealed record ReportingReadyStockSourceBaseUnitAllocationV1(
    Guid AllocationId,
    string RemainingQuantity,
    string? DemandKind,
    Guid? SalesOrderId,
    Guid? SalesOrderLineId);

/// <summary>
/// YOL-D144: one stocked label held in a base unit (pieces, metres…), in its own recorded unit only (<paramref name="UnitCode"/>,
/// Settings' unit code): physical = free + blocked, available = free − allocated. Never converted to kilograms. The owner fields
/// are as on <see cref="ReportingReadyStockSourceLabelV1"/> (AG-038).
/// </summary>
public sealed record ReportingReadyStockSourceBaseUnitLabelV1(
    Guid LabelId,
    string LabelCode,
    Guid ProductId,
    Guid LocationId,
    Guid UnitId,
    string UnitCode,
    string Physical,
    string Blocked,
    string Allocated,
    string Available,
    IReadOnlyList<ReportingReadyStockSourceBaseUnitAllocationV1> Allocations,
    string OwnerKind,
    Guid OwnerId,
    string Ownership,
    string? OwnerCode,
    string? OwnerName);

/// <summary>The owner's four cards of one base unit (over that unit's labels only; units are never added together).</summary>
public sealed record ReportingReadyStockBaseUnitTotalsV1(
    Guid UnitId,
    string UnitCode,
    int Labels,
    string Physical,
    string Blocked,
    string Allocated,
    string Available);

/// <summary>
/// <paramref name="TooManyLabels"/>: the company has more stocked labels than one run may read; the centre refuses (never a cut
/// list). <paramref name="BaseUnitLabels"/>: labels held in a base unit (pieces, metres…), each in its own unit, with their
/// cards per unit in <paramref name="BaseUnitTotals"/>. AG-038 (DEC-STK-001, URT-D22): <paramref name="Totals"/> and
/// <paramref name="BaseUnitTotals"/> are the company's OWN stock only; <paramref name="ThirdPartyTotals"/> and
/// <paramref name="ThirdPartyBaseUnitTotals"/> are the customer / fason / emanet stock, apart and never added to them.
/// </summary>
public sealed record ReportingReadyStockSourceV1(
    ReportingSourceOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<ReportingReadyStockSourceLabelV1> Labels,
    ReportingReadyStockTotalsV1? Totals,
    IReadOnlyList<ReportingReadyStockSourceBaseUnitLabelV1> BaseUnitLabels,
    IReadOnlyList<ReportingReadyStockBaseUnitTotalsV1> BaseUnitTotals,
    ReportingReadyStockTotalsV1? ThirdPartyTotals,
    IReadOnlyList<ReportingReadyStockBaseUnitTotalsV1> ThirdPartyBaseUnitTotals,
    bool TooManyLabels);

/// <summary>
/// YOL-D143 / S-22 (H-8, E-31): "Sevkiyat raporu" — every open sales order line of the company with Sales' own ordered (accepted),
/// shipped and remaining quantities (the API-41 open-order computation) and the stock allocated to the line ("hazır"). The report
/// centre only checks the owners' figures and lays them out (never recomputed or converted).
/// </summary>
public interface IReportingShipmentSourceV1
{
    Task<ReportingShipmentSourceV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default);
}

/// <summary>
/// One open order line. <paramref name="MeasureState"/> is <c>Measured</c> (the four quantities are Sales' exact texts in the order
/// unit <paramref name="UnitCode"/>) or the reason Sales could not measure the line (the quantities are then null, never zero).
/// <paramref name="ReadyState"/>: <c>Allocated</c> (active physical allocations hold <paramref name="Ready"/>, one entry per unit),
/// <c>None</c> (an empty list: no active allocation) or <c>Unreadable</c> (the order's allocations could not be stated per unit: no
/// list). S17: "Hazır miktar tahsisin kendi birimiyle
/// gösterilir; adet, metre ve kg ayrı kalır, birimler toplanmaz."
/// <paramref name="OrderDate"/> is null for an unmeasured line (Sales names only the order and the line there).
/// </summary>
public sealed record ReportingShipmentSourceLineV1(
    Guid OrderId,
    string OrderNumber,
    DateOnly? OrderDate,
    DateOnly? RequestedDeliveryDate,
    Guid PartyId,
    Guid CompanyAccountId,
    string PartyCode,
    string PartyName,
    Guid LineId,
    int LineNumber,
    Guid ProductId,
    string ProductCode,
    string ProductName,
    string UnitCode,
    string MeasureState,
    string? OrderedQuantity,
    string? ShippedQuantity,
    string? RemainingQuantity,
    string? AwaitingAcceptanceQuantity,
    bool CompletedWithinTolerance,
    string ReadyState,
    IReadOnlyList<ReportingShipmentReadyQuantityV1>? Ready);

/// <summary>
/// S17: one unit of a shipment line's "hazır" — the Settings unit code, whether it is the kilogram, the owner's exact quantity in that
/// unit (invariant text, never converted) and how many active allocations hold it. Units are never added together.
/// </summary>
public sealed record ReportingShipmentReadyQuantityV1(string UnitCode, bool IsKilogram, string Quantity, int Count);

/// <summary><paramref name="TooManyLines"/>: more open lines than one run may read (refused, never a cut list).</summary>
public sealed record ReportingShipmentSourceV1(
    ReportingSourceOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<ReportingShipmentSourceLineV1> Lines,
    bool TooManyLines);

/// <summary>
/// YOL-D143 / S-22 (E-31): "İrsaliye satış/alış/fark" — the period's issued sales dispatch-note lines and approved customer returns
/// (Logistics) and goods receipts, receipt corrections and recorded supplier returns (Purchasing), each in the unit it was recorded in, with the units the host resolved from Settings. The
/// report centre checks the facts and sums them per unit (never across units, never converted).
/// </summary>
public interface IReportingDispatchDifferenceSourceV1
{
    Task<ReportingDispatchDifferenceSourceV1> ReadAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default);
}

/// <summary>
/// One unit of the matrix as Settings names it. <paramref name="Kind"/> is <c>Kilogram</c>, <c>Piece</c> or <c>Metre</c> (the
/// Settings unit identities of KG, Adet and Metre) or <c>Other</c> (any other unit a fact was recorded in).
/// </summary>
public sealed record ReportingDispatchDifferenceUnitV1(Guid UnitId, string UnitCode, string Kind);

/// <summary>
/// One fact. <paramref name="Side"/>: <c>Sales</c> (an issued dispatch-note line; <paramref name="DocumentId"/> is the note,
/// <paramref name="LineNo"/> its line), <c>PurchaseAccepted</c> (a goods receipt share; the document is the acceptance) or
/// <c>PurchaseCorrected</c> (the quantity a receipt correction took back; the document is the adjustment), and
/// <c>CustomerReturn</c> (an approved physical customer return, Logistics; the document is the return) or <c>SupplierReturn</c> (a
/// recorded return to supplier, Purchasing; the document is the return). Every fact but a sales line carries line number 1.
/// <paramref name="BusinessDate"/> is the Europe/Istanbul day of the approval / receipt / correction / return time.
/// <paramref name="Quantity"/> is the owner's exact positive quantity in the unit — null only on a supplier return that recorded no
/// quantity in its line's unit (shown apart by its kilograms, never guessed); <paramref name="Kg"/> the recorded kilograms of a piece
/// sales or receipt line (null when none is recorded; a kilogram line's own quantity is its kilograms), and on a return only the
/// returned kilograms of a supplier return without a quantity.
/// </summary>
public sealed record ReportingDispatchDifferenceFactV1(
    string Side,
    Guid DocumentId,
    int LineNo,
    DateOnly BusinessDate,
    Guid UnitId,
    string? Quantity,
    string? Kg);

/// <summary><paramref name="TooManyLines"/>: more facts than one run may read (refused, never a cut matrix).</summary>
public sealed record ReportingDispatchDifferenceSourceV1(
    ReportingSourceOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<ReportingDispatchDifferenceUnitV1> Units,
    IReadOnlyList<ReportingDispatchDifferenceFactV1> Facts,
    bool TooManyLines);

/// <summary>The label trace (recall / traceability) as the stock owner walks it.</summary>
public interface IReportingRecallSourceV1
{
    Task<ReportingRecallSourceV1> ReadAsync(Guid companyId, Guid labelId, bool forward, CancellationToken cancellationToken = default);
}

public sealed record ReportingRecallSourceRowV1(
    Guid LabelId,
    string LabelCode,
    string Step,
    DateTimeOffset OccurredAtUtc,
    string QuantityKg,
    string? PartyRole,
    string? PartyCode,
    string? PartyName,
    string SourceKind,
    Guid SourceId);

/// <summary><paramref name="Statuses"/> are the owner's own enrichment statuses (production, party, party name) passed through.</summary>
public sealed record ReportingRecallSourceV1(
    ReportingSourceOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<ReportingRecallSourceRowV1> Rows,
    bool WindowFull,
    IReadOnlyList<KeyValuePair<string, string>> Statuses);

/// <summary>
/// ROL-D15 / EK-40 / YOL-D31: the company's intercompany legs — the Finance sub-ledger items (receivables and payables, any
/// status) of parties whose card carries a party ↔ group company link to ANOTHER group company (never a tax-number match),
/// admitted in [from, to] (Europe/Istanbul business day). More than the technical bound sets <c>WindowFull</c>.
/// </summary>
public interface IReportingIntercompanySourceV1
{
    Task<ReportingIntercompanySourcePageV1> ReadAsync(Guid companyId, DateOnly from, DateOnly to, int page, int pageSize,
        CancellationToken cancellationToken = default);
}

public sealed record ReportingIntercompanySourceRowV1(
    DateOnly DocumentDate,
    string DocumentKind,
    Guid SourceId,
    Guid PartyId,
    Guid CounterpartyCompanyId,
    string Direction,
    Guid CurrencyId,
    string InitialAmount,
    string OutstandingAmount,
    string Status);

public sealed record ReportingIntercompanySourcePageV1(
    ReportingSourceOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<ReportingIntercompanySourceRowV1> Rows,
    bool HasMore,
    bool WindowFull = false);

/// <summary>YOL-D30: the company's OPEN items of one direction (Finance's sub-ledger), with their due date and outstanding money.</summary>
public interface IReportingPartyAgingSourceV1
{
    /// <summary>The technical read bound (not a business threshold): more open items set <c>WindowFull</c>.</summary>
    const int MaximumItems = 10000;

    Task<ReportingPartyAgingSourceV1> ReadAsync(Guid companyId, bool receivable, CancellationToken cancellationToken = default);

    /// <summary>
    /// Historical outstanding amounts from the owner at the requested business date, including items
    /// subsequently closed and excluding items not yet admitted. A current-only source cannot answer
    /// this request by merely changing the due-date buckets.
    /// </summary>
    Task<ReportingPartyAgingSourceV1> ReadAsOfAsync(Guid companyId, DateOnly asOf, bool receivable,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ReportingPartyAgingSourceV1(ReportingSourceOutcomeV1.NotConnected, companyId, [], false));
}

/// <summary>
/// One open item's share. <paramref name="DishonouredInstrument"/> (P2-e3, YOL-D115): the item is the receivable of a cheque
/// dishonoured / note protested (the owner names which kinds); the report keeps it apart from invoice receivables.
/// </summary>
public sealed record ReportingPartyAgingItemV1(Guid PartyId, Guid CompanyAccountId, Guid CurrencyId, DateOnly? DueOn, string OutstandingAmount,
    bool DishonouredInstrument = false);

public sealed record ReportingPartyAgingSourceV1(
    ReportingSourceOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<ReportingPartyAgingItemV1> Items,
    bool WindowFull);

/// <summary>YOL-D13 auditor package section "mizan": the Accounting owner's trial balance (its own authority applies too).</summary>
public interface IReportingTrialBalanceSourceV1
{
    Task<ReportingTrialBalanceSourceV1> ReadAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default);
}

public sealed record ReportingTrialBalanceSourceRowV1(Guid AccountId, Guid CurrencyId, string Debit, string Credit, string BalanceSide,
    string Balance);

public sealed record ReportingTrialBalanceSourceV1(
    ReportingSourceOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<ReportingTrialBalanceSourceRowV1> Rows,
    string? SourceVersion);

/// <summary>Defaults registered by the module: a source the host has not replaced answers "not connected", never "nothing".</summary>
public sealed class ReportingNotConnectedSourcesV1 : IReportingStockAgingSourceV1, IReportingOtifSourceV1, IReportingRecallSourceV1,
    IReportingIntercompanySourceV1, IReportingTrialBalanceSourceV1, IReportingPartyAgingSourceV1, IReportingCustomerReturnSourceV1,
    IReportingPartyBalanceSourceV1, IReportingReadyStockSourceV1, IReportingShipmentSourceV1, IReportingDispatchDifferenceSourceV1
{
    Task<ReportingDispatchDifferenceSourceV1> IReportingDispatchDifferenceSourceV1.ReadAsync(Guid companyId, DateOnly from, DateOnly to,
        CancellationToken cancellationToken) =>
        Task.FromResult(new ReportingDispatchDifferenceSourceV1(ReportingSourceOutcomeV1.NotConnected, companyId, [], [], false));

    Task<ReportingShipmentSourceV1> IReportingShipmentSourceV1.ReadAsync(Guid companyId, CancellationToken cancellationToken) =>
        Task.FromResult(new ReportingShipmentSourceV1(ReportingSourceOutcomeV1.NotConnected, companyId, [], false));

    Task<ReportingReadyStockSourceV1> IReportingReadyStockSourceV1.ReadAsync(Guid companyId, CancellationToken cancellationToken) =>
        Task.FromResult(new ReportingReadyStockSourceV1(ReportingSourceOutcomeV1.NotConnected, companyId, [], null, [], [], null, [], false));

    Task<ReportingPartyBalanceSourceV1> IReportingPartyBalanceSourceV1.ReadAsync(Guid companyId, CancellationToken cancellationToken) =>
        Task.FromResult(new ReportingPartyBalanceSourceV1(ReportingSourceOutcomeV1.NotConnected, companyId, [], false));

    public Task<ReportingPartyAgingSourceV1> ReadAsync(Guid companyId, bool receivable, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ReportingPartyAgingSourceV1(ReportingSourceOutcomeV1.NotConnected, companyId, [], false));

    public Task<ReportingStockAgingSourcePageV1> ReadAsync(Guid companyId, int page, int pageSize, Guid? productId, Guid? locationId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ReportingStockAgingSourcePageV1(ReportingSourceOutcomeV1.NotConnected, companyId, [], false));

    public Task<ReportingOtifSourcePageV1> ReadAsync(Guid companyId, DateOnly from, DateOnly to, int page, int pageSize,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ReportingOtifSourcePageV1(ReportingSourceOutcomeV1.NotConnected, companyId, [], false));

    public Task<ReportingRecallSourceV1> ReadAsync(Guid companyId, Guid labelId, bool forward, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ReportingRecallSourceV1(ReportingSourceOutcomeV1.NotConnected, companyId, [], false, []));

    Task<ReportingCustomerReturnSourcePageV1> IReportingCustomerReturnSourceV1.ReadAsync(Guid companyId, DateOnly from, DateOnly to, int page,
        int pageSize, CancellationToken cancellationToken) =>
        Task.FromResult(new ReportingCustomerReturnSourcePageV1(ReportingSourceOutcomeV1.NotConnected, companyId, [], false));

    Task<ReportingIntercompanySourcePageV1> IReportingIntercompanySourceV1.ReadAsync(Guid companyId, DateOnly from, DateOnly to, int page,
        int pageSize, CancellationToken cancellationToken) =>
        Task.FromResult(new ReportingIntercompanySourcePageV1(ReportingSourceOutcomeV1.NotConnected, companyId, [], false));

    public Task<ReportingTrialBalanceSourceV1> ReadAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ReportingTrialBalanceSourceV1(ReportingSourceOutcomeV1.NotConnected, companyId, [], null));
}
