using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// Kilograms: today's balances without what moved, split or merged after the day. Lira: the pool changes recorded until the day ended. No
/// figure of the past is stored; the changes must add up to today's pool, otherwise the lira of that pool are not given.
/// </summary>
public sealed class InventoryDayValueReadPort(InventoryDbContext context, ICompanyContext company, TimeProvider clock) : IInventoryDayValueReadPortV1
{
    private const int LiraScale = 4;

    public async Task<InventoryDayValueAnswerV1> ReadAsync(Guid companyId, DateOnly day, CancellationToken cancellationToken = default)
    {
        var unreadable = new InventoryDayValueAnswerV1(InventoryDayReadOutcomeV1.Unreadable, day, null, 0);
        if (companyId == Guid.Empty || !company.IsResolved || company.CompanyId != companyId) return unreadable;
        try
        {
            if (day > InventoryBusinessDays.DayOf(clock.GetUtcNow())) return unreadable;
            var end = InventoryBusinessDays.EndOf(day);
            var goods = await GoodsAsync(end, cancellationToken);
            if (goods.Any(item => item.Kg < 0m)) return unreadable;
            // The class the goods had when the day ended.
            var costClasses = await ClassesAsync(goods, end, cancellationToken);
            var classes = new Dictionary<Guid, string>();
            foreach (var label in goods.Where(item => item.IsOurs(companyId)).Select(item => item.LabelId).Distinct())
                classes[label] = InventoryCostClasses.NameOf(costClasses[label]) ?? await InventoryLabelAccountClasses.OfOriginAsync(context, label, cancellationToken);
            var values = await PoolsAsync([.. goods.Where(item => item.Place == InventoryDayValuePlaceV1.InHand && item.IsOurs(companyId))], classes, costClasses, end, cancellationToken);
            values.AddRange(await AwayAsync(goods.Where(item => item.Place != InventoryDayValuePlaceV1.InHand && item.IsOurs(companyId)), classes, end, cancellationToken));
            values.AddRange(goods.Where(item => !item.IsOurs(companyId)).GroupBy(item => (item.ProductId, item.LocationId, item.OwnerKind, item.OwnerId, item.Place))
                .Select(group => new InventoryDayValueV1(group.Key.ProductId, group.Key.LocationId, ((StockPartyKind)group.Key.OwnerKind).ToString(),
                    group.Key.OwnerId, group.Key.Place, null, group.Sum(item => item.Kg), null, 0m, InventoryDayValueStatusV1.NotOurs)));
            var otherUnits = await context.Set<BaseUnitBalanceRow>().AsNoTracking().Where(row => row.BaseQuantity > 0m).Select(row => row.LabelId)
                .Distinct().CountAsync(cancellationToken);
            return new(InventoryDayReadOutcomeV1.Available, day, [.. values.OrderBy(value => value.ProductId).ThenBy(value => value.LocationId)
                .ThenBy(value => value.Place).ThenBy(value => value.OwnerId).ThenBy(value => value.AccountClass, StringComparer.Ordinal)], otherUnits);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return unreadable;
        }
    }

