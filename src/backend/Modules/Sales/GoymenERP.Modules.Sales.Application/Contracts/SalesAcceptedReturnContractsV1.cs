namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>SAT-D554: what the warehouse has definitely accepted back from one shipment, in one unit. Waiting and rejected
/// goods are not in it.</summary>
public sealed record SalesAcceptedReturnV1(Guid ShipmentId, Guid ProductId, Guid UnitId, decimal Quantity);

public interface ISalesAcceptedReturnReadPortV1
{
    /// <summary>Null: it could not be read. A shipment that is absent has nothing accepted.</summary>
    Task<IReadOnlyList<SalesAcceptedReturnV1>?> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> shipmentIds,
        CancellationToken cancellationToken = default);
}

public static class SalesAcceptedReturnProblemCodesV1
{
    public const string Exceeded = "sales_customer_return_accepted_quantity_exceeded";
    public const string Unreadable = "sales_customer_return_accepted_quantity_unreadable";
}
