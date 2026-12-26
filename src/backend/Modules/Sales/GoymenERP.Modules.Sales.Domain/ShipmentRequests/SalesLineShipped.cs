namespace GoymenERP.Modules.Sales.Domain.ShipmentRequests;

/// <summary>
/// S29 recorded link: one order line's definitely shipped quantity (line unit) as the delivery owner
/// answers it — the <see cref="Total"/> and the part shipped on instruction lines linked to each shipment request
/// (<see cref="ByRequest"/>; null = the owner names no links, so every shipment counts as independent). <see cref="HasUnmarked"/>:
/// part of the total was shipped on lines older than the link (neither linked nor declared independent); only a note shows it.
/// A plain decimal converts to "no links" — the safe side: no request is served, the floor is the largest.
/// </summary>
public readonly record struct SalesLineShipped(decimal Total, IReadOnlyDictionary<Guid, decimal>? ByRequest = null,
    bool HasUnmarked = false)
{
    public static implicit operator SalesLineShipped(decimal total) => new(total);

    /// <summary>What was shipped on lines linked to <paramref name="requestId"/> (0 when nothing is linked).</summary>
    public decimal LinkedTo(Guid requestId) =>
        ByRequest is not null && ByRequest.TryGetValue(requestId, out var linked) ? Math.Max(0m, linked) : 0m;
}
