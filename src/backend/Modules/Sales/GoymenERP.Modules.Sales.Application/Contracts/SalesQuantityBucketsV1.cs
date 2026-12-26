namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>
/// AG-049: the four mutually exclusive quantity buckets of a bağlantı or
/// an order line, computed ONLY here (the screen shows them, never recomputes). 100 t bağlantı, 20 t bound to a product, 8 t
/// requested, 5 t shipped → <see cref="ProductUndetermined"/> 80, <see cref="NotRequested"/> 12, <see cref="OpenRequested"/> 3,
/// <see cref="CountedShipped"/> 5 = 100. The measure is the shipment request ledger's own floor (S29: shipped + every request's part not
/// shipped for it), so a shipment made without a request counts as shipped and leaves the request open — the four still add up.
/// Nothing beyond the share makes a bucket negative; it is shown beside the four, in two separate figures: <see cref="OverShipped"/>
/// only from quantities REALLY shipped beyond the share, and <see cref="RequestedBeyondShare"/> for the open request parts the share
/// no longer covers (a request made before the line was bound to a smaller share). SAT-D561: of what the order shipped only the
/// part inside the share counts to the bağlantı (100 t, share 20, 25 shipped → <see cref="CountedShipped"/> 20,
/// <see cref="OverShipped"/> 5, <see cref="TotalShipped"/> 25, <see cref="Remaining"/> 80); the 5 bound later move by the share alone
/// (25 / 0 / 25 / 75), with no new shipment. The four add up to the bağlantı plus <see cref="RequestedBeyondShare"/>. An order line (no bağlantı) has <see cref="ProductUndetermined"/> 0.
/// SAT-D561 returns: an APPROVED physical customer return never moves the share by itself. It is shown apart
/// (<see cref="Returned"/>, <see cref="WithCustomer"/> = shipped − returned) and, when what counts to the bağlantı is more than the
/// customer still holds, <see cref="ShareCorrectionWaiting"/> says how much an authorised person has to release with a reason. The three
/// are null together when the returns could not be read.
/// An owner that did not answer leaves every figure but the first null ("hesaplanamadı", never 0).
/// Quantities are exact invariant text in the bağlantı's (or the line's) unit.
/// </summary>
public sealed record SalesQuantityBucketsV1(
    string ProductUndetermined,
    string? NotRequested,
    string? OpenRequested,
    string? CountedShipped,
    string? OverShipped,
    string? RequestedBeyondShare,
    string? TotalShipped,
    string? Remaining,
    string? Returned = null,
    string? WithCustomer = null,
    string? ShareCorrectionWaiting = null);

/// <summary>AG-049: one bound share (or order line) as the buckets read it. Null shipped/open/returned = its owner did not answer.</summary>
public readonly record struct SalesQuantityBucketLine(decimal Determined, decimal? Shipped, decimal? OpenRequested, decimal? Returned = null);

/// <summary>AG-049: the single calculator of <see cref="SalesQuantityBucketsV1"/>.</summary>
public static class SalesQuantityBuckets
{
    public static SalesQuantityBucketsV1 Of(decimal committed, IReadOnlyCollection<SalesQuantityBucketLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var undetermined = Math.Max(0m, committed - lines.Sum(line => Math.Max(0m, line.Determined)));
        if (lines.Any(line => line.Shipped is null || line.OpenRequested is null))
        {
            return new SalesQuantityBucketsV1(Text(undetermined), null, null, null, null, null, null, null);
        }

        decimal notRequested = 0m, open = 0m, shipped = 0m, over = 0m, beyond = 0m, returned = 0m, correction = 0m;
        foreach (var line in lines)
        {
            var lineShipped = Math.Max(0m, line.Shipped!.Value);
            var lineOpen = Math.Max(0m, line.OpenRequested!.Value);
            var determined = Math.Max(0m, line.Determined);
            shipped += lineShipped;
            open += lineOpen;
            notRequested += Math.Max(0m, determined - lineShipped - lineOpen);
            var lineOver = Math.Max(0m, lineShipped - determined);
            over += lineOver;
            beyond += Math.Max(0m, lineShipped + lineOpen - determined) - lineOver;
            var lineReturned = Math.Clamp(line.Returned ?? 0m, 0m, lineShipped);
            returned += lineReturned;
            // What counts to the share beyond what the customer still holds of this line.
            correction += Math.Max(0m, lineShipped - lineOver - (lineShipped - lineReturned));
        }

        var known = lines.All(line => line.Returned is not null);
        return new SalesQuantityBucketsV1(Text(undetermined), Text(notRequested), Text(open), Text(shipped - over), Text(over),
            Text(beyond), Text(shipped), Text(Math.Max(0m, committed - (shipped - over))),
            known ? Text(returned) : null, known ? Text(shipped - returned) : null, known ? Text(correction) : null);
    }

    private static string Text(decimal value) => SalesContractCommitmentJson.Text(value);
}
