using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// AG-080 / R6: Purchasing's answer to "how much of this invoice waits for a return invoice". Reads Purchasing's own rows only and
/// writes nothing. An amount is answered only when approved return invoices cover everything that waits; it is never estimated.
/// </summary>
public sealed class PurchaseSupplierReturnPendingReadPort(PurchasingDbContext dbContext, ICompanyContext companyContext)
    : IPurchaseSupplierReturnPendingReadPortV1
{
    private const int MaximumInvoices = 200;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<PurchaseSupplierReturnPendingV1>> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> invoiceIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(invoiceIds);
        if (!companyContext.IsResolved || companyId == Guid.Empty || companyContext.CompanyId != companyId)
            throw new InvalidOperationException("Bekleyen iade yalnız çözümlenmiş şirket bağlamında okunur.");
        var asked = invoiceIds.ToArray();
        if (asked.Length > MaximumInvoices || asked.Contains(Guid.Empty) || asked.Distinct().Count() != asked.Length)
            throw new ArgumentException("Fatura kimlikleri dolu, tekil ve en fazla 200 olmalıdır.", nameof(invoiceIds));
        if (asked.Length == 0) return [];

        var acceptances = await dbContext.InvoiceReceiptBindings.AsNoTracking().Where(row => asked.Contains(row.InvoiceId))
            .Select(row => row.AcceptanceId).Distinct().ToArrayAsync(cancellationToken);
        // Every invoice that billed one of these receipts competes for the same returned goods.
        var related = await dbContext.InvoiceReceiptBindings.AsNoTracking().Where(row => acceptances.Contains(row.AcceptanceId))
            .Select(row => row.InvoiceId).Distinct().ToArrayAsync(cancellationToken);
        var invoices = await ReadInvoicesAsync(dbContext, companyId, asked.Union(related).ToArray(), cancellationToken);
        if (asked.Any(id => !invoices.ContainsKey(id)))
            throw new InvalidOperationException("Sorulan alış faturası bu şirkette bulunamadı."); // Fail closed: unknown is not "nothing waits".
        var portions = await ReadPortionsAsync(dbContext, acceptances, cancellationToken);
        var returnIds = portions.Select(portion => portion.SupplierReturnId).Distinct().ToArray();
        var shares = await dbContext.SupplierReturnInvoiceShares.AsNoTracking()
            .Where(row => returnIds.Contains(row.SupplierReturnId) && !row.Released).ToArrayAsync(cancellationToken);
        var documentIds = shares.Select(share => share.ReturnInvoiceId).Distinct().ToArray();
        var documents = await dbContext.SupplierReturnInvoices.AsNoTracking().Where(row => documentIds.Contains(row.ReturnInvoiceId))
            .ToDictionaryAsync(row => row.ReturnInvoiceId, cancellationToken);
        return asked.Select(id => Answer(invoices[id], invoices.Values, portions, shares, documents)).ToArray();
    }

    /// <summary>The rule, free of the database. <paramref name="shares"/> are living shares only.</summary>
    internal static PurchaseSupplierReturnPendingV1 Answer(PurchaseIncomingInvoiceSnapshot invoice,
        IReadOnlyCollection<PurchaseIncomingInvoiceSnapshot> related, IReadOnlyList<PurchaseSupplierReturnPortion> portions,
        IReadOnlyList<PurchaseSupplierReturnInvoiceShareRow> shares, IReadOnlyDictionary<Guid, PurchaseSupplierReturnInvoiceRow> documents)
    {
        var returns = new List<PurchaseSupplierReturnPendingReturnV1>();
        var waiting = new HashSet<Guid>();
        var unpriced = false;
        foreach (var portion in portions)
        {
            var own = shares.Where(share => share.SupplierReturnId == portion.SupplierReturnId
                && share.SupplierReturnLineId == portion.SupplierReturnLineId).ToArray();
            foreach (var share in own.Where(share => share.OriginalInvoiceId == invoice.Id))
            {
                var document = documents.TryGetValue(share.ReturnInvoiceId, out var found) ? found : throw PurchaseSupplierReturnPortion.Unreadable();
                if (document.Status == (int)PurchaseSupplierReturnInvoiceStatus.FinanceAccepted) continue;
                returns.Add(new(portion.SupplierReturnId, portion.SupplierReturnLineId, portion.GoodsAcceptanceId, share.QuantityKg,
                    share.ReturnInvoiceId, false));
                waiting.Add(document.ReturnInvoiceId);
            }

            var open = portion.BilledKg - own.Sum(share => share.QuantityKg);
            if (open < 0m) throw PurchaseSupplierReturnPortion.Unreadable();
            if (open == 0m || !CanStillBill(invoice, portion, shares)) continue;
            returns.Add(new(portion.SupplierReturnId, portion.SupplierReturnLineId, portion.GoodsAcceptanceId, open, null,
                related.Any(other => other.Id != invoice.Id && CanStillBill(other, portion, shares))));
            unpriced = true;
        }

        if (returns.Count == 0) return new(invoice.Id, PurchaseSupplierReturnPendingStatesV1.None, null, invoice.CurrencyId, invoice.Version, []);
        var pending = waiting.Select(id => documents[id]).ToArray();
        // A draft's amount may still change; an approved or final one is frozen.
        return unpriced || pending.Any(document => document.PayableAmount is null || document.Status == (int)PurchaseSupplierReturnInvoiceStatus.Draft)
            ? new(invoice.Id, PurchaseSupplierReturnPendingStatesV1.AmountUnavailable, null, invoice.CurrencyId, invoice.Version, returns)
            : new(invoice.Id, PurchaseSupplierReturnPendingStatesV1.Amount, pending.Sum(document => document.PayableAmount!.Value),
                invoice.CurrencyId, invoice.Version, returns);
    }

    /// <summary>The invoice billed this receipt and return invoices do not cover its whole billed share yet.</summary>
    private static bool CanStillBill(PurchaseIncomingInvoiceSnapshot invoice, PurchaseSupplierReturnPortion portion,
        IReadOnlyList<PurchaseSupplierReturnInvoiceShareRow> shares) => portion.BilledBy(invoice) is { } match
        && shares.Where(share => share.OriginalInvoiceId == invoice.Id && share.GoodsAcceptanceId == portion.GoodsAcceptanceId)
            .Sum(share => share.Quantity) < match.Quantity;

    internal static async Task<Dictionary<Guid, PurchaseIncomingInvoiceSnapshot>> ReadInvoicesAsync(PurchasingDbContext database, Guid companyId,
        Guid[] invoiceIds, CancellationToken cancellationToken)
    {
        var rows = await database.IncomingInvoiceRevisions.AsNoTracking().Where(row => invoiceIds.Contains(row.InvoiceId)
            && row.Version == database.IncomingInvoiceRevisions.Where(item => item.CompanyId == row.CompanyId && item.InvoiceId == row.InvoiceId)
                .Max(item => item.Version)).ToArrayAsync(cancellationToken);
        return rows.Select(row =>
        {
            var snapshot = JsonSerializer.Deserialize<PurchaseIncomingInvoiceSnapshot>(row.SnapshotJson, Json);
            if (snapshot is null || snapshot.CompanyId != companyId || snapshot.Id != row.InvoiceId || snapshot.Version != row.Version
                || (int)snapshot.Status != row.Status) throw new InvalidOperationException("Kayıtlı alış faturası okunamadı.");
            _ = snapshot.Restore();
            return snapshot;
        }).ToDictionary(snapshot => snapshot.Id);
    }

    private static async Task<IReadOnlyList<PurchaseSupplierReturnPortion>> ReadPortionsAsync(PurchasingDbContext database, Guid[] acceptances,
        CancellationToken cancellationToken)
    {
        if (acceptances.Length == 0) return [];
        // A lineage return may name a receipt only inside its parts: those returns are read by the receipts' suppliers.
        var suppliers = await (from acceptance in database.Acceptances.AsNoTracking()
                               join order in database.Orders.AsNoTracking() on acceptance.OrderId equals order.Id
                               where acceptances.Contains(acceptance.AcceptanceId)
                               select order.SupplierPartyId).Distinct().ToArrayAsync(cancellationToken);
        const int recorded = (int)PurchaseSupplierReturnStatus.Recorded;
        var rows = await (from row in database.SupplierReturns.AsNoTracking()
                          join order in database.Orders.AsNoTracking() on row.OrderId equals order.Id
                          where row.Status == recorded && (acceptances.Contains(row.GoodsAcceptanceId)
                              || (row.LineagePartsJson != null && suppliers.Contains(order.SupplierPartyId)))
                          select row).ToArrayAsync(cancellationToken);
        return (await PortionsAsync(database, rows, cancellationToken))
            .Where(portion => acceptances.Contains(portion.GoodsAcceptanceId)).ToArray();
    }

    internal static async Task<IReadOnlyList<PurchaseSupplierReturnPortion>> PortionsAsync(PurchasingDbContext database,
        IReadOnlyCollection<PurchaseSupplierReturnRow> rows, CancellationToken cancellationToken)
    {
        var lineIds = rows.SelectMany(row => PurchaseSupplierReturnPortion.Of(row, _ => false)).Select(portion => portion.OrderLineId)
            .Distinct().ToArray();
        var kilogram = await database.OrderLines.AsNoTracking().Where(line => lineIds.Contains(line.LineId))
            .ToDictionaryAsync(line => line.LineId, line => line.UnitIsKilogram, cancellationToken);
        return rows.SelectMany(row => PurchaseSupplierReturnPortion.Of(row,
            lineId => kilogram.TryGetValue(lineId, out var isKilogram) ? isKilogram : throw PurchaseSupplierReturnPortion.Unreadable())).ToArray();
    }
}
