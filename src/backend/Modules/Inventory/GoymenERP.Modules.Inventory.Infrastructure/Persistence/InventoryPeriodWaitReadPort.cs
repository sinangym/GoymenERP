using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed class InventoryPeriodWaitReadPort(InventoryDbContext context, ICompanyContext company) : IInventoryPeriodWaitReadPortV1
{
    public async Task<InventoryPeriodWaitsV1?> ReadAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        if (companyId == Guid.Empty || !company.IsResolved || company.CompanyId != companyId || from > to || from == DateOnly.MinValue) return null;
        try
        {
            var kept = await InventoryStore.WaitingInvoiceCosts(context).Select(row => row.PayloadJson).ToListAsync(cancellationToken);
            var invoices = kept.Select(payload => InventoryPurchaseInvoiceCostSourceReaderV1.Read(InventoryStore.ReadArrivingInvoiceCost(payload).Invoice, company))
                .Count(invoice => invoice.InvoiceDate >= from && invoice.InvoiceDate <= to);

            var (begin, end) = (InventoryBusinessDays.EndOf(from.AddDays(-1)), InventoryBusinessDays.EndOf(to));
            string[] receipts = [InventoryGoodsReceiptContractV1.SourceKind, InventoryUnorderedGoodsReceiptContractV2.SourceKind];
            // A first class goes to everything that came of the receipt, so its own label tells.
            var open = await (from movement in context.Movements.AsNoTracking()
                join line in context.MovementLines.AsNoTracking() on movement.Id equals line.MovementId
                join label in context.Labels.AsNoTracking() on line.LabelId equals label.Id
                where movement.Kind == (int)StockMovementKind.Receipt && receipts.Contains(movement.SourceKind)
                    && movement.OccurredAtUtc >= begin && movement.OccurredAtUtc < end
                    && line.OwnerKind == (int)StockPartyKind.Company && line.OwnerId == companyId
                    && label.StockQuantityKind == 1 && label.CostClass == InventoryCostClasses.NotChosen
                select new { movement.Id, line.QuantityKg }).ToListAsync(cancellationToken);
            var undone = new Dictionary<Guid, decimal>();
            foreach (var batch in open.Select(row => row.Id).Distinct().Chunk(1000))
                foreach (var row in await context.GoodsReceiptReversals.AsNoTracking().Where(row => batch.Contains(row.OriginalMovementId))
                    .Select(row => new { row.OriginalMovementId, row.QuantityKg }).ToListAsync(cancellationToken))
                    undone[row.OriginalMovementId] = undone.GetValueOrDefault(row.OriginalMovementId) + row.QuantityKg;
            return new(companyId, from, to, invoices, open.GroupBy(row => row.Id).Count(receipt => receipt.Sum(row => row.QuantityKg) > undone.GetValueOrDefault(receipt.Key)));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }
}
