using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Place = GoymenERP.Modules.Inventory.Application.InventoryLateDifferencePlaceV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// ALS-D176: where the kilograms of one receipt, or of one output of ours, are by now. Every kilogram counts alike, whatever became of it, so a
/// late price difference can be shared by weight and by nothing else. What cannot be proven is not guessed.
/// </summary>
internal sealed class LateDifferenceParts(InventoryDbContext db, ICompanyContext company)
{
    private static readonly Guid Tl = SettingsCurrencyIdentitiesV1.TurkishLira;

    /// <param name="Kilograms">Of the original goods; a merged label counts with its part of them.</param>
    /// <param name="Outside">Set for goods of ours at somebody else.</param>
    internal sealed record Part(Place Place, Guid LabelId, Guid LocationId, int CostClass, ExactCostRatio Kilograms, Guid? MovementId = null, Guid? OrderId = null,
        OutsideLabel? Outside = null);

    internal sealed record OutsideLabel(Guid LabelId, decimal QuantityKg, ExactCostRatio UnitCost);

    /// <summary>The goods cannot be followed.</summary>
    internal sealed class NotTraceableException(Exception? inner = null) : Exception("late_difference_goods_not_traceable", inner);

    /// <summary>Some of the goods are on the way, or outside without a cost of their own: they have to arrive first.</summary>
    internal sealed class GoodsAwayException(Guid productId) : Exception("late_difference_goods_away")
    {
        internal Guid ProductId { get; } = productId;
    }

    internal async Task<IReadOnlyList<Part>> OfAsync(Guid productId, Guid rootLabelId, Guid rootLocationId, decimal rootKg, CancellationToken token)
    {
        var lineage = await InventoryCostLineageReader.ReadAsync(db, company.CompanyId, productId, rootLabelId, token);
        if (lineage.Outcome != InventoryCostLineageOutcome.Value || lineage.ProductionIssues is null) throw new NotTraceableException();
        var labels = lineage.Labels.Where(label => label.RootShare.Sign > 0).OrderBy(label => label.LabelId).ToDictionary(label => label.LabelId);
        if (await IsOnTheWayAsync(labels.Keys, token)) throw new GoodsAwayException(productId);
        var outside = await OutsideLabelsAsync(productId, labels.Keys, token);
        var classes = await InventoryCostClasses.ReadAsync(db, company.CompanyId, labels.Keys, token);

        var whole = new SortedDictionary<int, ExactCostRatio>();
        foreach (var (labelId, own) in await ReceivedKilogramsAsync(rootLabelId, rootKg, labels.Keys, token)) Add(classes[labelId], labels[labelId].RootShare.Multiply(own));
        var parts = new List<Part>();
        foreach (var exit in await ExitsAsync(lineage, labels, classes, token))
        {
            // What left a label before its purpose was changed left as what it was then.
            Add(classes[exit.LabelId], exit.Kilograms.Multiply(-1m));
            Add(exit.CostClass, exit.Kilograms);
            parts.Add(exit);
        }

        if (whole.Values.Any(value => value.Sign < 0)) throw new NotTraceableException();
        parts.AddRange(labels.Values.SelectMany(label => label.Positions.Where(position => position.QuantityKg > 0m && IsOurs(position))
                .Select(position => new Part(Place.InStock, rootLabelId, position.LocationId, classes[label.LabelId], label.RootShare.Multiply(position.QuantityKg))))
            .GroupBy(part => (part.LocationId, part.CostClass)).Select(group => group.First() with { Kilograms = Sum(group.Select(part => part.Kilograms)) }));
        parts.AddRange(outside.Values.Select(label => new Part(Place.Outside, label.LabelId, rootLocationId, classes[label.LabelId],
            labels[label.LabelId].RootShare.Multiply(label.QuantityKg), Outside: label)));
        foreach (var (costClass, kilograms) in whole)
        {
            var lost = kilograms.Subtract(Sum(parts.Where(part => part.CostClass == costClass).Select(part => part.Kilograms)));
            if (lost.Sign > 0) parts.Add(new(Place.Lost, rootLabelId, rootLocationId, costClass, lost));
        }

        return parts.Count == 0 ? throw new NotTraceableException()
            : [.. parts.OrderBy(part => part.Place).ThenBy(part => part.CostClass).ThenBy(part => part.LocationId).ThenBy(part => part.LabelId).ThenBy(part => part.MovementId)];

        void Add(int costClass, ExactCostRatio value) => whole[costClass] = whole.TryGetValue(costClass, out var sum) ? sum.Add(value) : value;

        bool IsOurs(InventoryCostLineagePositionSnapshot position) => position.Owner.Kind == StockPartyKind.Company && position.Owner.Id == company.CompanyId
            && position.Custodian.Kind == StockPartyKind.Company && position.Custodian.Id == company.CompanyId;
    }

