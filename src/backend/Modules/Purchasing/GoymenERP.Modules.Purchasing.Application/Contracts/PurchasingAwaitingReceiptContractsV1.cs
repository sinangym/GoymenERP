namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>
/// The goods-receipt queue (AG-044, AG-033): one row per still-open line of an
/// APPROVED purchase order — a draft or cancelled order, a service (HZM) line and a line with nothing left to receive (fully
/// accepted, cancelled, closed or definitively returned) are never listed. Read only; no amount travels. Kilograms and pieces are
/// never summed: every row carries its own unit kind and the quantities in that unit. Newest order first, then line number, paged in
/// SQL with a company-bound keyset cursor (the open-line reader's).
/// </summary>
public interface IPurchaseAwaitingReceiptReadPortV1
{
    Task<PurchaseAwaitingReceiptPageV1> ListAsync(int pageSize, string? cursor, CancellationToken cancellationToken = default);
}

/// <summary>
/// One open line as the owner stores it. <c>Ordered</c> is the committed quantity (ordered − technical), <c>Received</c> the accepted
/// one and <c>Remaining</c> the owner's one formula (committed + accepted excess − accepted − cancelled − closed − definitive
/// returned), all exact canonical text in the line's unit. <c>DeliveryDate</c> is the earliest date of the line's current delivery
/// schedule, null when the line has none.
/// </summary>
public sealed record PurchaseAwaitingReceiptRowV1(
    Guid CompanyId, Guid OrderId, string? DocumentNumber, Guid SupplierPartyId, Guid LineId, int LineNo,
    Guid ProductId, string ProductVersion, Guid UnitId, string UnitKind, string Ordered, string Received, string Remaining,
    DateOnly? DeliveryDate);

public sealed record PurchaseAwaitingReceiptPageV1(IReadOnlyList<PurchaseAwaitingReceiptRowV1> Items, string? NextCursor);

/// <summary>The queue read under the existing <c>purchasing.orders.read</c> (company-wide), with the supplier's Cari presentation.</summary>
public interface IPurchasingAwaitingReceiptServiceV1
{
    Task<PurchaseAwaitingReceiptListResponseV1> ListAwaitingReceiptAsync(int pageSize, string? cursor,
        CancellationToken cancellationToken = default);
}

/// <summary>The unit kinds a row is in: quantities of different kinds are never added together.</summary>
public static class PurchaseAwaitingReceiptUnitKindsV1
{
    public const string Kilogram = "Kilogram";
    public const string Piece = "Piece";
}

/// <summary>
/// One queue row. <c>ProductCode</c> / <c>ProductName</c> are the Product owner's current presentation, read once per distinct
/// product of the page; when they cannot be read both are null and <c>ProductDisplayUnavailableReason</c> says why
/// (<see cref="PurchaseRequestSourcingProductReasonsV1"/>: display unavailable, forbidden or not found) — the row stays listed.
/// </summary>
public sealed record PurchaseAwaitingReceiptItemViewV1(
    Guid OrderId, string? DocumentNumber, Guid SupplierPartyId, PurchasingSupplierDisplayV1 Supplier, Guid LineId, int LineNo,
    Guid ProductId, string ProductVersion, Guid UnitId, string UnitKind, string Ordered, string Received, string Remaining,
    DateOnly? DeliveryDate, string? ProductCode = null, string? ProductName = null, string? ProductDisplayUnavailableReason = null);

public sealed record PurchaseAwaitingReceiptListResponseV1(IReadOnlyList<PurchaseAwaitingReceiptItemViewV1> Items, string? NextCursor);
