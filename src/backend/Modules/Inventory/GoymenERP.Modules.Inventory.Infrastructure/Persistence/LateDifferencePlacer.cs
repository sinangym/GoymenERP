using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Part = GoymenERP.Modules.Inventory.Infrastructure.Persistence.LateDifferenceParts.Part;
using Place = GoymenERP.Modules.Inventory.Application.InventoryLateDifferencePlaceV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// ALS-D176: keeps where every part of a late price difference is and moves it with the goods: from an order to what the order made, and back to
/// the stock with goods that return. Each step takes from one place what it gives to another, so the parts of an invoice always add up to its difference.
/// </summary>
internal sealed class LateDifferencePlacer(InventoryDbContext db, ICompanyContext company, TimeProvider clock, string actor, string correlationId, string? causationId)
{
    /// <param name="Effect">What the average got; null when the invoice's own record keeps it.</param>
    private sealed record PoolStep(long Version, ExactCostRatio? Effect);

    private static readonly Guid Tl = SettingsCurrencyIdentitiesV1.TurkishLira;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly LateDifferenceParts where = new(db, company);
    private readonly List<LateDifferenceEntryRow> written = [];

    internal static LateDifferencePlacer For(InventoryDbContext db, ICompanyContext company, TimeProvider clock, InventoryCommandMetadata metadata) =>
        new(db, company, clock, metadata.ActorId.Trim(), metadata.CorrelationId.Trim(), metadata.CausationId?.Trim());

    /// <summary>One part of the bought goods themselves. What went into an order goes on to its goods if their cost is there already.</summary>
    internal async Task PlaceReceiptPartAsync(Guid source, Guid productId, Part part, ExactCostRatio amount, long? poolVersion, CancellationToken token)
    {
        await AddAsync(source, part.Place, true, productId, part, amount, poolVersion is { } version ? new(version, null) : null, token);
        if (part.Place == Place.InProduction) await PassOnAsync(source, part.OrderId!.Value, token);
    }

    /// <summary>The order has a cost now: every difference that waited in it goes to its goods.</summary>
    internal async Task PassOnAsync(Guid orderId, CancellationToken token)
    {
        foreach (var source in (await db.LateDifferenceEntries.AsNoTracking().Where(row => row.ManufacturingOrderId == orderId && row.Place == (int)Place.InProduction)
                     .Select(row => row.SourceEventId).Distinct().ToListAsync(token)).Order())
            await PassOnAsync(source, orderId, token);
    }

    /// <summary>The order is opened again: its goods, which are all back, give the difference back to it.</summary>
    internal async Task GiveBackAsync(Guid orderId, CancellationToken token)
    {
        if (await RecognizedAsync(orderId, token) is not { } generation) return;
        foreach (var passed in (await EntriesAsync(rows => rows.Where(row => row.ManufacturingOrderId == orderId && row.GenerationId == generation.GenerationId), token))
                     .GroupBy(row => row.SourceEventId).OrderBy(group => group.Key))
        {
            var (total, kilograms) = (ExactCostRatio.Of(0m), Kilograms(passed));
            foreach (var issue in passed.GroupBy(row => row.MovementId).OrderBy(group => group.Key))
            {
                var amount = Amount(issue).Multiply(-1m);
                if (amount.Sign == 0) continue;
                total = total.Add(amount);
                await AddLikeAsync(issue.First(), Place.InProduction, Kilograms(issue).Multiply(-1m), amount, generation.GenerationId, null, null, token);
            }

            if (total.Sign != 0) await PlaceOutputsAsync(passed.Key, generation, total.Multiply(-1m), taken: kilograms.Sign < 0, token);
        }
    }

