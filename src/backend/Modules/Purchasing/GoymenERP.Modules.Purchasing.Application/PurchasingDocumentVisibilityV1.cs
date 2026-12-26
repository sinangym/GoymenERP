using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// AG-006 (Q-14): the one gate the incoming invoice, service order and additional cost services share. An actor who sees all is never
/// asked further; an own-only actor without a composed store is unavailable, never shown; a hidden record is a missing one.
/// </summary>
internal sealed class PurchasingDocumentVisibilityV1(IErpAuthorityRevalidationService authority, IPurchasingDocumentVisibilityStoreV1? store,
    string? recordsAllReadPermission, Guid companyId, string actorId, Func<bool> same)
{
    public async Task<RecordVisibilityV1> MeasureAsync(CancellationToken token)
    {
        var visibility = await RecordVisibilityV1.MeasureAsync(authority, recordsAllReadPermission, companyId, actorId, token);
        return same() ? visibility : throw new PurchasingServiceException(403, "forbidden");
    }

    public Task<bool> SeesOrderAsync(Guid id, CancellationToken token) => SeesEveryAsync([id], (o, ids, v, t) => o.VisibleOrdersAsync(ids, v, t), token);

    public Task<bool> SeesServiceOrderAsync(Guid id, CancellationToken token) =>
        SeesEveryAsync([id], (o, ids, v, t) => o.VisibleServiceOrdersAsync(ids, v, t), token);

    public Task<bool> SeesInvoiceAsync(Guid id, CancellationToken token) =>
        SeesEveryAsync([id], (o, ids, v, t) => o.VisibleIncomingInvoicesAsync(ids, v, t), token);

    public static async Task RequireAsync(Task<bool> sees)
    {
        if (!await sees) throw new PurchasingServiceException(404, "not_found");
    }

    private async Task<bool> SeesEveryAsync(IReadOnlyCollection<Guid> ids,
        Func<IPurchasingDocumentVisibilityStoreV1, IReadOnlyCollection<Guid>, RecordVisibilityV1, CancellationToken, Task<IReadOnlySet<Guid>>> read,
        CancellationToken token)
    {
        var visibility = await MeasureAsync(token);
        if (visibility.Kind == RecordVisibilityKindV1.All || ids.Count == 0) return true;
        if (visibility.Kind != RecordVisibilityKindV1.Own) return false;
        var owner = store ?? throw new PurchasingServiceException(503, "service_unavailable");
        IReadOnlySet<Guid> seen;
        try { seen = await read(owner, ids, visibility, token); }
        catch (Exception exception) when (exception is not OperationCanceledException and not PurchasingServiceException)
        { throw new PurchasingServiceException(503, "service_unavailable"); }
        return same() ? ids.All(seen.Contains) : throw new PurchasingServiceException(403, "forbidden");
    }
}
