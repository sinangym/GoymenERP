using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// URT-D127: our own goods come back from a subcontractor as other goods. The material is used up where the subcontractor keeps it and the
/// new goods are born in our place, so the return is no transfer and gives no right to send again (LOJ-D33). The kilograms that went in
/// equal the goods, the scrap and the loss exactly; a difference is refused, never recorded silently. The new goods have no cost until the
/// invoice of the service is linked: then material and service enter the average together, once. A loss above the published tolerance of
/// the process changes no stock until a second person approves it (URT-D17, URT-D6).
/// </summary>
/// <param name="Process">The work done there, one of Settings' five processes; its published tolerance decides whether the loss waits.</param>
/// <param name="DocumentNumber">The subcontractor's own document of this return; it is recorded once per order.</param>
/// <param name="LossKg">What was lost in the process; "0" when nothing was. A loss needs a reason.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RecordInventorySubcontractProcessingV1(
    [property: JsonRequired] Guid ProcessingId,
    [property: JsonRequired] Guid SubcontractOrderId,
    [property: JsonRequired] string DocumentNumber,
    [property: JsonRequired] string Process,
    [property: JsonRequired] DateOnly ReceivedOn,
    [property: JsonRequired] Guid LocationId,
    [property: JsonRequired] IReadOnlyList<InventorySubcontractProcessingInputV1> Inputs,
    [property: JsonRequired] IReadOnlyList<InventorySubcontractProcessingOutputV1> Outputs,
    [property: JsonRequired] string LossKg,
    string? LossReason = null);

/// <summary>Material used up at the subcontractor. The count only for goods that are counted.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record InventorySubcontractProcessingInputV1(
    [property: JsonRequired] Guid LabelId,
    [property: JsonRequired] string ExpectedLabelVersion,
    [property: JsonRequired] string QuantityKg,
    int? PieceCount = null);

/// <param name="OutputClass">One of <see cref="InventorySubcontractProcessingOutputClassesV1"/>.</param>
/// <param name="AccountClass">SemiFinished or FinishedProduced; null while nobody chose it, and always for scrap.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record InventorySubcontractProcessingOutputV1(
    [property: JsonRequired] string OutputClass,
    [property: JsonRequired] Guid ProductId,
    [property: JsonRequired] string ProductVersion,
    [property: JsonRequired] string LabelCode,
    [property: JsonRequired] string QuantityKg,
    int? PieceCount = null,
    string? HeatNumber = null,
    string? CoilNumber = null,
    string? AccountClass = null);

public static class InventorySubcontractProcessingOutputClassesV1
{
    public const string GoodProduct = InventoryManufacturingOutputClassificationV2.GoodProduct;
    public const string SecondQuality = InventoryManufacturingOutputClassificationV2.SecondQuality;
    public const string Scrap = InventoryManufacturingOutputClassificationV2.Scrap;

    public static bool IsDefined(string? value) => value is GoodProduct or SecondQuality or Scrap;
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DecideInventorySubcontractProcessingV1([property: JsonRequired] bool Approve, [property: JsonRequired] string Reason);

/// <summary>Takes back a return that was recorded wrongly, while its goods are untouched and no service invoice is linked.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReverseInventorySubcontractProcessingV1([property: JsonRequired] string Reason);

/// <summary>
/// The invoiced services of one or more returns of an order. The amount goes to the returns by the kilograms of goods that came back
/// (KLN-D123); the last one takes what rounding leaves. A return and an invoice line are linked once.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LinkInventorySubcontractServiceCostV1([property: JsonRequired] Guid SubcontractOrderId,
    [property: JsonRequired] IReadOnlyList<Guid> InvoiceLineIds, [property: JsonRequired] IReadOnlyList<Guid> ProcessingIds);

public static class InventorySubcontractProcessingStatusesV1
{
    /// <summary>The loss waits for a second person; nothing moved.</summary>
    public const string Pending = "Pending";
    public const string Recorded = "Recorded";
    public const string Rejected = "Rejected";
    public const string Reversed = "Reversed";
}

/// <param name="LossPercent">The loss in the material that went in, two decimals.</param>
/// <param name="IsOwnRecord">Recorded by the reader, who therefore cannot approve it.</param>
/// <param name="ClosingReason">Why it was approved, rejected or taken back; the last one.</param>
/// <param name="Cost">Null for somebody who may not see the cost of stock, and while nothing is recorded.</param>
public sealed record InventorySubcontractProcessingViewV1(Guid ProcessingId, Guid SubcontractOrderId, Guid SubcontractorPartyId,
    string DocumentNumber, string Process, string Status, DateOnly ReceivedOn, Guid LocationId, string InputKg, string OutputKg, string ScrapKg,
    string LossKg, string LossPercent, string TolerancePercent, string? LossReason, bool IsOwnRecord, DateTimeOffset RecordedAtUtc,
    string? ClosingReason, IReadOnlyList<InventorySubcontractProcessingInputViewV1> Inputs,
    IReadOnlyList<InventorySubcontractProcessingOutputViewV1> Outputs, InventorySubcontractProcessingCostV1? Cost);

