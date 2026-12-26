using System.Globalization;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>AG-010: the remaining share of every line of one purchase request (read only).</summary>
public sealed partial class PurchasingService : IPurchaseRequestSourcingServiceV1
{
    public async Task<PurchaseRequestSourcingViewV1> GetRequestSourcingAsync(Guid requestId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(bindings.ReadPermission, cancellationToken);
        await RequireVisibleRequestAsync(scope, bindings.ReadPermission, requestId, cancellationToken);
        if (requestId == Guid.Empty)
        {
            throw new PurchasingServiceException(404, "not_found");
        }

        StoredPurchaseRequest? stored;
        IReadOnlyList<StoredRequestLineSourcing> sourcing;
        try
        {
            stored = await GuardedAsync(scope, bindings.ReadPermission, () => store.FindRequestAsync(requestId, cancellationToken), cancellationToken)
                ?? throw new PurchasingServiceException(404, "not_found");
            sourcing = await GuardedAsync(scope, bindings.ReadPermission, () => VisibleListAsync(scope,
                visibility => store.ListRequestSourcingAsync(requestId, visibility, cancellationToken), cancellationToken), cancellationToken);
        }
        catch (PurchasingStoreException exception)
        {
            throw Store(exception);
        }

        var request = stored.Request;
        var byLine = sourcing.ToDictionary(line => line.RequestLineId);
        IReadOnlyList<PurchaseRequestLineSourcingViewV1> lines = [.. request.Lines.Select((line, index) =>
            {
                var shares = byLine.GetValueOrDefault(line.Id);
                var ordered = shares?.Ordered ?? 0m;
                return new PurchaseRequestLineSourcingViewV1(line.Id, index + 1, line.ProductId, line.UnitId, SourcingText(line.Quantity.Value),
                    SourcingText(ordered), SourcingText(shares?.Draft ?? 0m), SourcingText(Math.Max(0m, line.Quantity.Value - ordered)),
                    [.. (shares?.Orders ?? []).Select(share => new PurchaseRequestLineOrderShareViewV1(share.OrderId, share.DocumentNumber,
                        share.Status.ToString(), share.OrderLineId, SourcingText(share.Quantity)))]);
            })];
        // UX (23 Dec 2026): each line names its product and today's purchasable version (null with a reason when not).
        lines = await WithProductsAsync(scope, lines, cancellationToken);
        return new PurchaseRequestSourcingViewV1(request.Id, request.Status.ToString(), request.Version.ToString(CultureInfo.InvariantCulture),
            lines);
    }

    /// <summary>Sums of stored decimals carry the column's scale; the answer does not ("400", not "400.000000").</summary>
    private static string SourcingText(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
}
