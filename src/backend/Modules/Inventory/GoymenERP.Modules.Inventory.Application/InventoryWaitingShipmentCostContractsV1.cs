namespace GoymenERP.Modules.Inventory.Application;

public static class InventoryWaitingShipmentCostApiV1
{
    public const string Path = "/api/v1/inventory/shipment-costs/waiting";
    public const string ListOperationId = "ListInventoryWaitingShipmentCostsV1";
    public const int PageSize = 100;
}

/// <summary>
/// The shipments that left without a cost in Turkish lira, oldest first; a cancelled shipment is not among them. Reading writes
/// nothing. <paramref name="After"/> of the next page is <see cref="InventoryWaitingShipmentCostPageV1.NextAfter"/>.
/// </summary>
public interface IInventoryWaitingShipmentCostListV1
{
    Task<InventoryWaitingShipmentCostPageV1> ReadAsync(Guid? after = null, CancellationToken cancellationToken = default);
}

/// <param name="NextAfter">Null on the last page.</param>
public sealed record InventoryWaitingShipmentCostPageV1(Guid CompanyId, IReadOnlyList<InventoryWaitingShipmentCostV1> Items,
    Guid? NextAfter);

/// <param name="State">One of <see cref="InventoryWaitingShipmentCostStatesV1"/>.</param>
/// <param name="Reason">Why nothing can complete it, one of <see cref="InventoryWaitingShipmentCostReasonsV1"/>; null while it waits for a first cost.</param>
/// <param name="WeighingEntryKg">The part of <paramref name="ShippedKg"/> that entered as a weighing difference without a value.</param>
/// <param name="Entries">The stock without a cost when the shipment left; some of it may have a cost by now.</param>
public sealed record InventoryWaitingShipmentCostV1(Guid ShipmentId, Guid MovementId, DateTimeOffset ShippedAtUtc, Guid ProductId,
    Guid LabelId, string LabelCode, Guid LocationId, string ShippedKg, string WeighingEntryKg, string State, string? Reason,
    IReadOnlyList<InventoryWaitingShipmentCostEntryV1> Entries);

/// <summary>One entry without a cost; <c>UnpricedKg</c> is rounded to a gram for reading, the stored share is exact.</summary>
public sealed record InventoryWaitingShipmentCostEntryV1(Guid MovementId, int LineNumber, Guid LabelId, string LabelCode, string UnpricedKg);

public static class InventoryWaitingShipmentCostStatesV1
{
    public const string Waiting = "Waiting";
    /// <summary>No later cost can complete it; a person has to value it.</summary>
    public const string ManualValuation = "ManualValuation";
}

public static class InventoryWaitingShipmentCostReasonsV1
{
    /// <summary>The stock has no cost record at all, for example an opening stock whose cost was never entered.</summary>
    public const string StockWithoutCostRecord = "stock_without_cost_record";
    /// <summary>The cost record and the stock did not agree when the shipment left.</summary>
    public const string CostRecordInconsistent = "cost_record_inconsistent";
    /// <summary>Where the stock without a cost came from could not be read when the shipment left.</summary>
    public const string CostSourceUnreadable = "cost_source_unreadable";
    /// <summary>The shipment is older than the record of the stock it left.</summary>
    public const string StockNotRecorded = "stock_not_recorded";
    /// <summary>The customer brought goods of this shipment back before its cost was known.</summary>
    public const string ReturnedBeforeCost = "returned_before_cost";
    /// <summary>Waiting: the invoice that had given the cost was cancelled; the right one completes it.</summary>
    public const string InvoiceCancelled = "invoice_cancelled";
}

public static class InventoryWaitingShipmentCostCodesV1
{
    public const string InvalidQuery = "inventory_waiting_shipment_cost_query_invalid";
    public const string Unavailable = "inventory_waiting_shipment_cost_unavailable";
}

/// <summary>A closed refusal: 400 and 503 carry a code, 401 and 403 none.</summary>
public sealed class InventoryWaitingShipmentCostException(int statusCode, string? code = null, Exception? inner = null)
    : Exception(code, inner)
{
    public int StatusCode { get; } = statusCode;
    public string? Code { get; } = code;
}
