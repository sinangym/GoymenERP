using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Application;

public sealed partial class SalesDraftService
{
    /// <summary>
    /// Peşin sevk ödeme kapısı: the PAYABLE amount (VAT included, withheld VAT deducted) of the given quantities per order line, at
    /// the order's APPROVED commercial fields and tax snapshots, from the same totals calculator the risk check uses (one
    /// deterministic calculator, never recomputed on a screen). Null when it cannot be computed — no approved basis, an unpriced
    /// line, a price in another unit, a line without a usable tax, a line outside the approved basis or an amount beyond range;
    /// the gate then holds (never a smaller amount).
    /// </summary>
    public static SalesRiskAmount? CashShipmentPayable(SalesOrderDraft order, IReadOnlyDictionary<Guid, decimal> quantities)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(quantities);
        return RiskBasis(order) is { } basis ? QuantityPayable(basis, quantities) : null;
    }
}
