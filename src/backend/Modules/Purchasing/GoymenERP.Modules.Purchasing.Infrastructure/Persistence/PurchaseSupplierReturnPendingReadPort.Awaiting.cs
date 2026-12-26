using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchaseSupplierReturnPendingReadPort
{
    internal const string AwaitsReturnInvoice = "ReturnInvoice";
    internal const string AwaitsPurchaseInvoice = "PurchaseInvoice";
    private const int AwaitingScan = 100;

    /// <summary>ALS-D157: reads the recorded returns oldest first until the page is full; what waits is decided per returned portion.</summary>
    internal static async Task<IReadOnlyList<PurchaseSupplierReturnAwaitingInvoiceV1>> ReadAwaitingAsync(PurchasingDbContext database, Guid companyId,
        RecordVisibilityV1 visibility, int skip, int take, CancellationToken cancellationToken)
    {
        const int recorded = (int)PurchaseSupplierReturnStatus.Recorded;
        var found = new List<PurchaseSupplierReturnAwaitingInvoiceV1>();
        // ROL-D60: the returns the reader does not see are left out before the page is filled.
        for (var offset = 0; found.Count < skip + take; offset += AwaitingScan)
        {
            var rows = await database.SupplierReturns.AsNoTracking().VisibleTo(visibility, database).Where(row => row.Status == recorded)
                .OrderBy(row => row.OccurredAtUtc).ThenBy(row => row.ReturnId).Skip(offset).Take(AwaitingScan).ToArrayAsync(cancellationToken);
            if (rows.Length == 0) break;
            var portions = await PortionsAsync(database, rows, cancellationToken);
            var receipts = portions.Select(portion => portion.GoodsAcceptanceId).Distinct().ToArray();
            var invoices = await ReadInvoicesOfAsync(database, companyId, receipts, cancellationToken);
            var returnIds = rows.Select(row => row.ReturnId).ToArray();
            var shares = await database.SupplierReturnInvoiceShares.AsNoTracking()
                .Where(row => returnIds.Contains(row.SupplierReturnId) && !row.Released).ToArrayAsync(cancellationToken);
            var orderIds = portions.Select(portion => portion.OrderId).Distinct().ToArray();
            var orders = await database.Orders.AsNoTracking().Where(row => orderIds.Contains(row.Id))
                .Select(row => new { row.Id, row.SupplierPartyId, row.DocumentNumber }).ToDictionaryAsync(row => row.Id, cancellationToken);
            var lines = await database.OrderLines.AsNoTracking().Where(row => orderIds.Contains(row.OrderId))
                .Select(row => new { row.OrderId, row.LineId, row.ProductId, row.UnitId }).ToDictionaryAsync(row => (row.OrderId, row.LineId), cancellationToken);
            var settled = PurchaseInvoiceClosureUses.Settled(await PurchaseInvoiceClosureUses.ReadAsync(database, companyId,
                orders.Values.Select(order => order.SupplierPartyId).Distinct().ToArray(), cancellationToken));
            var returned = rows.ToDictionary(row => row.ReturnId, row => row);
            foreach (var portion in portions.OrderBy(item => returned[item.SupplierReturnId].OccurredAtUtc).ThenBy(item => item.SupplierReturnId)
                .ThenBy(item => item.SupplierReturnLineId))
            {
                if (Awaited(portion, invoices, shares, returned[portion.SupplierReturnId].UndoQuantity,
                    settled.GetValueOrDefault(portion.SupplierReturnId)) is not { } waits) continue;
                var order = orders[portion.OrderId]; var line = lines[(portion.OrderId, portion.OrderLineId)];
                found.Add(new(waits.Awaits, portion.SupplierReturnId, portion.SupplierReturnLineId, order.SupplierPartyId, portion.OrderId, order.DocumentNumber,
                    portion.OrderLineId, portion.GoodsAcceptanceId, line.ProductId, line.UnitId,
                    waits.Quantity is { } quantity ? PurchaseSupplierReturnInvoiceWireV1.Text(quantity) : null,
                    PurchaseSupplierReturnInvoiceWireV1.Text(waits.Kilograms), returned[portion.SupplierReturnId].OccurredAtUtc.ToUniversalTime()));
            }
        }

        return found.Skip(skip).Take(take).ToArray();
    }

    /// <summary>
    /// The rule, free of the database; null: nothing waits. A return an invoice already left out is settled, and so is one whose
    /// invoice was closed because all its goods went back: <paramref name="settled"/> of the return's <paramref name="returned"/>, both in
    /// the purchase unit. The rest still waits, its kilograms in the same ratio. An invoice closed in expectation of a corrected one settles nothing.
    /// </summary>
    internal static (string Awaits, decimal? Quantity, decimal Kilograms)? Awaited(PurchaseSupplierReturnPortion portion,
        IReadOnlyCollection<PurchaseIncomingInvoiceSnapshot> invoices, IReadOnlyList<PurchaseSupplierReturnInvoiceShareRow> shares,
        decimal? returned, decimal settled)
    {
        var own = shares.Where(share => share.SupplierReturnId == portion.SupplierReturnId && share.SupplierReturnLineId == portion.SupplierReturnLineId).ToArray();
        if (invoices.Any(invoice => portion.BilledBy(invoice) is not null))
        {
            var kilograms = portion.BilledKg - own.Sum(share => share.QuantityKg);
            return kilograms > 0m && invoices.Any(invoice => CanStillBill(invoice, portion, shares))
                ? (AwaitsReturnInvoice, portion.Quantity - own.Sum(share => share.Quantity), kilograms) : null;
        }

        if (own.Length != 0 || portion.BilledKg <= 0m || (settled > 0m && settled >= returned)
            || invoices.Any(invoice => invoice.Matches.Any(match => match.AcceptanceId == portion.GoodsAcceptanceId && match.ServiceTypeId is null)))
            return null;
        // A return without its purchase quantity cannot be compared: all of it stays visible.
        if (settled <= 0m || returned is not { } whole) return (AwaitsPurchaseInvoice, portion.Quantity, portion.BilledKg);
        // Which part of a return in several parts was settled is not known: no quantity is claimed for one of them.
        return (AwaitsPurchaseInvoice, portion.Quantity == whole ? whole - settled : null,
            decimal.Round(portion.BilledKg * (whole - settled) / whole, PurchaseIncomingInvoice.MaximumStoredScale, MidpointRounding.ToZero));
    }
}