    /// <summary>
    /// The invoice is cancelled. What went through orders is taken back from where those goods are today; the bought goods' own parts end where they
    /// are, and their average is corrected by the caller.
    /// </summary>
    internal async Task CancelAsync(Guid source, CancellationToken token)
    {
        foreach (var issue in (await EntriesAsync(rows => rows.Where(row => row.SourceEventId == source && row.FromReceipt && row.Place == (int)Place.InProduction && row.GenerationId == null), token))
                     .GroupBy(row => row.MovementId).OrderBy(group => group.Key))
        {
            var amount = Amount(issue);
            if (amount.Sign == 0) continue;
            await AddLikeAsync(issue.First(), Place.InProduction, Kilograms(issue).Multiply(-1m), amount.Multiply(-1m), null, null, null, token);
            await PassOnAsync(source, issue.First().ManufacturingOrderId!.Value, token);
        }

        foreach (var place in (await EntriesAsync(rows => rows.Where(row => row.SourceEventId == source && row.FromReceipt && row.Place != (int)Place.InProduction), token))
                     .GroupBy(row => (row.Place, row.LabelId, row.LocationId, row.CostClass, row.MovementId)).ToArray())
            if (Amount(place) is { Sign: not 0 } amount)
                await AddLikeAsync(place.First(), (Place)place.Key.Place, Kilograms(place).Multiply(-1m), amount.Multiply(-1m), null, null, null, token);
    }

    /// <summary>
    /// Goods came back from a sale or an order with the cost they had left with. The part of a later difference that is theirs follows them, so it is
    /// charged neither to the sale nor to the order any more.
    /// </summary>
    /// <param name="fraction">Of what the sale or the order still held.</param>
    internal async Task FollowReturnAsync(Guid exitMovementId, Guid returnMovementId, Part back, ExactCostRatio fraction, CancellationToken token)
    {
        foreach (var held in (await EntriesAsync(rows => rows.Where(row => row.MovementId == exitMovementId && (row.Place == (int)Place.Sold || row.Place == (int)Place.InProduction)), token))
                     .GroupBy(row => (row.SourceEventId, row.Place)).OrderBy(group => group.Key))
        {
            var (amount, kilograms) = (Amount(held).Multiply(fraction), Kilograms(held).Multiply(fraction));
            if (back.Outside is { } outside)
            {
                if (amount.Sign == 0) continue;
                await AddLikeAsync(held.First(), (Place)held.Key.Place, kilograms.Multiply(-1m), amount.Multiply(-1m), null, null, returnMovementId, token);
                var kept = await KeepOutsideAsync(held.Key.SourceEventId, outside, amount, token);
                await AddLikeAsync(held.First(), kept ? Place.Outside : Place.UnderReview, kilograms, amount, null, null, returnMovementId, token, back);
                continue;
            }

            if (amount.Sign == 0) continue;
            // The goods left the sale or the order with their part, also when no average can take it: then it waits for a review with them.
            var joined = await IntoAverageAsync(held.First().ProductId, back.LocationId, back.CostClass, amount, whole: true, token);
            await AddLikeAsync(held.First(), (Place)held.Key.Place, kilograms.Multiply(-1m), amount.Multiply(-1m), null, null, returnMovementId, token);
            await AddLikeAsync(held.First(), joined is null ? Place.UnderReview : Place.InStock, kilograms, amount, null, joined?.Pool, returnMovementId, token, back);
        }
    }

    /// <param name="Brought">The return, and the cancelled sendings of it that brought its goods back again, each with its kilograms.</param>
    internal sealed record ReturnedGoods(IReadOnlyList<(Guid MovementId, decimal Kilograms)> Brought, DateTimeOffset ReturnedAtUtc, Guid SaleMovementId);

