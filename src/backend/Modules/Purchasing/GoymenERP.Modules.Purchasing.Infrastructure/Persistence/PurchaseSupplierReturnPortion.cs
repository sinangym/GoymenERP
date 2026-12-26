using System.Text.Json;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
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
/// <see cref="NamedInvoices"/> is null when Purchasing's record names no invoice. <see cref="IsQuantityReturn"/> is SAT-D441;
/// its price is the purchase invoice's (SAT-D536), so the order price the physical return recorded is not carried here.
/// <see cref="MostQuantity"/> bounds an unknown <see cref="Quantity"/>.
/// <see cref="PricedPerKilogram"/>: a line bought by another unit but priced by weight, where a quantity must not decide the amount.
/// </summary>
internal sealed record PurchaseSupplierReturnPortion(Guid SupplierReturnId, Guid SupplierReturnLineId, Guid GoodsAcceptanceId, Guid OrderId,
    Guid OrderLineId, Guid InventoryMovementId, decimal BilledKg, decimal? Quantity, IReadOnlyList<PurchaseSupplierReturnNamedInvoice>? NamedInvoices,
    bool IsQuantityReturn = false, decimal? MostQuantity = null,
    bool PricedPerKilogram = false)
{
    /// <summary>ALS-D170: <see cref="Quantity"/> is what one person wrote from the documents and another approved.</summary>
    public bool Declared { get; init; }

    /// <summary>
    /// The invoiced part alone is billable. Kilograms follow only a line bought by weight; for pieces they stay the upper bound, because pieces
    /// are not equally heavy.
    /// </summary>
    public PurchaseSupplierReturnPortion Declare(decimal invoiced, bool lineIsKilogram) => this with
    {
        Quantity = invoiced, MostQuantity = invoiced, BilledKg = lineIsKilogram || invoiced == 0m ? invoiced : BilledKg, Declared = true,
    };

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
                    row.LineageMode == (int)PurchaseSupplierReturnLineageModeV1.Quantity,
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

    /// <summary>The preparer took (some of) the goods from the invoiced part, so they did not leave with the part that waited for an invoice.</summary>
    internal static bool TakesInvoicedGoods(PurchaseSupplierReturnRow row) => row.CostAllocationJson is { } json
        && (JsonSerializer.Deserialize<Allocation>(json, Json)?.Selection?.InvoicedSources ?? throw Unreadable()).Count > 0;

    /// <summary>
    /// How much of the return the preparer took from the part no invoice had billed, in the purchase unit. Null when the record holds
    /// no such split, or holds it only as "all that was left" on both sides.
    /// </summary>
    internal static decimal? UninvoicedQuantity(PurchaseSupplierReturnRow row)
    {
        if (row.CostAllocationJson is not { } json || row.UndoQuantity is not { } all) return null;
        try
        {
            if (JsonSerializer.Deserialize<Allocation>(json, Json)?.Selection is not { Pending: { } pending, InvoicedSources: { } sources }) return null;
            decimal? uninvoiced = sources.Count == 0 ? all
                : pending.UndoQuantity is { } text ? PurchaseSupplierReturnLineagePartsV1.ParseKg(text)
                : sources.All(source => source.UndoQuantity is not null)
                    ? all - sources.Sum(source => PurchaseSupplierReturnLineagePartsV1.ParseKg(source.UndoQuantity!)) : null;
            return uninvoiced >= 0m && uninvoiced <= all ? uninvoiced : null;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or OverflowException)
        {
            return null;
        }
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

    /// <summary>
    /// SAT-D536: how <paramref name="quantity"/> of this portion is billed by its line of <paramref name="invoice"/>. Every return bills
    /// the purchase invoice's price; a line priced by weight is measured in kilograms, whatever the kind of the return: pieces are not
    /// equally heavy. For a quantity return, when another line of <paramref name="related"/> billed the same goods at another price, the
    /// line is not certain and the share says so.
    /// </summary>
    public PurchaseSupplierReturnPricedShare Share(PurchaseIncomingInvoiceSnapshot invoice, IEnumerable<PurchaseIncomingInvoiceSnapshot> related,
        decimal quantity, ExactRatio kilograms)
    {
        if (!IsQuantityReturn && !PricedPerKilogram) return new(quantity);
        var line = LineOf(invoice);
        var billedKg = PricedPerKilogram ? BilledKilograms(invoice, line, related) : null;
        if (PricedPerKilogram && billedKg is null) return new(quantity, null, Other(null));
        return new(quantity, billedKg is { } all ? line.Quantity * kilograms / all : quantity, Other(billedKg));

        PurchaseSupplierReturnOtherInvoicePrice? Other(ExactRatio? own)
        {
            if (!IsQuantityReturn) return null; // The return names its receipt.
            var price = (ExactRatio)line.Amounts.Net / line.Quantity;
            var differing = related.Where(other => other.Id != invoice.Id && BilledBy(other) is not null)
                .Select(other => PriceIn(other, own)).Where(other => other is not { } known || UnitPrice(known, invoice.CurrencyId) != UnitPrice(price, invoice.CurrencyId)).ToArray();
            return differing.Length == 0 ? null : new(differing.Any(other => other is null) ? null : differing.Max());
        }

        ExactRatio? PriceIn(PurchaseIncomingInvoiceSnapshot other, ExactRatio? own)
        {
            if (other.CurrencyId != invoice.CurrencyId) return null;
            var billed = LineOf(other);
            if (!PricedPerKilogram) return (ExactRatio)billed.Amounts.Net / billed.Quantity;
            return own is { } mine && BilledKilograms(other, billed, related) is { } theirs ? billed.Amounts.Net / theirs * mine / line.Quantity : null;
        }

        PurchaseInvoiceLine LineOf(PurchaseIncomingInvoiceSnapshot source) =>
            source.Lines.Single(item => item.Id == (BilledBy(source) ?? throw Unreadable()).InvoiceLineId);
    }

    // Unit prices are compared at the four decimals of SAT-D453.
    private static decimal UnitPrice(ExactRatio value, Guid currency) => value.Round(currency, PurchaseSupplierReturnQuantityPriceRuleV1.UnitPriceScale);

    /// <summary>The one TL net price finalised invoices billed the whole acceptance at; null when any part of that is not certain.</summary>
    internal static PurchaseSupplierReturnBilledPriceV1? BilledPrice(IReadOnlyCollection<PurchaseIncomingInvoiceSnapshot> invoices,
        Guid acceptance, decimal acceptedQuantity, bool pricedPerKilogram)
    {
        var bills = invoices.Select(invoice => (Invoice: invoice, Match: invoice.Matches.SingleOrDefault(item => item.AcceptanceId == acceptance
            && item.ServiceTypeId is null))).Where(bill => bill.Match is not null).ToArray();
        if (bills.Length == 0 || bills.Sum(bill => bill.Match!.Quantity) != acceptedQuantity
            || bills.Any(bill => bill.Invoice.Status < PurchaseIncomingInvoiceStatus.FinancePending
                || bill.Invoice.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira)) return null;
        var parts = bills.Select(bill =>
        {
            var line = bill.Invoice.Lines.Single(item => item.Id == bill.Match!.InvoiceLineId);
            return (line.Amounts.Net, Measure: pricedPerKilogram ? BilledKilograms(bill.Invoice, line, invoices) : (ExactRatio)line.Quantity);
        }).ToArray();
        if (parts.Any(part => part.Measure is null)
            || parts.Select(part => UnitPrice(part.Net / part.Measure!.Value, SettingsCurrencyIdentitiesV1.TurkishLira)).Distinct().ToArray() is not [> 0m and var price]) return null;
        // The return records its amount from the invoice's own figures, like the return invoice does; the four decimals are for reading.
        return new(price, pricedPerKilogram, parts.Sum(part => part.Net) / ExactRatio.Sum(parts.Select(part => part.Measure!.Value)));
    }

    /// <summary>
    /// The kilograms weighed for what the line billed; null when any receipt of the line has none, never an estimate. The same figure
    /// Inventory applies to the invoice's cost (ALS-D121/D122/D123/D124, golden EK1 E22-E29),
    /// and the return invoice uses it too (ALS-D162).
    /// </summary>
    internal static ExactRatio? BilledKilograms(PurchaseIncomingInvoiceSnapshot invoice, PurchaseInvoiceLine line,
        IEnumerable<PurchaseIncomingInvoiceSnapshot> related)
    {
        var others = related.ToArray();
        ExactRatio total = 0m;
        foreach (var match in invoice.Matches.Where(match => match.InvoiceLineId == line.Id && match.ServiceTypeId is null))
        {
            // ALS-D162: the piece ratio is used only for pieces declared equal in weight; an unanswered share has no kilograms.
            if (!PurchaseInvoiceReceiptWeight.Applies(match) || PurchaseInvoiceReceiptWeight.Resolve(invoice, match, others).Kilograms is not { } share)
                return null;
            total += share;
        }

        return total > 0m ? total : null;
    }

    internal static InvalidOperationException Unreadable() => new("Kayıtlı tedarikçi iadesinin fatura payı okunamadı.");
}
