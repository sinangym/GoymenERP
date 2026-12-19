using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// YOL-D144: the base-unit side of the ready-stock read (stocked base-unit labels with their non-zero balances and active
/// allocations, label-code windows, the label version read again after the rows like the kilogram capture) and the company-wide
/// label fingerprint the report compares before and after its windows. Company-filtered on every query (and tenant-filtered).
/// </summary>
internal sealed partial class SqlInventoryStockPositionReader
{
    public async Task<InventoryBaseUnitStockWindow> SearchBaseUnitStockAsync(Guid companyId, InventoryStockPositionPosition? after, int limit,
        CancellationToken cancellationToken)
    {
        var stockedLabelIds = db.PhysicalBalances.AsNoTracking().OfType<BaseUnitBalanceRow>()
            .Where(balance => balance.CompanyId == companyId && balance.BaseQuantity != 0m)
            .Select(balance => balance.LabelId);
        var query = db.Labels.AsNoTracking().Where(label => label.CompanyId == companyId && stockedLabelIds.Contains(label.Id));
        if (after is { } position)
        {
            query = query.Where(label => string.Compare(label.Code, position.LabelCode) > 0
                || label.Code == position.LabelCode && label.Id.CompareTo(position.LabelId) > 0);
        }

        var labels = await query.OrderBy(label => label.Code).ThenBy(label => label.Id).Take(limit + 1).ToListAsync(cancellationToken);
        var page = labels.Take(limit).ToArray();
        if (page.Length == 0) return new InventoryBaseUnitStockWindow([], false, null);
        var labelIds = page.Select(label => label.Id).ToArray();
        var balances = await db.PhysicalBalances.AsNoTracking()
            .Where(balance => balance.CompanyId == companyId && labelIds.Contains(balance.LabelId))
            .OrderBy(balance => balance.LocationId).ThenBy(balance => balance.OwnerKind).ThenBy(balance => balance.OwnerId)
            .ThenBy(balance => balance.CustodianKind).ThenBy(balance => balance.CustodianId).ThenBy(balance => balance.Block)
            .ToListAsync(cancellationToken);
        var allocations = await db.PhysicalAllocations.AsNoTracking()
            .Where(allocation => allocation.CompanyId == companyId && labelIds.Contains(allocation.LabelId)
                && allocation.Status == (int)StockAllocationStatus.Active)
            .ToListAsync(cancellationToken);
        var versions = await db.Labels.AsNoTracking()
            .Where(label => label.CompanyId == companyId && labelIds.Contains(label.Id))
            .Select(label => new { label.Id, label.Version })
            .ToDictionaryAsync(label => label.Id, label => label.Version, cancellationToken);
        if (page.Any(label => !versions.TryGetValue(label.Id, out var version) || version != label.Version))
        {
            throw new InventoryStockPositionException(409, InventoryStockPositionCodesV1.ReadConflict);
        }

        var records = page.Select(label =>
        {
            var identity = InventoryStore.IdentityOnly(label);
            // Only the stocked positions (a completed transfer keeps its empty source position); a kilogram row on a base-unit
            // label is refused by StoredBalance (a broken binding, never converted).
            var stocked = balances.Where(balance => balance.LabelId == label.Id
                    && balance is not BaseUnitBalanceRow { BaseQuantity: 0m } && balance is not BalanceRow { QuantityKg: 0m })
                .Select(balance => InventoryStore.StoredBalance(balance, identity)).ToArray();
            var active = allocations.Where(allocation => allocation.LabelId == label.Id).Select(allocation => allocation is BaseUnitAllocationRow held
                ? new InventoryBaseUnitActiveAllocationRecord(held.Id, ((StockPartyKind)held.OwnerKind).ToString(), held.OwnerId,
                    ((StockPartyKind)held.CustodianKind).ToString(), held.CustodianId, held.LocationId, ((BlockState)held.Block).ToString(),
                    held.UnitId, held.UnitProfileId, held.UnitProfileVersion, held.QuantityScale, held.RemainingBaseQuantity,
                    held.DemandKind, held.DemandId, held.DemandLineId)
                : throw new InventoryStockPositionException(503, InventoryStockPositionCodesV1.Unavailable)).ToArray();
            return new InventoryBaseUnitStockRecord(new InventoryLabelPhysicalRecordV2(label.Version, identity, stocked), active);
        }).ToArray();
        return new InventoryBaseUnitStockWindow(records, labels.Count > limit, new InventoryStockPositionPosition(page[^1].Code, page[^1].Id));
    }

    public async Task<InventoryReadyStockFingerprint> ReadStockFingerprintAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var observed = await db.Labels.AsNoTracking()
            .Where(label => label.CompanyId == companyId)
            .GroupBy(label => label.CompanyId)
            .Select(group => new { Labels = group.LongCount(), VersionSum = group.Sum(label => label.Version) })
            .ToListAsync(cancellationToken);
        return observed.Count == 0 ? new InventoryReadyStockFingerprint(0, 0) : new InventoryReadyStockFingerprint(observed[0].Labels, observed[0].VersionSum);
    }
}
