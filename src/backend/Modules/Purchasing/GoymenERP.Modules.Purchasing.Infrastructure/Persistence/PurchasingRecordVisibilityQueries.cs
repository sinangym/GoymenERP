using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// AG-006 / ROL-D60: the record separation as SQL conditions, applied before any page or count is taken. "All" adds no condition; an
/// own-only scope keeps the actor's records; anything else keeps nothing. The owners are those of <c>PurchasingRecordOwnersV1</c>.
/// </summary>
internal static class PurchasingRecordVisibilityQueries
{
    public static IQueryable<PurchaseOrderRow> VisibleTo(this IQueryable<PurchaseOrderRow> rows, RecordVisibilityV1 visibility)
    {
        var actorId = visibility.ActorId;
        return SeesAll(visibility) ? rows : actorId is null ? rows.Where(_ => false)
            : rows.Where(row => row.CreatedBy == actorId || row.CurrentPreparedBy == actorId);
    }

    public static IQueryable<PurchaseRequestRow> VisibleTo(this IQueryable<PurchaseRequestRow> rows, RecordVisibilityV1 visibility)
    {
        var actorId = visibility.ActorId;
        return SeesAll(visibility) ? rows : actorId is null ? rows.Where(_ => false) : rows.Where(row => row.CreatedBy == actorId);
    }

    public static bool SeesAll(RecordVisibilityV1 visibility)
    {
        ArgumentNullException.ThrowIfNull(visibility);
        return visibility.Kind == RecordVisibilityKindV1.All;
    }
}
