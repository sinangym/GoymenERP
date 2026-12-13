using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FX-D (FNS-D159, FNS-D6): the party ledger rows of cross-currency allocations. Currencies are never added together, so
/// a TRY receipt that settled a USD invoice would otherwise leave a TRY credit and a USD debit standing although the
/// invoice is closed. Each such allocation adds a pair derived from the allocation row itself — no money event, no
/// second fact: the source side in the source currency on the reverse side of the receipt (debit) or payment (credit),
/// and the item side in the item currency on the reverse side of the receivable (credit) or payable (debit). A release
/// (by the allocation command or an invoice cancellation) adds the reversing pair on its own day. The account is the
/// allocation's beneficiary (its explicit party/account, else the item's), the same one the allocation spent.
/// </summary>
internal static class FinancePartyLedgerConversions
{
    private sealed record Row(Guid Id, bool Payment, Guid SourceId, Guid OpenItemId, Guid SourceCurrencyId, string SourceAmount,
        Guid ItemCurrencyId, string ItemAmount, DateOnly? EconomicDate, DateTimeOffset CreatedAtUtc, int Status,
        DateOnly? ReleaseEconomicDate, DateTimeOffset? ReleasedAtUtc);

    public static async Task<IReadOnlyList<PartyLedgerFact>?> ReadAsync(FinanceDbContext database, Guid partyId,
        Guid accountId, DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        var receipts = await (from allocation in database.Allocations.AsNoTracking()
                join item in database.OpenItems.AsNoTracking() on allocation.OpenItemId equals item.Id
                where allocation.ItemCurrencyId != null
                    && (allocation.AllocationPartyId ?? item.PartyId) == partyId
                    && (allocation.AllocationAccountId ?? item.CompanyAccountId) == accountId
                select new Row(allocation.Id, false, allocation.SourceId, allocation.OpenItemId, allocation.CurrencyId,
                    allocation.AmountText, allocation.ItemCurrencyId!.Value, allocation.ItemAmountText!,
                    allocation.EconomicDate, allocation.CreatedAtUtc, allocation.Status, allocation.ReleaseEconomicDate,
                    allocation.ReleasedAtUtc))
            .ToListAsync(cancellationToken);
        var payments = await (from allocation in database.PaymentAllocations.AsNoTracking()
                join item in database.OpenItems.AsNoTracking() on allocation.OpenItemId equals item.Id
                where allocation.ItemCurrencyId != null
                    && (allocation.AllocationPartyId ?? item.PartyId) == partyId
                    && (allocation.AllocationAccountId ?? item.CompanyAccountId) == accountId
                select new Row(allocation.Id, true, allocation.PaymentId, allocation.OpenItemId, allocation.CurrencyId,
                    allocation.AmountText, allocation.ItemCurrencyId!.Value, allocation.ItemAmountText!,
                    allocation.EconomicDate, allocation.CreatedAtUtc, allocation.Status, allocation.ReleaseEconomicDate,
                    allocation.ReleasedAtUtc))
            .ToListAsync(cancellationToken);

        var facts = new List<PartyLedgerFact>();
        foreach (var row in receipts.Concat(payments))
        {
            var createdOn = row.EconomicDate ?? DateOnly.FromDateTime(row.CreatedAtUtc.UtcDateTime);
            var (sourceKind, itemKind) = row.Payment
                ? (PartyLedgerEntryKind.CurrencyConversionCredit, PartyLedgerEntryKind.CurrencyConversionDebit)
                : (PartyLedgerEntryKind.CurrencyConversionDebit, PartyLedgerEntryKind.CurrencyConversionCredit);
            if (Within(createdOn, from, to))
            {
                facts.Add(new PartyLedgerFact(sourceKind, row.Id, createdOn, row.CreatedAtUtc, row.SourceCurrencyId,
                    row.SourceAmount, row.SourceId, null, null, null, null));
                facts.Add(new PartyLedgerFact(itemKind, row.Id, createdOn, row.CreatedAtUtc, row.ItemCurrencyId,
                    row.ItemAmount, row.OpenItemId, null, null, null, null));
            }

            if (row.Status == FinanceAllocationStatuses.Active)
            {
                continue;
            }

            if (row.Status != FinanceAllocationStatuses.Released || row.ReleasedAtUtc is not { } releasedAt)
            {
                return null;
            }

            var releasedOn = row.ReleaseEconomicDate ?? DateOnly.FromDateTime(releasedAt.UtcDateTime);
            if (Within(releasedOn, from, to))
            {
                facts.Add(new PartyLedgerFact(Reverse(sourceKind), row.Id, releasedOn, releasedAt, row.SourceCurrencyId,
                    row.SourceAmount, row.SourceId, row.Id, null, null, null));
                facts.Add(new PartyLedgerFact(Reverse(itemKind), row.Id, releasedOn, releasedAt, row.ItemCurrencyId,
                    row.ItemAmount, row.OpenItemId, row.Id, null, null, null));
            }
        }

        return facts;
    }

    private static bool Within(DateOnly day, DateOnly? from, DateOnly? to) =>
        (from is null || day >= from.Value) && (to is null || day <= to.Value);

    private static PartyLedgerEntryKind Reverse(PartyLedgerEntryKind kind) => kind == PartyLedgerEntryKind.CurrencyConversionDebit
        ? PartyLedgerEntryKind.CurrencyConversionReversalCredit
        : PartyLedgerEntryKind.CurrencyConversionReversalDebit;
}
