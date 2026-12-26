using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D277 + FNS-D290 (kural): how much of a supplier invoice an order's advance may still close — the order's CERTAIN open
/// minimum. One rule for the proposal, its approval and the hand allocation:
/// <code>
/// certain(order) = max(0, verified share − what the order's own advances closed − the order's returned goods − uncertain)
/// uncertain      = what was closed without an order (unlinked payment, card, offset, …) + returned goods of unproven order
/// </code>
/// never above the invoice's open amount less its pending return. The uncertain part lowers the invoice once; whose part it
/// was is not known, so it is held back from every order's minimum. Returned goods bound to an order lower that order alone,
/// before and after Finance accepts the return invoice. It is a lower bound, not "what was paid for the order".
/// </summary>
internal static class FinanceInvoiceOrderShares
{
    /// <summary>The certain open minimum per order; an order the invoice does not verifiably bill is absent (nothing certain).</summary>
    internal sealed record Certain(IReadOnlyDictionary<Guid, FinanceExactDecimalText> ByOrder,
        IReadOnlyDictionary<Guid, FinanceExactDecimalText> IfReturnsWereProven)
    {
        internal FinanceExactDecimalText Of(Guid order) => ByOrder.TryGetValue(order, out var value) ? value : Zero();

        /// <summary>Null: the amount fits. Otherwise the one reason it does not.</summary>
        internal string? Refusal(Guid order, FinanceExactDecimalText amount) => amount.CompareTo(Of(order)) <= 0 ? null
            : IfReturnsWereProven.TryGetValue(order, out var proven) && amount.CompareTo(proven) <= 0
                ? FinanceSupplierAdvanceCodesV1.ReturnShareUnproven : FinanceSupplierAdvanceCodesV1.ExceedsOrderShare;
    }

    /// <summary>
    /// Measured in the caller's transaction, under the supplier account's lock. Null: the share, the pending return or a stored
    /// amount cannot be read, or the producer's invoice is not the one Finance holds — nothing is certain and the caller waits.
    /// </summary>
    internal static async Task<Certain?> ReadAsync(FinanceDbContext database, IFinanceInvoiceOrderSharePortV1? shares,
        IFinanceSupplierReturnPendingPortV1? returns, Guid companyId, Guid invoiceId, Guid currencyId,
        CancellationToken cancellationToken, IReadOnlyList<FinanceOpenItemRow>? newItems = null)
    {
        if (shares is null) return null;
        FinanceInvoiceOrderShareAnswerV1 answer;
        var pending = Zero();
        try
        {
            answer = await shares.ReadAsync(companyId, invoiceId, cancellationToken);
            if (returns is not null && newItems is null)
            {
                var read = await returns.ReadAsync(companyId, [invoiceId], cancellationToken);
                var own = read.Available ? read.Invoices.Where(x => x.InvoiceId == invoiceId).ToArray() : [];
                if (own.Length != 1 || own[0].CurrencyId != currencyId
                    || !FinanceExactDecimalText.TryParseNonNegative(own[0].PendingPayable, out pending))
                    return null;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
        if (answer is not { Outcome: FinanceInvoiceOrderShareOutcomeV1.Found, Payable: { } payableText, Orders: { } orders }
            || answer.InvoiceId != invoiceId || answer.CurrencyId != currencyId
            || !FinanceExactDecimalText.TryParseNonNegative(payableText, out var payable)
            || !FinanceExactDecimalText.TryParseNonNegative(answer.UnprovenReturnedAmount, out var unproven))
            return null;

        // The payable is read after the producer's answers (the AG-080 bridge order): a return accepted in between only holds back more.
        const string installment = FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment;
        var items = newItems is not null
            ? newItems.Select(x => (x.Id, x.OriginalAmountText, x.OutstandingAmountText)).ToList()
            : (await database.OpenItems.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.SourceKind == installment && x.SourceId == invoiceId)
                .Select(x => new { x.Id, x.OriginalAmountText, x.OutstandingAmountText }).ToListAsync(cancellationToken))
                .Select(x => (x.Id, x.OriginalAmountText, x.OutstandingAmountText)).ToList();
        var original = Zero();
        var open = Zero();
        foreach (var item in items)
        {
            if (!FinanceExactDecimalText.TryParseNonNegative(item.OriginalAmountText, out var first)
                || !FinanceExactDecimalText.TryParseNonNegative(item.OutstandingAmountText, out var left))
                return null;
            original = original.Add(first);
            open = open.Add(left);
        }
        if (items.Count == 0 || original.CompareTo(payable) != 0 || open.CompareTo(original) > 0) return null;

        var itemIds = items.Select(x => x.Id).ToArray();
        var linked = newItems is not null ? [] : await database.PaymentAllocations.AsNoTracking()
            .Where(x => x.CompanyId == companyId && itemIds.Contains(x.OpenItemId) && x.Status == FinanceAllocationStatuses.Active)
            .Join(database.SupplierAdvanceLinks.AsNoTracking().Where(x => x.CompanyId == companyId), x => x.PaymentId, x => x.PaymentId,
                (allocation, link) => new { link.PurchaseOrderId, link.CurrencyId, allocation.AmountText })
            .ToListAsync(cancellationToken);
        var closedByOrder = new Dictionary<Guid, FinanceExactDecimalText>();
        foreach (var row in linked)
        {
            // A link always carries the order's currency; an allocation in another one is money of no known part of this invoice.
            if (row.CurrencyId != currencyId) continue;
            if (!FinanceExactDecimalText.TryParsePositive(row.AmountText, out var amount)) return null;
            closedByOrder[row.PurchaseOrderId] = closedByOrder.TryGetValue(row.PurchaseOrderId, out var sum) ? sum.Add(amount) : amount;
        }
        // The accepted return documents Purchasing named: their credit is a known part of what the invoice closed. One it did not
        // name stays money of unknown order.
        var documents = (answer.ReturnInvoiceIds ?? []).Distinct().ToArray();
        var credits = newItems is not null || documents.Length == 0 ? [] : await database.CustomerReturnCredits.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.SourceKind == FinanceCustomerReturnCreditRules.SupplierSourceKind
                && x.OriginalInvoiceId == invoiceId && documents.Contains(x.DocumentId))
            .Select(x => new { x.CurrencyId, x.AppliedAmountText }).ToListAsync(cancellationToken);
        var accepted = Zero();
        foreach (var credit in credits)
        {
            if (credit.CurrencyId != currencyId || !FinanceExactDecimalText.TryParseNonNegative(credit.AppliedAmountText, out var applied))
                return null;
            accepted = accepted.Add(applied);
        }
        return Measure(orders, original, open, closedByOrder, unproven, accepted, pending);
    }

