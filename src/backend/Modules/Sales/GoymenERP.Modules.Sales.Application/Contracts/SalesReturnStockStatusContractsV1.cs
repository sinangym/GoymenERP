namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>
/// Where the goods that physically came back from a shipment stand. Information beside a customer return invoice only: no
/// decision of the invoice depends on it, and the physical return is not linked to the invoice, only to the shipment.
/// </summary>
/// <param name="State">One of <see cref="SalesReturnedGoodsStatesV1"/>; the quantities are present only for <c>in_stock</c>.</param>
public sealed record SalesReturnedGoodsV1(Guid LogisticsReturnId, Guid ShipmentId, string State, string? ReturnedKg = null,
    string? AcceptedKg = null, string? RejectedKg = null, string? WaitingKg = null, string? SentBackKg = null);

public static class SalesReturnedGoodsStatesV1
{
    public const string AwaitingEntry = "awaiting_entry";
    public const string NotEntered = "not_entered";
    public const string InStock = "in_stock";

    /// <summary>Entered before returned goods were blocked; there is no stock decision to show.</summary>
    public const string NoStockRecord = "no_stock_record";

    public const string Unreadable = "unreadable";
}

/// <summary><c>Readable</c> false: the physical returns of the shipments could not be listed at all.</summary>
public sealed record SalesReturnStockStatusV1(bool Readable, IReadOnlyList<SalesReturnedGoodsV1> Goods);

public interface ISalesReturnStockStatusReadPortV1
{
    Task<SalesReturnStockStatusV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> shipmentIds,
        CancellationToken cancellationToken = default);
}

public sealed record SalesCustomerReturnStockStatusItemV1(Guid CustomerReturnId, bool Readable,
    IReadOnlyList<SalesReturnedGoodsV1> Goods);

public sealed record SalesCustomerReturnStockStatusResponseV1(IReadOnlyList<SalesCustomerReturnStockStatusItemV1> Items);

public interface ISalesCustomerReturnStockStatusServiceV1
{
    public const int MaximumReturns = 100;

    /// <summary>Returns of another company or unknown ids are simply absent from the answer.</summary>
    Task<SalesCustomerReturnStockStatusResponseV1> GetAsync(IReadOnlyList<Guid> customerReturnIds,
        CancellationToken cancellationToken = default);
}
