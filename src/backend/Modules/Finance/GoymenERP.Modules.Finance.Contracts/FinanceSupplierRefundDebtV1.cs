namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// FNS-D253 / FNS-D289: while a supplier still has money to give back, a new advance to it is refused unless it is
/// bound to an approved, open order.
/// </summary>
public static class FinanceSupplierRefundDebtCodesV1
{
    /// <summary>
    /// A payment above the supplier's open invoice debt is a new advance: it goes only with a link to an approved, open order. What
    /// already uses that debt (unallocated and approved payments, given and endorsed instruments) is taken off first.
    /// </summary>
    public const string OrderRequired = "supplier_refund_debt_requires_order";

    /// <summary>
    /// A cheque, note or endorsement cannot be bound to an order yet (FNS-D288), so none is given as an advance while the
    /// supplier owes a refund. An invoice payment by the same instrument is not touched.
    /// </summary>
    public const string InstrumentAdvance = "supplier_refund_debt_blocks_instrument_advance";

    /// <summary>What the supplier owes back cannot be read now (an amount, or the state of a linked order): nothing is written.</summary>
    public const string Unavailable = "supplier_refund_debt_unavailable";
}

/// <summary>
/// What the supplier of a payment waiting for its decision still has to give back, shown to whoever decides; amounts are exact
/// text per currency, never converted or netted. <see cref="Readable"/> false: it cannot be read now (no figure is guessed).
/// </summary>
public sealed record FinanceSupplierRefundDebtViewV1(bool Readable, IReadOnlyList<FinanceSupplierRefundDebtLineV1> Currencies);

/// <summary>
/// <see cref="Total"/> = <see cref="Returns"/> + <see cref="CancelledOrders"/>. <see cref="OpenOrderAdvance"/> and
/// <see cref="ClosedOrderAdvance"/> (an order closed without being cancelled) are information only, in no total.
/// </summary>
public sealed record FinanceSupplierRefundDebtLineV1(Guid CurrencyId, string Total, string Returns, string CancelledOrders,
    string OpenOrderAdvance, string ClosedOrderAdvance);
