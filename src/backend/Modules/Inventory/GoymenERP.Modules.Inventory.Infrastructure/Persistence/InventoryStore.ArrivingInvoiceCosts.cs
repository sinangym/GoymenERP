using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryStore
{
    /// <summary>
    /// Goods arrived, came back, were given up as lost or were counted away outside: the invoices that waited for goods of the same products are due. Called after the
    /// movement was saved, in its transaction. A waiting invoice reads the movements under Serializable: it either sees this one, or keeps it
    /// back until the invoice is written, and then this query sees the invoice.
    /// </summary>
    private async Task AnnounceDueInvoiceCostsAsync(Guid transferId, InventoryCommandMetadata metadata, CancellationToken token) =>
        await AnnounceDueInvoiceCostsAsync(dbContext.TransferBuckets.AsNoTracking().Where(row => row.TransferId == transferId)
            .Select(row => row.ProductId), metadata, token);

    private async Task AnnounceDueInvoiceCostsAsync(IQueryable<Guid> moved, InventoryCommandMetadata metadata, CancellationToken token)
    {
        var waiting = await WaitingInvoiceCosts(dbContext).ToListAsync(token);
        if (waiting.Count == 0) return;
        var products = await moved.Distinct().ToListAsync(token);
        var now = timeProvider.GetUtcNow();
        foreach (var row in waiting)
        {
            var kept = ReadArrivingInvoiceCost(row.PayloadJson);
            if (!kept.ProductIds.Intersect(products).Any()) continue;
            var sequence = await dbContext.OutboxMessages.AsNoTracking().Where(sent => sent.AggregateId == row.AggregateId
                && sent.EventType == InventoryArrivingInvoiceCostOutboxV1.DueEventType).MaxAsync(sent => (long?)sent.Sequence, token) ?? 0;
            dbContext.OutboxMessages.Add(new InventoryOutboxRow
            {
                CompanyId = row.CompanyId, Id = Guid.NewGuid(), EventType = InventoryArrivingInvoiceCostOutboxV1.DueEventType,
                SchemaVersion = InventoryArrivingInvoiceCostOutboxV1.SchemaVersion, SourceOperation = InventoryArrivingInvoiceCostOutboxV1.SourceOperation,
                AggregateType = row.AggregateType, AggregateId = row.AggregateId, AggregateVersion = row.AggregateVersion, Sequence = sequence + 1,
                PayloadJson = row.PayloadJson, OccurredAtUtc = now, RecordedAtUtc = now, CorrelationId = metadata.CorrelationId.Trim(),
                CausationId = row.Id.ToString("D"),
            });
        }

        await dbContext.SaveChangesAsync(token);
    }

    internal static IQueryable<InventoryOutboxRow> WaitingInvoiceCosts(InventoryDbContext context) => context.OutboxMessages.AsNoTracking()
        .Where(row => row.EventType == InventoryArrivingInvoiceCostOutboxV1.WaitingEventType
            && !context.PurchaseInvoiceCostApplications.Any(applied => applied.InvoiceId == row.AggregateId)
            && !context.OutboxMessages.Any(closed => closed.AggregateId == row.AggregateId && closed.EventType == InventoryArrivingInvoiceCostOutboxV1.ClosedEventType));

    internal static InventoryArrivingInvoiceCostV1 ReadArrivingInvoiceCost(string payloadJson) =>
        JsonSerializer.Deserialize<InventoryArrivingInvoiceCostV1>(payloadJson, CostJson) is { Invoice: not null, ProductIds: not null, AcceptanceIds: not null } kept
            ? kept : throw new InvalidOperationException("purchase_invoice_cost_waiting_unreadable");
}
