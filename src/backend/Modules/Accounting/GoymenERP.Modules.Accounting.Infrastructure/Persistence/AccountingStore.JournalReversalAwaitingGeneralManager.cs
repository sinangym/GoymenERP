using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingStore
{
    /// <summary>
    /// FNS-D238 (S26b), read-only: the company's proposals in <see cref="AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager"/>
    /// with their waiting step and Finance rejection (company query filter on every table). A status-4 proposal without exactly
    /// one waiting step (and, when a Finance rejection names it, that rejection still Proposed) is inconsistent; S26c adds the
    /// general reversals and the status-4 normal journal drafts (virman included), each with exactly one waiting step: the list fails closed instead of guessing. The currency code
    /// label is resolved like the finance-rejection reversal candidates (<see cref="CurrencyCodesAsync"/>): Settings is read only
    /// when the list has items, and an unreadable source fails the list closed.
    /// </summary>
    public async Task<AccountingJournalReversalAwaitingGeneralManagerListV1> ListAwaitingGeneralManagerAsync(Guid actorId,
        CancellationToken cancellationToken = default)
    {
        var companyId = RequireResolvedCompany();
        var proposals = await dbContext.JournalReversalProposals.AsNoTracking()
            .Where(x => x.Status == (int)AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager)
            .OrderBy(x => x.ProposedAtUtc).ThenBy(x => x.Id)
            .Take(MaximumPageSize).ToListAsync(cancellationToken);
        var ids = proposals.Select(x => x.Id).ToArray();
        var journalIds = proposals.Select(x => x.SourceJournalId).Distinct().ToArray();
        var steps = await dbContext.JournalReversalGeneralManagerSteps.AsNoTracking()
            .Where(x => ids.Contains(x.ProposalId)).ToListAsync(cancellationToken);
        var rejections = await dbContext.FinanceRejectionReversals.AsNoTracking()
            .Where(x => x.ProposalId != null && ids.Contains(x.ProposalId.Value))
            .Select(x => new { ProposalId = x.ProposalId!.Value, x.EventId, x.RejectedBy, x.RecordedBy, x.OriginalRecordedBy, x.OriginalPreparedBy,
                x.ReversesRecordedBy, x.ReversesPreparedBy, x.ReversalPreparedBy, x.Status })
            .ToListAsync(cancellationToken);
        var currencies = await dbContext.Journals.AsNoTracking().Where(x => journalIds.Contains(x.Id))
            .Select(x => new { x.Id, x.CurrencyId }).ToListAsync(cancellationToken);
        var drafts = await dbContext.NormalJournalDrafts.AsNoTracking()
            .Where(x => x.Status == (int)NormalJournalDraftStatusV1.AwaitingGeneralManager)
            .OrderBy(x => x.PreparedAtUtc).ThenBy(x => x.Id)
            .Take(MaximumPageSize).ToListAsync(cancellationToken);
        var draftIds = drafts.Select(x => x.Id).ToArray();
        var draftSteps = await dbContext.NormalJournalDraftGeneralManagerSteps.AsNoTracking()
            .Where(x => draftIds.Contains(x.DraftId)).ToListAsync(cancellationToken);
        var labels = await TotalCurrenciesAsync(drafts, cancellationToken);
        // FNS-D248: the virman drafts' Finance recorders, read once.
        var recorders = await CashTransferRecordersAsync(dbContext, companyId, drafts, cancellationToken, cashTransferRecorders);
        var codes = proposals.Count + drafts.Count == 0 ? new Dictionary<Guid, string>() : await CurrencyCodesAsync(cancellationToken);
        RequireCompany(companyId);

        var items = new List<AccountingJournalReversalAwaitingGeneralManagerItemV1>(proposals.Count);
        foreach (var proposal in proposals)
        {
            var step = steps.Where(x => x.ProposalId == proposal.Id).ToArray();
            var rejection = rejections.Where(x => x.ProposalId == proposal.Id).ToArray();
            var currency = currencies.Where(x => x.Id == proposal.SourceJournalId).ToArray();
            // S26c: a general reversal (no Finance rejection names it) waits too; a linked one must still be Proposed.
            if (step is not [{ Status: (int)AccountingGeneralManagerStepStatusV1.Awaiting } waiting]
                || rejection is [_, _, ..]
                || rejection is [{ } linked] && linked.Status != (int)AccountingFinanceRejectionReversalStatusV1.Proposed
                || currency is not [var journal])
                throw Refused(AccountingJournalReversalStoreCodesV1.GeneralManagerRuleUnavailable,
                    "Genel Müdür onayı bekleyen bir ters kayıt teklifinin kayıtları tutarsız; liste verilmedi.");
            var finance = rejection.SingleOrDefault();
            var deciders = finance is null
                ? GeneralReversalDeciders(proposal.ProposedByUserId, waiting.ManagerApprovedBy)
                : new AccountingJournalReversalDecidersV1(proposal.ProposedByUserId, waiting.ManagerApprovedBy,
                    finance.RejectedBy, finance.RecordedBy, finance.OriginalRecordedBy, finance.OriginalPreparedBy,
                    finance.ReversesRecordedBy, finance.ReversesPreparedBy, finance.ReversalPreparedBy);
            // S9p lockout: the same exclusions as the decision, named by a fixed code (never a person).
            var excludedAs = AccountingJournalReversalDecisionEligibilityV1.ExcludedAs(actorId, deciders);
            items.Add(new(finance is null ? AccountingJournalReversalAwaitingGeneralManagerKindsV1.GeneralReversal
                    : AccountingJournalReversalAwaitingGeneralManagerKindsV1.FinanceRejectionReversal, proposal.Id,
                proposal.Version, proposal.AccountingDate, proposal.TransactionDate, Canonical(waiting.TotalDebit), journal.CurrencyId,
                proposal.Reason, proposal.ProposedByUserId, waiting.ManagerApprovedBy, waiting.ManagerApprovedAtUtc, finance?.EventId,
                actorId != Guid.Empty && excludedAs is null, codes.GetValueOrDefault(journal.CurrencyId), excludedAs) { Deciders = deciders });
        }

        // S26c: the normal journal drafts waiting for the General Manager: only manual drafts and the virman / cash-transfer
        // journal can be in status 4 (AccountingStore.NormalDraftRequiresGeneralManagerScope).
        foreach (var draft in drafts)
        {
            var step = draftSteps.Where(x => x.DraftId == draft.Id).ToArray();
            if (step is not [{ Status: (int)AccountingGeneralManagerStepStatusV1.Awaiting } waiting])
                throw Refused(AccountingJournalReversalStoreCodesV1.GeneralManagerRuleUnavailable,
                    "Genel Müdür onayı bekleyen bir normal fiş taslağının kayıtları tutarsız; liste verilmedi.");
            var recorder = recorders.GetValueOrDefault(draft.Id, CashTransferRecorderV1.None);
            if (!recorder.Available)
            {
                // inceleme: one virman whose recorder source cannot be read ("Kaynağı okunamıyor, karar verilemez") stays
                // listed for nobody to decide (CanDecide false, no excluded-actor code, no_eligible_approver) instead of making
                // the whole list unavailable; its decision still refuses 503 (NormalDraftGeneralManager).
                items.Add(new(NormalDraftAwaitingKind(draft.PostingPurpose), draft.Id, checked((int)draft.Version),
                    draft.AccountingDate, draft.TransactionDate, Canonical(waiting.TotalDebit), labels[draft.Id], null,
                    draft.PreparedByUserId, waiting.ManagerApprovedBy, waiting.ManagerApprovedAtUtc, null, false,
                    codes.GetValueOrDefault(labels[draft.Id]), null, AccountingJournalReversalDecisionEligibilityV1.NoEligibleApprover));
                continue;
            }
            var deciders = NormalDraftDeciders(draft.PreparedByUserId, waiting.ManagerApprovedBy, recorder);
            var excludedAs = AccountingJournalReversalDecisionEligibilityV1.ExcludedAs(actorId, deciders);
            items.Add(new(NormalDraftAwaitingKind(draft.PostingPurpose), draft.Id, checked((int)draft.Version),
                draft.AccountingDate, draft.TransactionDate, Canonical(waiting.TotalDebit), labels[draft.Id], null,
                draft.PreparedByUserId, waiting.ManagerApprovedBy, waiting.ManagerApprovedAtUtc, null,
                actorId != Guid.Empty && excludedAs is null, codes.GetValueOrDefault(labels[draft.Id]), excludedAs) { Deciders = deciders });
        }

        return new(companyId, [.. items.OrderBy(x => x.ManagerApprovedAtUtc).ThenBy(x => x.ProposalId)]);
    }

    /// <summary>
    /// The currency each draft's total is stated in: TL when every line of a foreign draft carries its rate, because its line amounts are
    /// then the TL equivalents the journal is posted with; otherwise the draft's own.
    /// </summary>
    private async Task<Dictionary<Guid, Guid>> TotalCurrenciesAsync(IReadOnlyList<NormalJournalDraftRow> drafts, CancellationToken cancellationToken)
    {
        var foreign = drafts.Where(draft => draft.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira).Select(draft => draft.Id).ToArray();
        var lines = foreign.Length == 0 ? [] : await dbContext.NormalJournalDraftLines.AsNoTracking()
            .Where(line => foreign.Contains(line.DraftId)).ToListAsync(cancellationToken);
        return drafts.ToDictionary(draft => draft.Id, draft => AccountingSourceVoucherRulesV1.HasTlEquivalent(draft.CurrencyId,
            SettingsCurrencyIdentitiesV1.TurkishLira, exchangeRate: null,
            [.. lines.Where(line => line.DraftId == draft.Id).Select(AccountingForeignLines.Read)])
            ? SettingsCurrencyIdentitiesV1.TurkishLira : draft.CurrencyId);
    }

    /// <summary>S26c: the list kind of a waiting normal draft; the virman journal is the Finance cash-transfer draft.</summary>
    private static string NormalDraftAwaitingKind(string postingPurpose) =>
        string.Equals(postingPurpose, FinanceNormalJournalRulePlanV1.CashTransferPurpose, StringComparison.Ordinal)
            ? AccountingJournalReversalAwaitingGeneralManagerKindsV1.CashTransferJournal
            : AccountingJournalReversalAwaitingGeneralManagerKindsV1.NormalJournalDraft;
}
