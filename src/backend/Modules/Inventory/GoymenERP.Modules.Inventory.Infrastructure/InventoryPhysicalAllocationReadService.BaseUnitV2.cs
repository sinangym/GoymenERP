using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Modules.Inventory.Infrastructure;

internal sealed partial class InventoryPhysicalAllocationReadService
{
    public async Task<InventoryLabelPhysicalAllocationsV2> ReadBaseLabelAsync(Guid labelId, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(null, cancellationToken);
        if (labelId == Guid.Empty) throw Error(400, InventoryPhysicalAllocationReadCodesV1.InvalidQuery);
        var source = reader ?? throw Error(503, InventoryPhysicalAllocationReadCodesV1.Unavailable);
        var answer = await FencedAsync(() => source.ReadBaseLabelAsync(scope.CompanyId, labelId, LabelWindow, cancellationToken), scope, cancellationToken)
            ?? throw Error(404, InventoryPhysicalAllocationReadCodesV1.NotFound);
        if (answer.LabelId != labelId || !PositiveVersion(answer.LabelVersion) || answer.Items.Count > LabelWindow
            || answer.Items.Select(item => item.Allocation.AllocationId).Distinct().Count() != answer.Items.Count
            || answer.Items.Any(item => item.Allocation.CompanyId != scope.CompanyId || item.Allocation.LabelId != labelId))
            throw Error(503, InventoryPhysicalAllocationReadCodesV1.Unavailable);
        return answer;
    }

    public async Task<InventoryPhysicalAllocationReadsV2> SearchBaseAsync(InventoryPhysicalAllocationReadQueryV1 query, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(null, cancellationToken);
        if (query is null || query.SalesOrderId == Guid.Empty || query.SalesOrderLineId == Guid.Empty || query.Limit is < 1 or > 100)
            throw Error(400, InventoryPhysicalAllocationReadCodesV1.InvalidQuery);
        var source = reader ?? throw Error(503, InventoryPhysicalAllocationReadCodesV1.Unavailable);
        var answer = await FencedAsync(() => source.SearchBaseAsync(scope.CompanyId, query.SalesOrderId, query.SalesOrderLineId, query.Limit, cancellationToken), scope, cancellationToken);
        if (answer.Items.Count > query.Limit || answer.Items.Select(item => item.Allocation.AllocationId).Distinct().Count() != answer.Items.Count
            || answer.Items.Any(item => item.Allocation.CompanyId != scope.CompanyId || item.Allocation.DemandId != query.SalesOrderId
                || item.Allocation.DemandLineId != query.SalesOrderLineId || !PositiveVersion(item.LabelVersion)))
            throw Error(503, InventoryPhysicalAllocationReadCodesV1.Unavailable);
        return answer;
    }
}
