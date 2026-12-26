namespace GoymenERP.Modules.Purchasing.Domain.Invoices;

/// <summary>
/// FNS-D277: the part of each invoice line that is proved to belong to one order. A line whose matches all name one order is that order's as a
/// whole. A line of several orders is shared only when the split follows from the matches themselves: every order bought at the same price and the
/// matched quantities are the whole line, so a share is that quantity × the invoice's own price. Otherwise nobody is named: a ratio of the
/// expected amounts would be a suggestion, not a payment. Shares are rounded down; the kuruş that is left belongs to no order either.
/// </summary>
public static class PurchaseInvoiceOrderShares
{
    /// <param name="orderOf">The order the user sees for a matched one (a mixed order's service document → its parent); null: the order itself.</param>
    public static IReadOnlyDictionary<Guid, decimal> Of(PurchaseIncomingInvoice invoice, Func<Guid, Guid>? orderOf = null)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var result = new Dictionary<Guid, decimal>();
        foreach (var line in invoice.Lines)
        {
            var parts = invoice.Matches.Where(item => item.InvoiceLineId == line.Id).Select(item => (item.OrderId, item.ExpectedNet, item.Quantity))
                .Concat(invoice.ServiceLineMatches.Where(item => item.InvoiceLineId == line.Id).Select(item => (item.OrderId, item.ExpectedNet, item.Quantity)))
                .Select(item => (Order: orderOf?.Invoke(item.OrderId) ?? item.OrderId, Price: item.ExpectedNet / item.Quantity, item.Quantity)).ToArray();
            var orders = parts.GroupBy(part => part.Order).ToArray();
            if (orders.Length > 1 && (parts.Select(part => part.Price).Distinct().Count() > 1 || parts.Sum(part => part.Quantity) != line.Quantity)) continue;
            foreach (var order in orders)
                result[order.Key] = result.GetValueOrDefault(order.Key) + (orders.Length == 1 ? line.Amounts.Payable
                    : decimal.Round(line.Amounts.Payable * order.Sum(part => part.Quantity) / line.Quantity, invoice.MoneyScale, MidpointRounding.ToZero));
        }

        return result;
    }
}
