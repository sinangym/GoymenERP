using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// AG-006 / ROL-D60: whose purchase orders and requests an actor sees (<see cref="PurchasingRecordOwnersV1"/>). Whoever holds the
/// "all purchasing records" name sees every record of the company. A hidden record is answered exactly like a missing one (404): the
/// gate stands before the version, the state and even a stored answer of the key are looked at, and lists are narrowed by the query
/// itself. Until the name is catalogued the separation is not in force and nothing is read for it.
/// </summary>
public sealed partial class PurchasingService
{
    /// <summary>The actor's purchasing record visibility, measured now.</summary>
    private async Task<RecordVisibilityV1> RecordVisibilityAsync(Scope scope, CancellationToken cancellationToken)
    {
        var visibility = await RecordVisibilityV1.MeasureAsync(authority, bindings.RecordsAllReadPermission, scope.CompanyId, scope.ActorId,
            cancellationToken);
        return Matches(scope.CompanyId, scope.ActorId) ? visibility : throw new PurchasingServiceException(403, "forbidden");
    }

    /// <summary>
    /// The gate of every operation on one order. An actor who sees all is never asked further. A later change of the preparer raises the
    /// order's version, so a command let through here under the old preparer is a version conflict.
    /// </summary>
    private async Task RequireVisibleOrderAsync(Scope scope, string? permission, Guid orderId, CancellationToken cancellationToken)
    {
        var visibility = await RecordVisibilityAsync(scope, cancellationToken);
        if (visibility.Kind == RecordVisibilityKindV1.All)
        {
            return;
        }

        StoredPurchaseOrder? stored;
        try
        {
            stored = orderId == Guid.Empty ? null
                : await GuardedAsync(scope, permission, () => store.FindOrderAsync(orderId, cancellationToken), cancellationToken);
        }
        catch (PurchasingStoreException exception)
        {
            throw Store(exception);
        }

        if (stored is null || !PurchasingRecordOwnersV1.SeesOrder(visibility, stored.CreatedBy, stored.Order.PreparedBy))
        {
            throw new PurchasingServiceException(404, "not_found");
        }
    }

    /// <summary>The request twin of <see cref="RequireVisibleOrderAsync"/>.</summary>
    private async Task RequireVisibleRequestAsync(Scope scope, string? permission, Guid requestId, CancellationToken cancellationToken)
    {
        if ((await RecordVisibilityAsync(scope, cancellationToken)).Kind == RecordVisibilityKindV1.All)
        {
            return;
        }

        try
        {
            if (requestId == Guid.Empty || await GuardedAsync(scope, permission,
                () => FindVisibleRequestAsync(scope, requestId, cancellationToken), cancellationToken) is null)
            {
                throw new PurchasingServiceException(404, "not_found");
            }
        }
        catch (PurchasingStoreException exception)
        {
            throw Store(exception);
        }
    }

    /// <summary>The request when this actor sees it, else null: a hidden request takes the caller's own "missing" path.</summary>
    private async Task<StoredPurchaseRequest?> FindVisibleRequestAsync(Scope scope, Guid requestId, CancellationToken cancellationToken)
    {
        var stored = await store.FindRequestAsync(requestId, cancellationToken);
        return stored is not null && (await RecordVisibilityAsync(scope, cancellationToken)).Sees(stored.Request.PreparedBy) ? stored : null;
    }

    /// <summary>The scope of a list, measured before the read and again after it: a page read under a scope that changed is never released.</summary>
    private async Task<T> VisibleListAsync<T>(Scope scope, Func<RecordVisibilityV1, Task<T>> read, CancellationToken cancellationToken)
    {
        var visibility = await RecordVisibilityAsync(scope, cancellationToken);
        var result = await read(visibility);
        return await RecordVisibilityAsync(scope, cancellationToken) == visibility
            ? result
            : throw new PurchasingServiceException(403, "forbidden");
    }
}
