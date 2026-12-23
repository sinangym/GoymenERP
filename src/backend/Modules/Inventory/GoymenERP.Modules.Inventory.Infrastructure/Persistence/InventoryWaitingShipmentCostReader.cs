using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>Reads the shipments without a cost; the caller owns the authority.</summary>
internal sealed class InventoryWaitingShipmentCostReader(InventoryDbContext db)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Null when <paramref name="after"/> names no shipment movement of the company.</summary>
    public async Task<InventoryWaitingShipmentCostPageV1?> ReadAsync(Guid companyId, Guid? after, int pageSize, CancellationToken token)
    {
        // From the stamps and not from the bases, so a shipment older than the bases does not go unnoticed.
        var waiting = from stamp in db.MovementCostStamps.AsNoTracking()
                      join movement in db.Movements.AsNoTracking() on stamp.MovementId equals movement.Id
                      join line in db.MovementLines.AsNoTracking()
                          on new { stamp.MovementId, stamp.LineNumber } equals new { line.MovementId, line.LineNumber }
                      where stamp.CompanyId == companyId && movement.CompanyId == companyId && line.CompanyId == companyId
                          && stamp.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira
                          && stamp.Status != (int)InventoryMovementCostStampStatusV1.Known
                          && stamp.Reason != InventoryStore.StockOutsideCompanyCostPool
                          && movement.Kind == (int)StockMovementKind.Issue && movement.SourceKind == StockMovementSourceKinds.DefiniteShipment
                          && !db.Movements.Any(reversal => reversal.SourceId == movement.Id
                              && reversal.Kind == (int)StockMovementKind.DefiniteShipmentReversal)
                          && !db.ShipmentCostCompletions.Any(done => done.MovementId == movement.Id)
                      select new { Movement = movement, Line = line };
        if (after is { } last)
        {
            var from = await db.Movements.AsNoTracking().Where(row => row.CompanyId == companyId && row.Id == last
                && row.SourceKind == StockMovementSourceKinds.DefiniteShipment).Select(row => (DateTimeOffset?)row.OccurredAtUtc)
                .SingleOrDefaultAsync(token);
            if (from is not { } instant)
            {
                return null;
            }

            waiting = waiting.Where(row => row.Movement.OccurredAtUtc > instant
                || row.Movement.OccurredAtUtc == instant && row.Movement.Id.CompareTo(last) > 0);
        }

        var rows = await waiting.OrderBy(row => row.Movement.OccurredAtUtc).ThenBy(row => row.Movement.Id).Take(pageSize + 1)
            .ToArrayAsync(token);
        var page = rows.Take(pageSize).ToArray();
        var movementIds = page.Select(row => row.Movement.Id).ToArray();
        var bases = await db.ShipmentCostBases.AsNoTracking().Where(row => row.CompanyId == companyId
            && movementIds.Contains(row.MovementId)).ToDictionaryAsync(row => row.MovementId, token);
        var returned = await db.Movements.AsNoTracking().Where(row => row.CompanyId == companyId && movementIds.Contains(row.SourceId)
            && row.Kind == (int)StockMovementKind.Return && row.SourceKind == InventoryCustomerReturnContractV1.SourceKind)
            .Select(row => row.SourceId).ToHashSetAsync(token);
        var parts = bases.ToDictionary(pair => pair.Key, pair => pair.Value.BasisJson is { } json
            ? JsonSerializer.Deserialize<StoredShipmentCostBasis>(json, Json)! : null);
        var entryIds = parts.Values.Where(basis => basis is not null).SelectMany(basis => basis!.Unpriced)
            .Select(part => part.MovementId).Distinct().ToArray();
        var entryLines = await db.MovementLines.AsNoTracking().Where(row => row.CompanyId == companyId && entryIds.Contains(row.MovementId))
            .ToDictionaryAsync(row => (row.MovementId, row.LineNumber), row => row.LabelId, token);
        var labelIds = page.Select(row => row.Line.LabelId).Concat(entryLines.Values).Distinct().ToArray();
        var codes = await db.Labels.AsNoTracking().Where(row => row.CompanyId == companyId && labelIds.Contains(row.Id))
            .ToDictionaryAsync(row => row.Id, row => row.Code, token);

        return new(companyId, [.. page.Select(row =>
        {
            var basis = bases.GetValueOrDefault(row.Movement.Id);
            var stored = basis is null ? null : parts[row.Movement.Id];
            var cameBack = returned.Contains(row.Movement.Id);
            return new InventoryWaitingShipmentCostV1(row.Movement.SourceId, row.Movement.Id, row.Movement.OccurredAtUtc,
                row.Line.ProductId, row.Line.LabelId, codes[row.Line.LabelId], row.Line.LocationId, Kilograms(row.Line.QuantityKg),
                Kilograms(basis?.WeighingEntryKg ?? 0m),
                stored is null || cameBack ? InventoryWaitingShipmentCostStatesV1.ManualValuation : InventoryWaitingShipmentCostStatesV1.Waiting,
                stored is not null ? cameBack ? InventoryWaitingShipmentCostReasonsV1.ReturnedBeforeCost : null : basis?.ManualReason ?? InventoryWaitingShipmentCostReasonsV1.StockNotRecorded,
                [.. (stored?.Unpriced ?? []).Select(part =>
                {
                    var label = entryLines[(part.MovementId, part.LineNumber)];
                    return new InventoryWaitingShipmentCostEntryV1(part.MovementId, part.LineNumber, label, codes[label],
                        Kilograms(part.UnpricedKg.Value().Round(3)));
                })]);
        })], rows.Length > pageSize ? page[^1].Movement.Id : null);
    }

    private static string Kilograms(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
