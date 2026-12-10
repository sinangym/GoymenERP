using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingStore
{
    /// <summary>
    /// B2c-2 (SINAN-CEVAP 2026-12-09 on Issue #1189, comment 7560369948 item 4): re-reads each service-line share's order and line
    /// under the match's order lock and refuses the save when the order version, supplier, account, currency, product, unit or the
    /// quantity still open for invoicing changed since the owner read; nothing is written then.
    /// </summary>
    private async Task<List<PurchaseInvoiceServiceLineBindingRow>> PrepareServiceLineInvoiceBindingsAsync(PurchaseIncomingInvoice invoice,
        Guid[] lockedOrders, CancellationToken token)
    {
        var rows = new List<PurchaseInvoiceServiceLineBindingRow>();
        foreach (var group in invoice.ServiceLineMatches.GroupBy(match => (match.OrderId, match.OrderLineId)))
        {
            var first = group.First();
            if (!lockedOrders.Contains(first.OrderId)) throw new InvalidOperationException("Fatura bağı sipariş kilidi gerektirir.");
            var order = await dbContext.Orders.AsNoTracking().SingleOrDefaultAsync(row => row.Id == first.OrderId, token);
            var line = await dbContext.OrderLines.AsNoTracking()
                .SingleOrDefaultAsync(row => row.OrderId == first.OrderId && row.LineId == first.OrderLineId, token);
            var billed = await dbContext.InvoiceServiceLineBindings.AsNoTracking()
                .Where(row => row.OrderId == first.OrderId && row.OrderLineId == first.OrderLineId)
                .SumAsync(row => (decimal?)row.Quantity, token) ?? 0m;
            if (order is null || line is null || order.Version != first.OrderVersion || order.Status != (int)PurchaseOrderStatus.Approved
                || order.SupplierPartyId != invoice.SupplierPartyId || order.CompanyAccountId != invoice.CompanyAccountId
                || order.CurrencyId != invoice.CurrencyId || !line.IsService || line.Kind != (int)PurchaseOrderLineKind.General
                || line.ProductId != first.ProductId || line.UnitId != first.UnitId
                || InvoiceableServiceQuantity(line.Ordered, line.Cancelled, line.Closed) != first.InvoiceableQuantity
                || ServiceShareScale(line.UnitIsKilogram, line.UnitIsMeasure) != first.QuantityScale
                || billed != first.PreviouslyInvoicedQuantity)
                throw new PurchasingRuleException(PurchaseIncomingInvoice.SourceMismatch, "Faturalanan hizmet satırı kaynağı değişti.");
            if (billed + group.Sum(match => match.Quantity) > first.InvoiceableQuantity)
                throw new PurchasingRuleException(PurchaseIncomingInvoice.ServiceLineOverInvoiced,
                    "Hizmet satırının faturalanan toplamı siparişin iptal ve kapanış dışı miktarını aşamaz.");
            rows.AddRange(group.Select(match => new PurchaseInvoiceServiceLineBindingRow
            {
                CompanyId = invoice.CompanyId, InvoiceId = invoice.Id, InvoiceLineId = match.InvoiceLineId,
                OrderId = match.OrderId, OrderLineId = match.OrderLineId, OrderVersion = match.OrderVersion, Quantity = match.Quantity,
            }));
        }
        return rows;
    }

    /// <summary>
    /// #1293 A P2-1, SINAN-CEVAP 7581557712: a service line is invoiced at most up to its ordered − cancelled − closed quantity (it
    /// has no accepted share), so a cancelled or closed remainder is never billed; after a cancel or closure it equals the invoiced quantity.
    /// </summary>
    internal static decimal InvoiceableServiceQuantity(decimal ordered, decimal cancelled, decimal closed) => ordered - cancelled - closed;

    /// <summary>
    /// #1293 A P3-2. Uygulama ayrıntısı (geri alınabilir): the scale a service share keeps, from the order line's stored unit kind —
    /// sefer/adet (piece) whole, kg and saat at the shared quantity scale. The Settings saat profile scale (2) is not read here.
    /// </summary>
    internal static int ServiceShareScale(bool unitIsKilogram, bool unitIsMeasure) => Quantity.AllowedScale(
        unitIsKilogram ? QuantityUnit.Kilogram : unitIsMeasure ? QuantityUnit.Measure : QuantityUnit.Piece);

    /// <summary>
    /// SINAN-CEVAP 7581557712 (#1189, "Evet, faturasız kalan kapansın"): reads, under the order's general-line locks (the same locks the
    /// invoice match takes), the quantity incoming invoices bound to each of the order's service lines and gives it to the aggregate,
    /// so a remainder cancel or a line closure moves only the uninvoiced remainder. Returns what it gave.
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, decimal>> BindInvoicedServiceQuantitiesAsync(PurchaseOrder order, CancellationToken token)
    {
        var serviceLines = order.Lines.Where(line => line.IsService && line.Kind == PurchaseOrderLineKind.General).Select(line => line.Id).ToArray();
        if (serviceLines.Length == 0) return new Dictionary<Guid, decimal>();
        var invoiced = await dbContext.InvoiceServiceLineBindings.AsNoTracking()
            .Where(row => row.OrderId == order.Id && serviceLines.Contains(row.OrderLineId))
            .GroupBy(row => row.OrderLineId)
            .Select(group => new { LineId = group.Key, Quantity = group.Sum(row => row.Quantity) })
            .ToDictionaryAsync(row => row.LineId, row => row.Quantity, token);
        order.BindInvoicedServiceQuantities(invoiced.ToDictionary(pair => pair.Key,
            pair => Quantity.Of(pair.Value, order.Lines.Single(line => line.Id == pair.Key).Quantity.Unit)));
        return invoiced;
    }

    /// <summary>
    /// SINAN-CEVAP 7581557712: fail-closed re-check after the domain ran — no service line's invoice cap (ordered − cancelled − closed)
    /// fell below its invoiced quantity, so an invoiced quantity is never recorded as cancelled or closed.
    /// </summary>
    private static void RequireInvoicedServiceQuantitiesKept(PurchaseOrder order, IReadOnlyDictionary<Guid, decimal> invoiced)
    {
        foreach (var (lineId, quantity) in invoiced)
        {
            var line = order.Lines.Single(candidate => candidate.Id == lineId);
            if (InvoiceableServiceQuantity(line.Quantity.Value, line.CancelledQuantity.Value, line.ClosedQuantity.Value) < quantity)
                throw new InvalidOperationException("Faturalanan hizmet miktarı iptal veya kapanışa girdi.");
        }
    }

    private sealed record InvoicedServiceLineJsonV1(Guid LineId, decimal Quantity);

    /// <summary>
    /// SINAN-CEVAP 7581557712: the cancel's held-back invoiced service quantities as stored JSON (ordered by line id), or null when no
    /// service line was invoiced.
    /// </summary>
    internal static string? InvoicedServiceLinesJson(IReadOnlyDictionary<Guid, decimal>? invoiced) =>
        invoiced is null || !invoiced.Any(pair => pair.Value > 0m) ? null
            : JsonSerializer.Serialize(invoiced.Where(pair => pair.Value > 0m).OrderBy(pair => pair.Key)
                .Select(pair => new InvoicedServiceLineJsonV1(pair.Key, pair.Value)).ToArray());

    /// <summary>
    /// SINAN-CEVAP 7581557712: reads a stored cancel's held-back invoiced service quantities back for the replay, fail-closed: each
    /// names a distinct general service line of this order with a positive quantity in that line's unit; anything else is not a
    /// history this store wrote.
    /// </summary>
    internal static IReadOnlyDictionary<Guid, Quantity> InvoicedServiceLinesOf(PurchaseOrderCancellationHistoryRow cancellation,
        IReadOnlyList<PurchaseOrderLineRow> lines)
    {
        if (cancellation.InvoicedServiceLinesJson is null) return new Dictionary<Guid, Quantity>();
        InvoicedServiceLineJsonV1[]? entries;
        try { entries = JsonSerializer.Deserialize<InvoicedServiceLineJsonV1[]>(cancellation.InvoicedServiceLinesJson); }
        catch (JsonException) { entries = null; }
        if (entries is null || entries.Length == 0 || entries.Select(entry => entry.LineId).Distinct().Count() != entries.Length)
            throw new InvalidOperationException("Kayıtlı iptalin faturalanan hizmet miktarları okunamadı.");
        var result = new Dictionary<Guid, Quantity>();
        foreach (var entry in entries)
        {
            var line = lines.SingleOrDefault(candidate => candidate.LineId == entry.LineId);
            if (line is null || !line.IsService || line.Kind != (int)PurchaseOrderLineKind.General || entry.Quantity <= 0m)
                throw new InvalidOperationException("Kayıtlı iptalin faturalanan hizmet miktarı bu siparişin hizmet satırına ait değil.");
            result[entry.LineId] = Quantity.Of(entry.Quantity, UnitOf(line.UnitIsKilogram, line.UnitIsMeasure));
        }

        return result;
    }

    /// <summary>
    /// #1293 B review 3 P2-1, SINAN-CEVAP 7581557712: the order with each service line's CURRENT invoiced quantity bound, for the
    /// cancel-impact preview only (read untracked, no lock, nothing written), so the preview shows what the cancel would move.
    /// </summary>
    public async Task<StoredPurchaseOrder?> FindOrderForCancelImpactAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        var stored = await FindOrderAsync(orderId, cancellationToken);
        if (stored is not null) await BindInvoicedServiceQuantitiesAsync(stored.Order, cancellationToken);
        return stored;
    }
}
