using System.Globalization;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using Microsoft.EntityFrameworkCore;
using Statuses = GoymenERP.Modules.Inventory.Application.InventorySubcontractProcessingStatusesV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>The invoiced service of a subcontractor beside the goods it was done on (URT-D131). It is read, and never enters an average.</summary>
internal static class SubcontractServiceShares
{
    internal static IQueryable<SubcontractProcessingServiceRow> Open(InventoryDbContext context) => context.SubcontractProcessingServices.AsNoTracking()
        .Where(share => context.SubcontractServiceInvoiceLines.Any(line => line.InvoiceLineId == share.InvoiceLineId && line.SubcontractOrderId == share.SubcontractOrderId
            && !context.PurchaseInvoiceCostReversals.Any(reversal => reversal.SourceEventId == line.SourceEventId)));

    /// <summary>By the kilograms of the goods; the part in stock takes what rounding leaves. Null when the goods cannot be followed.</summary>
    internal static async Task<InventorySubcontractServiceSplitV1?> SplitAsync(InventoryDbContext context, Guid companyId, IReadOnlyList<Guid> goods, decimal tl,
        decimal outputKg, CancellationToken token)
    {
        ExactCostRatio here = ExactCostRatio.Of(0m), sold = here, used = here;
        foreach (var labelId in goods)
        {
            var productId = await context.Labels.AsNoTracking().Where(row => row.Id == labelId).Select(row => row.ProductId).SingleAsync(token);
            var lineage = await InventoryCostLineageReader.ReadAsync(context, companyId, productId, labelId, token);
            if (lineage is not { Outcome: InventoryCostLineageOutcome.Value, RemainingKg: { } remaining, NetShippedKg: { } shipped, NetProductionKg: { } production }) return null;
            (here, sold, used) = (here.Add(remaining), sold.Add(shipped), used.Add(production));
        }

        var other = ExactCostRatio.Of(outputKg).Subtract(here).Subtract(sold).Subtract(used);
        if (other.Sign < 0) return null;
        decimal soldTl = Part(sold), usedTl = Part(used), otherTl = Part(other);
        return new(Text(tl - soldTl - usedTl - otherTl), Text(soldTl), Text(usedTl), Text(otherTl));

        decimal Part(ExactCostRatio kilograms) => kilograms.Multiply(tl).Divide(ExactCostRatio.Of(outputKg)).Round(2);
    }

    /// <summary>What a shipment of a label took of the services done on its goods. Null: no subcontractor made any of them.</summary>
    internal static async Task<InventoryShipmentServiceCostV1?> OfShipmentAsync(InventoryDbContext context, Guid companyId, Guid labelId, decimal quantityKg, CancellationToken token)
    {
        if (await InventoryLabelAccountClasses.RootsAsync(context, labelId, token) is not { } roots) return null;
        var made = await (from line in context.SubcontractProcessingLines.AsNoTracking()
            join processing in context.SubcontractProcessings.AsNoTracking() on line.ProcessingId equals processing.Id
            where roots.Contains(line.LabelId) && processing.Status == Statuses.Recorded
                && (line.OutputClass == InventorySubcontractProcessingOutputClassesV1.GoodProduct || line.OutputClass == InventorySubcontractProcessingOutputClassesV1.SecondQuality)
            select new { line.LabelId, line.ProductId, processing.Id, processing.OutputKg }).ToListAsync(token);
        if (made.Count == 0) return null;
        var total = ExactCostRatio.Of(0m);
        foreach (var root in made)
        {
            var shares = await Open(context).Where(share => share.ProcessingId == root.Id).Select(share => share.ShareTl).ToListAsync(token);
            if (shares.Count == 0) return new(InventorySubcontractProcessingCostStatusesV1.WaitingService, null);
            var lineage = await InventoryCostLineageReader.ReadAsync(context, companyId, root.ProductId, root.LabelId, token);
            if (lineage.Outcome != InventoryCostLineageOutcome.Value || lineage.Labels.SingleOrDefault(label => label.LabelId == labelId) is not { } label)
                return new(InventorySubcontractProcessingCostStatusesV1.WaitingService, null);
            total = total.Add(label.RootShare.Multiply(quantityKg).Multiply(shares.Sum()).Divide(ExactCostRatio.Of(root.OutputKg)));
        }

        return new(InventorySubcontractProcessingCostStatusesV1.Recorded, Text(total.Round(2)));
    }

    private static string Text(decimal tl) => tl.ToString("0.00", CultureInfo.InvariantCulture);
}
