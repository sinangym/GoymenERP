using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Application;

public sealed partial class SalesDraftService
{
    /// <summary>
    /// FNS-D283: the payable amount of the quantities (per order line) at the order's approved basis, by the same calculator as the
    /// risk read's "shipped, not invoiced"; null when it cannot be computed.
    /// </summary>
    internal static (Guid CurrencyId, decimal Amount)? PayableOf(SalesOrderDraft order, IReadOnlyDictionary<Guid, decimal> quantities) =>
        RiskBasis(order) is { } basis && QuantityPayable(basis, quantities) is { } payable ? (payable.CurrencyId, payable.Amount) : null;
}
