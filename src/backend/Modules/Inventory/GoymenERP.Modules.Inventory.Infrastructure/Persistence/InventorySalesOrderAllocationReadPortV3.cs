using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// S17 (Sinan, 20 Dec 2026, KARARLAR.md on claude/pano-kararlar-20261219 @ 3fa2db1f): "Hazır miktar tahsisin kendi birimiyle
/// gösterilir; adet, metre ve kg ayrı kalır, birimler toplanmaz." The Inventory-owned answer to the Sales-declared
/// <see cref="ISalesOrderAllocationReadPortV3"/> — per Sales order line, the ACTIVE PHYSICAL allocations of demand kind
/// <see cref="InventoryAllocationDemandKindsV1.SalesOrderLine"/> in their own unit, one entry per (line, unit):
/// <list type="bullet">
/// <item>the kilogram allocations (INV-AL-1): count and the kilograms they still hold, under the Settings kilogram identity —
/// exactly the V1 figure of <see cref="InventorySalesOrderAllocationReadPort"/>;</item>
/// <item>the base-unit allocations (piece, metre…, <see cref="BaseUnitAllocationRow"/>): count and the remaining base quantity, per
/// the allocation's own unit id — never converted to kilograms and never added to another unit.</item>
/// </list>
/// It reads Inventory's own rows only, under BOTH the tenant query filter and an explicit company predicate (another company's rows
/// are invisible, never a 403), untracked, and creates nothing. Released and consumed allocations are not active and are not
/// counted. Fail-closed: an active base-unit allocation of the order without a line, or one that names the kilogram identity
/// (its quantity is not kilograms), cannot be stated per line and unit and refuses the whole read. No authority (the AT-024 /
/// LOG-4 D6 shape): the Sales caller fences its own name around the call. V1 and V2 stay registered beside it, unchanged.
/// </summary>
internal sealed class InventorySalesOrderAllocationReadPortV3(InventoryDbContext dbContext, ICompanyContext companyContext)
    : ISalesOrderAllocationReadPortV3
{
    public async Task<SalesOrderAllocationReadAnswerV3> ReadOrderAllocationsAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            // Without a server-resolved company there is no tenant filter to read under: refuse, never read unscoped.
            throw new InvalidOperationException("Tahsis okuması yalnız çözümlenmiş şirket bağlamında yapılır.");
        }

        var companyId = companyContext.CompanyId;
        if (orderId == Guid.Empty)
        {
            return new SalesOrderAllocationReadAnswerV3(companyId, orderId, []);
        }

        const int active = (int)StockAllocationStatus.Active;
        var kilograms = await dbContext.Allocations.AsNoTracking()
            .Where(row => row.CompanyId == companyId
                && row.DemandKind == InventoryAllocationDemandKindsV1.SalesOrderLine
                && row.DemandId == orderId
                && row.DemandLineId != null
                && row.Status == active)
            .GroupBy(row => row.DemandLineId!.Value)
            .Select(group => new { LineId = group.Key, Count = group.Count(), Remaining = group.Sum(row => row.RemainingKg) })
            .ToListAsync(cancellationToken);

        var baseUnits = await dbContext.BaseUnitAllocations.AsNoTracking()
            .Where(row => row.CompanyId == companyId
                && row.DemandKind == InventoryAllocationDemandKindsV1.SalesOrderLine
                && row.DemandId == orderId
                && row.Status == active)
            .GroupBy(row => new { row.DemandLineId, row.UnitId })
            .Select(group => new
            {
                LineId = group.Key.DemandLineId,
                group.Key.UnitId,
                Count = group.Count(),
                Remaining = group.Sum(row => row.RemainingBaseQuantity),
            })
            .ToListAsync(cancellationToken);
        if (baseUnits.Any(total => total.LineId is null || total.LineId == Guid.Empty || total.UnitId == Guid.Empty
                || total.UnitId == SettingsUnitIdentitiesV1.Kilogram))
        {
            throw new InvalidOperationException("An active base-unit allocation of the order cannot be stated per line and unit.");
        }

        var lines = kilograms
            .Select(total => new SalesOrderLineAllocationV3(total.LineId, SettingsUnitIdentitiesV1.Kilogram, total.Count, total.Remaining))
            .Concat(baseUnits.Select(total => new SalesOrderLineAllocationV3(total.LineId!.Value, total.UnitId, total.Count, total.Remaining)))
            .OrderBy(line => line.OrderLineId)
            .ThenBy(line => line.UnitId)
            .ToArray();
        return new SalesOrderAllocationReadAnswerV3(companyId, orderId, lines);
    }
}
