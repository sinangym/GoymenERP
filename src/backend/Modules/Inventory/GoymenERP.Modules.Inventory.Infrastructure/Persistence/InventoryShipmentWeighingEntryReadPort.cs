using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

internal sealed class InventoryShipmentWeighingEntryReadPort(InventoryDbContext dbContext, ICompanyContext companyContext)
    : IInventoryShipmentWeighingEntryReadPortV1
{
    public async Task<InventoryProductPhysicalStockReadV1> ReadAsync(
        Guid companyId, IReadOnlyCollection<Guid> shipmentIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(shipmentIds);
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || companyId != companyContext.CompanyId
            || shipmentIds.Count == 0 || shipmentIds.Contains(Guid.Empty))
        {
            return InventoryProductPhysicalStockReadV1.Unreadable;
        }

        var requested = shipmentIds.Distinct().ToArray();
        var sums = await dbContext.Movements.AsNoTracking()
            .Where(movement => movement.CompanyId == companyId
                && movement.Kind == (int)StockMovementKind.WeighingDifferenceEntry
                && movement.SourceKind == StockMovementSourceKinds.WeighingDifference && requested.Contains(movement.SourceId))
            .Join(dbContext.MovementLines.AsNoTracking().Where(line => line.CompanyId == companyId),
                movement => movement.Id, line => line.MovementId, (_, line) => line)
            .GroupBy(line => line.ProductId)
            .Select(group => new { ProductId = group.Key, QuantityKg = group.Sum(line => line.QuantityKg) })
            .ToListAsync(cancellationToken);
        return new InventoryProductPhysicalStockReadV1(true, sums.ToDictionary(sum => sum.ProductId, sum => sum.QuantityKg));
    }
}