    /// <summary>
    /// Returned goods are sent back to the customer: their part of each later price goes from the stock to their sale again. A price that came
    /// after the return found them in the stock; it is theirs all the same.
    /// </summary>
    /// <param name="leaving">The label that leaves, with its own kilograms.</param>
    internal async Task SendBackAsync(ReturnedGoods returned, Guid movementId, Guid productId, Part leaving, CancellationToken token)
    {
        var cancelled = db.PurchaseInvoiceCostReversals.Select(row => row.SourceEventId);
        var movements = returned.Brought.Select(row => row.MovementId).ToArray();
        var done = new HashSet<Guid>();
        foreach (var step in (await EntriesAsync(rows => rows.Where(row => row.CauseMovementId != null && movements.Contains(row.CauseMovementId.Value) && !cancelled.Contains(row.SourceEventId)), token))
                     .GroupBy(row => (row.SourceEventId, row.CauseMovementId)).OrderBy(group => group.Key.SourceEventId).ThenBy(group => Array.IndexOf(movements, group.Key.CauseMovementId!.Value)))
        {
            // Each movement brought the same part per kilogram; one of them is enough.
            if (!done.Add(step.Key.SourceEventId)) continue;
            var fraction = leaving.Kilograms.Divide(returned.Brought.Single(row => row.MovementId == step.Key.CauseMovementId).Kilograms);
            foreach (var (from, stock) in step.Zip(step.Skip(1)).Where(pair => pair.Second.Place is (int)Place.InStock or (int)Place.UnderReview))
            {
                var (amount, kilograms) = (Amount([stock]).Multiply(fraction), Kilograms([stock]).Multiply(fraction));
                PoolStep? pool = null;
                if (stock.Place == (int)Place.InStock)
                {
                    if (await IntoAverageAsync(stock.ProductId, stock.LocationId!.Value, stock.CostClass, amount.Multiply(-1m), whole: true, token) is not { } joined) continue;
                    pool = joined.Pool;
                }

                await AddLikeAsync(from, (Place)from.Place, kilograms, amount, null, null, movementId, token);
                await AddLikeAsync(stock, (Place)stock.Place, kilograms.Multiply(-1m), amount.Multiply(-1m), null, pool, movementId, token);
            }
        }

        var found = await db.LateDifferenceEntries.AsNoTracking().Where(row => row.ProductId == productId && row.CauseMovementId == null && row.Place == (int)Place.InStock
            && row.RecordedAtUtc > returned.ReturnedAtUtc && !cancelled.Contains(row.SourceEventId)).ToListAsync(token);
        foreach (var goods in found.Where(row => !done.Contains(row.SourceEventId)).GroupBy(row => (row.SourceEventId, row.LabelId)).OrderBy(group => group.Key.SourceEventId).ThenBy(group => group.Key.LabelId))
        {
            var (whole, weight) = (Amount(goods), Kilograms(goods));
            if (whole.Sign == 0 || weight.Sign <= 0) continue;
            var lineage = await InventoryCostLineageReader.ReadAsync(db, company.CompanyId, productId, goods.Key.LabelId, token);
            if (lineage.Outcome != InventoryCostLineageOutcome.Value
                || lineage.Labels.SingleOrDefault(label => label.LabelId == leaving.LabelId) is not { RootShare.Sign: > 0 } part) continue;
            var kilograms = part.RootShare.Multiply(leaving.Kilograms);
            var amount = whole.Multiply(kilograms).Divide(weight);
            if (await IntoAverageAsync(productId, leaving.LocationId, leaving.CostClass, amount.Multiply(-1m), whole: true, token) is not { } joined) continue;
            var sold = leaving with { Place = Place.Sold, Kilograms = kilograms, MovementId = returned.SaleMovementId };
            await AddAsync(goods.Key.SourceEventId, Place.Sold, goods.First().FromReceipt, productId, sold, amount, null, token, movementId);
            await AddAsync(goods.Key.SourceEventId, Place.InStock, goods.First().FromReceipt, productId, leaving with { Kilograms = kilograms.Multiply(-1m) },
                amount.Multiply(-1m), joined.Pool, token, movementId);
        }
    }

