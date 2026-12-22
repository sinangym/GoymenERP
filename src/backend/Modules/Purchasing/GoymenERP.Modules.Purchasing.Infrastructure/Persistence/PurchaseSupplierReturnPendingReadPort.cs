using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// AG-080 / R6: Purchasing's answer to "how much of this invoice waits for a return invoice". Reads Purchasing's own rows only and
/// writes nothing. Approved documents count with their frozen amounts; the rest is priced by the same calculator as the document itself.
/// Whatever that calculator cannot answer stays unavailable; it is never taken as zero.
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
        // The approved returns of the same original lines, also of receipts nobody asked about, decide the last return's remainder.
        var documents = await dbContext.SupplierReturnInvoices.AsNoTracking()
            .Where(row => documentIds.Contains(row.ReturnInvoiceId) || asked.Contains(row.OriginalInvoiceId))
            .ToDictionaryAsync(row => row.ReturnInvoiceId, cancellationToken);
        return asked.Select(id => Answer(invoices[id], invoices.Values, portions, shares, documents)).ToArray();
    }

    /// <summary>The rule, free of the database. <paramref name="shares"/> are living shares only.</summary>
    internal static PurchaseSupplierReturnPendingV1 Answer(PurchaseIncomingInvoiceSnapshot invoice,
        IReadOnlyCollection<PurchaseIncomingInvoiceSnapshot> related, IReadOnlyList<PurchaseSupplierReturnPortion> portions,
        IReadOnlyList<PurchaseSupplierReturnInvoiceShareRow> shares, IReadOnlyDictionary<Guid, PurchaseSupplierReturnInvoiceRow> documents)
    {
        var returns = new List<PurchaseSupplierReturnPendingReturnV1>();
        var frozen = new HashSet<Guid>();
        var open = new Dictionary<Guid, decimal>(); // Original line -> returned quantity without an approved amount.
        var billable = new Dictionary<Guid, decimal>(); // Receipt -> its billed quantity that no living document holds.
        var unavailable = false;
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
                if (document.Status != (int)PurchaseSupplierReturnInvoiceStatus.Draft) { frozen.Add(document.ReturnInvoiceId); continue; }
                unavailable |= portion.IsQuantityReturn;
                open[share.OriginalInvoiceLineId] = open.GetValueOrDefault(share.OriginalInvoiceLineId) + share.Quantity;
            }

            var openKg = portion.BilledKg - own.Sum(share => share.QuantityKg);
            if (openKg < 0m) throw PurchaseSupplierReturnPortion.Unreadable();
            if (openKg == 0m || !CanStillBill(invoice, portion, shares)) continue;
            returns.Add(new(portion.SupplierReturnId, portion.SupplierReturnLineId, portion.GoodsAcceptanceId, openKg, null,
                related.Any(other => other.Id != invoice.Id && CanStillBill(other, portion, shares))));
            if (portion.Quantity is not { } quantity || portion.IsQuantityReturn) { unavailable = true; continue; }
            var match = portion.BilledBy(invoice)!;
            var left = billable.TryGetValue(portion.GoodsAcceptanceId, out var known) ? known
                : match.Quantity - shares.Where(share => share.OriginalInvoiceId == invoice.Id && share.GoodsAcceptanceId == portion.GoodsAcceptanceId)
                    .Sum(share => share.Quantity);
            var take = Math.Min(quantity - own.Sum(share => share.Quantity), left); // An invoice never waits for more than it billed.
            if (take < 0m) throw PurchaseSupplierReturnPortion.Unreadable();
            billable[portion.GoodsAcceptanceId] = left - take;
            unavailable |= take == 0m && left > 0m; // Kilograms are open but no purchase quantity is: not zero money.
            if (take > 0m) open[match.InvoiceLineId] = open.GetValueOrDefault(match.InvoiceLineId) + take;
        }

        if (returns.Count == 0) return new(invoice.Id, PurchaseSupplierReturnPendingStatesV1.None, null, invoice.CurrencyId, invoice.Version, []);
        var amount = frozen.Sum(id => documents[id].PayableAmount ?? throw PurchaseSupplierReturnPortion.Unreadable());
        if (!unavailable && open.Count != 0)
        {
            var priors = PurchaseSupplierReturnInvoiceStore.Priors(documents.Values.Where(row => row.OriginalInvoiceId == invoice.Id), invoice.CompanyId);
            var original = new PurchaseSupplierReturnInvoiceOriginal(invoice.Id, invoice.Version, invoice.AdmissionId ?? Guid.Empty, invoice.SupplierPartyId,
                invoice.CompanyAccountId, invoice.CurrencyId, invoice.FunctionalCurrencyId, invoice.MoneyScale, invoice.FunctionalScale,
                invoice.OfficialRate, invoice.Source.InvoiceDate);
            foreach (var (lineId, quantity) in open)
            {
                var line = PurchaseSupplierReturnInvoiceCalculator.Calculate(invoice.Lines.Single(item => item.Id == lineId), original,
                    priors[lineId].ToArray(), quantity);
                unavailable |= line.Review.Count != 0;
                amount += line.Amounts.Payable;
            }
        }

        return unavailable
            ? new(invoice.Id, PurchaseSupplierReturnPendingStatesV1.AmountUnavailable, null, invoice.CurrencyId, invoice.Version, returns)
            : new(invoice.Id, PurchaseSupplierReturnPendingStatesV1.Amount, amount, invoice.CurrencyId, invoice.Version, returns);
    }

    /// <summary>The same question for the preparer: which returned goods of this invoice still have no document. Null: unknown invoice.</summary>
    internal static async Task<IReadOnlyList<PurchaseSupplierReturnInvoiceCandidateV1>?> ReadCandidatesAsync(PurchasingDbContext database,
        Guid companyId, Guid invoiceId, CancellationToken cancellationToken)
    {
        if (!(await ReadInvoicesAsync(database, companyId, [invoiceId], cancellationToken)).TryGetValue(invoiceId, out var invoice)) return null;
        if (invoice.Status != PurchaseIncomingInvoiceStatus.FinanceAccepted) return [];
        var acceptances = invoice.Matches.Where(match => match.ServiceTypeId is null).Select(match => match.AcceptanceId).Distinct().ToArray();
        var portions = await ReadPortionsAsync(database, acceptances, cancellationToken);
        var returnIds = portions.Select(portion => portion.SupplierReturnId).Distinct().ToArray();
        return Candidates(invoice, portions, await database.SupplierReturnInvoiceShares.AsNoTracking()
            .Where(row => returnIds.Contains(row.SupplierReturnId) && !row.Released).ToArrayAsync(cancellationToken));
    }

    internal static IReadOnlyList<PurchaseSupplierReturnInvoiceCandidateV1> Candidates(PurchaseIncomingInvoiceSnapshot invoice,
        IReadOnlyList<PurchaseSupplierReturnPortion> portions, IReadOnlyList<PurchaseSupplierReturnInvoiceShareRow> shares)
    {
        var items = new List<PurchaseSupplierReturnInvoiceCandidateV1>();
        foreach (var portion in portions)
        {
            var own = shares.Where(share => share.SupplierReturnId == portion.SupplierReturnId
                && share.SupplierReturnLineId == portion.SupplierReturnLineId).ToArray();
            var openKg = portion.BilledKg - own.Sum(share => share.QuantityKg);
            if (openKg < 0m) throw PurchaseSupplierReturnPortion.Unreadable();
            if (openKg == 0m || !CanStillBill(invoice, portion, shares)) continue;
            var match = portion.BilledBy(invoice)!;
            decimal? take = null;
            if (portion.Quantity is { } quantity)
            {
                var open = quantity - own.Sum(share => share.Quantity);
                var left = match.Quantity - shares.Where(share => share.OriginalInvoiceId == invoice.Id
                    && share.GoodsAcceptanceId == portion.GoodsAcceptanceId).Sum(share => share.Quantity);
                take = Math.Min(open, left);
                if (take <= 0m) continue;
                // The rest belongs to another invoice of the receipt: its kilograms stay with it, never rounded up.
                if (take < open) openKg = decimal.Round(openKg * take.Value / open, PurchaseIncomingInvoice.MaximumStoredScale, MidpointRounding.ToZero);
            }

            items.Add(new(match.InvoiceLineId, portion.SupplierReturnId, portion.SupplierReturnLineId, portion.GoodsAcceptanceId, portion.OrderId,
                portion.OrderLineId, take is { } value ? PurchaseSupplierReturnInvoiceWireV1.Text(value) : null, PurchaseSupplierReturnInvoiceWireV1.Text(openKg)));
        }

        return items;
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
