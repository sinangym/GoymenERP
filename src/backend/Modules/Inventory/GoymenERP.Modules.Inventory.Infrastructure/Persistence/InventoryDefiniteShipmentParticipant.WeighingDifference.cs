using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryDefiniteShipmentParticipant
{
    /// <summary>SAT-D322: the label's live stock and the kilograms the scale read above it. <c>EntryKg</c> 0 = nothing enters.</summary>
    private sealed record WeighingDifference(decimal LabelKg, decimal EntryKg, decimal OtherProductKg, Guid MovementId);

    /// <summary>
    /// Read under the company's stock lock, so the stock is live and not the loading's copy. Something enters only when the whole
    /// label leaves with this allocation, the difference is below the owner's limit and the rest of the product could not have
    /// covered it. OPEN: from the limit on (S04-2) and with enough other stock of the product (S04-7) the owner has not decided;
    /// until then nothing enters and the shipment is refused as before.
    /// </summary>
    private async Task<WeighingDifference> ReadWeighingDifferenceAsync(InventoryDefiniteShipmentRequestV1 request,
        StockAllocation allocation, StockPosition position, Kilograms weighed, PieceCount? pieces, CancellationToken cancellationToken)
    {
        var buckets = await context.Balances.AsNoTracking().Where(row => row.LabelId == request.LabelId && row.QuantityKg != 0m)
            .ToArrayAsync(cancellationToken);
        var labelKg = buckets.Sum(row => row.QuantityKg);
        var none = new WeighingDifference(labelKg, 0m, 0m, Guid.Empty);
        var entryKg = weighed.Value - labelKg;
        if (InventoryDefiniteShipmentContractV1.WeighingDifferenceLimit(request) is not { } limit || entryKg <= 0m
            || entryKg >= limit * labelKg || buckets is not [var bucket] || position.Block != BlockState.Free
            || bucket.Block != (int)BlockState.Free || bucket.LocationId != position.LocationId
            || bucket.OwnerKind != (int)position.Owner.Kind || bucket.OwnerId != position.Owner.Id
            || bucket.CustodianKind != (int)position.Custodian.Kind || bucket.CustodianId != position.Custodian.Id
            || bucket.PieceCount != pieces?.Value
            || !allocation.CanRaiseToWeighed(allocation.Version, request.LabelId, weighed, pieces)
            || await context.Allocations.AnyAsync(row => row.LabelId == request.LabelId && row.Id != allocation.Id
                && row.Status == (int)StockAllocationStatus.Active && row.RemainingKg > 0m, cancellationToken))
        {
            return none;
        }

        var otherProductKg = await context.Balances.AsNoTracking().Where(row => row.ProductId == position.ProductId
                && row.LabelId != request.LabelId && row.OwnerKind == (int)StockPartyKind.Company && row.OwnerId == companyId
                && row.CustodianKind == (int)StockPartyKind.Company && row.CustodianId == companyId)
            .SumAsync(row => row.QuantityKg, cancellationToken);
        return otherProductKg >= entryKg ? none : new(labelKg, entryKg, otherProductKg, Guid.NewGuid());
    }

    private StockMovement WeighingEntryMovement(InventoryDefiniteShipmentRequestV1 request, WeighingDifference weighing,
        StockPosition position, PieceCount? pieces) => new(weighing.MovementId, companyId, StockMovementKind.WeighingDifferenceEntry,
            request.OccurredAtUtc,
            new StockSourceReference(StockMovementSourceKinds.WeighingDifference, request.ShipmentId, request.LoadingInstructionLineId),
            [new StockMovementLine(position, StockDirection.In, Kilograms.Positive(weighing.EntryKg),
                pieces is null ? null : PieceCount.Zero)], CostResult.NotCalculated);

    /// <summary>Accounting hears of the entry only with its value; without one the kilograms wait and nothing is announced.</summary>
    private void AnnounceWeighingEntry(InventoryDefiniteShipmentRequestV1 request, WeighingDifference weighing,
        StockPosition position, InventoryCommandMetadata metadata)
    {
        var stamp = context.MovementCostStamps.Local.Single(row => row.MovementId == weighing.MovementId
            && row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira);
        if (stamp is not { Status: (int)InventoryMovementCostStampStatusV1.Known, LedgerVersion: { } ledgerVersion })
        {
            return;
        }

        var unit = InventoryExactCostRatioV1.Resolve(stamp.UnitCostPerKg, stamp.UnitCostRatioJson is { } ratio
            ? JsonSerializer.Deserialize<InventoryExactCostRatioV1>(ratio, Json) : null);
        var eventId = Guid.NewGuid();
        context.OutboxMessages.Add(InventoryWeighingDifferenceOutbox.Row(eventId, companyId,
            InventoryWeighingDifferenceOutboxV1.ValuedEventType, InventoryDefiniteShipmentOutboxV1.SourceOperation, weighing.MovementId, 1,
            JsonSerializer.Serialize(new InventoryWeighingDifferenceEntryValuedV1(eventId, companyId, weighing.MovementId, 1, 1,
                request.ShipmentId, position.ProductId, request.LabelId, Kilograms.Of(weighing.EntryKg).ToString(), stamp.CurrencyId,
                InventoryExactCostRatioV1.From(unit), InventoryExactCostRatioV1.From(unit.Multiply(weighing.EntryKg)),
                stamp.UnitCostPerKg, stamp.Amount, stamp.RecordedAtUtc, ledgerVersion,
                InventoryWeighingDifferenceOutbox.BusinessDate(request.OccurredAtUtc), CompletionId: null, metadata.ActorId), Json),
            request.OccurredAtUtc, clock.GetUtcNow(), metadata));
    }
}

/// <summary>The outbox row shape both weighing-difference events share.</summary>
internal static class InventoryWeighingDifferenceOutbox
{
    public static InventoryOutboxRow Row(Guid eventId, Guid companyId, string eventType, string operation, Guid entryMovementId,
        long version, string payloadJson, DateTimeOffset occurredAtUtc, DateTimeOffset recordedAtUtc, InventoryCommandMetadata metadata) =>
        new()
        {
            Id = eventId,
            CompanyId = companyId,
            EventType = eventType,
            SchemaVersion = InventoryWeighingDifferenceOutboxV1.SchemaVersion,
            SourceOperation = operation,
            AggregateType = InventoryWeighingDifferenceOutboxV1.AggregateType,
            AggregateId = entryMovementId,
            AggregateVersion = version,
            Sequence = version,
            PayloadJson = payloadJson,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = metadata.CorrelationId,
            CausationId = metadata.CausationId,
            RecordedAtUtc = recordedAtUtc,
        };

    /// <summary>SAT-D10: the business day is the Europe/Istanbul calendar day.</summary>
    public static DateOnly BusinessDate(DateTimeOffset instant) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);
}