    /// <summary>One message per invoice for everything this command placed. Call it last.</summary>
    internal async Task AnnounceAsync(CancellationToken token)
    {
        var now = clock.GetUtcNow();
        foreach (var entries in written.GroupBy(row => row.SourceEventId))
        {
            var invoice = await db.PurchaseInvoiceCostApplications.AsNoTracking().Where(row => row.SourceEventId == entries.Key).Select(row => (Guid?)row.InvoiceId).SingleOrDefaultAsync(token)
                ?? db.PurchaseInvoiceCostApplications.Local.Single(row => row.SourceEventId == entries.Key).InvoiceId;
            var revision = await db.OutboxMessages.CountAsync(row => row.EventType == InventoryLateDifferenceOutboxV1.EventType && row.AggregateId == entries.Key, token)
                + db.OutboxMessages.Local.Count(row => row.EventType == InventoryLateDifferenceOutboxV1.EventType && row.AggregateId == entries.Key
                    && db.Entry(row).State == EntityState.Added) + 1L;
            var id = Guid.NewGuid();
            db.OutboxMessages.Add(new InventoryOutboxRow
            {
                Id = id, CompanyId = company.CompanyId, EventType = InventoryLateDifferenceOutboxV1.EventType, SchemaVersion = InventoryLateDifferenceOutboxV1.SchemaVersion,
                SourceOperation = InventoryLateDifferenceOutboxV1.SourceOperation, AggregateType = InventoryLateDifferenceOutboxV1.AggregateType, AggregateId = entries.Key,
                AggregateVersion = revision, Sequence = revision,
                PayloadJson = JsonSerializer.Serialize(new InventoryLateDifferencePlacedV1(id, company.CompanyId, entries.Key, invoice, revision,
                    [.. entries.OrderBy(row => row.Number).Select(View)], now, actor, correlationId), Json),
                OccurredAtUtc = now, RecordedAtUtc = now, CorrelationId = correlationId, CausationId = causationId,
            });
        }

        written.Clear();
    }

    internal static InventoryLateDifferenceEntryV1 View(LateDifferenceEntryRow row) => new(row.Number, (Place)row.Place, row.FromReceipt, row.ProductId, row.LabelId, row.LocationId,
        InventoryCostClasses.NameOf(row.CostClass), row.MovementId, row.ManufacturingOrderId, Read(row.QuantityKgRatioJson), Read(row.AmountRatioJson), row.CauseMovementId);

    /// <summary>What the averages got by these entries themselves.</summary>
    internal static ExactCostRatio PoolEffect(IEnumerable<LateDifferenceEntryRow> rows) =>
        LateDifferenceParts.Sum(rows.Where(row => row.PoolEffectRatioJson is not null).Select(row => Read(row.PoolEffectRatioJson!).Value()));

    internal static ExactCostRatio Amount(IEnumerable<LateDifferenceEntryRow> rows) => LateDifferenceParts.Sum(rows.Select(row => Read(row.AmountRatioJson).Value()));

    private static ExactCostRatio Kilograms(IEnumerable<LateDifferenceEntryRow> rows) => LateDifferenceParts.Sum(rows.Select(row => Read(row.QuantityKgRatioJson).Value()));

    private async Task PassOnAsync(Guid source, Guid orderId, CancellationToken token)
    {
        if (await RecognizedAsync(orderId, token) is not { } generation) return;
        var (total, kilograms) = (ExactCostRatio.Of(0m), ExactCostRatio.Of(0m));
        foreach (var issue in (await EntriesAsync(rows => rows.Where(row => row.SourceEventId == source && row.ManufacturingOrderId == orderId && row.Place == (int)Place.InProduction), token))
                     .GroupBy(row => row.MovementId).OrderBy(group => group.Key).ToArray())
        {
            var amount = Amount(issue);
            if (amount.Sign == 0) continue;
            (total, kilograms) = (total.Add(amount), kilograms.Add(Kilograms(issue)));
            await AddLikeAsync(issue.First(), Place.InProduction, Kilograms(issue).Multiply(-1m), amount.Multiply(-1m), generation.GenerationId, null, null, token);
        }

        if (total.Sign != 0) await PlaceOutputsAsync(source, generation, total, taken: kilograms.Sign < 0, token);
    }

