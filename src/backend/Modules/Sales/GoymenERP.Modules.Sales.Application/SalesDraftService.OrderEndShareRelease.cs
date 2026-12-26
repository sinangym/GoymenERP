using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// A11 = a: an order cancellation, a user closure, a force-closure and a line closure give the
/// bound bağlantı shares back in the command's OWN SQL transaction, under the sales order line locks in ascending order (S31):
/// a cancellation returns the whole share (20 t share, 18 t open request, nothing shipped → 20 t back with the cancellation); a
/// closure keeps what was definitely shipped (20 t share, 8 t shipped → 8 t kept, 12 t back). The shipped quantity is read from
/// the loading owner inside the transaction and again by the store after the locks; a shipment in between refuses (409
/// concurrent change, nothing written). A command that rolls back leaves the share unchanged. Composed with the S31 release
/// (<see cref="WithRevisionRequestFit"/>, SalesModuleExtensions); a service built without the bağlantı store leaves the release to
/// the bağlantı command's later reading (AG-079).
/// </summary>
public sealed partial class SalesDraftService
{
    /// <summary>The in-transaction hook of a cancellation or closure, or null when the bağlantı store is not composed.</summary>
    private Func<SalesOrderDraft, CancellationToken, Task>? OrderEndShareRelease(Func<Scope> scope, string? permission,
        SalesDraftWriteEnvelope envelope, SalesOrderEndKind kind, Guid? onlyLine = null)
    {
        if (revisionDeterminations is null)
        {
            return null;
        }

        var determinations = revisionDeterminations;
        return async (draft, cancellationToken) =>
        {
            var lineIds = onlyLine is { } single ? [single] : draft.AllLines.Select(line => line.Id).Order().ToArray();
            IReadOnlyList<SalesOrderEndLineShare> lines;
            Func<CancellationToken, Task<IReadOnlyDictionary<Guid, decimal?>>>? again = null;
            if (kind == SalesOrderEndKind.Cancelled)
            {
                lines = [.. lineIds.Select(id => new SalesOrderEndLineShare(id, 0m))];
            }
            else
            {
                var shipped = await ShippedForShareReleaseAsync(scope(), permission, draft, lineIds, cancellationToken)
                    ?? throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.DeliveryProviderUnavailable);
                lines = [.. lineIds.Select(id => new SalesOrderEndLineShare(id, shipped[id]!.Value))];
                again = token => ShippedAgainForShareReleaseAsync(scope(), permission, draft, lineIds, token);
            }

            try
            {
                await determinations.ReleaseSharesOnOrderEndAsync(envelope, new SalesOrderEndShareRelease(draft.Id, kind, lines, again),
                    cancellationToken);
            }
            catch (SalesDraftStoreException)
            {
                await RequireStillAsync(scope(), permission, cancellationToken);
                throw;
            }

            // The owner reads are the slow step; the authority is fenced again before the single save.
            await RequireStillAsync(scope(), permission, cancellationToken);
        };
    }

    /// <summary>The lines' shipped totals from the loading owner (order unit); null when it cannot answer or a line is unknown.</summary>
    private async Task<IReadOnlyDictionary<Guid, decimal?>?> ShippedForShareReleaseAsync(Scope scope, string? permission,
        SalesOrderDraft draft, IReadOnlyList<Guid> lineIds, CancellationToken cancellationToken)
    {
        var loading = await ReadLoadingAsync(scope, permission, draft, cancellationToken);
        return loading is null ? null : lineIds.ToDictionary(id => id, id => (decimal?)(loading.GetValueOrDefault(id)?.Shipped ?? 0m));
    }

    private async Task<IReadOnlyDictionary<Guid, decimal?>> ShippedAgainForShareReleaseAsync(Scope scope, string? permission,
        SalesOrderDraft draft, IReadOnlyList<Guid> lineIds, CancellationToken cancellationToken) =>
        await ShippedForShareReleaseAsync(scope, permission, draft, lineIds, cancellationToken)
        ?? lineIds.ToDictionary(id => id, _ => (decimal?)null);
}
