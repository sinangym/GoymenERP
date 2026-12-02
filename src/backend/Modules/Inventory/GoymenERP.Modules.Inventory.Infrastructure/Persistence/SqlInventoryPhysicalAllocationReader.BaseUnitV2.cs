using System.Globalization;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

internal sealed partial class SqlInventoryPhysicalAllocationReader
{
    public async Task<InventoryLabelPhysicalAllocationsV2?> ReadBaseLabelAsync(Guid companyId, Guid labelId, int limit, CancellationToken token)
    {
        var label = await db.Labels.AsNoTracking().SingleOrDefaultAsync(row => row.CompanyId == companyId && row.Id == labelId, token);
        if (label is null) return null;
        if (label.StockQuantityKind != 2) throw Error(503, InventoryPhysicalAllocationReadCodesV1.Unavailable);
        var rows = await db.BaseUnitAllocations.AsNoTracking().Where(row => row.CompanyId == companyId && row.LabelId == labelId)
            .OrderByDescending(row => row.CreatedAtUtc).ThenByDescending(row => row.Id).Take(limit + 1).ToArrayAsync(token);
        var captured = rows.Take(limit).ToArray(); var ids = captured.Select(row => row.Id).ToArray();
        var changes = await db.Set<BaseUnitAllocationChangeRow>().AsNoTracking().Where(row => row.CompanyId == companyId
            && (ids.Contains(row.SourceAllocationId) || ids.Contains(row.TargetAllocationId)))
            .OrderBy(row => row.ChangedAtUtc).ThenBy(row => row.SourceVersion).ThenBy(row => row.Id).ToArrayAsync(token);
        var verification = await db.BaseUnitAllocations.AsNoTracking().Where(row => row.CompanyId == companyId && row.LabelId == labelId)
            .OrderByDescending(row => row.CreatedAtUtc).ThenByDescending(row => row.Id).Take(limit + 1)
            .Select(row => new AllocationCapture(row.Id, row.Version)).ToArrayAsync(token);
        var after = await db.Labels.AsNoTracking().Where(row => row.CompanyId == companyId && row.Id == labelId).Select(row => row.Version).SingleAsync(token);
        if (after != label.Version || !rows.Select(row => new AllocationCapture(row.Id, row.Version)).SequenceEqual(verification))
            throw Error(409, InventoryPhysicalAllocationReadCodesV1.ReadConflict);
        return new(labelId, label.Version.ToString(CultureInfo.InvariantCulture), captured.Select(row => new InventoryLabelPhysicalAllocationV2(
            BaseCapture(row, label), row.ReleasedAtUtc, row.ReleaseReason,
            changes.Where(change => change.SourceAllocationId == row.Id || change.TargetAllocationId == row.Id).Select(change => BaseChange(change, row)).ToArray())).ToArray(), rows.Length > limit);
    }

    public async Task<InventoryPhysicalAllocationReadsV2> SearchBaseAsync(Guid companyId, Guid orderId, Guid lineId, int limit, CancellationToken token)
    {
        var rows = await db.BaseUnitAllocations.AsNoTracking().Where(row => row.CompanyId == companyId && row.DemandId == orderId && row.DemandLineId == lineId)
            .OrderBy(row => row.CreatedAtUtc).ThenBy(row => row.Id).Take(limit + 1).ToArrayAsync(token);
        var captured = rows.Take(limit).ToArray(); var labelIds = captured.Select(row => row.LabelId).Distinct().ToArray();
        var labels = await db.Labels.AsNoTracking().Where(row => row.CompanyId == companyId && labelIds.Contains(row.Id)).ToDictionaryAsync(row => row.Id, token);
        if (labels.Count != labelIds.Length) throw Error(503, InventoryPhysicalAllocationReadCodesV1.Unavailable);
        var items = captured.Select(row => new InventoryPhysicalAllocationReadItemV2(BaseCapture(row, labels[row.LabelId]), labels[row.LabelId].Version.ToString(CultureInfo.InvariantCulture))).ToArray();
        var verification = await db.BaseUnitAllocations.AsNoTracking().Where(row => row.CompanyId == companyId && row.DemandId == orderId && row.DemandLineId == lineId)
            .OrderBy(row => row.CreatedAtUtc).ThenBy(row => row.Id).Take(limit + 1).Select(row => new AllocationCapture(row.Id, row.Version)).ToArrayAsync(token);
        var labelsAfter = await db.Labels.AsNoTracking().Where(row => row.CompanyId == companyId && labelIds.Contains(row.Id)).Select(row => new { row.Id, row.Version }).ToArrayAsync(token);
        if (!rows.Select(row => new AllocationCapture(row.Id, row.Version)).SequenceEqual(verification) || labelsAfter.Length != labels.Count
            || labelsAfter.Any(row => row.Version != labels[row.Id].Version)) throw Error(409, InventoryPhysicalAllocationReadCodesV1.ReadConflict);
        return new(items, rows.Length > limit);
    }

