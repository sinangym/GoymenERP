using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Reporting.Domain;

/// <summary>The kind of one parameter, as the server parses it. Nothing has a default: a missing required value is refused.</summary>
public enum ReportingParameterKindV1
{
    Date = 1,
    Guid = 2,
    Choice = 3,
    WholeNumber = 4,
    Decimal = 5,
}

/// <summary>The kind of one column's cells (all cells are invariant text on the wire; numbers are lossless).</summary>
public enum ReportingColumnKindV1
{
    Text = 1,
    Number = 2,
    Date = 3,
    Instant = 4,
    Identifier = 5,
    Flag = 6,
}

public sealed record ReportingParameterDefinitionV1(
    string Id,
    ReportingParameterKindV1 Kind,
    bool Required,
    IReadOnlyList<string> Choices,
    decimal? Minimum,
    decimal? Maximum);

public sealed record ReportingColumnDefinitionV1(string Id, ReportingColumnKindV1 Kind);

/// <summary>
/// One report of the centre: its stable id, the module that owns its numbers, the owner read permissions an actor must hold
/// company-wide to see it at all, its parameters and its columns. The centre lists only reports whose every required permission
/// the actor holds now (ROL-D13/ROL-D15: no report is visible "just in case").
/// </summary>
public sealed record ReportingReportDefinitionV1(
    string Id,
    string OwnerModule,
    IReadOnlyList<string> RequiredPermissions,
    IReadOnlyList<ReportingParameterDefinitionV1> Parameters,
    IReadOnlyList<ReportingColumnDefinitionV1> Columns);

/// <summary>
/// WP14: the closed report catalogue. Report ids, parameter ids and column ids are wire names (the screen holds the Turkish
/// labels). Measures come from the decisions — OTIF (YOL-D29: on or before the promised day AND the whole quantity, no
/// tolerance), receivable/payable aging (YOL-D30: from the due date, 0-30/31-60/61-90/90+, not-yet-due apart), group company
/// (YOL-D31: the party ↔ company link on the party card). Stock aging (YOL-D39) uses the same fixed buckets from the label root's
/// first entry. A measure no decision defines would stay a required parameter.
/// </summary>
public static class ReportingCatalogV1
{
    public const string StockAging = "stock-aging";
    public const string Otif = "otif";
    public const string Recall = "recall";
    public const string Intercompany = "intercompany";
    public const string PartyAging = "party-aging";
    public const string CustomerReturns = "customer-returns";
    public const string ReceivableAgingSummary = "receivable-aging-summary";
    public const string PartyBalances = "party-balances";
    public const string ReadyStock = "ready-stock";
    public const string Shipments = "shipments";
    public const string DispatchDifference = "dispatch-difference";

    public const string DirectionReceivable = "receivable";
    public const string DirectionPayable = "payable";
    public const string DirectionForward = "forward";
    public const string DirectionBackward = "backward";

    /// <summary>Technical bounds (not business thresholds).</summary>
    public const int MaximumPageSize = 500;
    public const int DefaultPageSize = 50;
    public const int MaximumExportPageSize = 5000;
    public const int MaximumPeriodDays = 366;

    private static ReportingParameterDefinitionV1 Date(string id) => new(id, ReportingParameterKindV1.Date, true, [], null, null);

    private static ReportingColumnDefinitionV1 Col(string id, ReportingColumnKindV1 kind) => new(id, kind);