public sealed record InventorySubcontractProcessingInputViewV1(Guid LabelId, string LabelCode, Guid ProductId, string QuantityKg, int? PieceCount);

public sealed record InventorySubcontractProcessingOutputViewV1(string OutputClass, Guid LabelId, string LabelCode, Guid ProductId,
    string ProductCode, string ProductName, string QuantityKg, int? PieceCount);

/// <summary>
/// Turkish lira. The stock holds the material alone, from the day of the return; the service stands beside it and enters no average
/// (URT-D131). The two together are a figure for management, not the value of the stock.
/// </summary>
/// <param name="MaterialTl">Null when a material left without a known cost.</param>
/// <param name="MaterialTlPerKg">Of the material that went in.</param>
/// <param name="StockTlPerKg">Of the goods that came back, as the average got it; null while the material has no cost.</param>
/// <param name="Service">Null while the invoice is awaited; that is not zero.</param>
/// <param name="TlPerKg">Of the goods that came back, material and service together; null until both are known.</param>
public sealed record InventorySubcontractProcessingCostV1(string Status, string? MaterialTl, string? MaterialTlPerKg, string? StockTlPerKg,
    InventorySubcontractServiceCostV1? Service, string? TlPerKg);

/// <param name="Split">Null when what became of the goods cannot be read.</param>
public sealed record InventorySubcontractServiceCostV1(string Tl, string TlPerKg, InventorySubcontractServiceSplitV1? Split);

/// <summary>The service by what became of the goods since; the four parts are the whole amount.</summary>
/// <param name="UsedTl">Of goods that a production order holds.</param>
/// <param name="OtherTl">Of goods that left in another way: scrapped, lost, counted off.</param>
public sealed record InventorySubcontractServiceSplitV1(string InStockTl, string SoldTl, string UsedTl, string OtherTl);

public static class InventorySubcontractProcessingCostStatusesV1
{
    /// <summary>The material is in the average; the invoice of the service is not linked yet.</summary>
    public const string WaitingService = "WaitingService";

    /// <summary>The goods are in no average: the material, or the scrap that came with them, has no price yet.</summary>
    public const string MaterialCostMissing = "MaterialCostMissing";
    public const string Recorded = "Recorded";
}

/// <param name="IsShared">The invoice line covers more than one order; its amount per order is not known and it cannot be linked.</param>
public sealed record InventorySubcontractServiceInvoiceLineV1(Guid InvoiceLineId, Guid InvoiceId, int LineNo, DateOnly InvoiceDate,
    string NetTl, bool IsShared, bool IsLinked);

/// <summary>A label of the order that is still at the subcontractor and is ours alone.</summary>
/// <param name="PieceCount">Null for goods that are not counted.</param>
public sealed record InventorySubcontractProcessingMaterialV1(Guid LabelId, string LabelCode, string LabelVersion, Guid ProductId,
    Guid SubcontractorPartyId, string QuantityKg, int? PieceCount);

/// <param name="HasOtherGoods">
/// Goods of the order that cannot be processed here: a customer's, on the way, or merged with goods of another order.
/// </param>
/// <param name="ServiceInvoices">Null for somebody who may not see the cost of stock.</param>
public sealed record InventorySubcontractProcessingsV1(Guid SubcontractOrderId, IReadOnlyList<InventorySubcontractProcessingMaterialV1> Materials,
    bool HasOtherGoods, IReadOnlyList<InventorySubcontractProcessingViewV1> Processings,
    IReadOnlyList<InventorySubcontractServiceInvoiceLineV1>? ServiceInvoices);

/// <summary>Every return of the company whose loss waits for a decision, the oldest first.</summary>
public sealed record InventorySubcontractProcessingsWaitingV1(IReadOnlyList<InventorySubcontractProcessingViewV1> Items);

public sealed record InventorySubcontractServiceCostResultV1(Guid SubcontractOrderId, IReadOnlyList<Guid> ProcessingIds, bool IsReplay, string OriginalCorrelationId);

public sealed record InventorySubcontractProcessingResultV1(InventorySubcontractProcessingViewV1 Processing, bool IsReplay, string OriginalCorrelationId);

/// <summary>Identity, company and permission are measured here.</summary>
public interface IInventorySubcontractProcessingServiceV1
{
    Task<InventorySubcontractProcessingsV1> ReadAsync(Guid subcontractOrderId, CancellationToken cancellationToken = default);

    Task<InventorySubcontractProcessingsWaitingV1> ReadWaitingAsync(CancellationToken cancellationToken = default);

    Task<InventorySubcontractProcessingResultV1> RecordAsync(RecordInventorySubcontractProcessingV1 request, InventoryCommandMetadata transport,
        CancellationToken cancellationToken = default);

    Task<InventorySubcontractProcessingResultV1> DecideAsync(Guid processingId, DecideInventorySubcontractProcessingV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default);

    Task<InventorySubcontractProcessingResultV1> ReverseAsync(Guid processingId, ReverseInventorySubcontractProcessingV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default);

    Task<InventorySubcontractServiceCostResultV1> LinkServiceCostAsync(LinkInventorySubcontractServiceCostV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default);
}

