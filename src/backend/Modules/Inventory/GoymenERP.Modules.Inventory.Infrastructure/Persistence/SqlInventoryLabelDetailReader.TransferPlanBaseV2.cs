using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

internal sealed partial class SqlInventoryLabelDetailReader : IInventoryTransferPlanCandidateReaderV2
{
    public async Task<InventoryTransferPlanCandidateWindowV2> SearchBaseAsync(Guid companyId, string? query, int limit, CancellationToken token)
    {
        if (companyId == Guid.Empty || limit is < 1 or > 100) throw Error(503, InventoryLabelDetailCodesV1.Unavailable);
        var stockedIds = db.PhysicalBalances.OfType<BaseUnitBalanceRow>().AsNoTracking()
            .Where(balance => balance.CompanyId == companyId && balance.BaseQuantity > 0m).Select(balance => balance.LabelId);
        var labels = db.Labels.AsNoTracking().Where(label => label.CompanyId == companyId && label.StockQuantityKind == 2 && stockedIds.Contains(label.Id));
        if (query is not null) labels = labels.Where(label => label.Code.Contains(query));
        var rows = await labels.OrderBy(label => label.Code).ThenBy(label => label.Id).Take(limit + 1)
            .Select(label => new { label.Id, label.Version }).ToArrayAsync(token);
        var page = rows.Take(limit).ToArray();
        var result = new List<InventoryTransferPlanCandidateRecordV2>(page.Length);
        foreach (var row in page)
        {
            var physical = await ReadPhysicalAsync(companyId, row.Id, token);
            if (physical is null || physical.Version != row.Version || physical.Label.BaseUnitBinding is null)
                throw Error(409, InventoryLabelDetailCodesV1.ReadConflict);
            var allocated = await db.PhysicalAllocations.AsNoTracking().AnyAsync(allocation => allocation.CompanyId == companyId
                && allocation.LabelId == row.Id && allocation.Status == (int)StockAllocationStatus.Active, token);
            result.Add(new(physical, allocated));
        }
        var ids = page.Select(row => row.Id).ToArray();
        var versions = await db.Labels.AsNoTracking().Where(label => label.CompanyId == companyId && ids.Contains(label.Id))
            .ToDictionaryAsync(label => label.Id, label => label.Version, token);
        if (page.Any(row => !versions.TryGetValue(row.Id, out var version) || version != row.Version))
            throw Error(409, InventoryLabelDetailCodesV1.ReadConflict);
        return new(result, rows.Length > limit);
    }
}
