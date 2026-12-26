namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>
/// AG-043 (ALS-D50, FNS-D144): Purchasing's own answer about the orders a supplier advance belongs to. Facts only: no
/// limit (Q-27 is open) and no write. The host translates it for Finance; Purchasing does not reference Finance.
/// </summary>
public interface IPurchaseOrderAdvanceReadPortV1
{
    /// <summary>One goods or service order of the caller's company; another company's order is NotFound.</summary>
    Task<PurchaseOrderAdvanceAnswerV1> ReadAsync(Guid companyId, Guid orderId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The given orders plus the mixed parent of every service order among them: an advance is paid for the order the user sees,
    /// while a service invoice line names the member service order. Distinct, ascending.
    /// </summary>
    Task<IReadOnlyList<Guid>> WithParentOrdersAsync(Guid companyId, IReadOnlyCollection<Guid> orderIds,
        CancellationToken cancellationToken = default);
}

public enum PurchaseOrderAdvanceOutcomeV1 { Found = 1, NotFound = 2, Unavailable = 3 }

/// <summary>
/// <see cref="NothingToInvoice"/>: an approved order whose every line was closed, cancelled or returned with nothing accepted.
/// <see cref="Cancelled"/>: a cancelled order with nothing left to invoice. One whose accepted goods or bound service orders still have to
/// be invoiced is <see cref="Open"/>, like an order whose remainder was closed.
/// <see cref="FullyInvoiced"/> (FNS-D253): nothing is still to be received and finalised invoices cover everything.
/// </summary>
public enum PurchaseOrderAdvanceStateV1 { NotApproved = 1, Open = 2, NothingToInvoice = 3, Cancelled = 4, FullyInvoiced = 5 }

/// <summary>
/// <see cref="UninvoicedAmount"/> (FNS-D253): only of an <see cref="PurchaseOrderAdvanceStateV1.Open"/> order, in its currency: what would
/// be paid (net + VAT − withholding) for the quantity no finalised invoice covers yet, at the order's own price, a mixed order's service
/// orders included. Null is "not known" (a price is awaited, a tax rate is not resolved), never zero and never "no limit".
/// <see cref="HeldAmount"/> (ALS-D170) is the part of it that is only there because of <see cref="Holds"/>: it falls away if every one of those
/// returns took goods without an invoice. It is INSIDE <see cref="UninvoicedAmount"/>, never on top of it. Null is "not known"; zero: nothing is held.
/// </summary>
public sealed record PurchaseOrderAdvanceFactsV1(Guid CompanyId, Guid OrderId, long Version, string DocumentNumber,
    Guid SupplierPartyId, Guid CompanyAccountId, Guid CurrencyId, PurchaseOrderAdvanceStateV1 State,
    decimal? UninvoicedAmount = null, IReadOnlyList<PurchaseOrderAdvanceHoldV1>? Holds = null, decimal? HeldAmount = null);

/// <summary>
/// A return that keeps the order <see cref="PurchaseOrderAdvanceStateV1.Open"/> (or its amount higher) only because its record does not
/// say what it did to the uninvoiced goods. Whoever shows the held advance shows this reason with it.
/// <see cref="Quantity"/> in <see cref="UnitId"/> is the return's own quantity; null when it was not recorded in the purchase unit.
/// </summary>
public sealed record PurchaseOrderAdvanceHoldV1(Guid SupplierReturnId, Guid GoodsAcceptanceId, string ReasonCode,
    decimal? Quantity = null, Guid? UnitId = null);

public static class PurchaseOrderAdvanceHoldReasonsV1
{
    /// <summary>Invoiced goods or goods without an invoice: the return does not say which went back.</summary>
    public const string ReturnSourceUnknown = "purchasing_advance_return_source_unknown";

    /// <summary>The goods went back, but the return was not deducted from the order's received quantity.</summary>
    public const string ReturnNotOnOrder = "purchasing_advance_return_not_on_order";
}

public sealed record PurchaseOrderAdvanceAnswerV1(PurchaseOrderAdvanceOutcomeV1 Outcome, PurchaseOrderAdvanceFactsV1? Order)
{
    public static PurchaseOrderAdvanceAnswerV1 NotFound { get; } = new(PurchaseOrderAdvanceOutcomeV1.NotFound, null);
    public static PurchaseOrderAdvanceAnswerV1 Unavailable { get; } = new(PurchaseOrderAdvanceOutcomeV1.Unavailable, null);
}
