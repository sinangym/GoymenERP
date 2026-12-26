using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// AG-006 / ROL-D60: who owns a sales order for the record separation — the actor who prepared it and its sales owner (SAT-D27,
/// an Identity user id; an actor id that is not one owns nothing through it). One rule for the services; the store's queries
/// (<c>SalesRecordVisibilityQueries</c>) say the same in SQL.
/// </summary>
public static class SalesRecordOwnersV1
{
    public static bool SeesOrder(RecordVisibilityV1 visibility, string? createdBy, Guid? salesOwnerUserId)
    {
        ArgumentNullException.ThrowIfNull(visibility);
        return visibility.Sees(createdBy) || OwnerUserId(visibility) is { } actor && salesOwnerUserId == actor;
    }

    /// <summary>The actor of an own-only scope as an Identity user id; null when there is none.</summary>
    public static Guid? OwnerUserId(RecordVisibilityV1 visibility)
    {
        ArgumentNullException.ThrowIfNull(visibility);
        return visibility.Kind == RecordVisibilityKindV1.Own && Guid.TryParse(visibility.ActorId, out var actor) && actor != Guid.Empty
            ? actor
            : null;
    }
}
