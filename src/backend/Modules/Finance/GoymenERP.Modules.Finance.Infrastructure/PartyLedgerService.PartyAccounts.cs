using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

public sealed partial class PartyLedgerService
{
    /// <summary>
    /// Every party account of the context company (tenant-filtered <see cref="FinanceDbContext"/>) that has a recorded
    /// fact the party ledger reads, ordered by party then account. The one list the period carry snapshot and the dated
    /// company-wide party balance both read, so neither can leave an account out that the other counts.
    /// </summary>
    internal static async Task<IReadOnlyList<(Guid PartyId, Guid AccountId)>> ListAccountsWithFactsAsync(
        FinanceDbContext db, CancellationToken cancellationToken)
    {
        var parties = await db.MoneyEvents.AsNoTracking().Select(x => new { x.PartyId, AccountId = x.CompanyAccountId })
            .Union(db.OutgoingMoneyEvents.Select(x => new { x.PartyId, AccountId = x.CompanyAccountId }))
            .Union(db.GivenInstrumentMovements.Select(x => new { x.PartyId, AccountId = x.CompanyAccountId }))
            // P2-f1a: an endorsement's two sides — the instrument's customer account and the endorsee supplier account.
            .Union(db.CustomerInstruments.Where(x => x.EndorseePartyId != null)
                .Select(x => new { x.PartyId, AccountId = x.CompanyAccountId }))
            .Union(db.CustomerInstruments.Where(x => x.EndorseePartyId != null && x.EndorseeCompanyAccountId != null)
                .Select(x => new { PartyId = x.EndorseePartyId!.Value, AccountId = x.EndorseeCompanyAccountId!.Value }))
            // P2-f2: an opening instrument's customer account (its opening pair, or the receivable it re-opened).
            .Union(db.CustomerInstruments.Where(x => x.OpeningStatus != null)
                .Select(x => new { x.PartyId, AccountId = x.CompanyAccountId }))
            .Union(db.OpenItems.Select(x => new { x.PartyId, AccountId = x.CompanyAccountId }))
            .Union(db.OpeningBalanceMovements.Where(x => x.TargetKind == FinanceOpeningBalanceService.PartyAccountKind && x.PartyId.HasValue)
                .Select(x => new { PartyId = x.PartyId!.Value, AccountId = x.TargetId }))
            .Union(db.PartyBalanceTransfers.Select(x => new { PartyId = x.PredecessorPartyId, AccountId = x.PredecessorAccountId }))
            .Union(db.PartyBalanceTransfers.Select(x => new { PartyId = x.SuccessorPartyId, AccountId = x.SuccessorAccountId }))
            .ToListAsync(cancellationToken);
        return [.. parties.OrderBy(x => x.PartyId).ThenBy(x => x.AccountId).Select(x => (x.PartyId, x.AccountId))];
    }
}