    /// <summary>The goods share it in the proportion they shared the cost of the material. Scrap keeps its own price.</summary>
    /// <param name="taken">What the goods had got is taken back from them, with its kilograms.</param>
    private async Task PlaceOutputsAsync(Guid source, InventoryManufacturingCostGenerationResultV1 generation, ExactCostRatio total, bool taken, CancellationToken token)
    {
        var classes = await InventoryProductionCostEvents.OutputClassesAsync(db, [.. generation.Outputs.Select(output => output.OutputId)], token);
        var goods = generation.Outputs.Where(output => output is { OriginalTlAmount: > 0m, NetQuantityKg: > 0m }
            && classes.GetValueOrDefault(output.OutputId) != InventoryManufacturingOutputClassificationV2.Scrap).OrderBy(output => output.LabelId).ToArray();
        if (goods.Length == 0)
        {
            var label = generation.Outputs[0].LabelId;
            await AddReviewAsync(source, await ProductAsync(label, token), label, ExactCostRatio.Of(0m), total, token);
            return;
        }

        var weights = goods.Select(output => ExactCostRatio.Of(output.OriginalTlAmount!.Value)).ToArray();
        var shares = LateInvoiceDifferenceSharesCalculator.Split(total, LateDifferenceParts.Sum(weights), weights);
        for (var index = 0; index < goods.Length; index++) await PlaceGoodsAsync(source, goods[index], shares[index], taken, token);
    }

    private async Task PlaceGoodsAsync(Guid source, InventoryManufacturingCostGenerationOutputResultV1 output, ExactCostRatio amount, bool taken, CancellationToken token)
    {
        if (amount.Sign == 0) return;
        var productId = await ProductAsync(output.LabelId, token);
        var kilograms = ExactCostRatio.Of(taken ? -output.NetQuantityKg : output.NetQuantityKg);
        IReadOnlyList<Part> parts;
        try
        {
            var entry = await db.MovementLines.AsNoTracking().SingleAsync(line => line.MovementId == output.ReceiptMovementId && line.LabelId == output.LabelId, token);
            parts = await where.OfAsync(productId, output.LabelId, entry.LocationId, output.NetQuantityKg, token);
        }
        catch (LateDifferenceParts.NotTraceableException)
        {
            await AddReviewAsync(source, productId, output.LabelId, kilograms, amount, token);
            return;
        }

        var shares = LateInvoiceDifferenceSharesCalculator.Split(amount, ExactCostRatio.Of(output.OriginalTlAmount!.Value), [.. parts.Select(part => part.Kilograms)]);
        for (var index = 0; index < parts.Count; index++)
        {
            var (part, share) = (parts[index], shares[index]);
            if (share.Sign == 0) continue;
            if (taken) part = part with { Kilograms = part.Kilograms.Multiply(-1m) };
            switch (part.Place)
            {
                case Place.InStock:
                    if (await IntoAverageAsync(productId, part.LocationId, part.CostClass, share, whole: false, token) is not { } joined)
                    {
                        await AddReviewAsync(source, productId, output.LabelId, part.Kilograms, share, token);
                        continue;
                    }

                    if (joined.Taken.Sign != 0) await AddAsync(source, Place.InStock, false, productId, part, joined.Taken, joined.Pool, token);
                    if (joined.Left.Sign != 0) await AddAsync(source, Place.Sold, false, productId, part, joined.Left, null, token);
                    break;
                case Place.Outside when await KeepOutsideAsync(source, part.Outside!, share, token):
                    await AddAsync(source, Place.Outside, false, productId, part, share, null, token);
                    break;
                case Place.Outside:
                    await AddReviewAsync(source, productId, part.LabelId, part.Kilograms, share, token);
                    break;
                default:
                    await AddAsync(source, part.Place, false, productId, part, share, null, token);
                    if (part.Place == Place.InProduction) await PassOnAsync(source, part.OrderId!.Value, token);
                    break;
            }
        }
    }

