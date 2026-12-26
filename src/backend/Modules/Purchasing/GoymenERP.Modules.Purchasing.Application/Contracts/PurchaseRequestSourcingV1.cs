namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>
/// AG-010: what is left to order of each line of one purchase request. A read only: the binding check is the order
/// approval's own (<see cref="PurchasingStoreCodes.RequestLineOverSourced"/>), which measures again in its save.
/// </summary>
public sealed record PurchaseRequestSourcingViewV1(Guid RequestId, string RequestStatus, string RequestVersion,
    IReadOnlyList<PurchaseRequestLineSourcingViewV1> Lines);

/// <summary>
/// Quantities are in the request line's unit. <paramref name="OrderedQuantity"/> is the share of the approved AND the cancelled
/// orders (ALS-D68: a cancelled order does not give the need back); <paramref name="DraftQuantity"/> is information only, drafts
/// reserve nothing; <paramref name="RemainingQuantity"/> = requested − ordered.
/// UX (23 Dec 2026): <paramref name="ProductCode"/> / <paramref name="ProductName"/> are the Product owner's price-free identity
/// (null when it cannot be read); <paramref name="PurchasableProductVersion"/> is the version the purchase eligibility owner answers as
/// purchasable in the line's unit today (Europe/Istanbul), else null with <paramref name="ProductUnavailableReason"/>
/// (<see cref="PurchaseRequestSourcingProductReasonsV1"/> or the owner's own refusal code, e.g. not_purchasable).
/// </summary>
public sealed record PurchaseRequestLineSourcingViewV1(Guid LineId, int LineNo, Guid ProductId, Guid UnitId, string RequestedQuantity,
    string OrderedQuantity, string DraftQuantity, string RemainingQuantity, IReadOnlyList<PurchaseRequestLineOrderShareViewV1> Orders,
    string? ProductCode = null, string? ProductName = null, string? PurchasableProductVersion = null, string? ProductUnavailableReason = null);

/// <summary>One order line bound to the request line.</summary>
public sealed record PurchaseRequestLineOrderShareViewV1(Guid OrderId, string? DocumentNumber, string OrderStatus, Guid OrderLineId, string Quantity);

public interface IPurchaseRequestSourcingServiceV1
{
    /// <summary>404 for another company's request or none; the caller needs the Purchasing read permission.</summary>
    Task<PurchaseRequestSourcingViewV1> GetRequestSourcingAsync(Guid requestId, CancellationToken cancellationToken = default);
}

/// <summary>The stored shares of one request line, summed by the same rule the order approval uses.</summary>
public sealed record StoredRequestLineSourcing(Guid RequestLineId, decimal Ordered, decimal Draft, IReadOnlyList<StoredRequestLineOrderShare> Orders);

public sealed record StoredRequestLineOrderShare(Guid OrderId, string? DocumentNumber, Domain.Orders.PurchaseOrderStatus Status, Guid OrderLineId, decimal Quantity);