    /// <summary>What was sold, used or scrapped, less what came back.</summary>
    private async Task<IReadOnlyList<Part>> ExitsAsync(InventoryCostLineageSnapshot lineage, Dictionary<Guid, InventoryCostLineageLabelSnapshot> labels,
        IReadOnlyDictionary<Guid, int> classes, CancellationToken token)
    {
        var exits = lineage.Shipments.Select(row => (Place: Place.Sold, row.MovementId, row.LabelId, row.LocationId, Kilograms: row.NetRootQuantityKg, OrderId: (Guid?)null)).ToList();
        var issues = lineage.ProductionIssues!.Select(row => row.IssueMovementId).ToArray();
        var places = new Dictionary<Guid, Guid>();
        foreach (var batch in issues.Chunk(1000))
            foreach (var line in await db.MovementLines.AsNoTracking().Where(line => batch.Contains(line.MovementId)).Select(line => new { line.MovementId, line.LocationId }).ToListAsync(token))
                places[line.MovementId] = line.LocationId;
        exits.AddRange(lineage.ProductionIssues!.Select(row => (Place.InProduction, row.IssueMovementId, row.LabelId, places[row.IssueMovementId], row.NetRootQuantityKg, (Guid?)row.ManufacturingOrderId)));
        foreach (var batch in labels.Keys.Chunk(1000))
            exits.AddRange((await (from line in db.MovementLines.AsNoTracking()
                join movement in db.Movements.AsNoTracking() on line.MovementId equals movement.Id
                where batch.Contains(line.LabelId) && movement.Kind == (int)StockMovementKind.Scrap
                select new { line.MovementId, line.LabelId, line.LocationId, line.QuantityKg }).ToListAsync(token))
                .Select(row => (Place.Scrapped, row.MovementId, row.LabelId, row.LocationId, labels[row.LabelId].RootShare.Multiply(row.QuantityKg), (Guid?)null)));

        var changed = new HashSet<Guid>();
        foreach (var batch in labels.Keys.Chunk(1000))
            changed.UnionWith(await (from label in db.StockCostClassChangeLabels.AsNoTracking()
                join change in db.StockCostClassChanges.AsNoTracking() on label.ChangeId equals change.Id
                where batch.Contains(label.LabelId) && change.Kind == (int)StockCostClassChangeKind.PurposeChange
                select label.LabelId).Distinct().ToListAsync(token));
        var parts = new List<Part>();
        foreach (var batch in exits.Where(exit => exit.Kilograms.Sign > 0).Chunk(1000))
        {
            var ids = batch.Where(exit => changed.Contains(exit.LabelId)).Select(exit => exit.MovementId).Distinct().ToArray();
            var stamps = (await (from stamp in db.MovementCostStamps.AsNoTracking()
                join line in db.MovementLines.AsNoTracking() on new { stamp.MovementId, stamp.LineNumber } equals new { line.MovementId, line.LineNumber }
                where ids.Contains(stamp.MovementId) && stamp.CurrencyId == Tl
                select new { stamp.MovementId, line.LabelId, stamp.CostClass, stamp.RecordedAtUtc }).ToListAsync(token)).ToLookup(row => (row.MovementId, row.LabelId));
            foreach (var exit in batch)
            {
                var costClass = classes[exit.LabelId];
                if (changed.Contains(exit.LabelId))
                {
                    var stamp = stamps[(exit.MovementId, exit.LabelId)].FirstOrDefault() ?? throw new NotTraceableException();
                    costClass = await InventoryLabelAccountClasses.ExitCostClassAsync(db, exit.LabelId, stamp.CostClass, stamp.RecordedAtUtc, token);
                }

                parts.Add(new(exit.Place, exit.LabelId, exit.LocationId, costClass, exit.Kilograms, exit.MovementId, exit.OrderId));
            }
        }

        return parts;
    }