/// <summary>
/// The company's production cost calculator, answered by the host: Inventory has no formula of its own. It writes nothing and gives no
/// authority.
/// </summary>
public interface IInventorySubcontractCostCalculatorV1
{
    Task<InventorySubcontractCostAnswerV1> CalculateAsync(Guid companyId, InventorySubcontractCostInputV1 input, CancellationToken cancellationToken = default);
}

/// <param name="ReceivedOn">The month whose scrap price values the scrap.</param>
public sealed record InventorySubcontractCostInputV1(DateOnly ReceivedOn, IReadOnlyList<InventorySubcontractCostMaterialV1> Materials,
    IReadOnlyList<InventorySubcontractCostOutputV1> Outputs, decimal LossKg);

public sealed record InventorySubcontractCostMaterialV1(Guid IssueMovementId, decimal QuantityKg, decimal TlPerKg);

public sealed record InventorySubcontractCostOutputV1(Guid LabelId, string LabelCode, string OutputClass, decimal QuantityKg);

public enum InventorySubcontractCostOutcomeV1
{
    Unavailable = 0,
    Calculated = 1,

    /// <summary>The month of the scrap has no price yet.</summary>
    ScrapPriceMissing = 2,

    /// <summary>The figures give no cost, for example a scrap price above the material's.</summary>
    NotCalculable = 3,
}

public sealed record InventorySubcontractCostAnswerV1(InventorySubcontractCostOutcomeV1 Outcome, string? CalculatorVersion = null,
    decimal? InputTotalTl = null, IReadOnlyList<InventorySubcontractCostLineV1>? Lines = null);

public sealed record InventorySubcontractCostLineV1(Guid LabelId, decimal? TlPerKg, decimal? TlAmount, decimal? SeparateScrapExpenseTl);

public static class InventorySubcontractProcessingApiV1
{
    public const string Path = "/api/v1/inventory/subcontract-processings";
    public const string DecisionPath = Path + "/{processingId:guid}/decision";
    public const string ReversePath = Path + "/{processingId:guid}/reverse";
    public const string ServiceCostPath = Path + "/service-costs";
    public const string WaitingPath = Path + "/waiting";
    public const string ReadWaitingOperationId = "ReadWaitingInventorySubcontractProcessingsV1";
    public const string ReadOperationId = "ReadInventorySubcontractProcessingsV1";
    public const string RecordOperationId = "RecordInventorySubcontractProcessingV1";
    public const string DecideOperationId = "DecideInventorySubcontractProcessingV1";
    public const string ReverseOperationId = "ReverseInventorySubcontractProcessingV1";
    public const string LinkServiceCostOperationId = "LinkInventorySubcontractServiceCostV1";
    public const int MaximumInputs = 100;
    public const int MaximumOutputs = 100;
    public const int MaximumDocumentNumberLength = 64;
    public const int MaximumReasonLength = 1000;
}

public static class InventorySubcontractProcessingCodesV1
{
    public const string NotFound = "inventory_subcontract_processing_not_found";

    /// <summary>The material does not equal the goods, the scrap and the loss.</summary>
    public const string KilogramsNotBalanced = "inventory_subcontract_processing_kilograms_not_balanced";
    public const string DocumentAlreadyRecorded = "inventory_subcontract_processing_document_already_recorded";

    /// <summary>The label is not at the subcontractor on this order, is somebody else's, or is merged with goods of another order.</summary>
    public const string MaterialNotAvailable = "inventory_subcontract_processing_material_not_available";
    public const string SeveralSubcontractors = "inventory_subcontract_processing_several_subcontractors";
    public const string MaterialNotEnough = "inventory_subcontract_processing_material_not_enough";
    public const string LabelCodeTaken = "inventory_subcontract_processing_label_code_taken";
    public const string LocationNotUsable = "inventory_subcontract_processing_location_not_usable";
    public const string ProductNotUsable = "inventory_subcontract_processing_product_not_usable";
    public const string PieceCountRequired = "inventory_subcontract_processing_piece_count_required";

    /// <summary>It is not in the state the command needs: already decided, taken back, or still waiting.</summary>
    public const string StateConflict = "inventory_subcontract_processing_state_conflict";
    public const string SamePerson = "inventory_subcontract_processing_same_person";

    /// <summary>The goods were moved, reserved, used or sold since.</summary>
    public const string GoodsUsed = "inventory_subcontract_processing_goods_used";
    public const string CostAlreadyRecorded = "inventory_subcontract_processing_cost_already_recorded";

    /// <summary>The invoice line is not this order's, is cancelled, already used, or covers several orders.</summary>
    public const string ServiceInvoiceNotAvailable = "inventory_subcontract_processing_service_invoice_not_available";
    public const string MaterialCostMissing = "inventory_subcontract_processing_material_cost_missing";
    public const string ScrapPriceMissing = "inventory_subcontract_processing_scrap_price_missing";
    public const string CostNotCalculable = "inventory_subcontract_processing_cost_not_calculable";

    /// <summary>Some of the goods are on the way: the cost waits until they arrive.</summary>
    public const string GoodsOnTheWay = "inventory_subcontract_processing_goods_on_the_way";
}
