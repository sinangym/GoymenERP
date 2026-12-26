using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D312 ("mal iadesi karşılığı"): money a supplier pays back for returned goods their invoice no longer held. A receipt
/// marked so names one accepted return; what it pays is frozen on the receipt in its recording save under the account's lock —
/// at most what the return still has to be paid, so a receivable is never closed twice; the rest is unmarked money. Partial
/// payments add up. Amounts are derived from the rows each time: a reversed or rejected receipt opens the receivable again by
/// itself. It is another kind than an advance refund (<see cref="FinanceAdvanceRefundsV1"/>) and moves no advance.
/// </summary>
internal static class FinanceSupplierReturnRefunds
{
    internal sealed record SupplierReturn(Guid Id, Guid DocumentId, DateOnly BusinessDate, Guid CompanyAccountId, Guid CurrencyId,
        FinanceExactDecimalText Due, FinanceExactDecimalText Left);

    /// <summary>The account's returns in one currency that left something to be paid back, oldest first; null when unreadable.</summary>
    internal static Task<IReadOnlyList<SupplierReturn>?> OpenReturnsAsync(FinanceDbContext database, Guid companyId,
        Guid companyAccountId, Guid currencyId, CancellationToken cancellationToken) =>
        ReadAsync(database, companyId, database.CustomerReturnCredits.Where(x => x.CompanyAccountId == companyAccountId
            && x.CurrencyId == currencyId), cancellationToken);

    /// <summary>All returns of the supplier, over every account and currency.</summary>
    internal static Task<IReadOnlyList<SupplierReturn>?> OfPartyAsync(FinanceDbContext database, Guid companyId, Guid partyId,
        CancellationToken cancellationToken) =>
        ReadAsync(database, companyId, database.CustomerReturnCredits.Where(x => x.PartyId == partyId), cancellationToken);

    /// <summary>
    /// The part of a receipt of <paramref name="amountText"/> that pays <paramref name="returnId"/>, or the refusal code: not a
    /// return of this account and currency with a receivable, or already paid in full.
    /// </summary>
    internal static async Task<(string? Part, string? Refusal)> PartAsync(FinanceDbContext database, Guid companyId,
        Guid companyAccountId, Guid currencyId, Guid returnId, string amountText, CancellationToken cancellationToken)
    {
        if (await OpenReturnsAsync(database, companyId, companyAccountId, currencyId, cancellationToken) is not { } returns
            || !FinanceExactDecimalText.TryParsePositive(amountText, out var amount))
            return (null, ManualReceiptPurposeCodesV1.ReturnUnreadable);
        if (returns.SingleOrDefault(x => x.Id == returnId) is not { } chosen)
            return (null, ManualReceiptPurposeCodesV1.ReturnNotFound);
        if (chosen.Left.IsZero) return (null, ManualReceiptPurposeCodesV1.ReturnSettled);
        return ((amount.CompareTo(chosen.Left) <= 0 ? amount : chosen.Left).Text, null);
    }

    private static async Task<IReadOnlyList<SupplierReturn>?> ReadAsync(FinanceDbContext database, Guid companyId,
        IQueryable<FinanceCustomerReturnCreditRow> query, CancellationToken cancellationToken)
    {
        var rows = await query.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.SourceKind == FinanceCustomerReturnCreditRules.SupplierSourceKind)
            .OrderBy(x => x.BusinessDate).ThenBy(x => x.AcceptedAtUtc).ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.DocumentId, x.BusinessDate, x.CompanyAccountId, x.CurrencyId, x.AdvanceAmountText })
            .ToListAsync(cancellationToken);
        if (rows.Count == 0) return [];
        var ids = rows.Select(x => x.Id).ToArray();
        var approved = ReversalProposalStatuses.Approved;
        var refund = (int)ManualReceiptPurposeV1.SupplierReturnRefund;
        var paid = await database.ReceiptDrafts.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.Purpose == refund && x.RefundsReturnId != null
                && ids.Contains(x.RefundsReturnId.Value) && x.Stage == ReceiptStages.Recorded
                && !database.ReversalProposals.Any(r => r.CompanyId == companyId && r.Status == approved && r.OriginalSourceId == x.Id)
                && !database.ReceiptRejections.Any(r => r.CompanyId == companyId && r.OriginalSourceId == x.Id))
            .Select(x => new { ReturnId = x.RefundsReturnId!.Value, x.AdvanceAmountText }).ToListAsync(cancellationToken);
        var byReturn = paid.ToLookup(x => x.ReturnId, x => x.AdvanceAmountText);
        var returns = new List<SupplierReturn>();
        foreach (var row in rows)
        {
            if (!FinanceExactDecimalText.TryParseNonNegative(row.AdvanceAmountText, out var due)) return null;
            if (due.IsZero) continue;
            var left = due;
            foreach (var text in byReturn[row.Id])
            {
                if (!FinanceExactDecimalText.TryParseNonNegative(text ?? string.Empty, out var part) || part.CompareTo(left) > 0) return null;
                left = left.Subtract(part);
            }
            returns.Add(new(row.Id, row.DocumentId, row.BusinessDate, row.CompanyAccountId, row.CurrencyId, due, left));
        }
        return returns;
    }
}