    /// <summary>The kilograms each label got from its entry or a repacking, less what it handed on or went back to the supplier.</summary>
    private async Task<IReadOnlyDictionary<Guid, decimal>> ReceivedKilogramsAsync(Guid rootLabelId, decimal rootKg, IReadOnlyCollection<Guid> labelIds, CancellationToken token)
    {
        var kilograms = labelIds.ToDictionary(id => id, _ => 0m);
        kilograms[rootLabelId] = rootKg;
        int[] back = [(int)StockMovementKind.SupplierReturnExit, (int)StockMovementKind.PurchaseAcceptanceReversal];
        foreach (var batch in labelIds.Chunk(1000))
        {
            var repackings = db.LabelTransformations.AsNoTracking().Where(row => row.Kind != (int)InventoryLabelTransformationKind.Manufacturing);
            foreach (var row in await (from edge in db.LabelTransformationOutputs.AsNoTracking()
                         join repacking in repackings on edge.TransformationId equals repacking.Id
                         where batch.Contains(edge.LabelId)
                         select new { edge.LabelId, edge.StoredQuantityKg }).ToListAsync(token))
                kilograms[row.LabelId] += row.StoredQuantityKg ?? throw new NotTraceableException();
            foreach (var row in await (from edge in db.LabelTransformationInputs.AsNoTracking()
                         join repacking in repackings on edge.TransformationId equals repacking.Id
                         where batch.Contains(edge.LabelId)
                         select new { edge.LabelId, edge.StoredQuantityKg }).ToListAsync(token))
                kilograms[row.LabelId] -= row.StoredQuantityKg ?? throw new NotTraceableException();
            foreach (var row in await (from line in db.MovementLines.AsNoTracking()
                         join movement in db.Movements.AsNoTracking() on line.MovementId equals movement.Id
                         where batch.Contains(line.LabelId) && back.Contains(movement.Kind)
                         select new { line.LabelId, line.QuantityKg }).ToListAsync(token))
                kilograms[row.LabelId] -= row.QuantityKg;
        }

        return kilograms;
    }

    /// <summary>The labels of ours outside with what they are worth by now. Goods whose own cost is not known yet have nothing a difference could join.</summary>
    private async Task<IReadOnlyDictionary<Guid, OutsideLabel>> OutsideLabelsAsync(Guid productId, IEnumerable<Guid> labelIds, CancellationToken token)
    {
        var labels = new SortedDictionary<Guid, OutsideLabel>();
        foreach (var batch in labelIds.Chunk(1000))
            foreach (var row in await db.Balances.AsNoTracking().Where(row => row.QuantityKg > 0m && batch.Contains(row.LabelId)
                    && row.OwnerKind == (int)StockPartyKind.Company && row.OwnerId == company.CompanyId
                    && !(row.CustodianKind == (int)StockPartyKind.Company && row.CustodianId == company.CompanyId))
                .GroupBy(row => row.LabelId).Select(group => new { LabelId = group.Key, Kilograms = group.Sum(row => row.QuantityKg) }).ToListAsync(token))
                labels.Add(row.LabelId, new(row.LabelId, row.Kilograms, (await InventoryStore.OutsideCostAsync(db, row.LabelId, Tl, token)
                    ?? throw new GoodsAwayException(productId)).UnitWithShares));
        return labels;
    }

    /// <summary>Some of these labels are with somebody else or on the way.</summary>
    internal async Task<bool> IsAwayAsync(IReadOnlyCollection<Guid> labelIds, CancellationToken token)
    {
        foreach (var batch in labelIds.Chunk(1000))
            if (await db.Balances.AsNoTracking().AnyAsync(row => row.QuantityKg > 0m && batch.Contains(row.LabelId)
                && row.OwnerKind == (int)StockPartyKind.Company && row.OwnerId == company.CompanyId
                && !(row.CustodianKind == (int)StockPartyKind.Company && row.CustodianId == company.CompanyId), token)) return true;
        return await IsOnTheWayAsync(labelIds, token);
    }

    private async Task<bool> IsOnTheWayAsync(IEnumerable<Guid> labelIds, CancellationToken token)
    {
        foreach (var batch in labelIds.Chunk(1000))
            if (await (from bucket in db.TransferBuckets.AsNoTracking()
                where batch.Contains(bucket.LabelId) && bucket.QuantityKind == 1 && db.TransferDispatches.Any(row => row.TransferId == bucket.TransferId)
                    && !db.TransferDispatchCancellations.Any(row => row.TransferId == bucket.TransferId)
                    && !db.TransferAcceptances.Any(row => row.TransferId == bucket.TransferId && row.LineId == bucket.LineId)
                    && !db.TransferLossDecisions.Any(row => row.TransferId == bucket.TransferId && row.LineId == bucket.LineId
                        && row.Decision == InventoryStore.ApproveDecision)
                select bucket).AnyAsync(token)) return true;
        return false;
    }

    internal static ExactCostRatio Sum(IEnumerable<ExactCostRatio> values) => values.Aggregate(ExactCostRatio.Of(0m), (sum, value) => sum.Add(value));
}