    private async Task<IReadOnlyList<Goods>> GoodsAsync(DateTimeOffset end, CancellationToken token)
    {
        var held = (await context.Balances.AsNoTracking().Select(row => new { Place = new Position(row.LabelId, row.ProductId, row.LocationId,
                row.OwnerKind, row.OwnerId, row.CustodianKind, row.CustodianId), row.QuantityKg }).ToListAsync(token))
            .GroupBy(row => row.Place).ToDictionary(group => group.Key, group => group.Sum(row => row.QuantityKg));
        var places = held.Keys.ToLookup(place => place.LabelId);
        var later = await (from line in context.MovementLines.AsNoTracking()
            join movement in context.Movements.AsNoTracking() on line.MovementId equals movement.Id
            where movement.RecordedAtUtc >= end
            orderby movement.RecordedAtUtc
            select new { Place = new Position(line.LabelId, line.ProductId, line.LocationId, line.OwnerKind, line.OwnerId, line.CustodianKind, line.CustodianId),
                line.Direction, line.QuantityKg, movement.RecordedAtUtc }).ToListAsync(token);
        foreach (var line in later) Add(line.Place, line.Direction == (int)StockDirection.In ? -line.QuantityKg : line.QuantityKg);

        // A split or a merge has no movement. Its labels were where its first output stood before that one was moved.
        var changes = await context.LabelTransformations.AsNoTracking().Where(row => row.RecordedAtUtc >= end
            && row.Kind != (int)InventoryLabelTransformationKind.Manufacturing).Select(row => row.Id).ToListAsync(token);
        var inputs = new List<(Guid Change, Guid LabelId, decimal Kg)>();
        var outputs = new List<(Guid Change, Guid LabelId, decimal Kg)>();
        foreach (var batch in changes.Chunk(1000))
        {
            inputs.AddRange((await context.LabelTransformationInputs.AsNoTracking().Where(row => batch.Contains(row.TransformationId))
                .Select(row => new { row.TransformationId, row.LabelId, row.QuantityKg }).ToListAsync(token)).Select(row => (row.TransformationId, row.LabelId, row.QuantityKg)));
            outputs.AddRange((await context.LabelTransformationOutputs.AsNoTracking().Where(row => batch.Contains(row.TransformationId))
                .Select(row => new { row.TransformationId, row.LabelId, row.QuantityKg }).ToListAsync(token)).Select(row => (row.TransformationId, row.LabelId, row.QuantityKg)));
        }

        var produced = outputs.ToLookup(row => row.Change);
        var firstExit = later.Where(line => line.Direction == (int)StockDirection.Out).GroupBy(line => line.Place.LabelId)
            .ToDictionary(group => group.Key, group => group.First().Place);
        foreach (var change in inputs.GroupBy(row => row.Change))
        {
            var output = produced[change.Key].First().LabelId;
            var place = firstExit.TryGetValue(output, out var left) ? left : places[output].Single();
            foreach (var (_, label, kilograms) in change) Add(place with { LabelId = label }, kilograms);
            foreach (var (_, label, kilograms) in produced[change.Key]) Add(place with { LabelId = label }, -kilograms);
        }

        var goods = held.Where(row => row.Value != 0m).Select(row => new Goods(row.Key.LabelId, row.Key.ProductId, row.Key.LocationId, row.Key.OwnerKind,
            row.Key.OwnerId, row.Key.CustodianKind == (int)StockPartyKind.Company && row.Key.CustodianId == company.CompanyId
                ? InventoryDayValuePlaceV1.InHand : InventoryDayValuePlaceV1.WithOthers, row.Value)).ToList();
        goods.AddRange((await (from bucket in context.TransferBuckets.AsNoTracking()
                join dispatch in context.TransferDispatches.AsNoTracking() on bucket.TransferId equals dispatch.TransferId
                where bucket.QuantityKind == 1 && dispatch.RecordedAtUtc < end
                    && !context.TransferDispatchCancellations.Any(row => row.TransferId == bucket.TransferId && row.RecordedAtUtc < end)
                    && !context.TransferAcceptances.Any(row => row.TransferId == bucket.TransferId && row.LineId == bucket.LineId && row.RecordedAtUtc < end)
                select new { bucket.LabelId, bucket.ProductId, bucket.LocationId, bucket.OwnerKind, bucket.OwnerId, bucket.StoredQuantityKg }).ToListAsync(token))
            .Select(row => new Goods(row.LabelId, row.ProductId, row.LocationId, row.OwnerKind, row.OwnerId, InventoryDayValuePlaceV1.InTransit, row.StoredQuantityKg!.Value)));
        return goods;

        void Add(Position place, decimal kilograms) => held[place] = held.GetValueOrDefault(place) + kilograms;
    }

    private async Task<IReadOnlyDictionary<Guid, int>> ClassesAsync(IReadOnlyCollection<Goods> goods, DateTimeOffset end, CancellationToken token)
    {
        var classes = (await InventoryCostClasses.ReadAsync(context, company.CompanyId, goods.Select(item => item.LabelId), token)).ToDictionary();
        foreach (var change in (await (from label in context.StockCostClassChangeLabels.AsNoTracking()
                     join change in context.StockCostClassChanges.AsNoTracking() on label.ChangeId equals change.Id
                     where change.RecordedAtUtc >= end
                     select new { label.LabelId, change.RecordedAtUtc, change.FromClass }).ToListAsync(token)).GroupBy(row => row.LabelId))
            if (classes.ContainsKey(change.Key)) classes[change.Key] = change.MinBy(row => row.RecordedAtUtc)!.FromClass;
        return classes;
    }