    public static IReadOnlyList<ReportingReportDefinitionV1> Reports { get; } =
    [
        new(StockAging, "inventory", [ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead],
        [
            Date("asOf"),
            new("productId", ReportingParameterKindV1.Guid, false, [], null, null),
            new("locationId", ReportingParameterKindV1.Guid, false, [], null, null),
        ],
        [
            Col("labelCode", ReportingColumnKindV1.Text), Col("labelId", ReportingColumnKindV1.Identifier),
            Col("productId", ReportingColumnKindV1.Identifier), Col("locationId", ReportingColumnKindV1.Identifier),
            Col("heatNumber", ReportingColumnKindV1.Text), Col("coilNumber", ReportingColumnKindV1.Text),
            Col("physicalKg", ReportingColumnKindV1.Number), Col("entryDate", ReportingColumnKindV1.Date),
            Col("entryInherited", ReportingColumnKindV1.Flag), Col("ageDays", ReportingColumnKindV1.Number),
            Col("bucket", ReportingColumnKindV1.Text),
        ]),
        new(Otif, "sales", [ErpPermissions.SalesReportsRead],
        [
            Date("from"), Date("to"),
        ],
        [
            Col("orderNumber", ReportingColumnKindV1.Text), Col("orderId", ReportingColumnKindV1.Identifier),
            Col("lineNumber", ReportingColumnKindV1.Number), Col("customerId", ReportingColumnKindV1.Identifier),
            Col("unitCode", ReportingColumnKindV1.Text), Col("promisedDate", ReportingColumnKindV1.Date),
            Col("orderedQuantity", ReportingColumnKindV1.Number), Col("shippedByPromisedDate", ReportingColumnKindV1.Number),
            Col("shippedQuantity", ReportingColumnKindV1.Number), Col("inFullDate", ReportingColumnKindV1.Date),
            Col("otif", ReportingColumnKindV1.Flag),
        ]),
        new(Recall, "inventory", [ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead],
        [
            new("labelId", ReportingParameterKindV1.Guid, true, [], null, null),
            new("direction", ReportingParameterKindV1.Choice, true, [DirectionForward, DirectionBackward], null, null),
        ],
        [
            Col("labelCode", ReportingColumnKindV1.Text), Col("labelId", ReportingColumnKindV1.Identifier),
            Col("step", ReportingColumnKindV1.Text), Col("occurredAt", ReportingColumnKindV1.Instant),
            Col("quantityKg", ReportingColumnKindV1.Number), Col("partyRole", ReportingColumnKindV1.Text),
            Col("partyCode", ReportingColumnKindV1.Text), Col("partyName", ReportingColumnKindV1.Text),
            Col("sourceKind", ReportingColumnKindV1.Text), Col("sourceId", ReportingColumnKindV1.Identifier),
        ]),
        new(Intercompany, "finance", [ReportingPermissionManifestV1.IntercompanyRead, ErpPermissions.FinanceOpenItemsRead,
            ErpPermissions.FinanceOpenItemsAmountRead],
        [
            Date("from"), Date("to"),
        ],
        [
            Col("documentDate", ReportingColumnKindV1.Date), Col("documentKind", ReportingColumnKindV1.Text),
            Col("sourceId", ReportingColumnKindV1.Identifier), Col("partyId", ReportingColumnKindV1.Identifier),
            Col("counterpartyCompanyId", ReportingColumnKindV1.Identifier), Col("direction", ReportingColumnKindV1.Text),
            Col("currencyId", ReportingColumnKindV1.Identifier), Col("initialAmount", ReportingColumnKindV1.Number),
            Col("outstandingAmount", ReportingColumnKindV1.Number), Col("status", ReportingColumnKindV1.Text),
        ]),
        new(PartyAging, "finance", [ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead],
        [
            Date("asOf"),
            new("direction", ReportingParameterKindV1.Choice, true, [DirectionReceivable, DirectionPayable], null, null),
        ],
        [
            Col("partyId", ReportingColumnKindV1.Identifier), Col("companyAccountId", ReportingColumnKindV1.Identifier),
            Col("currencyId", ReportingColumnKindV1.Identifier), Col("notDue", ReportingColumnKindV1.Number),
            // S-7 (#1189 7697199223 md.2): due today is its own column; overdue starts the next day.
            Col("dueToday", ReportingColumnKindV1.Number), Col("overdue1To30", ReportingColumnKindV1.Number),
            Col("overdue31To60", ReportingColumnKindV1.Number), Col("overdue61To90", ReportingColumnKindV1.Number),
            Col("overdue90Plus", ReportingColumnKindV1.Number), Col("dueUnknown", ReportingColumnKindV1.Number),
            Col("total", ReportingColumnKindV1.Number), Col("itemCount", ReportingColumnKindV1.Number),
            // P2-e3 (YOL-D115, SINAN-CEVAP 7654029844): a dishonoured cheque / protested note's receivable is its own row.
            Col("dishonouredInstrument", ReportingColumnKindV1.Flag),
        ]),
        // KLN-D126 (#1189 7657376509 item 6): every customer return, read-only (view and export); a return is started only from its
        // invoice. Gated exactly as Sales' company-wide return list (the return read and the price read: the rows carry amounts).
        new(CustomerReturns, "sales", [ErpPermissions.SalesReturnsRead, ErpPermissions.SalesOrdersPriceRead],
        [
            Date("from"), Date("to"),
        ],
        [
            Col("customerDocumentNo", ReportingColumnKindV1.Text), Col("customerDocumentDate", ReportingColumnKindV1.Date),
            Col("originalDocumentNo", ReportingColumnKindV1.Text), Col("partyId", ReportingColumnKindV1.Identifier),
            Col("state", ReportingColumnKindV1.Text), Col("currencyId", ReportingColumnKindV1.Identifier),
            Col("lineTotalAmount", ReportingColumnKindV1.Number), Col("isShipmentLinked", ReportingColumnKindV1.Flag),
            Col("needsReview", ReportingColumnKindV1.Flag), Col("lineCount", ReportingColumnKindV1.Number),
            Col("createdAt", ReportingColumnKindV1.Instant), Col("customerReturnId", ReportingColumnKindV1.Identifier),
        ]),
        // #1189 7660186861 md.1 / 7662078536: the home page's customer receivable aging chart. The party aging's receivable side
        // (same owner read, same gate, same YOL-D30 buckets) summed per currency only: one row per currency, never converted or added
        // across currencies. No new permission.
        new(ReceivableAgingSummary, "finance", [ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead],
        [
            Date("asOf"),
        ],
        [
            Col("currencyId", ReportingColumnKindV1.Identifier), Col("notDue", ReportingColumnKindV1.Number),
            // S-7 (#1189 7697199223 md.2): due today is its own column; overdue starts the next day.
            Col("dueToday", ReportingColumnKindV1.Number), Col("overdue1To30", ReportingColumnKindV1.Number),
            Col("overdue31To60", ReportingColumnKindV1.Number), Col("overdue61To90", ReportingColumnKindV1.Number),
            Col("overdue90Plus", ReportingColumnKindV1.Number), Col("dueUnknown", ReportingColumnKindV1.Number),
            Col("total", ReportingColumnKindV1.Number), Col("itemCount", ReportingColumnKindV1.Number),
            // YOL-D115: the dishonoured cheque / protested note part of the currency's total, shown apart (already inside the buckets).
            Col("dishonouredAmount", ReportingColumnKindV1.Number),
        ]),
        // YOL-D143: "Cari bakiye listesi" — every party account of the company, with
        // or without movements, and per currency the party ledger's all-time totals and balance (Finance's own summary rule)
        // with the balance's informational TL equivalent (FNS-D163/D164). Read-only; currencies are never added together
        // (OPEN-012/AT-011). Gated as the party ledger (its read and amount read: every row carries amounts) plus the party
        // read (the account list, party code and name come from Counterparty). No parameter: all recorded facts. No new
        // permission.
        new(PartyBalances, "finance", [ErpPermissions.FinancePartyLedgerRead, ErpPermissions.FinancePartyLedgerAmountRead,
            ErpPermissions.CounterpartyPartiesRead],
        [],
        [
            Col("partyCode", ReportingColumnKindV1.Text), Col("partyName", ReportingColumnKindV1.Text),
            Col("companyAccountId", ReportingColumnKindV1.Identifier), Col("partyId", ReportingColumnKindV1.Identifier),
            Col("currencyId", ReportingColumnKindV1.Identifier), Col("debitTotal", ReportingColumnKindV1.Number),
            Col("creditTotal", ReportingColumnKindV1.Number), Col("balance", ReportingColumnKindV1.Number),
            Col("balanceSide", ReportingColumnKindV1.Text), Col("tryEquivalent", ReportingColumnKindV1.Number),
            Col("tryEquivalentSide", ReportingColumnKindV1.Text), Col("tryEquivalentState", ReportingColumnKindV1.Text),
            Col("tryRateDay", ReportingColumnKindV1.Date), Col("calculation", ReportingColumnKindV1.Text),
        ]),
        // YOL-D144 (YOL-D143): "Hazır stok" — every stocked label (finished labels are not listed,
        // KLN-D146) with the stock-position screen's own components, and per label one row for each active allocation with the
        // sales order it belongs to. A row is a kilogram label row ("Label"), a base-unit label row ("BaseUnitLabel": pieces,
        // metres… in its own unit — unitCode and the *Quantity columns; its kg columns stay empty, never converted) or an
        // allocation row ("Allocation"); "allocated" marks the rows to highlight (a label holding active allocations, and every
        // allocation row) and is a required column, so the highlight always has its text. Gated exactly as the stock-position
        // screen (its two reads); the order link carries only Inventory's own allocation facts, so no Sales read is made. No
        // parameter: the whole current stock. No new permission.
        new(ReadyStock, "inventory", [ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead],
        [],
        [
            Col("rowKind", ReportingColumnKindV1.Text), Col("labelCode", ReportingColumnKindV1.Text),
            Col("labelId", ReportingColumnKindV1.Identifier), Col("productId", ReportingColumnKindV1.Identifier),
            Col("locationId", ReportingColumnKindV1.Identifier), Col("allocated", ReportingColumnKindV1.Flag),
            Col("physicalKg", ReportingColumnKindV1.Number), Col("allocatedKg", ReportingColumnKindV1.Number),
            Col("availableKg", ReportingColumnKindV1.Number), Col("blockedKg", ReportingColumnKindV1.Number),
            Col("pieceState", ReportingColumnKindV1.Text), Col("physicalPieces", ReportingColumnKindV1.Number),
            Col("allocatedPieces", ReportingColumnKindV1.Number), Col("availablePieces", ReportingColumnKindV1.Number),
            Col("blockedPieces", ReportingColumnKindV1.Number), Col("unitCode", ReportingColumnKindV1.Text),
            Col("physicalQuantity", ReportingColumnKindV1.Number), Col("allocatedQuantity", ReportingColumnKindV1.Number),
            Col("availableQuantity", ReportingColumnKindV1.Number), Col("blockedQuantity", ReportingColumnKindV1.Number),
            Col("demandKind", ReportingColumnKindV1.Text),
            Col("salesOrderId", ReportingColumnKindV1.Identifier), Col("salesOrderLineId", ReportingColumnKindV1.Identifier),
            Col("allocationId", ReportingColumnKindV1.Identifier),
            // AG-038 (DEC-STK-001, URT-D22): the owner of every row — own stock or customer / fason / emanet stock, its kind and id,
            // and Counterparty's code and name when the actor may read them (empty otherwise, never guessed).
            Col("ownership", ReportingColumnKindV1.Text), Col("ownerKind", ReportingColumnKindV1.Text),
            Col("ownerId", ReportingColumnKindV1.Identifier), Col("ownerCode", ReportingColumnKindV1.Text),
            Col("ownerName", ReportingColumnKindV1.Text),
            // URT-D22: why a row's free quantity is empty (customer goods held for a sales order: not calculable, never 0).
            Col("availableState", ReportingColumnKindV1.Text),
        ]),
        // YOL-D143 / S-22 (H-8, E-31): "Sevkiyat raporu" — per open sales order line the ordered (accepted) quantity, the shipped
        // quantity and the remainder (Sales' own API-41 open-order computation, run over the whole company), and the stock
        // allocated to the line ("hazır" = siparişe ayrılan stok, decision md.2; Inventory's active allocation kilograms
        // through the Sales-declared allocation port). Order quantities stay in the order line's unit; S17 (kural,
        //: "Hazır miktar tahsisin kendi birimiyle gösterilir; adet, metre ve
        // kg ayrı kalır, birimler toplanmaz."): the allocation is shown in its own unit(s) in one text column, each unit apart,
        // never converted or added. Gated as the open-order report (its report read) plus the party read (the customer
        // code and name come from Counterparty). No parameter: every open line. No new permission.
        new(Shipments, "sales", [ErpPermissions.SalesReportsRead, ErpPermissions.CounterpartyPartiesRead],
        [],
        [
            Col("orderNumber", ReportingColumnKindV1.Text), Col("orderId", ReportingColumnKindV1.Identifier),
            Col("orderDate", ReportingColumnKindV1.Date), Col("requestedDeliveryDate", ReportingColumnKindV1.Date),
            Col("partyCode", ReportingColumnKindV1.Text), Col("partyName", ReportingColumnKindV1.Text),
            Col("partyId", ReportingColumnKindV1.Identifier), Col("companyAccountId", ReportingColumnKindV1.Identifier),
            Col("lineNumber", ReportingColumnKindV1.Number), Col("salesOrderLineId", ReportingColumnKindV1.Identifier),
            Col("productCode", ReportingColumnKindV1.Text), Col("productName", ReportingColumnKindV1.Text),
            Col("productId", ReportingColumnKindV1.Identifier), Col("unitCode", ReportingColumnKindV1.Text),
            Col("orderedQuantity", ReportingColumnKindV1.Number), Col("shippedQuantity", ReportingColumnKindV1.Number),
            Col("remainingQuantity", ReportingColumnKindV1.Number), Col("readyQuantities", ReportingColumnKindV1.Text),
            Col("readyAllocationCount", ReportingColumnKindV1.Number), Col("readyState", ReportingColumnKindV1.Text),
            Col("awaitingAcceptanceQuantity", ReportingColumnKindV1.Number),
            Col("completedWithinTolerance", ReportingColumnKindV1.Flag), Col("measureState", ReportingColumnKindV1.Text),
        ]),
        // YOL-D143 / S-22 (E-31): "İrsaliye satış/alış/fark" — for a business period, one row per unit (KG, Adet, Metre always; any
        // other unit a document line was recorded in as its own row): the issued sales dispatch notes' quantity (Logistics: approved,
        // not cancelled notes of a sale instruction by their approval day; a subcontract delivery, fason teslim, is not a sale and is
        // not counted), the goods receipts' quantity (Purchasing: mal kabul shares by their receipt day,
        // decision), the receipt corrections recorded in the period, the net receipt and the difference. Each unit is its own
        // row from quantities recorded in that unit; nothing is converted between kg, pieces and metres. The recorded kilograms (a kg
        // line's quantity, a piece line's weighed kg) are separate informational columns (gross: corrections and returns are not
        // deducted from them). No money. decision: returns enter in their own columns — the approved customer returns
        // (Logistics, by their approval day) and the recorded returns to supplier (Purchasing, by their recording day); net sales =
        // sales − customer returns, net purchase = receipts − corrections − supplier returns, and the difference keeps the decided
        // "Alış − Satış" direction on the netted totals. decision: a
        // supplier return that recorded no quantity in its line's unit (a stock-exit-only return of a piece or metre line) is its own
        // row after the unit rows (unitKind UnmeasuredSupplierReturn), its recorded kilograms in the supplier return column, every other
        // figure empty, deducted from no net, never converted. Gated by the existing report read of the sales side (dispatch
        // notes and customer returns, as quantities only) and the purchase order read (goods receipts and supplier returns are read
        // under it); no new permission.
        new(DispatchDifference, "logistics", [ErpPermissions.SalesReportsRead, ErpPermissions.PurchasingOrdersRead],
        [
            Date("from"), Date("to"),
        ],
        [
            Col("unitKind", ReportingColumnKindV1.Text), Col("unitCode", ReportingColumnKindV1.Text), Col("unitId", ReportingColumnKindV1.Identifier),
            Col("salesQuantity", ReportingColumnKindV1.Number), Col("customerReturnQuantity", ReportingColumnKindV1.Number),
            Col("salesNetQuantity", ReportingColumnKindV1.Number), Col("purchaseAcceptedQuantity", ReportingColumnKindV1.Number),
            Col("purchaseCorrectedQuantity", ReportingColumnKindV1.Number), Col("supplierReturnQuantity", ReportingColumnKindV1.Number),
            Col("purchaseNetQuantity", ReportingColumnKindV1.Number), Col("differenceQuantity", ReportingColumnKindV1.Number),
            Col("salesLines", ReportingColumnKindV1.Number), Col("customerReturnLines", ReportingColumnKindV1.Number),
            Col("purchaseReceiptLines", ReportingColumnKindV1.Number), Col("purchaseCorrectionLines", ReportingColumnKindV1.Number),
            Col("supplierReturnLines", ReportingColumnKindV1.Number),
            Col("salesRecordedKg", ReportingColumnKindV1.Number), Col("salesKgMissingLines", ReportingColumnKindV1.Number),
            Col("purchaseRecordedKg", ReportingColumnKindV1.Number), Col("purchaseKgMissingLines", ReportingColumnKindV1.Number),
        ]),
    ];

