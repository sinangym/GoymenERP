using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

internal sealed partial class SqlInventoryLabelDetailReader
{
    public async Task<InventoryLabelPhysicalRecordV2?> ReadPhysicalAsync(Guid companyId, Guid labelId, CancellationToken cancellationToken)
    {
        var label = await db.Labels.AsNoTracking().SingleOrDefaultAsync(row => row.CompanyId == companyId && row.Id == labelId, cancellationToken);
        if (label is null) return null;
        var rows = await db.PhysicalBalances.AsNoTracking().Where(row => row.CompanyId == companyId && row.LabelId == labelId)
            .OrderBy(row => row.LocationId).ThenBy(row => row.OwnerKind).ThenBy(row => row.OwnerId)
            .ThenBy(row => row.CustodianKind).ThenBy(row => row.CustodianId).ThenBy(row => row.Block).ToListAsync(cancellationToken);
        var version = await db.Labels.AsNoTracking().Where(row => row.CompanyId == companyId && row.Id == labelId)
            .Select(row => (long?)row.Version).SingleOrDefaultAsync(cancellationToken);
        if (version != label.Version) throw Error(409, InventoryLabelDetailCodesV1.ReadConflict);
        var identity = InventoryStore.IdentityOnly(label);
        return new InventoryLabelPhysicalRecordV2(label.Version, identity,
            rows.Select(row => InventoryStore.StoredBalance(row, identity)).ToArray());
    }
}
