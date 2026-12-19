namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>
/// AG-110 Option 3 (Sinan, 19 Dec 2026) — the Sales-owned read port the loading/shipping owner (Logistics) asks before a new loading
/// or a definite shipment of a Sales order line: may this line move now, and if not, why. Same rules as the other Sales read ports:
/// NO authority (the consumer measures its own name), the caller's server-resolved company only (another company's order is
/// <see cref="SalesShipmentRequestHoldOutcomeV1.NotFound"/>, never a 403), and it CREATES NOTHING.
/// <para>
/// Fail-closed contract: the port never throws for a store problem; it answers
/// <see cref="SalesShipmentRequestHoldOutcomeV1.Unreadable"/> and the consumer must then refuse to load or ship (no assumed "open").
/// A line absent from a <see cref="SalesShipmentRequestHoldOutcomeV1.Found"/> answer is not an active line of the order (refuse).
/// </para>
/// </summary>
public interface ISalesShipmentRequestHoldReadPortV1
{
    Task<SalesShipmentRequestHoldAnswerV1> ReadOrderLineHoldsAsync(Guid orderId, CancellationToken cancellationToken = default);
}

public enum SalesShipmentRequestHoldOutcomeV1
{
    /// <summary>The order exists in the context company; <see cref="SalesShipmentRequestHoldAnswerV1.Lines"/> names every active line.</summary>
    Found = 1,

    /// <summary>No such order in the context company (or the company context is not resolved).</summary>
    NotFound = 2,

    /// <summary>Sales could not read the order now; the consumer refuses (fail-closed).</summary>
    Unreadable = 3,
}

/// <summary>
/// One active line: <paramref name="Hold"/> is <c>None</c> (may load/ship), <c>NotOpen</c>, <c>LineRevisionPending</c> or
/// <c>CommonTermsRevisionPending</c> (wait; the reason is shown); <paramref name="ApprovedQuantity"/> is the line quantity of the
/// approved revision in force (exact, the line's order unit) when the line may move, otherwise null.
/// </summary>
public sealed record SalesShipmentRequestLineHoldV1(Guid OrderLineId, Guid UnitId, string Hold, decimal? ApprovedQuantity);

public sealed record SalesShipmentRequestHoldAnswerV1(SalesShipmentRequestHoldOutcomeV1 Outcome, Guid CompanyId, Guid OrderId,
    IReadOnlyList<SalesShipmentRequestLineHoldV1> Lines)
{
    public static SalesShipmentRequestHoldAnswerV1 NotFound(Guid companyId, Guid orderId) =>
        new(SalesShipmentRequestHoldOutcomeV1.NotFound, companyId, orderId, []);

    public static SalesShipmentRequestHoldAnswerV1 Unreadable(Guid companyId, Guid orderId) =>
        new(SalesShipmentRequestHoldOutcomeV1.Unreadable, companyId, orderId, []);
}
