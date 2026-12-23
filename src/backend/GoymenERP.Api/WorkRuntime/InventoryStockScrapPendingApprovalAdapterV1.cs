using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.WorkRuntime;

internal sealed class InventoryStockScrapPendingApprovalAdapterV1(
    IInventoryStockScrapPendingApprovalReadServiceV1 owner,
    ISettingsUnitIdentityCatalogV1 units)
    : INativeApprovalReadAdapterV1
{
    public string Kind => NativeApprovalKindsV1.InventoryStockScrap;

    public async Task<NativeApprovalReadResultV1<NativeApprovalReadPageV1>> ListAsync(
        NativeApprovalReadContextV1 context,
        string? cursor,
        CancellationToken cancellationToken)
    {
        var result = await owner.ListAsync(Inventory(context), cursor, cancellationToken);
        if (result.Outcome != InventoryPendingApprovalReadOutcomeV1.Found)
        {
            return StrictFailure<NativeApprovalReadPageV1>(result.Outcome, result.Resource);
        }
        var codes = await UnitCodesAsync(result.Resource?.Items, cancellationToken);
        if (codes is null || !TryMapPage(context, result.Resource, codes, out var page))
        {
            return new(NativeApprovalReadOutcomeV1.Unavailable, null);
        }
        return new(NativeApprovalReadOutcomeV1.Found, page);
    }

    public async Task<NativeApprovalReadResultV1<NativeApprovalReadDetailV1>> GetAsync(
        NativeApprovalReadContextV1 context,
        Guid approvalId,
        CancellationToken cancellationToken)
    {
        if (approvalId == Guid.Empty)
        {
            return new(NativeApprovalReadOutcomeV1.NotFound, null);
        }

        var result = await owner.GetAsync(Inventory(context), approvalId, cancellationToken);
        if (result.Outcome != InventoryPendingApprovalReadOutcomeV1.Found)
        {
            return StrictFailure<NativeApprovalReadDetailV1>(result.Outcome, result.Resource);
        }
        var codes = await UnitCodesAsync(result.Resource is null ? null : [result.Resource.Item], cancellationToken);
        if (result.Resource is null || codes is null
            || !TryMapItem(context, approvalId, result.Resource.Item, codes, out var item))
        {
            return new(NativeApprovalReadOutcomeV1.Unavailable, null);
        }
        return new(NativeApprovalReadOutcomeV1.Found,
            new InventoryStockScrapNativeApprovalReadDetailV1(item));
    }

    /// <summary>
    /// The Settings-owned unit codes (adet, m) of the page's piece and metre requests; the read needs no permission. Null when a unit
    /// has no code: a request is never shown with a guessed unit, nor with its bare identity.
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, string>?> UnitCodesAsync(
        IEnumerable<InventoryStockScrapPendingApprovalItemV1?>? items,
        CancellationToken cancellationToken)
    {
        var codes = new Dictionary<Guid, string>();
        foreach (var unitId in (items ?? []).Select(item => item?.BaseQuantity?.UnitId).OfType<Guid>().Distinct())
        {
            UnitIdentityV1? identity;
            try
            {
                identity = await units.ReadAsync(unitId, cancellationToken);
            }
            catch (SettingsPrerequisiteException)
            {
                return null;
            }

            if (identity is null || identity.UnitId != unitId || identity.IsKilogram || string.IsNullOrWhiteSpace(identity.Code))
            {
                return null;
            }

            codes.Add(unitId, identity.Code);
        }

        return codes;
    }

    private static bool TryMapPage(
        NativeApprovalReadContextV1 context,
        InventoryStockScrapPendingApprovalPageV1? source,
        IReadOnlyDictionary<Guid, string> unitCodes,
        out NativeApprovalReadPageV1 page)
    {
        page = null!;
        if (source is null
            || source.CompanyId != context.CompanyId
            || source.Items is null
            || source.NextCursor is { Length: 0 })
        {
            return false;
        }

        var items = new NativeApprovalReadItemV1[source.Items.Count];
        var seen = new HashSet<Guid>();
        for (var index = 0; index < source.Items.Count; index++)
        {
            var sourceItem = source.Items[index];
            if (sourceItem is null
                || !seen.Add(sourceItem.ScrapId)
                || !TryMapItem(context, sourceItem.ScrapId, sourceItem, unitCodes, out var item))
            {
                return false;
            }
            items[index] = item;
        }

        page = new(source.CompanyId, items, source.NextCursor);
        return true;
    }

    private static bool TryMapItem(
        NativeApprovalReadContextV1 context,
        Guid approvalId,
        InventoryStockScrapPendingApprovalItemV1? source,
        IReadOnlyDictionary<Guid, string> unitCodes,
        out InventoryStockScrapNativeApprovalReadItemV1 item)
    {
        item = null!;
        if (source is null
            || source.ScrapId == Guid.Empty
            || source.ScrapId != approvalId
            || source.CompanyId != context.CompanyId
            || source.LabelId == Guid.Empty
            || !InventoryPendingApprovalReadContractV1.IsCanonicalLabelCode(source.LabelCode)
            || source.ProductId == Guid.Empty
            || source.LocationId == Guid.Empty
            || source.OwnerId == Guid.Empty
            || source.CustodianId == Guid.Empty
            || string.IsNullOrWhiteSpace(source.LabelVersion)
            || string.IsNullOrWhiteSpace(source.OwnerKind)
            || string.IsNullOrWhiteSpace(source.CustodianKind)
            || string.IsNullOrWhiteSpace(source.Block)
            || !InventoryPendingApprovalReadContractV1.HasOneScrapQuantity(source)
            || string.IsNullOrWhiteSpace(source.Reason)
            || string.IsNullOrWhiteSpace(source.SubmittedBy)
            || string.Equals(source.SubmittedBy, context.ActorId, StringComparison.Ordinal))
        {
            return false;
        }

        item = new(
            source.ScrapId,
            source.CompanyId,
            InventoryStockScrapStatusesV1.PendingApproval,
            source.LabelVersion,
            source.LabelId,
            source.ProductId,
            source.LocationId,
            source.ScrapKg,
            source.LabelVersion,
            source.OwnerKind,
            source.OwnerId,
            source.CustodianKind,
            source.CustodianId,
            source.Block,
            source.BookKg,
            source.RemainingKg,
            source.Reason,
            context.IncludeInventoryLabelCode ? source.LabelCode : null,
            source.SubmittedBy,
            source.SubmittedAtUtc,
            source.BaseQuantity is { } native
                ? new(native.UnitId, unitCodes[native.UnitId], native.UnitProfileId, native.UnitProfileVersion, native.QuantityScale, native.BookQuantity,
                    native.ScrapQuantity, native.RemainingQuantity)
                : null);
        return true;
    }

    private static InventoryPendingApprovalReadContextV1 Inventory(
        NativeApprovalReadContextV1 context) => new(context.CompanyId, context.ActorId);

    private static NativeApprovalReadResultV1<TTarget> StrictFailure<TTarget>(
        InventoryPendingApprovalReadOutcomeV1 outcome,
        object? resource)
        where TTarget : class =>
        resource is null && outcome is InventoryPendingApprovalReadOutcomeV1.Unavailable
            or InventoryPendingApprovalReadOutcomeV1.Denied
            or InventoryPendingApprovalReadOutcomeV1.NotFound
                ? new(Map(outcome), null)
                : new(NativeApprovalReadOutcomeV1.Unavailable, null);

    private static NativeApprovalReadOutcomeV1 Map(
        InventoryPendingApprovalReadOutcomeV1 outcome) => outcome switch
    {
        InventoryPendingApprovalReadOutcomeV1.Found => NativeApprovalReadOutcomeV1.Found,
        InventoryPendingApprovalReadOutcomeV1.NotFound => NativeApprovalReadOutcomeV1.NotFound,
        InventoryPendingApprovalReadOutcomeV1.Denied => NativeApprovalReadOutcomeV1.Denied,
        InventoryPendingApprovalReadOutcomeV1.Unavailable => NativeApprovalReadOutcomeV1.Unavailable,
        _ => NativeApprovalReadOutcomeV1.Unavailable,
    };
}