    /// <summary>The rule itself, pure. Null when the verified shares are unreadable, repeated or pass the invoice.</summary>
    internal static Certain? Measure(IReadOnlyList<FinanceInvoiceOrderShareV1> orders, FinanceExactDecimalText original,
        FinanceExactDecimalText open, IReadOnlyDictionary<Guid, FinanceExactDecimalText> closedByOrder,
        FinanceExactDecimalText unprovenReturned, FinanceExactDecimalText acceptedReturns, FinanceExactDecimalText pendingReturn)
    {
        var verified = new Dictionary<Guid, FinanceExactDecimalText>();
        var returned = new Dictionary<Guid, FinanceExactDecimalText>();
        var total = Zero();
        var allReturned = unprovenReturned;
        foreach (var order in orders)
        {
            if (order.PurchaseOrderId == Guid.Empty || !FinanceExactDecimalText.TryParseNonNegative(order.VerifiedAmount, out var amount)
                || !FinanceExactDecimalText.TryParseNonNegative(order.ReturnedAmount, out var back)
                || !verified.TryAdd(order.PurchaseOrderId, amount))
                return null;
            returned[order.PurchaseOrderId] = back;
            total = total.Add(amount);
            allReturned = allReturned.Add(back);
        }
        if (total.CompareTo(original) > 0) return null;
        // What an order's advances closed beyond its verified share (a free advance after its order closed) is not certainly its own:
        // like money without an order it may have paid any part of the invoice.
        var own = verified.ToDictionary(x => x.Key, x => closedByOrder.TryGetValue(x.Key, out var closed) ? Lower(closed, x.Value) : Zero());
        var ownTotal = own.Values.Aggregate(Zero(), (sum, value) => sum.Add(value));
        var closedTotal = original.Subtract(open);
        if (ownTotal.CompareTo(closedTotal) > 0) return null;
        // An accepted return is counted by its order (or as unproven) below, never a second time as money without an order.
        var withoutOrder = Less(closedTotal.Subtract(ownTotal), Lower(acceptedReturns, allReturned));
        var reach = Less(open, pendingReturn);
        Dictionary<Guid, FinanceExactDecimalText> Minimum(FinanceExactDecimalText uncertain) => verified.ToDictionary(x => x.Key,
            x => Lower(Less(Less(Less(x.Value, own[x.Key]), returned[x.Key]), uncertain), reach));
        return new Certain(Minimum(withoutOrder.Add(unprovenReturned)), Minimum(withoutOrder));
    }

    private static FinanceExactDecimalText Less(FinanceExactDecimalText value, FinanceExactDecimalText taken) =>
        value.CompareTo(taken) <= 0 ? Zero() : value.Subtract(taken);

    private static FinanceExactDecimalText Lower(FinanceExactDecimalText a, FinanceExactDecimalText b) => a.CompareTo(b) <= 0 ? a : b;

    private static FinanceExactDecimalText Zero() => new(0, 0);
}
