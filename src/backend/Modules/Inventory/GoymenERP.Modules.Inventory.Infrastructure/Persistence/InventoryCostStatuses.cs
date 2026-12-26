using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>Reads how far the purchase price behind a label is settled (<see cref="InventoryCostStatusV1"/>), through splits, merges and production.</summary>
internal static class InventoryCostStatuses
{
    /// <summary>Null when the family is too large to follow or its receipts disagree with their invoices.</summary>
    internal static async Task<(string? Status, DateTimeOffset? WaitingSinceUtc)> OfAsync(InventoryDbContext context, Guid labelId, CancellationToken token)
    {
        if (await InventoryLabelAccountClasses.RootsAsync(context, labelId, token, throughProduction: true) is not { } roots) return default;
        var receipts = await (from line in context.MovementLines.AsNoTracking()
            join movement in context.Movements.AsNoTracking() on line.MovementId equals movement.Id
            where roots.Contains(line.LabelId) && movement.SourceKind == InventoryGoodsReceiptContractV1.SourceKind
            select new { line.MovementId, line.QuantityKg, AcceptanceId = movement.SourceId }).ToListAsync(token);
        if (receipts.Count == 0) return (InventoryCostStatusV1.Final, null);
        var reviewed = await context.LateDifferenceEntries.AsNoTracking().Where(row => row.Place == (int)InventoryLateDifferencePlaceV1.UnderReview
            && (roots.Contains(row.LabelId) || row.LabelId == labelId)).ToListAsync(token);
        if (reviewed.GroupBy(row => row.SourceEventId).Any(group => LateDifferencePlacer.Amount(group).Sign != 0)) return (InventoryCostStatusV1.DistributionReview, null);
        var movements = receipts.Select(receipt => receipt.MovementId).Distinct().ToArray();
        // The filter of the effects leaves out cancelled invoices.
        var invoiced = (await context.PurchaseInvoiceReceiptCostEffects.AsNoTracking().Where(row => movements.Contains(row.MovementId))
            .Select(row => new { row.MovementId, row.MatchedQuantity, row.AcceptedQuantity }).ToListAsync(token)).ToLookup(row => row.MovementId);
        var undone = (await context.GoodsReceiptReversals.AsNoTracking().Where(row => movements.Contains(row.OriginalMovementId))
            .Select(row => new { row.OriginalMovementId, row.QuantityKg }).ToListAsync(token)).ToLookup(row => row.OriginalMovementId, row => row.QuantityKg);
        var priced = (await context.MovementCostStamps.AsNoTracking().Where(row => movements.Contains(row.MovementId)
                && row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira
                && row.Status == (int)InventoryMovementCostStampStatusV1.Known)
            .Select(row => row.MovementId).ToListAsync(token)).ToHashSet();
        var status = InventoryCostStatusV1.Final;
        var uncovered = new HashSet<Guid>();
        foreach (var receipt in receipts)
        {
            var shares = invoiced[receipt.MovementId].ToArray();
            // Goods sent back need no invoice: what is invoiced of the accepted quantity against what stayed of the received weight.
            var stayed = ExactCostRatio.Of(receipt.QuantityKg - undone[receipt.MovementId].Sum());
            var covered = shares.Length > 0 && shares.Aggregate(ExactCostRatio.Of(0m), (sum, row) => sum.Add(ExactCostRatio.Of(row.MatchedQuantity)))
                .Multiply(ExactCostRatio.Of(receipt.QuantityKg)).CompareTo(ExactCostRatio.Of(shares[0].AcceptedQuantity).Multiply(stayed)) >= 0;
            if (covered) continue;
            uncovered.Add(receipt.AcceptanceId);
            if (status != InventoryCostStatusV1.Pending)
                status = priced.Contains(receipt.MovementId) ? InventoryCostStatusV1.Provisional : InventoryCostStatusV1.Pending;
        }

        if (uncovered.Count == 0) return (status, null);
        var waiting = (await InventoryStore.WaitingInvoiceCosts(context).Select(row => new { row.PayloadJson, row.RecordedAtUtc }).ToListAsync(token))
            .Where(row => InventoryStore.ReadArrivingInvoiceCost(row.PayloadJson).AcceptanceIds.Any(uncovered.Contains)).ToArray();
        return waiting.Length == 0 ? (status, null) : (InventoryCostStatusV1.Arriving, waiting.Min(row => row.RecordedAtUtc));
    }
}
