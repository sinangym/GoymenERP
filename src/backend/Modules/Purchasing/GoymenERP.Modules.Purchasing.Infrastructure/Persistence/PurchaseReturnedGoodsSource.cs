using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// What one supplier return took out of its receipt. <see cref="Uninvoiced"/> is the part no invoice had billed, in the purchase
/// unit; the rest was invoiced goods. Null: the record does not say which goods went back, and nothing is guessed.
/// <see cref="Room"/> is what the documents allow when only a person can say it (ALS-D170); <see cref="Declared"/>: somebody did and another approved.
/// </summary>
internal sealed record PurchaseReturnedGoods(Guid ReturnId, Guid AcceptanceId, Guid OrderLineId, decimal Quantity, bool ReplacementExpected,
    decimal? Uninvoiced)
{
    public PurchaseReturnShareRoom? Room { get; init; }
    public bool Declared { get; init; }
    public DateTimeOffset RecordedAtUtc { get; init; }
    public decimal? Invoiced => Quantity - Uninvoiced;
}

/// <summary>
/// The one answer to "did the returned goods have an invoice?" that the advance remainder, the match of a later invoice, the
/// closing of an invoice and the cost rate all use. In order: the preparer's own split of the return's cost; then what the finalised
/// invoices of the receipt prove (each of them already left the return out, or together they had billed the whole receipt); then what one person
/// wrote from the documents and another approved, as long as the documents still allow it (ALS-D170).
/// </summary>
internal static class PurchaseReturnedGoodsSource
{
    // The options the store writes invoice snapshots with.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<IReadOnlyList<PurchaseReturnedGoods>> ReadAsync(PurchasingDbContext database, IReadOnlyCollection<Guid> acceptances,
        CancellationToken cancellationToken)
    {
        if (acceptances.Count == 0) return [];
        var all = await database.ReceiptAdjustments.AsNoTracking().Where(row => acceptances.Contains(row.AcceptanceId))
            .Select(row => new { row.AdjustmentId, row.AcceptanceId, row.LineId, row.UndoQuantity, row.ReplacementExpected, row.IsSupplierReturn, row.RecordedAtUtc }).ToListAsync(cancellationToken);
        var steps = all.Where(row => row.IsSupplierReturn).ToList();
        if (steps.Count == 0) return [];
        var ids = steps.Select(step => step.AdjustmentId).ToArray();
        // The step of a supplier return carries that return's id.
        var returns = await database.SupplierReturns.AsNoTracking().Where(row => ids.Contains(row.ReturnId)).ToDictionaryAsync(row => row.ReturnId, cancellationToken);
        var receipts = steps.Select(step => step.AcceptanceId).Distinct().ToArray();
        var accepted = await database.Acceptances.AsNoTracking().Where(row => receipts.Contains(row.AcceptanceId))
            .ToDictionaryAsync(row => row.AcceptanceId, row => row.Quantity, cancellationToken);
        var shares = await FinalSharesAsync(database, receipts, cancellationToken);
        PurchaseReturnedGoods[] goods = [.. steps.Select(step =>
        {
            var split = returns.TryGetValue(step.AdjustmentId, out var row) && row.Status == (int)PurchaseSupplierReturnStatus.Recorded
                && row.GoodsAcceptanceId == step.AcceptanceId && row.UndoQuantity == step.UndoQuantity
                ? PurchaseSupplierReturnPortion.UninvoicedQuantity(row) : null;
            return new PurchaseReturnedGoods(step.AdjustmentId, step.AcceptanceId, step.LineId, step.UndoQuantity, step.ReplacementExpected, split
                ?? Proved(step.AdjustmentId, step.UndoQuantity, accepted.GetValueOrDefault(step.AcceptanceId),
                    [.. shares.Where(share => share.AcceptanceId == step.AcceptanceId)])) { RecordedAtUtc = step.RecordedAtUtc };
        })];
        var open = goods.Where(item => item.Uninvoiced is null).Select(item => item.ReturnId).ToArray();
        if (open.Length == 0) return goods;
        var claims = await PurchasingStore.ApprovedReturnSharesAsync(database, open, cancellationToken);
        foreach (var receipt in goods.Where(item => item.Uninvoiced is null).Select(item => item.AcceptanceId).Distinct().ToArray())
            Declare(goods, receipt, accepted.GetValueOrDefault(receipt), all.Where(step => step.AcceptanceId == receipt && !step.IsSupplierReturn).Sum(step => step.UndoQuantity),
                [.. shares.Where(share => share.AcceptanceId == receipt)], claims);
        return goods;
    }

    /// <summary>The approved claims in the order they were approved, each against what the earlier ones left; one that no longer fits leaves its return unknown.</summary>
    private static void Declare(PurchaseReturnedGoods[] goods, Guid receipt, decimal accepted, decimal corrected, FinalShare[] shares,
        IReadOnlyList<PurchaseReturnShareClaim> claims)
    {
        foreach (var claim in claims.Where(claim => claim.GoodsAcceptanceId == receipt))
        {
            var index = Array.FindIndex(goods, item => item.ReturnId == claim.SupplierReturnId && item.AcceptanceId == receipt);
            if (index >= 0 && Room(goods[index]).Allows(claim)) goods[index] = goods[index] with { Uninvoiced = claim.Uninvoiced, Declared = true };
        }

        for (var index = 0; index < goods.Length; index++)
            if (goods[index].AcceptanceId == receipt && (goods[index].Uninvoiced is null || goods[index].Declared)) goods[index] = goods[index] with { Room = Room(goods[index]) };

        PurchaseReturnShareRoom Room(PurchaseReturnedGoods own)
        {
            var others = goods.Where(item => item.AcceptanceId == receipt && item.ReturnId != own.ReturnId && item.Uninvoiced is not null).ToArray();
            return PurchaseReturnShareRoom.Of(own.Quantity, accepted, corrected, [.. shares.OrderBy(share => share.InvoiceDate).ThenBy(share => share.InvoiceId)
                .Select(share => new PurchaseReturnShareInvoice(share.InvoiceId, share.DocumentNo, share.InvoiceDate, share.Quantity, share.Returns.Contains(own.ReturnId)))],
                others.Sum(item => item.Invoiced!.Value), others.Sum(item => item.Uninvoiced!.Value));
        }
    }

    /// <summary>What is proved without the preparer's split; an invoice that cannot be read names no return.</summary>
    internal static decimal? Proved(Guid returnId, decimal quantity, decimal accepted, IReadOnlyCollection<FinalShare> invoices)
    {
        var earlier = invoices.Where(share => !share.Returns.Contains(returnId)).ToArray();
        if (earlier.Length == 0) return quantity;
        return accepted > 0m && earlier.Sum(share => share.Quantity) >= accepted ? 0m : null;
    }

    private static async Task<IReadOnlyList<FinalShare>> FinalSharesAsync(PurchasingDbContext database, Guid[] receipts, CancellationToken cancellationToken)
    {
        var bindings = await database.InvoiceReceiptBindings.AsNoTracking().Where(row => receipts.Contains(row.AcceptanceId))
            .Select(row => new { row.InvoiceId, row.AcceptanceId, row.Quantity }).ToListAsync(cancellationToken);
        var invoices = bindings.Select(row => row.InvoiceId).Distinct().ToArray();
        var revisions = invoices.Length == 0 ? [] : await database.IncomingInvoiceRevisions.AsNoTracking().Where(row => invoices.Contains(row.InvoiceId))
            .Where(row => !database.IncomingInvoiceRevisions.Any(later => later.InvoiceId == row.InvoiceId && later.Version > row.Version))
            .Select(row => new { row.InvoiceId, row.Status, row.SnapshotJson }).ToListAsync(cancellationToken);
        var named = revisions.Where(row => PurchaseInvoiceRealizationRule.CountsTowardRealization((PurchaseIncomingInvoiceStatus)row.Status))
            .ToDictionary(row => row.InvoiceId, row => ReadInvoice(row.SnapshotJson));
        return [.. bindings.Where(row => named.ContainsKey(row.InvoiceId)).Select(row => new FinalShare(row.AcceptanceId, row.Quantity,
            [.. named[row.InvoiceId].Returns.Where(item => item.Acceptance == row.AcceptanceId).Select(item => item.Adjustment)])
            { InvoiceId = row.InvoiceId, DocumentNo = named[row.InvoiceId].DocumentNo, InvoiceDate = named[row.InvoiceId].Date })];
    }

    private static (HashSet<(Guid Acceptance, Guid Adjustment)> Returns, string DocumentNo, DateOnly Date) ReadInvoice(string snapshotJson)
    {
        try
        {
            var invoice = JsonSerializer.Deserialize<PurchaseIncomingInvoiceSnapshot>(snapshotJson, Json);
            return ([.. (invoice?.Matches ?? []).SelectMany(match => (match.ReceiptAdjustments ?? []).Select(item => (match.AcceptanceId, item.AdjustmentId)))],
                invoice?.Source?.OfficialNumber ?? string.Empty, invoice?.Source?.InvoiceDate ?? default);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            return ([], string.Empty, default);
        }
    }

    /// <summary>What one finalised invoice billed of a receipt, and the returns its match already left out.</summary>
    internal sealed record FinalShare(Guid AcceptanceId, decimal Quantity, IReadOnlyCollection<Guid> Returns)
    {
        public Guid InvoiceId { get; init; }
        public string DocumentNo { get; init; } = string.Empty;
        public DateOnly InvoiceDate { get; init; }
    }
}