    private async Task<List<InventoryDayValueV1>> PoolsAsync(IReadOnlyCollection<Goods> goods, IReadOnlyDictionary<Guid, string> classes,
        IReadOnlyDictionary<Guid, int> costClasses, DateTimeOffset end,
        CancellationToken token)
    {
        var effects = (await InventoryCostPoolEffects.ReadAsync(context, token)).ToLookup(effect => (effect.ProductId, effect.LocationId, effect.CostClass));
        var current = await InventoryCostPoolEffects.CurrentAsync(context, token);
        var values = new List<InventoryDayValueV1>();
        foreach (var place in goods.GroupBy(item => (item.ProductId, item.LocationId, CostClass: costClasses[item.LabelId])))
        {
            var all = Sum(effects[place.Key]);
            var pool = current.TryGetValue(place.Key, out var stored) ? stored : new ExactAverageCostPool(InventoryCostPoolEffects.Zero, 0m);
            var (lira, priced) = Sum(effects[place.Key].Where(effect => effect.RecordedAtUtc < end));
            var kilograms = place.Sum(item => item.Kg);
            var waiting = ExactCostRatio.Of(kilograms).Subtract(priced);
            var byClass = place.GroupBy(item => classes[item.LabelId]).ToDictionary(group => group.Key, group => group.Sum(item => item.Kg));
            if (pool is null || all.Tl.CompareTo(pool.Value) != 0 || all.Kg.CompareTo(pool.QuantityKg) != 0 || waiting.Sign < 0 || priced.Sign < 0)
                values.AddRange(byClass.Select(item => Value(item.Key, item.Value, null, item.Value, InventoryDayValueStatusV1.Unreadable)));
            else if (priced.Sign == 0)
                values.AddRange(byClass.Select(item => Value(item.Key, item.Value, null, item.Value, InventoryDayValueStatusV1.Waiting)));
            else if (waiting.Sign == 0)
                values.AddRange(byClass.Select(item => Value(item.Key, item.Value, lira.Multiply(item.Value).Divide(priced).Round(LiraScale), 0m, InventoryDayValueStatusV1.Known)));
            else
                values.Add(Value(byClass.Count == 1 ? byClass.Keys.Single() : null, kilograms, lira.Round(LiraScale), waiting.Round(3), InventoryDayValueStatusV1.Partly));

            InventoryDayValueV1 Value(string? accountClass, decimal kg, decimal? tl, decimal unknown, InventoryDayValueStatusV1 status) =>
                new(place.Key.ProductId, place.Key.LocationId, nameof(StockPartyKind.Company), company.CompanyId, InventoryDayValuePlaceV1.InHand, accountClass, kg, tl, unknown, status);
        }

        return values;

        static (ExactCostRatio Tl, ExactCostRatio Kg) Sum(IEnumerable<InventoryCostPoolEffects.Effect> from) => from.Aggregate(
            (Tl: InventoryCostPoolEffects.Zero, Kg: InventoryCostPoolEffects.Zero), (sum, effect) => (sum.Tl.Add(effect.Tl), sum.Kg.Add(effect.Kg)));
    }

    /// <summary>Goods of ours outside our places keep the cost they left with.</summary>
    private async Task<IReadOnlyList<InventoryDayValueV1>> AwayAsync(IEnumerable<Goods> goods, IReadOnlyDictionary<Guid, string> classes, DateTimeOffset end,
        CancellationToken token)
    {
        var away = goods.ToArray();
        var units = await LeftWithAsync([.. away.Select(item => item.LabelId).Distinct()], end, token);
        return [.. away.GroupBy(item => (item.ProductId, item.LocationId, item.Place, Class: classes[item.LabelId])).Select(group =>
        {
            var known = group.Where(item => units.GetValueOrDefault(item.LabelId) is not null).ToArray();
            var (kilograms, waiting) = (group.Sum(item => item.Kg), group.Sum(item => item.Kg) - known.Sum(item => item.Kg));
            decimal? lira = known.Length == 0 ? null : known.Aggregate(InventoryCostPoolEffects.Zero, (sum, item) => sum.Add(units[item.LabelId]!.Multiply(item.Kg))).Round(LiraScale);
            return new InventoryDayValueV1(group.Key.ProductId, group.Key.LocationId, nameof(StockPartyKind.Company), company.CompanyId, group.Key.Place,
                group.Key.Class, kilograms, lira, waiting,
                waiting == 0m ? InventoryDayValueStatusV1.Known : known.Length == 0 ? InventoryDayValueStatusV1.Waiting : InventoryDayValueStatusV1.Partly);
        })];
    }

