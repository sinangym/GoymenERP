using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using Microsoft.EntityFrameworkCore;
namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;
public sealed partial class InventoryStore : IInventoryTransferPhysicalReferenceReaderV2
{
    public async Task<InventoryTransferPhysicalReferenceV2?> ReadPhysicalReferenceAsync(Guid transferId, CancellationToken token = default)
    {
        RequireResolvedCompany();
        var header = await dbContext.Transfers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == transferId, token);
        if (header is null) return null;
        if (header.CompanyId != companyContext.CompanyId || header.QuantityKind is not (1 or 2)
            || !Enum.IsDefined((InventoryTransferStatus)header.Status)) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        var lines = await dbContext.TransferLines.AsNoTracking().Where(x => x.TransferId == transferId).OrderBy(x => x.Sequence)
            .Select(x => new { x.LineId, x.Sequence, x.QuantityKind }).Take(InventoryTransferApiV1.MaximumLines + 1).ToArrayAsync(token);
        var dispatch = await dbContext.TransferDispatches.AsNoTracking().Where(x => x.TransferId == transferId)
            .Select(x => (DateTimeOffset?)x.DispatchedAtUtc).SingleOrDefaultAsync(token);
        var current = await dbContext.Transfers.AsNoTracking().Where(x => x.Id == transferId).Select(x => x.Version).SingleOrDefaultAsync(token);
        if (current != header.Version) throw TransferError(409, InventoryTransferCodesV1.TransferVersionConflict);
        if (lines.Length is < 1 or > InventoryTransferApiV1.MaximumLines || lines.Any(x => x.LineId == Guid.Empty || x.QuantityKind != header.QuantityKind)
            || !lines.Select(x => x.Sequence).SequenceEqual(Enumerable.Range(1, lines.Length))
            || lines.Select(x => x.LineId).Distinct().Count() != lines.Length
            || header.Status == (int)InventoryTransferStatus.Planned && dispatch is not null
            || header.Status != (int)InventoryTransferStatus.Planned && dispatch is null)
            throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        return new(header.CompanyId, header.Id, header.QuantityKind == 1 ? "Kilograms" : "BaseUnit", BaseTransferText(header.Version),
            ((InventoryTransferStatus)header.Status).ToString(), header.SourceLocationId, ((StockPartyKind)header.SourceCustodianKind).ToString(),
            header.SourceCustodianId, header.DestinationLocationId, ((StockPartyKind)header.DestinationCustodianKind).ToString(),
            header.DestinationCustodianId, header.PlannedAtUtc, dispatch, lines.Select(x => x.LineId).ToArray());
    }
}
