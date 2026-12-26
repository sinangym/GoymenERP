using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// ALS-D157, ALS-D168: what the closed and the waiting invoices of these suppliers took of the recorded returns. A return explains each unit once, so this is the ONE
/// set read by the next closure, by the match and by the list of awaited invoices. The caller of a command holds the order's lock.
/// </summary>
internal static class PurchaseInvoiceClosureUses
{
    public static async Task<IReadOnlyList<PurchaseIncomingInvoiceSnapshot>> ReadAsync(PurchasingDbContext database,
        Guid companyId, Guid[] suppliers, CancellationToken cancellationToken)
    {
        const int closed = (int)PurchaseIncomingInvoiceStatus.Closed, waiting = (int)PurchaseIncomingInvoiceStatus.AwaitingCorrection;
        var ids = await (from row in database.IncomingInvoiceRevisions.AsNoTracking()
                         join invoice in database.IncomingInvoices.AsNoTracking() on row.InvoiceId equals invoice.InvoiceId
                         where (row.Status == closed || row.Status == waiting) && suppliers.Contains(invoice.SupplierPartyId)
                         select row.InvoiceId).Distinct().ToArrayAsync(cancellationToken);
        if (ids.Length == 0) return [];
        return [.. (await PurchaseSupplierReturnPendingReadPort.ReadInvoicesAsync(database, companyId, ids, cancellationToken)).Values
            .Where(invoice => invoice.Closure is not null)];
    }

    /// <summary>
    /// Settled for good, per return: the invoice of these goods came and was closed because they all went back. An invoice that
    /// waits for a corrected one settles nothing, nor does its own end: the corrected one may bill the returned goods again.
    /// </summary>
    public static IReadOnlyDictionary<Guid, decimal> Settled(IEnumerable<PurchaseIncomingInvoiceSnapshot> closed) =>
        closed.Where(invoice => invoice.Closure!.Kind == PurchaseInvoiceClosureKind.GoodsReturned).SelectMany(invoice => invoice.Closure!.Returns)
            .GroupBy(goods => goods.SupplierReturnId).ToDictionary(group => group.Key, group => group.Sum(goods => goods.Quantity));

    /// <summary>
    /// How much of a return the other invoices took, without the chain of <paramref name="previous"/>. Invoices that corrected each other
    /// bill the same goods, so a chain took the most any one of them did: a later, smaller one frees nothing for another invoice.
    /// </summary>
    public static decimal Taken(IReadOnlyCollection<PurchaseIncomingInvoiceSnapshot> closed, Guid supplierReturn, Guid? previous)
    {
        var first = Chains(closed);
        var own = previous is { } id ? first.GetValueOrDefault(id, id) : (Guid?)null;
        return closed.Where(invoice => first[invoice.Id] != own).GroupBy(invoice => first[invoice.Id])
            .Sum(chain => chain.Max(invoice => invoice.Closure!.Returns.Where(goods => goods.SupplierReturnId == supplierReturn).Sum(goods => goods.Quantity)));
    }

    /// <summary>The first invoice of each one's chain. A chain that comes back to itself is a broken record: nothing is answered from it.</summary>
    public static IReadOnlyDictionary<Guid, Guid> Chains(IReadOnlyCollection<PurchaseIncomingInvoiceSnapshot> closed)
    {
        var earlier = closed.ToDictionary(invoice => invoice.Id, invoice => invoice.Closure!.PreviousInvoiceId);
        return earlier.Keys.ToDictionary(id => id, id =>
        {
            var seen = new HashSet<Guid>(); var invoice = id;
            while (earlier.GetValueOrDefault(invoice) is { } before)
            {
                if (!seen.Add(invoice)) throw new PurchasingServiceException(503, "service_unavailable");
                invoice = before;
            }
            return invoice;
        });
    }
}
