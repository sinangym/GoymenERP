using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D263: the part of an account's incoming money that waits for a decision — an advance refund, or the customer's own
/// payment. Until somebody decides it is nobody's: it is not paid back to the customer and pays for no cash sale.
/// </summary>
internal static class FinanceUndecidedReceipts
{
    /// <summary>
    /// The undistributed money under review among what <c>FinanceSalesPartyRiskReadPortV1.UnallocatedPaymentsAsync</c> counts
    /// for the account: at most what may be a refund of the receiving account's open advances
    /// (<see cref="FinanceAdvanceRefundsV1.UnderReview"/>), and at most the account's own share of those receipts. A receipt
    /// transferred here is measured against the account that received it, so a transfer does not decide it. A reversed or
    /// rejected receipt, a marked refund part and a receipt chosen as the customer's are not in it, so it falls by itself.
    /// Takes no lock: a caller that writes from the answer already holds the account's. Null: unreadable, never zero.
    /// </summary>
    internal static async Task<FinanceExactDecimalText?> AmountAsync(FinanceDbContext database, Guid companyId,
        Guid companyAccountId, Guid currencyId, CancellationToken cancellationToken)
    {
        var receipt = MoneyEventKinds.ManualBankReceiptRecorded;
        const int assignment = FinanceBalanceAssignmentKinds.Receipt;
        var approved = ReversalProposalStatuses.Approved;
        var rows = await database.MoneyEvents.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.CurrencyId == currencyId && x.Kind == receipt
                && (x.CompanyAccountId == companyAccountId || database.PartyBalanceAssignments.Any(a => a.CompanyId == companyId
                    && a.Kind == assignment && a.SourceId == x.SourceId && a.CurrentAccountId == companyAccountId))
                && !database.ReversalProposals.Any(r => r.CompanyId == companyId && r.Status == approved
                    && r.OriginalSourceId == x.SourceId)
                && !database.ReceiptRejections.Any(r => r.CompanyId == companyId && r.OriginalSourceId == x.SourceId))
            .Select(x => new
            {
                x.SourceId, x.PartyId, x.CompanyAccountId,
                Unallocated = database.SourceAllocationStates.Where(s => s.CompanyId == companyId && s.SourceId == x.SourceId)
                    .Select(s => s.UnallocatedAmountText).FirstOrDefault() ?? x.AmountText,
                Source = database.ReceiptDrafts.Where(s => s.CompanyId == companyId && s.Id == x.SourceId)
                    .Select(s => new { s.Purpose, s.AdvanceAmountText }).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        var zero = new FinanceExactDecimalText(System.Numerics.BigInteger.Zero, 0);
        if (rows.Count == 0) return zero;
        var ids = rows.Select(x => x.SourceId).ToArray();
        var assigned = (await database.PartyBalanceAssignments.AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.Kind == assignment && ids.Contains(a.SourceId))
            .ToListAsync(cancellationToken)).ToLookup(a => a.SourceId);

        var total = zero;
        foreach (var received in rows.GroupBy(x => x.CompanyAccountId))
        {
            var here = zero;
            foreach (var row in received)
            {
                if (ShareOf(row.PartyId, row.CompanyAccountId, currencyId, row.Unallocated, assigned[row.SourceId].ToArray(),
                        companyAccountId) is not { } share
                    || FinanceAdvanceRefundsV1.Unmarked(row.Source?.Purpose, row.Source?.AdvanceAmountText, share) is not { } part)
                    return null;
                here = here.Add(part);
            }
            if (here.IsZero) continue;
            if (await FinanceAdvanceRefundsV1.OpenAdvancesAsync(database, companyId, received.Key, currencyId, cancellationToken)
                    is not { } advances
                || await FinanceAdvanceRefundsV1.UnmarkedAsync(database, companyId, received.Key, currencyId, cancellationToken)
                    is not { } unmarked)
                return null;
            var review = FinanceAdvanceRefundsV1.UnderReview(unmarked.Receipts, FinanceAdvanceRefundsV1.Left(advances));
            total = total.Add(here.CompareTo(review) <= 0 ? here : review);
        }
        return total;
    }

    private static string? ShareOf(Guid partyId, Guid accountId, Guid currencyId, string unallocated,
        IReadOnlyList<FinancePartyBalanceAssignmentRow> assigned, Guid companyAccountId)
    {
        try
        {
            return new FinanceAllocationPositions(partyId, accountId, currencyId, unallocated, assigned).All()
                .SingleOrDefault(x => x.CompanyAccountId == companyAccountId)?.AvailableAmount ?? "0";
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
