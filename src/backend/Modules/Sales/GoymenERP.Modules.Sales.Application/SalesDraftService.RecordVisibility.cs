using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.Requests;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// AG-006 / ROL-D60: whose sales orders and requests an actor sees. An order's owners are the actor who prepared it and its sales
/// owner (SAT-D27); a request's owner is the actor who prepared it. Whoever holds the "all sales records" name sees every record of
/// the company. A hidden record is answered exactly like a missing one (404): in reads, in commands before the version, the state
/// and even a stored answer of the key are looked at, and in lists by the query itself. Until the name is catalogued the separation
/// is not in force and nothing is read for it.
/// </summary>
public sealed partial class SalesDraftService
{
    private static bool Sees(RecordVisibilityV1 visibility, SalesOrderDraft draft) =>
        SalesRecordOwnersV1.SeesOrder(visibility, draft.CreatedBy, draft.Header.SalesOwnerUserId);

    /// <summary>The draft when this actor sees it, else null: a hidden draft takes the caller's own "missing" path.</summary>
    private async Task<SalesOrderDraft?> FindVisibleDraftAsync(Scope scope, Guid draftId, CancellationToken cancellationToken)
    {
        var draft = await store.FindDraftAsync(draftId, cancellationToken);
        return draft is not null && Sees(await RecordVisibilityAsync(scope, cancellationToken), draft) ? draft : null;
    }

    /// <summary>
    /// The command gate, asked before the key's replay so that neither a stored answer nor a rule of a hidden draft is told. A later
    /// change of the sales owner raises the draft's version, so a command let through here under the old owner is a version conflict.
    /// </summary>
    private async Task RequireVisibleDraftAsync(Scope scope, string? permission, Guid draftId, CancellationToken cancellationToken)
    {
        if (await HidesDraftAsync(scope, permission, draftId, cancellationToken))
        {
            throw new SalesDraftServiceException(404, "not_found");
        }
    }

    /// <summary>True for a missing or hidden draft of an actor who sees only their own; an actor who sees all is never asked further.</summary>
    private async Task<bool> HidesDraftAsync(Scope scope, string? permission, Guid draftId, CancellationToken cancellationToken)
    {
        if ((await RecordVisibilityAsync(scope, cancellationToken)).Kind == RecordVisibilityKindV1.All)
        {
            return false;
        }

        try
        {
            return draftId == Guid.Empty || await GuardedAsync(scope, permission,
                () => FindVisibleDraftAsync(scope, draftId, cancellationToken), cancellationToken) is null;
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }
    }

    private async Task<bool> SeesRequestAsync(Scope scope, SalesRequest request, CancellationToken cancellationToken) =>
        (await RecordVisibilityAsync(scope, cancellationToken)).Sees(request.CreatedBy);

    /// <summary>The request twin of <see cref="RequireVisibleDraftAsync"/>: asked before the key's replay.</summary>
    private async Task RequireVisibleRequestAsync(Scope scope, string? permission, Guid requestId, CancellationToken cancellationToken)
    {
        var visibility = await RecordVisibilityAsync(scope, cancellationToken);
        if (visibility.Kind == RecordVisibilityKindV1.All)
        {
            return;
        }

        try
        {
            var requestStore = RequestStore();
            var request = requestId == Guid.Empty ? null : await GuardedAsync(scope, permission,
                () => requestStore.FindRequestAsync(requestId, cancellationToken), cancellationToken);
            if (request is null || !visibility.Sees(request.CreatedBy))
            {
                throw new SalesDraftServiceException(404, "not_found");
            }
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }
    }

    /// <summary>The scope of a list, measured before the read and again after it: a page read under a scope that changed is never released.</summary>
    private async Task<T> VisibleListAsync<T>(Scope scope, Func<RecordVisibilityV1, Task<T>> read, CancellationToken cancellationToken)
    {
        var visibility = await RecordVisibilityAsync(scope, cancellationToken);
        var result = await read(visibility);
        await RequireSameVisibilityAsync(scope, visibility, cancellationToken);
        return result;
    }

    private async Task RequireSameVisibilityAsync(Scope scope, RecordVisibilityV1 visibility, CancellationToken cancellationToken)
    {
        if (await RecordVisibilityAsync(scope, cancellationToken) != visibility)
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }
    }
}
