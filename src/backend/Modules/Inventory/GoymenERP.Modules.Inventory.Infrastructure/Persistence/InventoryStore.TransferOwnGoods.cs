using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryStore : IInventoryTransferOwnGoodsReadPortV1
{
    /// <summary>A label without any stock row proves nothing, so it is not ours.</summary>
    public async Task<bool> HoldOnlyOwnGoodsAsync(IReadOnlyCollection<Guid> labelIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(labelIds);
        RequireResolvedCompany();
        var companyId = companyContext.CompanyId;
        var labels = labelIds.Distinct().ToArray();
        var owners = await dbContext.Balances.AsNoTracking().Where(row => labels.Contains(row.LabelId) && row.QuantityKg > 0m)
            .Select(row => new { row.LabelId, row.OwnerKind, row.OwnerId })
            .Concat(dbContext.PhysicalBalances.OfType<BaseUnitBalanceRow>().AsNoTracking().Where(row => labels.Contains(row.LabelId) && row.BaseQuantity > 0m)
                .Select(row => new { row.LabelId, row.OwnerKind, row.OwnerId }))
            .ToListAsync(cancellationToken);
        return labels.Length > 0
            && labels.All(label => owners.Any(owner => owner.LabelId == label))
            && owners.All(owner => owner.OwnerKind == (int)StockPartyKind.Company && owner.OwnerId == companyId);
    }
}
