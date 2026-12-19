using System.Security.Cryptography;
using System.Text;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// KK-1b (FNS-D201 E-42; SINAN-CEVAP Issue #1189 7872683579 item 2): a supplier invoice paid by the company card closes the
/// supplier's payable without a money event, so the party ledger names it itself: one debit row on the card payment's day
/// (<see cref="PartyLedgerEntryKind.CompanyCardPayment"/>) and, for a cancelled one, one credit row on its cancellation day
/// (<see cref="PartyLedgerEntryKind.CompanyCardPaymentCancellation"/>). The payable item's own row stays as admitted.
/// </summary>
public sealed partial class PartyLedgerService
{
    private sealed record CompanyCardPaymentRead(Guid SpendId, Guid CurrencyId, string AmountText, DateOnly SpentOn,
        DateTimeOffset CreatedAtUtc, int Status, DateOnly? CancelledOn, DateTimeOffset? ClosedAtUtc);

    /// <summary>The account's card payment rows in the range (both bounds inclusive; null is unbounded), or null when a stored
    /// shape is broken (the ledger is then withheld, never partial).</summary>
    private async Task<List<PartyLedgerFact>?> CompanyCardPaymentFactsAsync(Guid partyId, Guid accountId, DateOnly? lower,
        DateOnly? upper, int take, CancellationToken cancellationToken)
    {
        // #1492 review B P3-3: the payment rows (by their day) and the cancellation rows (by theirs) are read separately, each up
        // to the cap, so a range of many cancellations is never cut by payments outside it; a full read trips the caller's cap.
        var spends = from spend in dbContext.CompanyCardSpends.AsNoTracking()
                     join item in dbContext.OpenItems.AsNoTracking()
                         on new { spend.CompanyId, Id = spend.PayableOpenItemId!.Value } equals new { item.CompanyId, item.Id }
                     where spend.PayableOpenItemId != null && item.PartyId == partyId && item.CompanyAccountId == accountId
                     select new { spend, item.CurrencyId };
        var paid = await spends.Where(x => (lower == null || x.spend.SpentOn >= lower) && (upper == null || x.spend.SpentOn <= upper))
            .OrderBy(x => x.spend.SpentOn).ThenBy(x => x.spend.Id).Take(take)
            .Select(x => new CompanyCardPaymentRead(x.spend.Id, x.CurrencyId, x.spend.AmountText, x.spend.SpentOn,
                x.spend.CreatedAtUtc, x.spend.Status, x.spend.CancelledOn, x.spend.ClosedAtUtc)).ToListAsync(cancellationToken);
        var undone = await spends.Where(x => x.spend.CancelledOn != null && (lower == null || x.spend.CancelledOn >= lower)
                && (upper == null || x.spend.CancelledOn <= upper))
            .OrderBy(x => x.spend.CancelledOn).ThenBy(x => x.spend.Id).Take(take)
            .Select(x => new CompanyCardPaymentRead(x.spend.Id, x.CurrencyId, x.spend.AmountText, x.spend.SpentOn,
                x.spend.CreatedAtUtc, x.spend.Status, x.spend.CancelledOn, x.spend.ClosedAtUtc)).ToListAsync(cancellationToken);
        var reads = paid.Concat(undone).DistinctBy(x => x.SpendId).ToList();
        var facts = new List<PartyLedgerFact>(reads.Count);
        foreach (var read in reads)
        {
            var cancelled = read.Status == FinanceCompanyCardStates.SpendCancelled;
            if ((!cancelled && (read.Status != FinanceCompanyCardStates.SpendRecorded || read.CancelledOn is not null))
                || (cancelled && (read.CancelledOn is not { } day || day < read.SpentOn || read.ClosedAtUtc is null))) return null;
            if (Within(read.SpentOn, lower, upper))
                facts.Add(new PartyLedgerFact(PartyLedgerEntryKind.CompanyCardPayment, read.SpendId, read.SpentOn, read.CreatedAtUtc,
                    read.CurrencyId, read.AmountText, read.SpendId, null, null, null, null));
            if (cancelled && Within(read.CancelledOn!.Value, lower, upper))
                facts.Add(new PartyLedgerFact(PartyLedgerEntryKind.CompanyCardPaymentCancellation, CardCancellationEntryId(read.SpendId),
                    read.CancelledOn.Value, read.ClosedAtUtc!.Value, read.CurrencyId, read.AmountText, read.SpendId, read.SpendId,
                    null, null, null));
        }
        return facts;

        static bool Within(DateOnly day, DateOnly? low, DateOnly? high) => (low is null || day >= low) && (high is null || day <= high);
    }

    /// <summary>A stable row id for a card payment's cancellation row (the spend id names the payment row itself).</summary>
    internal static Guid CardCancellationEntryId(Guid spendId)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"goymenerp.company-card-payment.v1|{spendId:N}|cancellation"));
        var guid = bytes[..16];
        guid[6] = (byte)((guid[6] & 0x0F) | 0x50);
        guid[8] = (byte)((guid[8] & 0x3F) | 0x80);
        return new Guid(guid, bigEndian: true);
    }
}