    private static InventoryPhysicalAllocationViewV2 BaseCapture(BaseUnitAllocationRow row, LabelRow label)
    {
        try
        {
            var binding = InventoryStore.IdentityOnly(label).BaseUnitBinding;
            if (row.CompanyId != label.CompanyId || row.LabelId != label.Id || label.ProductId != row.DemandProductId || binding is null
                || row.UnitId != binding.UnitId || row.UnitProfileId != binding.ProfileId || row.UnitProfileVersion != binding.ProfileVersion
                || row.QuantityScale != binding.Scale || row.Version <= 0 || !Enum.IsDefined((StockAllocationStatus)row.Status)
                || row.AllocatedBaseQuantity <= 0m || row.RemainingBaseQuantity < 0m || row.RemainingBaseQuantity > row.AllocatedBaseQuantity
                || ((StockAllocationStatus)row.Status == StockAllocationStatus.Active) != (row.RemainingBaseQuantity > 0m)
                || ((StockAllocationStatus)row.Status == StockAllocationStatus.Released) != (row.ReleasedAtUtc is not null)
                || (row.ReleasedAtUtc is null) != (row.ReleaseReason is null))
                throw Error(503, InventoryPhysicalAllocationReadCodesV1.Unavailable);
            _ = StockPhysicalQuantityV1.InBaseUnit(binding, row.AllocatedBaseQuantity);
            _ = StockPhysicalQuantityV1.InBaseUnit(binding, row.RemainingBaseQuantity);
            return InventoryStore.BaseAllocationView(row);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or OverflowException)
        { throw new InventoryPhysicalAllocationReadException(503, InventoryPhysicalAllocationReadCodesV1.Unavailable, error); }
    }

    private static InventoryPhysicalAllocationChangeEntryV2 BaseChange(BaseUnitAllocationChangeRow row, BaseUnitAllocationRow allocation)
    {
        if (row.UnitId != allocation.UnitId || row.UnitProfileId != allocation.UnitProfileId || row.UnitProfileVersion != allocation.UnitProfileVersion
            || row.QuantityScale != allocation.QuantityScale || row.SourceVersion <= 0 || row.SourceRemainingBaseQuantity <= 0m || row.TargetRemainingBaseQuantity <= 0m
            || row.Kind is not (1 or 2) || string.IsNullOrWhiteSpace(row.Reason) || row.ChangedAtUtc.Offset != TimeSpan.Zero)
            throw Error(503, InventoryPhysicalAllocationReadCodesV1.Unavailable);
        return new(row.Id, row.Kind == 1 ? InventoryAllocationChangeKindsV1.Resize : InventoryAllocationChangeKindsV1.Move,
            row.SourceAllocationId, row.SourceVersion.ToString(CultureInfo.InvariantCulture), row.SourceLabelId, BaseQuantityText(row.SourceRemainingBaseQuantity),
            row.TargetAllocationId, row.TargetLabelId, BaseQuantityText(row.TargetRemainingBaseQuantity), row.UnitId, row.UnitProfileId,
            row.UnitProfileVersion.ToString(CultureInfo.InvariantCulture), row.QuantityScale, row.Reason, row.ChangedAtUtc);
    }
    private static string BaseQuantityText(decimal quantity) => quantity.ToString("0.############################", CultureInfo.InvariantCulture);
}
