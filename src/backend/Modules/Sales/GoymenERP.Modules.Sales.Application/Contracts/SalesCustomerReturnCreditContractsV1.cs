namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>
/// KT-16 v2: what one credit question is about — the shipment, the product that came back and the EXACT unit (a Settings unit
/// identity: kilogram, piece …). Nothing is converted.
/// </summary>
public readonly record struct SalesReturnCreditKeyV1(Guid ShipmentId, Guid ProductId, Guid UnitId);

/// <summary>
/// KT-16 / SAT-D545 (Logistics' "girişi yapılmış, alacağı düşmemiş" list): for returned goods that entered stock (the quantity
/// Logistics approved), whether Sales CREDITED the customer for the WHOLE of it. The Sales-owned read the host adapts to Logistics'
/// <c>ILogisticsSalesReturnCreditReadPortV1</c> (same fields; the adapter is registered in the host). Several entries of one key are
/// added up: the credit has to cover them together.
/// </summary>
public sealed record SalesReturnCreditQueryV1(Guid ShipmentId, Guid ProductId, Guid UnitId, decimal EnteredQuantity)
{
    public SalesReturnCreditKeyV1 Key => new(ShipmentId, ProductId, UnitId);
}

/// <summary>
/// <see cref="Status"/> is the Sales return state's name of the latest return document of that shipment AND product (Draft …
/// FinanceRefusedClosed), shown as it is; <see cref="Credited"/> is true ONLY when finalised returns cover the entered quantity in
/// full. A partial, draft, pending, rejected, cancelled or Finance-refused-and-closed return is never credited (SAT-D545: the goods'
/// fate stays open on Logistics' list).
/// </summary>
public sealed record SalesReturnCreditV1(string Status, bool Credited);

/// <summary>The bounds of the read.</summary>
public static class SalesReturnCreditContractV1
{
    /// <summary>The most queries one read answers (Logistics asks at most ~200).</summary>
    public const int MaximumQueries = 500;
}

/// <summary>
/// Read only, company-scoped (the caller's server-resolved company; another company's return is never answered). A key with no Sales
/// return document is left out of the answer (Logistics shows "NoDocument"); null = Sales could not be read (Logistics shows
/// "Unknown"). A return in another unit is never converted or guessed: Credited is false with the state's name.
/// </summary>
public interface ISalesCustomerReturnCreditReadPortV1
{
    Task<IReadOnlyDictionary<SalesReturnCreditKeyV1, SalesReturnCreditV1>?> ReadAsync(Guid companyId,
        IReadOnlyCollection<SalesReturnCreditQueryV1> queries, CancellationToken cancellationToken = default);
}