    /// <summary>False when the label keeps a part of this invoice already: two parts on one label cannot be told apart when goods come back.</summary>
    private async Task<bool> KeepOutsideAsync(Guid source, LateDifferenceParts.OutsideLabel label, ExactCostRatio amount, CancellationToken token)
    {
        // A cancelled invoice's shares are nothing any more; there is nothing to write for taking one back.
        if (await db.PurchaseInvoiceCostReversals.AnyAsync(row => row.SourceEventId == source, token)
            || db.PurchaseInvoiceCostReversals.Local.Any(row => row.SourceEventId == source)) return true;
        if (await db.OutsideInvoiceShares.AnyAsync(row => row.SourceEventId == source && row.LabelId == label.LabelId, token)
            || db.OutsideInvoiceShares.Local.Any(row => row.SourceEventId == source && row.LabelId == label.LabelId)
            || label.UnitCost.Sign > 0 && label.UnitCost.Multiply(label.QuantityKg).Add(amount).Sign < 0) return false;
        db.OutsideInvoiceShares.Add(new OutsideInvoiceShareRow
        {
            CompanyId = company.CompanyId, SourceEventId = source, LabelId = label.LabelId, QuantityKg = label.QuantityKg,
            AmountRatioJson = OutsideInvoiceShareReader.Write(amount), RecordedAtUtc = clock.GetUtcNow(),
        });
        return true;
    }

    /// <summary>Null when that average cannot take it; with <paramref name="whole"/> also when it could take only a part.</summary>
    private async Task<(ExactCostRatio Taken, ExactCostRatio Left, PoolStep Pool)?> IntoAverageAsync(Guid productId, Guid locationId, int costClass, ExactCostRatio amount, bool whole,
        CancellationToken token)
    {
        var pool = await InventoryStore.ReadCostPoolAsync(db, company, locationId, productId, Tl, costClass, token);
        if (pool.ExactPosition is not { QuantityKg.Sign: > 0 } position) return null;
        var applied = AverageCostLateInvoiceDifferenceCalculator.ApplyExact(position, amount);
        if (whole && applied.UnabsorbedDifference.Sign != 0 || applied.Position.AverageCostPerKg >= 100_000_000_000_000m) return null;
        if (applied.AbsorbedDifference.Sign == 0) return (applied.AbsorbedDifference, applied.UnabsorbedDifference, new(Math.Max(1, pool.Version), applied.AbsorbedDifference));
        return (applied.AbsorbedDifference, applied.UnabsorbedDifference,
            new(await InventoryStore.WriteCostPoolAsync(db, company, clock, locationId, productId, Tl, pool, applied.Position, token),
                applied.Position.Value.Subtract(position.Value)));
    }

    private async Task<InventoryManufacturingCostGenerationResultV1?> RecognizedAsync(Guid orderId, CancellationToken token)
    {
        const int recognized = (int)InventoryManufacturingCostGenerationStateV1.Recognized;
        var row = db.ManufacturingCostGenerations.Local.SingleOrDefault(row => row.ManufacturingOrderId == orderId && row.State == recognized)
            ?? await db.ManufacturingCostGenerations.SingleOrDefaultAsync(row => row.ManufacturingOrderId == orderId && row.State == recognized, token);
        return row is null ? null : JsonSerializer.Deserialize<InventoryManufacturingCostGenerationResultV1>(row.LastResultJson, Json)
            ?? throw new InvalidOperationException("late_difference_generation_unreadable");
    }

    private async Task<IReadOnlyList<LateDifferenceEntryRow>> EntriesAsync(Func<IQueryable<LateDifferenceEntryRow>, IQueryable<LateDifferenceEntryRow>> which, CancellationToken token)
    {
        var stored = await which(db.LateDifferenceEntries.AsNoTracking()).ToListAsync(token);
        return [.. stored.Concat(which(Unsaved().AsQueryable())).OrderBy(row => row.SourceEventId).ThenBy(row => row.Number)];
    }

