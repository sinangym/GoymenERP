using GoymenERP.BuildingBlocks.Messaging;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryPurchaseInvoiceCostStoreV1
{
    /// <param name="Result">What the receipt's average of one class gets, or what of it is a cost: sold, scrapped and lost goods.</param>
    /// <param name="Gone">The part of <see cref="Result"/>'s difference that no stock takes.</param>
    private sealed record ReceiptPart(InventoryPurchaseInvoiceCostReceiptResultV1 Result, ExactCostRatio Gone);

    /// <summary>A part of the difference with the goods it belongs to; placed once the averages are written.</summary>
    private sealed record PlacedPart(Guid ProductId, LateDifferenceParts.Part Part, ExactCostRatio Amount);

    /// <summary>What the labels outside take of this invoice, over all of its receipts.</summary>
    private readonly SortedDictionary<Guid, (LateDifferenceParts.OutsideLabel Label, ExactCostRatio Amount)> outsideShares = [];
    private readonly List<PlacedPart> placedParts = [];
    private readonly List<InventoryPurchaseInvoiceProductionShareV1> productionShares = [];
    private readonly List<(InventoryPurchaseInvoiceCostReceiptResultV1 Receipt, ExactCostRatio Amount)> reviewed = [];

    /// <summary>
    /// ALS-D176: every kilogram of the receipt takes the same part of the difference, wherever it is by now. The rows are what stays with the bought
    /// goods: one per class and location. The parts outside, in production and under review are kept apart and are in no row.
    /// </summary>
    private async Task<IReadOnlyList<ReceiptPart>> ShareReceiptAsync(InventoryPurchaseInvoiceCostReceiptResultV1 whole, decimal receivedKg, CancellationToken token)
    {
        var zero = ExactCostRatio.Of(0m);
        IReadOnlyList<LateDifferenceParts.Part> parts;
        try
        {
            parts = await new LateDifferenceParts(db, company).OfAsync(whole.ProductId, whole.LabelId, whole.LocationId, receivedKg, token);
        }
        catch (LateDifferenceParts.NotTraceableException)
        {
            reviewed.Add((whole, whole.SourceDifference.Value()));
            return [];
        }

        var total = Sum(parts.Select(part => part.Kilograms));
        var differences = LateInvoiceDifferenceSharesCalculator.Split(whole.SourceDifference.Value(), whole.PreviouslyRecognizedTlValue.Value(),
            [.. parts.Select(part => part.Kilograms)]);
        var gone = parts.Select((part, index) => IsGone(part) ? differences[index] : zero).ToArray();
        for (var index = 0; index < parts.Count; index++)
        {
            var part = parts[index];
            if (part.Outside is { } outside)
            {
                var before = outsideShares.TryGetValue(outside.LabelId, out var earlier) ? earlier.Amount : zero;
                var after = before.Add(differences[index]);
                // Goods that left at a lower average cannot become worth less than nothing; what they cannot take is a cost like the gone part.
                var least = outside.UnitCost.Multiply(-outside.QuantityKg);
                if (after.CompareTo(least) < 0)
                {
                    gone[index] = after.Subtract(least);
                    after = least;
                    placedParts.Add(new(whole.ProductId, part with { Place = InventoryLateDifferencePlaceV1.Sold, Kilograms = zero }, gone[index]));
                }

                outsideShares[outside.LabelId] = (outside, after);
            }

            if (part.Place == InventoryLateDifferencePlaceV1.InProduction)
                productionShares.Add(new(part.OrderId!.Value, part.MovementId!.Value, part.LabelId, Ratio(part.Kilograms), Ratio(differences[index])));
            placedParts.Add(new(whole.ProductId, part, part.Outside is null ? differences[index] : differences[index].Subtract(gone[index])));
        }

        // Accounting reads one row per class and location, whose positions add up to it; the other parts are listed on their own.
        return [.. parts.Select((part, index) => (part, index)).Where(item => item.part.Place == InventoryLateDifferencePlaceV1.InStock || gone[item.index].Sign != 0)
            .GroupBy(item => (item.part.CostClass, LocationId: item.part.Place == InventoryLateDifferencePlaceV1.InStock ? item.part.LocationId : whole.LocationId))
            .OrderBy(group => group.Key.CostClass).ThenBy(group => group.Key.LocationId).Select(group =>
            {
                var kilograms = Sum(group.Select(item => item.part.Kilograms));
                var previous = whole.PreviouslyRecognizedTlValue.Value().Multiply(kilograms).Divide(total);
                var difference = Sum(group.Select(item => IsGone(item.part) || item.part.Outside is not null ? gone[item.index] : differences[item.index]));
                return new ReceiptPart(whole with
                {
                    LocationId = group.Key.LocationId, CostClass = InventoryCostClasses.NameOf(group.Key.CostClass),
                    InvoicedKg = Ratio(whole.InvoicedKg.Value().Multiply(kilograms).Divide(total)),
                    PreviouslyRecognizedTlValue = Ratio(previous), SourceDifference = Ratio(difference), InvoiceTlValue = Ratio(previous.Add(difference)),
                }, Sum(group.Select(item => gone[item.index])));
            })];

        static bool IsGone(LateDifferenceParts.Part part) => part.Place is InventoryLateDifferencePlaceV1.Sold or InventoryLateDifferencePlaceV1.Scrapped
            or InventoryLateDifferencePlaceV1.Lost;
    }

    /// <summary>
    /// Records where every part is and takes what went into an order on to its goods. Comes after the averages of the bought goods and the
    /// invoice's own record are saved. What an average could not take of a lower price went to the cost of sales with its position.
    /// </summary>
    private async Task PlaceAsync(WorkInboxEventV1 envelope, string finalizedBy, IReadOnlyList<InventoryPurchaseInvoiceCostPositionResultV1> positions, CancellationToken token)
    {
        var placer = new LateDifferencePlacer(db, company, clock, finalizedBy, envelope.CorrelationId, envelope.EventId.ToString("D"));
        foreach (var (receipt, amount) in reviewed)
            await placer.AddReviewAsync(envelope.EventId, receipt.ProductId, receipt.LabelId, receipt.InvoicedKg.Value(), amount, token, fromReceipt: true);
        foreach (var place in placedParts.GroupBy(item => (item.ProductId, item.Part.Place, item.Part.LabelId, item.Part.LocationId, item.Part.CostClass, item.Part.MovementId)).ToArray())
        {
            var amount = Sum(place.Select(item => item.Amount));
            if (amount.Sign == 0) continue;
            var part = place.First().Part with { Kilograms = Sum(place.Select(item => item.Part.Kilograms)) };
            var version = part.Place != InventoryLateDifferencePlaceV1.InStock ? null : positions.SingleOrDefault(row => row.ProductId == place.Key.ProductId
                && row.LocationId == part.LocationId && row.CostClass == InventoryCostClasses.NameOf(part.CostClass))?.PoolVersion;
            await placer.PlaceReceiptPartAsync(envelope.EventId, place.Key.ProductId, part, amount, version is > 0 ? version : null, token);
        }

        foreach (var position in positions)
        {
            // Not sold yet and still not on the stock: a lower price took more than these goods are worth.
            var gone = Sum(placedParts.Where(item => item.ProductId == position.ProductId && InventoryCostClasses.NameOf(item.Part.CostClass) == position.CostClass
                && item.Part.Place is InventoryLateDifferencePlaceV1.InStock && item.Part.LocationId == position.LocationId).Select(item => item.Amount)).Subtract(position.AbsorbedDifference.Value());
            if (gone.Sign == 0) continue;
            var part = placedParts.First(item => item.ProductId == position.ProductId && item.Part.Place == InventoryLateDifferencePlaceV1.InStock
                && item.Part.LocationId == position.LocationId && InventoryCostClasses.NameOf(item.Part.CostClass) == position.CostClass).Part with { Kilograms = ExactCostRatio.Of(0m) };
            await placer.PlaceReceiptPartAsync(envelope.EventId, position.ProductId, part, gone.Multiply(-1m), null, token);
            await placer.PlaceReceiptPartAsync(envelope.EventId, position.ProductId, part with { Place = InventoryLateDifferencePlaceV1.Sold }, gone, null, token);
        }

        await placer.AnnounceAsync(token);
    }

    /// <summary>
    /// Keeps the invoice in the transaction that read where its goods are, so their return cannot pass it unseen. Nothing of the attempt
    /// itself was saved before.
    /// </summary>
    private async Task KeepUntilArrivalAsync(WorkInboxEventV1 envelope, InventoryPurchaseInvoiceCostProjectionV1 source, Guid awayProductId, CancellationToken token)
    {
        db.ChangeTracker.Clear();
        if (await db.OutboxMessages.AnyAsync(row => row.EventType == InventoryArrivingInvoiceCostOutboxV1.WaitingEventType
            && row.AggregateId == source.InvoiceId, token)) return;
        db.OutboxMessages.Add(new InventoryOutboxRow
        {
            CompanyId = source.CompanyId, Id = Guid.NewGuid(), EventType = InventoryArrivingInvoiceCostOutboxV1.WaitingEventType,
            SchemaVersion = InventoryArrivingInvoiceCostOutboxV1.SchemaVersion, SourceOperation = InventoryArrivingInvoiceCostOutboxV1.SourceOperation,
            AggregateType = InventoryPurchaseInvoiceCostDifferenceV1.AggregateType, AggregateId = source.InvoiceId, AggregateVersion = source.InvoiceVersion,
            Sequence = 1, PayloadJson = JsonSerializer.Serialize(new InventoryArrivingInvoiceCostV1(envelope, source.AdmissionId,
                [.. source.Receipts.Select(share => share.ProductId).Append(awayProductId).Distinct()], [.. source.Receipts.Select(share => share.AcceptanceId)]), Json),
            OccurredAtUtc = envelope.OccurredAtUtc, RecordedAtUtc = clock.GetUtcNow(), CorrelationId = envelope.CorrelationId,
            CausationId = envelope.EventId.ToString("D"),
        });
        await db.SaveChangesAsync(token);
    }

    private static ExactCostRatio Sum(IEnumerable<ExactCostRatio> values) => values.Aggregate(ExactCostRatio.Of(0m), (sum, value) => sum.Add(value));
}
