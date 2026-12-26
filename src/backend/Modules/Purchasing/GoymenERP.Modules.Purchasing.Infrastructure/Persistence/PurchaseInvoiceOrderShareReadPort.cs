using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>FNS-D277: answers <see cref="IPurchaseInvoiceOrderShareReadPortV1"/> from the invoice's own frozen record. Untracked, creates nothing.</summary>
internal sealed class PurchaseInvoiceOrderShareReadPort(PurchasingDbContext database, ICompanyContext company) : IPurchaseInvoiceOrderShareReadPortV1
{
    public async Task<PurchaseInvoiceOrderShareAnswerV1> ReadAsync(Guid companyId, Guid invoiceId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Deny-first: without the caller's resolved company there is no tenant filter to read under.
        if (!company.IsResolved || company.CompanyId == Guid.Empty || company.CompanyId != companyId)
            throw new InvalidOperationException("Fatura payı yalnız çözümlenmiş şirket bağlamında okunur.");
        if (invoiceId == Guid.Empty || !await database.IncomingInvoices.AsNoTracking().AnyAsync(row => row.InvoiceId == invoiceId, cancellationToken))
            return new(PurchaseInvoiceOrderShareOutcomeV1.NotFound, invoiceId);
        PurchaseIncomingInvoice invoice; var parts = new List<PurchaseSupplierReturnAmountPart>(); Guid[] documents = [];
        try
        {
            invoice = (await PurchaseSupplierReturnPendingReadPort.ReadInvoicesAsync(database, companyId, [invoiceId], cancellationToken))[invoiceId].Restore();
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException or System.Text.Json.JsonException)
        {
            return new(PurchaseInvoiceOrderShareOutcomeV1.Unavailable, invoiceId);
        }

        if (invoice.Status is not (PurchaseIncomingInvoiceStatus.FinancePending or PurchaseIncomingInvoiceStatus.FinanceAccepted)
            || invoice.FinalizedVersion is not { } version || invoice.AdmissionId is not { } admission)
            return new(PurchaseInvoiceOrderShareOutcomeV1.NotFinal, invoiceId);
        try
        {
            var pending = (await PurchaseSupplierReturnPendingReadPort.PreparedAsync(database, companyId, [invoiceId], cancellationToken))(invoiceId, parts);
            // Held at an unknown amount: no order's part can be told either.
            if (pending.State == PurchaseSupplierReturnPendingStatesV1.AmountUnavailable) return new(PurchaseInvoiceOrderShareOutcomeV1.Unavailable, invoiceId);
            // A document Finance accepted between the two reads is in the first one already.
            var held = pending.Returns.Select(item => item.ReturnInvoiceId).OfType<Guid>().Distinct().ToArray();
            var accepted = await database.SupplierReturnInvoices.AsNoTracking().Where(row => row.OriginalInvoiceId == invoiceId && !held.Contains(row.ReturnInvoiceId)
                && row.Status == (int)PurchaseSupplierReturnInvoiceStatus.FinanceAccepted).OrderBy(row => row.ReturnInvoiceId).ToArrayAsync(cancellationToken);
            foreach (var row in accepted) PurchaseSupplierReturnAmountPart.Add(parts, row, companyId);
            documents = [.. held.Concat(accepted.Select(row => row.ReturnInvoiceId)).Order()];
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException or System.Text.Json.JsonException)
        {
            return new(PurchaseInvoiceOrderShareOutcomeV1.Unavailable, invoiceId);
        }

        var billed = invoice.Matches.Select(item => item.OrderId).Concat(invoice.ServiceLineMatches.Select(item => item.OrderId)).Distinct().ToArray();
        var parents = await database.OrderServiceMemberships.AsNoTracking().Where(row => billed.Contains(row.ServiceOrderId))
            .Select(row => new { row.ServiceOrderId, row.OrderId }).Distinct().ToDictionaryAsync(row => row.ServiceOrderId, row => row.OrderId, cancellationToken);
        // The service documents of one mixed order are one order here, so a line that bills two of them is not a line of two orders.
        var shares = PurchaseInvoiceOrderShares.Of(invoice, order => parents.GetValueOrDefault(order, order));
        // Goods come back to the order that bought them; a service document has none.
        var proved = parts.Where(part => part.Orders.Count == 1).GroupBy(part => part.Orders.Single(), part => part.Amount).ToDictionary(group => group.Key, group => group.Sum());
        var orders = shares.Keys.Union(proved.Keys).Order()
            .Select(order => new PurchaseInvoiceOrderShareV1(order, shares.GetValueOrDefault(order), proved.GetValueOrDefault(order))).ToArray();
        return new(PurchaseInvoiceOrderShareOutcomeV1.Found, invoiceId, version, admission, invoice.CurrencyId, invoice.Amounts.Payable,
            Array.AsReadOnly(orders), invoice.Amounts.Payable - orders.Sum(order => order.PayAmount))
        { UnprovenReturnedAmount = parts.Where(part => part.Orders.Count != 1).Sum(part => part.Amount), ReturnInvoiceIds = documents };
    }
}
