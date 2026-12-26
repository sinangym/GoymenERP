using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>Adds up the material events of the orders without a cost in force; values nothing again.</summary>
public sealed class InventoryOpenProductionReadPort(InventoryDbContext context, ICompanyContext company, TimeProvider clock)
    : IInventoryOpenProductionReadPortV1
{
    private const int Batch = 1000;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] SourceKinds = [InventoryManufacturingRealizationContractV1.InputIssueSourceKind,
        InventoryManufacturingRealizationContractV1.InputReturnSourceKind, InventoryManufacturingRealizationContractV1.OutputSourceKind];

    public async Task<InventoryOpenProductionAnswerV1> ReadAsync(Guid companyId, DateOnly day, CancellationToken cancellationToken = default)
    {
        var unreadable = new InventoryOpenProductionAnswerV1(InventoryDayReadOutcomeV1.Unreadable, day, null);
        if (companyId == Guid.Empty || !company.IsResolved || company.CompanyId != companyId) return unreadable;
        try
        {
            return day <= InventoryBusinessDays.DayOf(clock.GetUtcNow())
                && await ReadCoreAsync(InventoryBusinessDays.EndOf(day), cancellationToken) is { } orders
                    ? new(InventoryDayReadOutcomeV1.Available, day, orders) : unreadable;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return unreadable;
        }
    }

    private async Task<IReadOnlyList<InventoryOpenProductionOrderV1>?> ReadCoreAsync(DateTimeOffset end, CancellationToken token)
    {
        var settled = await SettledOrdersAsync(end, token);
        var recognized = (int)InventoryManufacturingCostGenerationStateV1.Recognized;
        var moves = (await (from movement in context.Movements.AsNoTracking()
                where SourceKinds.Contains(movement.SourceKind) && movement.RecordedAtUtc < end
                    // Settled long ago and untouched since: the usual order, left in the database.
                    && !context.ManufacturingCostGenerations.Any(row => row.ManufacturingOrderId == movement.SourceId
                        && row.State == recognized && row.UpdatedAtUtc < end)
                join line in context.MovementLines.AsNoTracking() on movement.Id equals line.MovementId
                select new Move(movement.Id, movement.SourceId, movement.SourceKind, line.ProductId, line.LocationId, line.OwnerKind, line.OwnerId,
                    line.QuantityKg)).ToListAsync(token))
            .Where(move => !settled.Contains(move.OrderId)).ToList();
        var materials = moves.Where(move => move.SourceKind != InventoryManufacturingRealizationContractV1.OutputSourceKind).ToArray();
        var events = await LastAsync<InventoryProductionMaterialRecordedV1>(InventoryProductionCostOutboxV1.MaterialRecordedEventType,
            [.. materials.Select(move => move.MovementId)], end, token);
        // A material movement always has its event; without it its lira would silently be missing.
        if (events.Count != materials.Length) return null;
        var places = events.Values.Where(item => item.Direction == ProductionMaterialDirectionV1.Issue).ToDictionary(item => item.MovementId, item => item.LocationId);
        return [.. moves.GroupBy(move => move.OrderId).OrderBy(order => order.Key).Select(order => new InventoryOpenProductionOrderV1(order.Key, null,
            [.. order.Where(move => events.ContainsKey(move.MovementId)).Select(move => events[move.MovementId])
                .GroupBy(item => (item.ProductId, LocationId: item.SourceMovementId is { } issue && places.TryGetValue(issue, out var place) ? place : item.LocationId,
                    item.OwnerKind, item.OwnerId))
                .OrderBy(group => group.Key.ProductId).ThenBy(group => group.Key.LocationId).ThenBy(group => group.Key.OwnerId)
                .Select(group => Material(group.Key.ProductId, group.Key.LocationId, group.Key.OwnerKind, group.Key.OwnerId, [.. group]))],
            [.. order.Where(move => move.SourceKind == InventoryManufacturingRealizationContractV1.OutputSourceKind)
                .GroupBy(move => (move.ProductId, move.LocationId, move.OwnerKind, move.OwnerId))
                .OrderBy(group => group.Key.ProductId).ThenBy(group => group.Key.LocationId).ThenBy(group => group.Key.OwnerId)
                .Select(group => new InventoryOpenProductionOutputV1(group.Key.ProductId, group.Key.LocationId, ((StockPartyKind)group.Key.OwnerKind).ToString(),
                    group.Key.OwnerId, group.Sum(move => move.QuantityKg)))]))];
    }

    private static InventoryOpenProductionMaterialV1 Material(Guid product, Guid location, string ownerKind, Guid ownerId,
        IReadOnlyList<InventoryProductionMaterialRecordedV1> items)
    {
        var issues = items.Where(item => item.Direction == ProductionMaterialDirectionV1.Issue).ToArray();
        var returns = items.Where(item => item.Direction == ProductionMaterialDirectionV1.Return).ToArray();
        var (issued, returned) = (issues.Sum(Kg), returns.Sum(Kg));
        if (items.Any(item => item.TlStatus == ProductionMaterialTlStatusV1.NotOurs))
            return new(product, location, ownerKind, ownerId, issued, null, returned, null, issued - returned, null, null, 0m);
        var known = issues.Sum(Tl) - returns.Sum(Tl);
        var waiting = Waiting(issues).Sum(Kg) - Waiting(returns).Sum(Kg);
        var complete = Waiting(items).Length == 0;
        return new(product, location, ownerKind, ownerId, issued, Waiting(issues).Length == 0 ? issues.Sum(Tl) : null, returned,
            Waiting(returns).Length == 0 ? returns.Sum(Tl) : null, issued - returned, complete || waiting == 0m ? known : null, known, waiting);

        static InventoryProductionMaterialRecordedV1[] Waiting(IEnumerable<InventoryProductionMaterialRecordedV1> from) =>
            [.. from.Where(item => item.TlStatus == ProductionMaterialTlStatusV1.Waiting)];
        static decimal Kg(InventoryProductionMaterialRecordedV1 item) => Number(item.QuantityKg);
        static decimal Tl(InventoryProductionMaterialRecordedV1 item) => item.TlAmountRounded is { } amount ? Number(amount) : 0m;
        static decimal Number(string text) => decimal.Parse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
    }

    /// <summary>Orders whose closing had a cost at that moment although it changed afterwards, for example because it was opened again.</summary>
    private async Task<HashSet<Guid>> SettledOrdersAsync(DateTimeOffset end, CancellationToken token)
    {
        var changed = await context.ManufacturingCostGenerations.AsNoTracking().Where(row => row.UpdatedAtUtc >= end && row.CreatedAtUtc < end)
            .Select(row => row.Id).ToListAsync(token);
        var closings = await LastAsync<InventoryProductionOutputCostRecordedV1>(InventoryProductionCostOutboxV1.OutputCostRecordedEventType, changed, end, token);
        return [.. closings.Values.Where(closing => closing.State == ProductionOutputCostStateV1.Recognized).Select(closing => closing.OrderId)];
    }

    /// <summary>The highest revision of each record that had been written by then.</summary>
    private async Task<Dictionary<Guid, T>> LastAsync<T>(string eventType, IReadOnlyCollection<Guid> ids, DateTimeOffset end, CancellationToken token)
        where T : class
    {
        var result = new Dictionary<Guid, T>();
        foreach (var batch in ids.Chunk(Batch))
        {
            var written = context.OutboxMessages.AsNoTracking().Where(row => row.EventType == eventType && row.RecordedAtUtc < end);
            var last = await written.Where(row => batch.Contains(row.AggregateId)
                    && !written.Any(later => later.AggregateId == row.AggregateId && later.AggregateVersion > row.AggregateVersion))
                .Select(row => new { row.AggregateId, row.PayloadJson }).ToListAsync(token);
            foreach (var row in last)
                result.Add(row.AggregateId, JsonSerializer.Deserialize<T>(row.PayloadJson, Json)
                    ?? throw new InvalidOperationException("inventory_production_event_unreadable"));
        }

        return result;
    }

    private sealed record Move(Guid MovementId, Guid OrderId, string SourceKind, Guid ProductId, Guid LocationId, int OwnerKind, Guid OwnerId, decimal QuantityKg);
}