    /// <summary>
    /// Columns a selection never drops (a saved view or an export that leaves one out gets it appended): they tell two rows
    /// of the same other keys apart. P2-e3 review B: the party aging's dishonoured instrument row beside the invoices'. KLN-D126:
    /// a customer return row keeps its return id (the customer's document number is unique only per customer).
    /// </summary>
    public static IReadOnlyList<string> RequiredColumns(string reportId) => reportId switch
    {
        PartyAging => ["dishonouredInstrument"],
        CustomerReturns => ["customerReturnId"],
        ReceivableAgingSummary => ["currencyId"],
        // YOL-D143: a row is one account in one currency (two currencies of one account are never one row).
        PartyBalances => ["companyAccountId", "currencyId"],
        // YOL-D144: a label row and its allocation rows share the label; the row kind and the allocation tell them apart. The
        // highlight flag is required so a highlighted row never relies on colour alone. AG-038 (DEC-STK-001): the ownership is a
        // mandatory axis of every stock row, so a row never leaves without it (own stock or customer / fason / emanet stock).
        ReadyStock => ["rowKind", "labelId", "allocated", "allocationId", "ownership"],
        // YOL-D143 (Sevkiyat raporu): a row is one order line.
        Shipments => ["orderId", "salesOrderLineId"],
        // YOL-D143 (İrsaliye satış/alış/fark): a row is one unit.
        DispatchDifference => ["unitKind", "unitId"],
        _ => [],
    };

    public static ReportingReportDefinitionV1? Find(string? reportId) =>
        reportId is null ? null : Reports.FirstOrDefault(report => string.Equals(report.Id, reportId, StringComparison.Ordinal));
}