    /// <summary>The unit cost each label left our places with; a label split or merged outside has that of its sources. Null when it had none.</summary>
    private async Task<IReadOnlyDictionary<Guid, ExactCostRatio?>> LeftWithAsync(IReadOnlyCollection<Guid> labels, DateTimeOffset end, CancellationToken token)
    {
        var units = new Dictionary<Guid, ExactCostRatio?>();
        // URT-D129: later price differences that waited with the goods on that day.
        var shares = new List<OutsideInvoiceShareRow>();
        foreach (var batch in labels.Chunk(1000))
            shares.AddRange(await context.OutsideInvoiceShares.AsNoTracking().Where(row => batch.Contains(row.LabelId) && row.RecordedAtUtc < end
                && !context.PurchaseInvoiceCostReversals.Any(reversal => reversal.SourceEventId == row.SourceEventId && reversal.RecordedAtUtc < end)).ToListAsync(token));
        var later = shares.ToLookup(row => row.LabelId);
        foreach (var batch in labels.Chunk(1000))
            foreach (var left in (await (from line in context.MovementLines.AsNoTracking()
                         join movement in context.Movements.AsNoTracking() on line.MovementId equals movement.Id
                         where batch.Contains(line.LabelId) && movement.Kind == (int)StockMovementKind.TransferDispatch
                             && line.CustodianKind == (int)StockPartyKind.Company && movement.RecordedAtUtc < end
                         join stamp in context.MovementCostStamps.AsNoTracking().Where(row => row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira)
                             on new { line.MovementId, line.LineNumber } equals new { stamp.MovementId, stamp.LineNumber }
                         select new { line.LabelId, movement.RecordedAtUtc, Stamp = stamp }).ToListAsync(token)).GroupBy(row => row.LabelId))
            {
                var last = left.MaxBy(row => row.RecordedAtUtc)!;
                units[left.Key] = last.Stamp.Status == (int)InventoryMovementCostStampStatusV1.Known
                    ? WithShares(left.Key, InventoryStore.StampUnit(last.Stamp), last.Stamp.RecordedAtUtc) : null;
            }

        var changed = labels.Where(label => !units.ContainsKey(label)).ToArray();
        var sources = new List<(Guid LabelId, Guid SourceId, decimal Kg)>();
        foreach (var batch in changed.Chunk(1000))
            sources.AddRange((await (from output in context.LabelTransformationOutputs.AsNoTracking()
                where batch.Contains(output.LabelId)
                join change in context.LabelTransformations.AsNoTracking() on output.TransformationId equals change.Id
                where change.Kind != (int)InventoryLabelTransformationKind.Manufacturing
                join input in context.LabelTransformationInputs.AsNoTracking() on output.TransformationId equals input.TransformationId
                select new { output.LabelId, SourceId = input.LabelId, input.QuantityKg }).ToListAsync(token)).Select(row => (row.LabelId, row.SourceId, row.QuantityKg)));
        // Labels only come from older ones, so this ends.
        var before = sources.Count == 0 ? units : await LeftWithAsync([.. sources.Select(row => row.SourceId).Distinct()], end, token);
        foreach (var change in sources.GroupBy(row => row.LabelId))
            units[change.Key] = change.Any(row => before.GetValueOrDefault(row.SourceId) is null) ? null
                : change.Aggregate(InventoryCostPoolEffects.Zero, (sum, row) => sum.Add(before[row.SourceId]!.Multiply(row.Kg))).Divide(change.Sum(row => row.Kg));
        foreach (var change in sources.Select(row => row.LabelId).Distinct())
            if (units[change] is { } unit) units[change] = WithShares(change, unit, null);
        return units;

        ExactCostRatio WithShares(Guid labelId, ExactCostRatio unit, DateTimeOffset? after) => later[labelId].Where(row => after is null || row.RecordedAtUtc > after)
            .Aggregate(unit, (sum, row) => sum.Add(OutsideInvoiceShareReader.Read(row.AmountRatioJson).Divide(row.QuantityKg)));
    }

    private sealed record Position(Guid LabelId, Guid ProductId, Guid LocationId, int OwnerKind, Guid OwnerId, int CustodianKind, Guid CustodianId);

    private sealed record Goods(Guid LabelId, Guid ProductId, Guid LocationId, int OwnerKind, Guid OwnerId, InventoryDayValuePlaceV1 Place, decimal Kg)
    {
        internal bool IsOurs(Guid companyId) => OwnerKind == (int)StockPartyKind.Company && OwnerId == companyId;
    }
}
