using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryStore
{
    /// <summary>
    /// ALS-D176: goods that come back from a customer or an order bring the part of a later purchase price difference that went with them. The
    /// movement keeps the cost they had left with; the difference is a step of its own.
    /// </summary>
    private async Task MoveLateDifferencesAsync(StockMovement movement, InventoryCommandMetadata metadata, CancellationToken token)
    {
        Guid? exit = IsCustomerReturn(movement) || movement.Kind == StockMovementKind.DefiniteShipmentReversal ? movement.Source.Id
            : movement.Kind == StockMovementKind.CustomerReturnSendBackCancellation ? await SourceOfAsync(await SourceOfAsync(movement.Source.Id))
            : movement.Source.Kind == InventoryManufacturingRealizationContractV1.InputReturnSourceKind ? returnIssueCostInputs.GetValueOrDefault(movement.Id) : null;
        if (exit is not { } earlier || !await dbContext.LateDifferenceEntries.AnyAsync(row => row.MovementId == earlier, token)) return;
        var placer = LateDifferencePlacer.For(dbContext, companyContext, timeProvider, metadata);
        var left = await HeldByExitAsync(earlier, movement.Id, token);
        var classes = await InventoryCostClasses.ReadAsync(dbContext, movement.CompanyId, movement.Lines.Select(line => line.Position.LabelId), token);
        foreach (var line in movement.Lines)
        {
            var kilograms = line.Quantity.Value;
            var fraction = kilograms >= left ? ExactCostRatio.Of(1m) : ExactCostRatio.Of(kilograms).Divide(left);
            left -= kilograms;
            var position = line.Position;
            var back = new LateDifferenceParts.Part(InventoryLateDifferencePlaceV1.InStock, position.LabelId, position.LocationId, classes.GetValueOrDefault(position.LabelId),
                ExactCostRatio.Of(kilograms));
            var here = position.Custodian.Kind == StockPartyKind.Company && position.Custodian.Id == movement.CompanyId;
            if (!here)
            {
                // A processing at a subcontractor was taken back: its material is there again, and the difference waits with it (URT-D129).
                var there = await dbContext.Balances.AsNoTracking().Where(row => row.LabelId == position.LabelId
                    && !(row.CustodianKind == (int)StockPartyKind.Company && row.CustodianId == movement.CompanyId)).SumAsync(row => row.QuantityKg, token);
                back = back with { Place = InventoryLateDifferencePlaceV1.Outside, Outside = new(position.LabelId, there + kilograms, ExactCostRatio.Of(0m)) };
            }

            await placer.FollowReturnAsync(earlier, movement.Id, back, fraction, token);
        }

        await placer.AnnounceAsync(token);

        Task<Guid> SourceOfAsync(Guid movementId) => dbContext.Movements.AsNoTracking().Where(row => row.Id == movementId).Select(row => row.SourceId).SingleAsync(token);
    }

    /// <summary>Returned goods go back to the customer: the sale they came from is charged again with their part of every later price.</summary>
    private async Task TakeLateDifferencesBackAsync(StockMovement movement, InventoryCommandMetadata metadata, CancellationToken token)
    {
        if (movement.Kind != StockMovementKind.CustomerReturnSendBack) return;
        var returned = movement.Source.Id;
        var line = movement.Lines.Single();
        if (!await dbContext.LateDifferenceEntries.AnyAsync(row => row.ProductId == line.Position.ProductId, token)) return;
        var sale = await dbContext.Movements.AsNoTracking().Where(row => row.Id == returned).Select(row => row.SourceId).SingleAsync(token);
        var brought = await (from entered in dbContext.MovementLines.AsNoTracking()
            join entry in dbContext.Movements.AsNoTracking() on entered.MovementId equals entry.Id
            where entry.Id == returned || entry.Kind == (int)StockMovementKind.CustomerReturnSendBackCancellation && dbContext.Movements.Any(sending => sending.Id == entry.SourceId
                && sending.Kind == (int)StockMovementKind.CustomerReturnSendBack && sending.SourceId == returned)
            orderby entry.RecordedAtUtc, entry.Id
            select new { entered.MovementId, entered.QuantityKg, entry.RecordedAtUtc }).ToListAsync(token);
        var classes = await InventoryCostClasses.ReadAsync(dbContext, movement.CompanyId, [line.Position.LabelId], token);
        var placer = LateDifferencePlacer.For(dbContext, companyContext, timeProvider, metadata);
        await placer.SendBackAsync(new([.. brought.Select(row => (row.MovementId, row.QuantityKg))], brought.Single(row => row.MovementId == returned).RecordedAtUtc, sale),
            movement.Id, line.Position.ProductId, new(InventoryLateDifferencePlaceV1.InStock, line.Position.LabelId, line.Position.LocationId,
                classes.GetValueOrDefault(line.Position.LabelId), ExactCostRatio.Of(line.Quantity.Value)), token);
        await placer.AnnounceAsync(token);
    }

    /// <summary>
    /// What a sale or an order still holds of what left with it: less every return, and again more by the returned goods that were sent back and
    /// whose sending was not cancelled.
    /// </summary>
    private async Task<decimal> HeldByExitAsync(Guid exit, Guid except, CancellationToken token)
    {
        var returns = await dbContext.MovementCostStamps.AsNoTracking().Where(stamp => stamp.SourceIssueMovementId == exit
            && stamp.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira && stamp.MovementId != except).Select(stamp => stamp.MovementId).Distinct().ToArrayAsync(token);
        var sent = await SourcedAsync(StockMovementKind.CustomerReturnSendBack, returns);
        var cancelled = await SourcedAsync(StockMovementKind.CustomerReturnSendBackCancellation, sent);
        // Goods going back to the stock now are still with the customer here.
        return await KilogramsAsync([exit]) - await ReturnedAsync() + await KilogramsAsync(sent) - await KilogramsAsync([.. cancelled.Where(id => id != except)]);

        Task<Guid[]> SourcedAsync(StockMovementKind kind, Guid[] sources) =>
            dbContext.Movements.AsNoTracking().Where(row => row.Kind == (int)kind && sources.Contains(row.SourceId)).Select(row => row.Id).ToArrayAsync(token);

        Task<decimal> KilogramsAsync(Guid[] movements) =>
            dbContext.MovementLines.AsNoTracking().Where(line => movements.Contains(line.MovementId)).SumAsync(line => line.QuantityKg, token);

        // One order's returns may name different issues line by line.
        Task<decimal> ReturnedAsync() => (from stamp in dbContext.MovementCostStamps.AsNoTracking()
            join line in dbContext.MovementLines.AsNoTracking() on new { stamp.MovementId, stamp.LineNumber } equals new { line.MovementId, line.LineNumber }
            where stamp.SourceIssueMovementId == exit && stamp.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira && stamp.MovementId != except
            select line.QuantityKg).SumAsync(token);
    }
}
