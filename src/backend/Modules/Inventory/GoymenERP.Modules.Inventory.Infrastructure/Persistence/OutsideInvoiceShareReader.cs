using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>What of an invoice's difference still waits with goods of ours outside. Shares of a cancelled invoice are nothing any more.</summary>
internal static class OutsideInvoiceShareReader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <param name="Open">What no movement took yet.</param>
    internal sealed record Share(OutsideInvoiceShareRow Row, ExactCostRatio PerKg, ExactCostRatio Open);

    internal static string Write(ExactCostRatio amount) => JsonSerializer.Serialize(InventoryExactCostRatioV1.From(amount), Json);

    internal static ExactCostRatio Read(string json) => (JsonSerializer.Deserialize<InventoryExactCostRatioV1>(json, Json)
        ?? throw new InvalidOperationException("outside_invoice_share_unreadable")).Value();

    /// <param name="after">When the label left our places; null when it never left as itself.</param>
    internal static async Task<IReadOnlyList<Share>> ReadAsync(InventoryDbContext context, Guid labelId, DateTimeOffset? after,
        CancellationToken token)
    {
        var rows = await context.OutsideInvoiceShares.AsNoTracking().Where(row => row.LabelId == labelId
                && (after == null || row.RecordedAtUtc > after)
                && !context.PurchaseInvoiceCostReversals.Any(reversal => reversal.SourceEventId == row.SourceEventId))
            .OrderBy(row => row.RecordedAtUtc).ThenBy(row => row.SourceEventId).ToListAsync(token);
        var shares = new List<Share>();
        foreach (var row in rows)
        {
            var amount = Read(row.AmountRatioJson);
            // Another line of the same movement may have taken its part a moment ago.
            var taken = (await context.OutsideInvoiceShareTakes.AsNoTracking().Where(take => take.SourceEventId == row.SourceEventId && take.LabelId == labelId)
                    .Select(take => take.AmountRatioJson).ToListAsync(token))
                .Concat(context.ChangeTracker.Entries<OutsideInvoiceShareTakeRow>().Where(entry => entry.State == EntityState.Added
                    && entry.Entity.SourceEventId == row.SourceEventId && entry.Entity.LabelId == labelId).Select(entry => entry.Entity.AmountRatioJson));
            shares.Add(new(row, amount.Divide(row.QuantityKg), taken.Aggregate(amount, (left, take) => left.Subtract(Read(take)))));
        }

        return shares;
    }
}
