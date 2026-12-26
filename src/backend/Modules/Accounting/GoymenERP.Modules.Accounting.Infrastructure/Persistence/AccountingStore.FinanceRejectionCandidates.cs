using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingStore
{
    /// <summary>
    /// The read-only choice list for the S9a-2 command. It uses the command's own eligibility functions
    /// (<see cref="FinanceRejectionPostedJournalIdsAsync"/>, <see cref="JournalReversalStandsAsync"/>), so a journal listed
    /// as not standing is one the command accepts and a standing one is one it refuses.
    /// </summary>
    public async Task<AccountingFinanceRejectionReversalCandidatesV1?> ListFinanceRejectionReversalCandidatesAsync(Guid eventId,
        CancellationToken cancellationToken = default)
    {
        var companyId = RequireResolvedCompany();
        var rejection = await dbContext.FinanceRejectionReversals.AsNoTracking()
            .Where(x => x.EventId == eventId).Select(x => new { x.SourceKind, x.SourceId }).SingleOrDefaultAsync(cancellationToken);
        if (rejection is null) return null;
        var journalIds = await FinanceRejectionPostedJournalIdsAsync(rejection.SourceKind, rejection.SourceId, cancellationToken);
        var journals = await dbContext.Journals.AsNoTracking().Where(x => journalIds.Contains(x.Id))
            .OrderBy(x => x.AccountingDate).ThenBy(x => x.Id)
            .Select(x => new
            {
                x.Id, x.Kind, x.PeriodId, x.TransactionDate, x.AccountingDate, x.CurrencyId, x.PostingPurpose,
                Debit = dbContext.JournalLines.Where(line => line.JournalId == x.Id).Sum(line => line.Debit),
            }).ToListAsync(cancellationToken);
        var codes = journals.Count == 0 ? new Dictionary<Guid, string>() : await CurrencyCodesAsync(cancellationToken);
        var items = new List<AccountingFinanceRejectionReversalCandidateV1>(journals.Count);
        foreach (var x in journals)
            items.Add(new(x.Id, ((JournalKind)x.Kind).ToString(), x.PeriodId, x.TransactionDate, x.AccountingDate, x.CurrencyId,
                Canonical(x.Debit), x.PostingPurpose, await JournalReversalStandsAsync(x.Id, cancellationToken),
                codes.GetValueOrDefault(x.CurrencyId)));
        RequireCompany(companyId);
        return new(companyId, eventId, items);
    }

    /// <summary>
    /// The Settings owner's currency codes (labels) through the existing candidate port of this store's company. A missing
    /// port, an unreadable source or a malformed list is a store refusal (the read answers 503), never a guessed code.
    /// </summary>
    private async Task<Dictionary<Guid, string>> CurrencyCodesAsync(CancellationToken cancellationToken)
    {
        if (generalManagerCurrencies is null)
            throw Refused(AccountingStoreCodes.ProviderUnavailable, "Para birimi kodları Ayarlar'dan okunamıyor.");
        try
        {
            var candidates = MoneyCurrencyCandidatesV1.EnsureWellFormed(
                await generalManagerCurrencies.GetMoneyCurrencyCandidatesAsync(cancellationToken));
            return candidates.ToDictionary(x => x.CurrencyId, x => x.Code);
        }
        catch (SettingsPrerequisiteException)
        {
            throw Refused(AccountingStoreCodes.ProviderUnavailable, "Para birimi kodları Ayarlar'dan okunamadı.");
        }
    }

    /// <summary>
    /// The posted journals of a rejected source (more than one when the manual draft command reused its id). S9p: a party
    /// reversal's original is a posted source voucher of the same document kind (any version: the accountant chooses).
    /// </summary>
    private Task<List<Guid>> FinanceRejectionPostedJournalIdsAsync(string sourceKind, Guid sourceId, CancellationToken cancellationToken) =>
        AccountingFinanceRejectionReversalInboxV1.HasSourceVoucherOriginal(sourceKind)
            ? PartyOriginalJournalIdsAsync(sourceKind, sourceId, cancellationToken)
            : FinanceRejectionPostedJournalIdsAsync(sourceId, cancellationToken);

    private Task<List<Guid>> FinanceRejectionPostedJournalIdsAsync(Guid sourceId, CancellationToken cancellationToken) =>
        dbContext.NormalJournalDrafts.AsNoTracking()
            .Where(x => x.SourceId == sourceId && x.Status == (int)NormalJournalDraftStatusV1.Approved && x.PostedJournalId != null)
            .Select(x => x.PostedJournalId!.Value).ToListAsync(cancellationToken);

    /// <summary>A reversal journal or a pending, GM-awaiting or approved reversal proposal already stands for the journal.</summary>
    private async Task<bool> JournalReversalStandsAsync(Guid journalId, CancellationToken cancellationToken) =>
        await dbContext.JournalReversalProposals.AsNoTracking().AnyAsync(p => p.SourceJournalId == journalId
            && (p.Status == (int)AccountingJournalReversalProposalStatusV1.Pending
                || p.Status == (int)AccountingJournalReversalProposalStatusV1.Approved
                || p.Status == (int)AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager), cancellationToken)
        || await dbContext.Journals.AsNoTracking().AnyAsync(x => x.Kind == (int)JournalKind.Reversal && x.LinkedJournalId == journalId,
            cancellationToken);
}
