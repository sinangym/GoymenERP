using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// AG-006 / ROL-D60: who owns a purchase order for the record separation — the actor who first prepared it and the actor who prepared
/// its current content (a supplier revision names a new preparer). A request's owner is the actor who prepared it. One rule for the
/// services; the store's queries (<c>PurchasingRecordVisibilityQueries</c>) say the same in SQL.
/// </summary>
public static class PurchasingRecordOwnersV1
{
    public static bool SeesOrder(RecordVisibilityV1 visibility, string? createdBy, string? currentPreparedBy)
    {
        ArgumentNullException.ThrowIfNull(visibility);
        return visibility.Sees(createdBy, currentPreparedBy);
    }
}
