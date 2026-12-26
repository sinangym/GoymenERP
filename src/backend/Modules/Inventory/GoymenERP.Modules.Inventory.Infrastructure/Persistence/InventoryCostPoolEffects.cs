using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// Every change the lira pools got, from the records that already keep it: movements, late costs, invoices, invoice cancellations, production
/// closings and opening costs. Added up they are the pool itself; a pool they do not add up to is one a reader must not trust.
/// </summary>
internal static class InventoryCostPoolEffects
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Guid Tl = SettingsCurrencyIdentitiesV1.TurkishLira;

    internal enum Source
    {
        Movement, LateCost, Invoice, InvoiceCancelled, Production, Opening, CostClass, LateDifference,
    }

    /// <param name="SourceId">The movement, or the record the change came from.</param>
    /// <param name="Own">A movement's value at its own cost, before the average was rounded; otherwise the same as <paramref name="Tl"/>.</param>
    /// <param name="Entries">The entries an invoice or a production closing priced.</param>
    internal sealed record Effect(Guid ProductId, Guid LocationId, int CostClass, DateTimeOffset RecordedAtUtc, ExactCostRatio Tl, ExactCostRatio Kg,
        Source From, Guid SourceId, ExactCostRatio Own, IReadOnlyCollection<Guid> Entries);

    internal static async Task<IReadOnlyList<Effect>> ReadAsync(InventoryDbContext context, CancellationToken token)
    {
        var effects = new List<Effect>();
        var places = from movement in context.MovementLines.AsNoTracking()
                     select new { movement.MovementId, movement.LineNumber, movement.ProductId, movement.LocationId };
        foreach (var row in await (from stamp in context.MovementCostStamps.AsNoTracking()
                     where stamp.CurrencyId == Tl && stamp.PoolEffectJson != null
                     join place in places on new { stamp.MovementId, stamp.LineNumber } equals new { place.MovementId, place.LineNumber }
                     select new { place.ProductId, place.LocationId, stamp.CostClass, stamp.RecordedAtUtc, stamp.MovementId, Effect = stamp.PoolEffectJson! }).ToListAsync(token))
        {
            var (value, kilograms) = InventoryStore.PoolEffectOf(row.Effect);
            effects.Add(new(row.ProductId, row.LocationId, row.CostClass, row.RecordedAtUtc, value, kilograms, Source.Movement, row.MovementId,
                InventoryStore.PoolEffectOwnValueOf(row.Effect), []));
        }

        // A completed exit gives back to, or takes from, the pool of its goods: the one it left, unless they changed their class since.
        var stamps = context.MovementCostStamps.AsNoTracking().Where(stamp => stamp.CurrencyId == Tl && stamp.LineNumber == 1);
        var completions = await (from completion in context.ShipmentCostCompletions.AsNoTracking()
            join place in places on new { completion.MovementId, LineNumber = 1 } equals new { place.MovementId, place.LineNumber }
            join stamp in stamps on completion.MovementId equals stamp.MovementId
            select new { place.ProductId, place.LocationId, stamp.CostClass, completion.MovementId, At = completion.CompletedAtUtc, Result = completion.ResultJson }).ToListAsync(token);
        completions.AddRange(await (from correction in context.ShipmentCostCorrections.AsNoTracking()
            where correction.ResultJson != null
            join place in places on new { correction.MovementId, LineNumber = 1 } equals new { place.MovementId, place.LineNumber }
            join stamp in stamps on correction.MovementId equals stamp.MovementId
            select new { place.ProductId, place.LocationId, stamp.CostClass, correction.MovementId, At = correction.RecordedAtUtc, Result = correction.ResultJson! }).ToListAsync(token));
        effects.AddRange(completions.Select(row => (Row: row, Stored: StoredShipmentCostCompletion.Read(row.Result, Json))).Select(item => Other(item.Row.ProductId,
            item.Row.LocationId, item.Stored.CostClass ?? item.Row.CostClass, item.Row.At, item.Stored.RecordedPoolValueEffect.Value(), Zero, Source.LateCost, item.Row.MovementId)));

        foreach (var row in await context.PurchaseInvoiceCostApplications.AsNoTracking().Select(row => new { row.SourceEventId, row.RecordedAtUtc, row.ResultJson }).ToListAsync(token))
        {
            var applied = Read<InventoryPurchaseInvoiceCostApplicationResultV1>(row.ResultJson);
            effects.AddRange((applied.Positions ?? []).Select(position => Other(position.ProductId, position.LocationId, InventoryCostClasses.Of(position.CostClass), row.RecordedAtUtc,
                position.RecordedPoolValueEffect.Value(), Zero, Source.Invoice, row.SourceEventId, [.. applied.Receipts.Where(receipt => receipt.ProductId == position.ProductId
                    && receipt.LocationId == position.LocationId && receipt.CostClass == position.CostClass).Select(receipt => receipt.MovementId)])));
            effects.AddRange((applied.InitialRecognitions ?? []).SelectMany(line => line.Positions.Where(position => position.IncludedInCompanyPool)
                .Select(position => Other(line.ProductId, position.LocationId, InventoryCostClasses.Of(position.CostClass), row.RecordedAtUtc, position.RecordedPoolValueEffect.Value(),
                    position.InvoicedQuantityKg.Value(), Source.Invoice, row.SourceEventId, [.. line.Receipts.Select(receipt => receipt.ReceiptMovementId)]))));
        }

        foreach (var row in await context.PurchaseInvoiceCostReversals.AsNoTracking().Select(row => new { row.SourceEventId, row.RecordedAtUtc, row.ResultJson }).ToListAsync(token))
            effects.AddRange(Read<InventoryPurchaseInvoiceCancellationResultV1>(row.ResultJson).Positions.Select(position => Other(position.ProductId,
                position.LocationId, InventoryCostClasses.Of(position.CostClass), row.RecordedAtUtc, position.PoolValueEffect.Value(),
                // A cancelled first cost empties the pool: its kilograms are its value at the average it had.
                position.AverageCostPerKgAfter == 0m && position.AverageCostPerKgBefore > 0m
                    ? position.PoolValueEffect.Value().Divide(position.AverageCostPerKgBefore) : Zero, Source.InvoiceCancelled, row.SourceEventId)));

        foreach (var row in await context.ManufacturingCostGenerationHistory.AsNoTracking().Select(row => new { row.GenerationId, row.RecordedAtUtc, row.ResultJson }).ToListAsync(token))
            effects.AddRange(Read<InventoryManufacturingCostGenerationResultV1>(row.ResultJson).Outputs.SelectMany(output => (output.PoolEffects ?? [])
                .Where(effect => effect.CurrencyId == Tl).Select(effect => Other(effect.ProductId, effect.LocationId, InventoryCostClasses.Of(effect.CostClass), row.RecordedAtUtc,
                    InventoryExactCostRatioV1.Resolve(effect.RecordedPoolValueEffect, effect.RecordedPoolValueEffectRatio),
                    InventoryExactCostRatioV1.Resolve(effect.AfterQuantityKg, effect.AfterQuantityKgRatio)
                        .Subtract(InventoryExactCostRatioV1.Resolve(effect.BeforeQuantityKg, effect.BeforeQuantityKgRatio)), Source.Production, row.GenerationId,
                    [output.ReceiptMovementId]))));

        effects.AddRange((await (from opening in context.OpeningCosts.AsNoTracking()
                join decision in context.OpeningCostDecisions.AsNoTracking() on opening.Id equals decision.OpeningCostId
                where decision.Decision == 1 && decision.CostedStockKg != null
                select new { opening.Id, opening.ProductId, opening.LocationId, opening.CostClass, decision.DecidedAtUtc, Kg = decision.CostedStockKg!.Value, opening.UnitCostPerKg }).ToListAsync(token))
            .Select(row => Other(row.ProductId, row.LocationId, row.CostClass, row.DecidedAtUtc, ExactCostRatio.Of(row.UnitCostPerKg).Multiply(row.Kg), ExactCostRatio.Of(row.Kg),
                Source.Opening, row.Id)));

        foreach (var row in await context.StockCostClassChanges.AsNoTracking().ToListAsync(token))
            foreach (var move in Read<StoredStockCostClassMove[]>(row.MovesJson).Where(move => move.CurrencyId == Tl))
            {
                effects.Add(Other(row.ProductId, row.LocationId, row.FromClass, row.RecordedAtUtc, move.ValueOut.Value(), move.Kilograms.Value().Multiply(-1m), Source.CostClass, row.Id));
                effects.Add(Other(row.ProductId, row.LocationId, row.ToClass, row.RecordedAtUtc, move.ValueIn.Value(), move.Kilograms.Value(), Source.CostClass, row.Id));
            }

        // ALS-D176: later purchase prices that reached the average with goods an order made, or with goods that came back.
        effects.AddRange((await context.LateDifferenceEntries.AsNoTracking().Where(row => row.PoolEffectRatioJson != null).ToListAsync(token))
            .Select(row => Other(row.ProductId, row.LocationId!.Value, row.CostClass, row.RecordedAtUtc, Read<InventoryExactCostRatioV1>(row.PoolEffectRatioJson!).Value(), Zero,
                Source.LateDifference, row.SourceEventId)));

        return effects;

        static Effect Other(Guid product, Guid location, int costClass, DateTimeOffset at, ExactCostRatio value, ExactCostRatio kilograms, Source from, Guid sourceId,
            IReadOnlyCollection<Guid>? entries = null) => new(product, location, costClass, at, value, kilograms, from, sourceId, value, entries ?? []);
    }

    /// <summary>The lira pools as they stand; null for one that cannot be read.</summary>
    internal static async Task<IReadOnlyDictionary<(Guid ProductId, Guid LocationId, int CostClass), ExactAverageCostPool?>> CurrentAsync(InventoryDbContext context,
        CancellationToken token)
    {
        var pools = (await context.AverageCostLedger.AsNoTracking().ToListAsync(token)).ToDictionary(row => (row.ProductId, row.LocationId, row.CostClass), row =>
            row.Status == (int)AverageCostStatus.Known && row.QuantityKg is { } kilograms && row.AverageCostPerKg is { } average
                ? new ExactAverageCostPool(ExactCostRatio.Of(kilograms), average) : null);
        foreach (var row in await context.ExactCostPools.AsNoTracking().Where(row => row.CurrencyId == Tl && row.QuantityKind == 1).ToListAsync(token))
            pools[(row.ProductId, row.LocationId, row.CostClass)] = row.Status == (int)AverageCostStatus.Known && row.QuantityRatioJson is { } ratio && row.AverageCostPerKg is { } average
                ? new ExactAverageCostPool(Read<InventoryExactCostRatioV1>(ratio).Value(), average) : null;
        return pools;
    }

    internal static ExactCostRatio Zero { get; } = ExactCostRatio.Of(0m);

    private static T Read<T>(string json) where T : class =>
        JsonSerializer.Deserialize<T>(json, Json) ?? throw new InvalidOperationException("inventory_cost_pool_effect_unreadable");
}