    /// <summary>What this save placed already, by another movement of the same command too.</summary>
    private LateDifferenceEntryRow[] Unsaved() => [.. db.LateDifferenceEntries.Local.Where(row => db.Entry(row).State == EntityState.Added)];

    private Task AddAsync(Guid source, Place place, bool fromReceipt, Guid productId, Part part, ExactCostRatio amount, PoolStep? pool, CancellationToken token, Guid? cause = null) =>
        WriteAsync(new LateDifferenceEntryRow
        {
            SourceEventId = source, Place = (int)place, FromReceipt = fromReceipt, ProductId = productId, LabelId = part.LabelId, LocationId = part.LocationId,
            CostClass = part.CostClass, MovementId = part.MovementId, ManufacturingOrderId = part.OrderId, CauseMovementId = cause, PoolVersion = pool?.Version, PoolEffectRatioJson = pool?.Effect is { } effect ? Write(effect) : null,
            QuantityKgRatioJson = Write(part.Kilograms), AmountRatioJson = Write(amount),
        }, token);

    internal Task AddReviewAsync(Guid source, Guid productId, Guid labelId, ExactCostRatio kilograms, ExactCostRatio amount, CancellationToken token, bool fromReceipt = false) =>
        WriteAsync(new LateDifferenceEntryRow
        {
            SourceEventId = source, Place = (int)Place.UnderReview, FromReceipt = fromReceipt, ProductId = productId, LabelId = labelId,
            QuantityKgRatioJson = Write(kilograms), AmountRatioJson = Write(amount),
        }, token);

    private Task AddLikeAsync(LateDifferenceEntryRow row, Place place, ExactCostRatio kilograms, ExactCostRatio amount, Guid? generationId, PoolStep? pool, Guid? cause,
        CancellationToken token, Part? at = null) =>
        WriteAsync(new LateDifferenceEntryRow
        {
            SourceEventId = row.SourceEventId, Place = (int)place, FromReceipt = row.FromReceipt, ProductId = row.ProductId, LabelId = at?.LabelId ?? row.LabelId,
            LocationId = at?.LocationId ?? row.LocationId, CostClass = at?.CostClass ?? row.CostClass, MovementId = at is null ? row.MovementId : null,
            ManufacturingOrderId = at is null ? row.ManufacturingOrderId : null, GenerationId = generationId, CauseMovementId = cause, PoolVersion = pool?.Version, PoolEffectRatioJson = pool?.Effect is { } effect ? Write(effect) : null,
            QuantityKgRatioJson = Write(kilograms), AmountRatioJson = Write(amount),
        }, token);

    private async Task WriteAsync(LateDifferenceEntryRow row, CancellationToken token)
    {
        row.CompanyId = company.CompanyId;
        row.Number = Math.Max(await db.LateDifferenceEntries.Where(entry => entry.SourceEventId == row.SourceEventId).MaxAsync(entry => (int?)entry.Number, token) ?? 0,
            Unsaved().Where(entry => entry.SourceEventId == row.SourceEventId).Select(entry => entry.Number).DefaultIfEmpty().Max()) + 1;
        row.RecordedAtUtc = clock.GetUtcNow();
        row.CorrelationId = correlationId;
        db.LateDifferenceEntries.Add(row);
        written.Add(row);
    }

    private Task<Guid> ProductAsync(Guid labelId, CancellationToken token) =>
        db.Labels.AsNoTracking().Where(label => label.Id == labelId).Select(label => label.ProductId).SingleAsync(token);

    private static string Write(ExactCostRatio value) => JsonSerializer.Serialize(InventoryExactCostRatioV1.From(value), Json);
    private static InventoryExactCostRatioV1 Read(string json) => JsonSerializer.Deserialize<InventoryExactCostRatioV1>(json, Json)
        ?? throw new InvalidOperationException("late_difference_entry_unreadable");
}
