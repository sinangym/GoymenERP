using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>An invoice line the preparer of the return named as the source; a null kg means "all that is left of it".</summary>
internal sealed record PurchaseSupplierReturnNamedInvoice(Guid InvoiceId, Guid InvoiceLineId, decimal? QuantityKg);

/// <summary>
/// AG-080: what left with one recorded return from one goods receipt. <see cref="BilledKg"/> is the most that can be billed goods:
/// kilograms the preparer explicitly took from the not yet invoiced part (K3-B2) are not in it. <see cref="Quantity"/> is the same
/// in the purchase unit; null when the return recorded none, and it is never derived from kilograms.
/// <see cref="NamedInvoices"/> is null when Purchasing's record names no invoice. <see cref="IsQuantityReturn"/> is SAT-D441 and
/// <see cref="OrderNetUnitPrice"/> its selected order's price, the one the return recorded when it recorded one. <see cref="MostQuantity"/> bounds an unknown <see cref="Quantity"/>.
/// <see cref="PricedPerKilogram"/>: a line bought by another unit but priced by weight, where a quantity must not decide the amount.
/// </summary>
internal sealed record PurchaseSupplierReturnPortion(Guid SupplierReturnId, Guid SupplierReturnLineId, Guid GoodsAcceptanceId, Guid OrderId,
    Guid OrderLineId, Guid InventoryMovementId, decimal BilledKg, decimal? Quantity, IReadOnlyList<PurchaseSupplierReturnNamedInvoice>? NamedInvoices,
    bool IsQuantityReturn = false, decimal? OrderNetUnitPrice = null, decimal? MostQuantity = null,
    bool PricedPerKilogram = false)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Allocation(PurchaseSupplierReturnCostAllocationV1 Selection, IReadOnlyList<PurchaseSupplierReturnInvoiceSourceLabelV1> InvoiceSources);

    /// <summary>Only a recorded return has portions: a pending or refused cost exception moved no goods.</summary>
    public static IReadOnlyList<PurchaseSupplierReturnPortion> Of(PurchaseSupplierReturnRow row, Func<Guid, bool> lineIsKilogram)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(lineIsKilogram);
        if (row.Status != (int)PurchaseSupplierReturnStatus.Recorded) return [];
        if (row.LineagePartsJson is { } partsJson)
        {
            var parts = JsonSerializer.Deserialize<PurchaseSupplierReturnLineagePartV1[]>(partsJson, Json) ?? throw Unreadable();
            return parts.Select(part =>
            {
                var pending = part.PendingKg is { } text ? PurchaseSupplierReturnLineagePartsV1.ParseKg(text) : 0m;
                var billed = part.QuantityKg - pending;
                if (pending < 0m || billed < 0m) throw Unreadable();
                return new PurchaseSupplierReturnPortion(row.ReturnId, part.ReturnLineId, part.GoodsAcceptanceId, part.PurchaseOrderId,
                    part.PurchaseOrderLineId, part.InventoryMovementId, billed,
                    lineIsKilogram(part.PurchaseOrderLineId) ? billed : pending == 0m ? part.SupplierPieceQuantity : null, null,
                    row.LineageMode == (int)PurchaseSupplierReturnLineageModeV1.Quantity, part.SupplierUnitPriceTry,
                    MostQuantity: lineIsKilogram(part.PurchaseOrderLineId) ? billed : part.SupplierPieceQuantity);
            }).ToArray();
        }

        var quantity = row.UndoQuantity ?? (lineIsKilogram(row.LineId) ? row.QuantityKg : (decimal?)null);
        var most = quantity;
        var kilograms = row.QuantityKg;
        IReadOnlyList<PurchaseSupplierReturnNamedInvoice>? named = null;
        if (row.CostAllocationJson is { } allocationJson)
        {
            var stored = JsonSerializer.Deserialize<Allocation>(allocationJson, Json);
            if (stored?.Selection?.InvoicedSources is not { } sources || stored.InvoiceSources is null) throw Unreadable();
            named = sources.Select(source =>
            {
                var label = stored.InvoiceSources.SingleOrDefault(item => item.SourceEventId == source.SourceEventId) ?? throw Unreadable();
                return new PurchaseSupplierReturnNamedInvoice(label.InvoiceId, label.InvoiceLineId, source.TakeAll ? null
                    : PurchaseSupplierReturnLineagePartsV1.ParseKg(source.QuantityKg!));
            }).ToArray();
            if (!stored.Selection.Pending.TakeAll)
            {
                kilograms -= PurchaseSupplierReturnLineagePartsV1.ParseKg(stored.Selection.Pending.QuantityKg!);
                quantity -= PurchaseSupplierReturnLineagePartsV1.ParseKg(stored.Selection.Pending.UndoQuantity!);
            }
            else if (sources.All(source => !source.TakeAll))
            {
                kilograms = sources.Sum(source => PurchaseSupplierReturnLineagePartsV1.ParseKg(source.QuantityKg!));
                quantity = sources.Sum(source => PurchaseSupplierReturnLineagePartsV1.ParseKg(source.UndoQuantity!));
            }
            else quantity = null; // Neither side was stored as a number: the kilograms stay an upper bound, the quantity is unknown.
            if (kilograms < 0m || quantity < 0m) throw Unreadable();
        }

        return [new(row.ReturnId, row.ReturnLineId, row.GoodsAcceptanceId, row.OrderId, row.LineId, row.MovementId, kilograms, quantity, named,
            row.LineageMode == (int)PurchaseSupplierReturnLineageModeV1.Quantity, MostQuantity: most)];
    }

    /// <summary>
    /// The receipt share of an invoice this portion can come from, or null. A return the invoice match already deducted was never
    /// billed; an old match without that evidence is not taken as proof and stays a candidate.
    /// </summary>
    public PurchaseInvoiceReceiptMatch? BilledBy(PurchaseIncomingInvoiceSnapshot invoice)
    {
        var match = invoice.Matches.SingleOrDefault(item => item.AcceptanceId == GoodsAcceptanceId && item.ServiceTypeId is null);
        return match is null || BilledKg <= 0m || match.ReceiptAdjustments?.Any(item => item.AdjustmentId == SupplierReturnId) == true
            || (NamedInvoices is { } named && !named.Any(item => item.InvoiceId == invoice.Id && item.InvoiceLineId == match.InvoiceLineId))
            ? null : match;
    }

    internal static InvalidOperationException Unreadable() => new("Kayıtlı tedarikçi iadesinin fatura payı okunamadı.");
}
