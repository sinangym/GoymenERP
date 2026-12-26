using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryDefiniteShipmentReversalCodesV1;
using Outbox = GoymenERP.Modules.Inventory.Application.InventoryDefiniteShipmentReversalOutboxV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryDefiniteShipmentReversalParticipant
{
    private sealed record WeighingEntry(Guid MovementId, Guid ReversalMovementId, Kilograms Quantity, Kilograms Raised);

    /// <summary>The weighing difference this shipment entered, as stored; null when there was none.</summary>
    private async Task<WeighingEntry?> ReadWeighingEntryAsync(InventoryDefiniteShipmentResultV1 shipped, MovementLineRow issued,
        CancellationToken cancellationToken)
    {
        if (shipped.WeighingEntryMovementId is not { } entryId)
        {
            return null;
        }

        var entry = await context.Movements.AsNoTracking().SingleOrDefaultAsync(row => row.Id == entryId, cancellationToken);
        var lines = await context.MovementLines.AsNoTracking().Where(row => row.MovementId == entryId).ToArrayAsync(cancellationToken);
        if (entry is null || entry.Kind != (int)StockMovementKind.WeighingDifferenceEntry || entry.SourceId != shipped.ShipmentId
            || entry.SourceKind != StockMovementSourceKinds.WeighingDifference || lines is not [var line]
            || line.LabelId != issued.LabelId || line.LocationId != issued.LocationId
            || !decimal.TryParse(shipped.WeighingRaisedKg, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var raised)
            || raised < line.QuantityKg || raised >= issued.QuantityKg)
        {
            throw Refused(503, Codes.Unavailable);
        }

        return new(entryId, Guid.NewGuid(), Kilograms.Positive(line.QuantityKg), Kilograms.Positive(raised));
    }

    /// <summary>
    /// The entry leaves at its own recorded value, after the shipped goods came back. Accounting hears of it only when it heard of
    /// the entry.
    /// </summary>
    private async Task StageWeighingReversalAsync(WeighingEntry weighing, InventoryDefiniteShipmentReversalRequestV1 request,
        StockPosition position, PieceCount? pieces, InventoryCommandMetadata metadata, CancellationToken cancellationToken)
    {
        if (await store.StageMovementAsync(new StockMovement(weighing.ReversalMovementId, companyId,
                StockMovementKind.WeighingDifferenceEntryReversal, request.OccurredAtUtc,
                new StockSourceReference(StockMovementSourceKinds.WeighingDifferenceReversal, weighing.MovementId, request.ShipmentId),
                [new StockMovementLine(position, StockDirection.Out, weighing.Quantity, pieces is null ? null : PieceCount.Zero)],
                CostResult.NotCalculated), metadata, recordAudit: false, cancellationToken) != InventoryWriteOutcome.Recorded)
        {
            throw Refused(409, Codes.IdempotencyConflict);
        }

        var announced = await context.OutboxMessages.AsNoTracking().SingleOrDefaultAsync(row =>
            row.EventType == InventoryWeighingDifferenceOutboxV1.ValuedEventType && row.AggregateId == weighing.MovementId, cancellationToken);
        if (announced is null)
        {
            return;
        }

        var valued = JsonSerializer.Deserialize<InventoryWeighingDifferenceEntryValuedV1>(announced.PayloadJson, Json)
            ?? throw Refused(503, Codes.Unavailable);
        var eventId = Guid.NewGuid();
        context.OutboxMessages.Add(InventoryWeighingDifferenceOutbox.Row(eventId, companyId,
            InventoryWeighingDifferenceOutboxV1.ReversedEventType, Outbox.SourceOperation, weighing.MovementId, 2,
            JsonSerializer.Serialize(new InventoryWeighingDifferenceEntryReversedV1(eventId, companyId, weighing.MovementId,
                valued.EntryMovementLineNumber, valued.EntryVersion, announced.Id, weighing.ReversalMovementId, request.ShipmentId,
                valued.QuantityKg, valued.CurrencyId, valued.AmountRatio, valued.AmountTl,
                InventoryWeighingDifferenceOutbox.BusinessDate(request.OccurredAtUtc), metadata.ActorId), Json),
            request.OccurredAtUtc, clock.GetUtcNow(), metadata));
    }
}
