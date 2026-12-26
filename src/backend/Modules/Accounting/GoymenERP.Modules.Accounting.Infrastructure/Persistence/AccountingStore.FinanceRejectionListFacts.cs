using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Domain.Journals;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// UX contract (S9a/S9b/S26b): the proposal status and the review reason of each listed Finance rejection, read in the same
/// list read from Accounting's own tables (company query filter on each). Nothing is stored or decided here: the system
/// closure and the General Manager's rejection reasons are the proposal's recorded <c>DecisionReason</c>; the other review
/// causes are the fixed texts the admission wrote into the audit, shown for the cause the current facts still show.
/// </summary>
public sealed partial class AccountingStore
{
    private const string ExchangeJournalAppearedReason =
        "Kendi muhasebe fişi olmadığı görülen döviz bozdurmanın kaynağına sonradan fiş kesinleşti; muhasebe incelemesi bekliyor.";

    internal const string CorrectionLinkedAtAdmissionReason =
        "Asıl muhasebe fişine bağlı bir düzeltme fişi var; ters fiş önerisi kendiliğinden üretilmez, muhasebe incelemesi bekliyor. "
        + FinanceRejectionCorrectionPath;

    internal const string AlreadyReversedElsewhereReason =
        "Reddedilen işlemin muhasebe fişi başka bir yoldan terslenmiş; ikinci ters fiş üretilmez, muhasebe incelemesi bekliyor.";

    private const string ProposalHeldByAnotherReason =
        "Bu muhasebe fişinin ters fiş önerisi başka bir Finans reddine bağlı; muhasebe incelemesi bekliyor.";

    private sealed record FinanceRejectionListFacts(
        IReadOnlyDictionary<Guid, (int Status, string? DecisionReason)> Linked,
        IReadOnlyDictionary<Guid, (Guid ProposalId, string Reason)> ClosedBySystem,
        IReadOnlyDictionary<Guid, string> ReviewCause,
        IReadOnlySet<Guid> RejectedByGeneralManager);

    private async Task<FinanceRejectionListFacts> FinanceRejectionListFactsAsync(
        IReadOnlyCollection<AccountingFinanceRejectionReversalRow> rows, CancellationToken cancellationToken)
    {
        var linkedIds = rows.Where(x => x.ProposalId is not null).Select(x => x.ProposalId!.Value).Distinct().ToArray();
        var linked = linkedIds.Length == 0
            ? []
            : await dbContext.JournalReversalProposals.AsNoTracking().Where(x => linkedIds.Contains(x.Id))
                .Select(x => new { x.Id, x.Status, x.DecisionReason }).ToListAsync(cancellationToken);

        var review = rows.Where(x => x.Status == (int)AccountingFinanceRejectionReversalStatusV1.WaitingReview).ToArray();
        var closedBySystem = new Dictionary<Guid, (Guid ProposalId, string Reason)>();
        var reviewCause = new Dictionary<Guid, string>();
        if (review.Length > 0)
        {
            var sourceIds = review.Where(x => !AccountingFinanceRejectionReversalInboxV1.HasSourceVoucherOriginal(x.SourceKind)).Select(x => x.SourceId)
                .Distinct().ToArray();
            var posted = await dbContext.NormalJournalDrafts.AsNoTracking()
                .Where(x => sourceIds.Contains(x.SourceId) && x.Status == (int)NormalJournalDraftStatusV1.Approved
                    && x.PostedJournalId != null)
                .Select(x => new { x.SourceId, JournalId = x.PostedJournalId!.Value }).ToListAsync(cancellationToken);
            // S9p part 2: a bank receipt's original is its normal draft; each party kind reads its own originals (review rows are few).
            var partyPosted = new Dictionary<Guid, List<PartyPostedOriginal>>();
            foreach (var party in review.Where(x => AccountingFinanceRejectionReversalInboxV1.HasSourceVoucherOriginal(x.SourceKind)))
                partyPosted[party.EventId] = await PartyPostedOriginalsAsync(party.SourceKind, party.SourceId, cancellationToken);
            Guid[] JournalsOf(AccountingFinanceRejectionReversalRow row) => partyPosted.TryGetValue(row.EventId, out var originals)
                ? originals.Select(x => x.JournalId).Distinct().ToArray()
                : posted.Where(x => x.SourceId == row.SourceId).Select(x => x.JournalId).Distinct().ToArray();
            var journalIds = posted.Select(x => x.JournalId).Concat(partyPosted.Values.SelectMany(x => x).Select(x => x.JournalId))
                .Distinct().ToArray();
            var closed = await dbContext.JournalReversalProposals.AsNoTracking()
                .Where(x => journalIds.Contains(x.SourceJournalId)
                    && x.Status == (int)AccountingJournalReversalProposalStatusV1.Rejected
                    && x.DecisionReason == FinanceRejectionCorrectionLinkedReason)
                .Select(x => new { x.Id, x.SourceJournalId, x.DecidedAtUtc, x.DecisionReason }).ToListAsync(cancellationToken);
            var corrected = await EffectiveFinanceRejectionCorrections()
                .Where(x => x.LinkedJournalId != null && journalIds.Contains(x.LinkedJournalId.Value))
                .Select(x => x.LinkedJournalId!.Value).Distinct().ToListAsync(cancellationToken);
            var reversedJournals = await dbContext.Journals.AsNoTracking()
                .Where(x => x.Kind == (int)JournalKind.Reversal && x.LinkedJournalId != null && journalIds.Contains(x.LinkedJournalId.Value))
                .Select(x => x.LinkedJournalId!.Value).Distinct().ToListAsync(cancellationToken);
            var standing = await dbContext.JournalReversalProposals.AsNoTracking()
                .Where(p => journalIds.Contains(p.SourceJournalId)
                    && (p.Status == (int)AccountingJournalReversalProposalStatusV1.Pending
                        || p.Status == (int)AccountingJournalReversalProposalStatusV1.Approved
                        || p.Status == (int)AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager))
                .Select(p => new { p.Id, p.SourceJournalId }).ToListAsync(cancellationToken);
            var standingIds = standing.Select(x => x.Id).ToArray();
            var holders = standingIds.Length == 0
                ? []
                : await dbContext.FinanceRejectionReversals.AsNoTracking()
                    .Where(x => x.ProposalId != null && standingIds.Contains(x.ProposalId.Value))
                    .Select(x => new { ProposalId = x.ProposalId!.Value, x.EventId }).ToListAsync(cancellationToken);

            foreach (var row in review)
            {
                var journals = JournalsOf(row);
                // The newest system closure of one of this source's journals (S26b correction re-check); its row stays.
                if (closed.Where(x => journals.Contains(x.SourceJournalId))
                        .OrderByDescending(x => x.DecidedAtUtc).ThenBy(x => x.Id).FirstOrDefault() is { } systemClosed)
                {
                    closedBySystem[row.EventId] = (systemClosed.Id, systemClosed.DecisionReason!);
                    continue;
                }

                string? cause = null;
                if (journals.Length > 1) cause = MoreThanOnePostedReason;
                else if (journals.Any(corrected.Contains)) cause = CorrectionLinkedAtAdmissionReason;
                else if (standing.Any(p => journals.Contains(p.SourceJournalId)
                             && holders.Any(h => h.ProposalId == p.Id && h.EventId != row.EventId)))
                    cause = ProposalHeldByAnotherReason;
                else if (journals is [var only] && reversedJournals.Contains(only) && !standing.Any(p => p.SourceJournalId == only))
                    cause = AlreadyReversedElsewhereReason;
                else if (journals.Length == 1 && row.SourceKind == AccountingFinanceRejectionReversalInboxV1.CashExchangeKind)
                    cause = ExchangeJournalAppearedReason;
                else if (partyPosted.TryGetValue(row.EventId, out var originals)
                         && originals.Any(x => x.Version is { } version
                             && version != (row.OriginalSourceVersion ?? AccountingEmployeeAdvanceRejectionReaderV1.OriginalVersion)))
                    cause = PartyOriginalVersionReviewReason;
                else if (row.ReversalSourceId is not null && partyPosted.TryGetValue(row.EventId, out var single) && single is [var original] && !SameAmount(row, original))
                    cause = PartyAmountReviewReason;
                else if (row.ReversalSourceId is not null && partyPosted.TryGetValue(row.EventId, out var known) && known is [var unknown] && unknown.Recorder is null
                         && row.OriginalRecordedBy is null && row.ReversesRecordedBy is null)
                    cause = PartyRecorderUnknownReviewReason;
                if (cause is not null) reviewCause[row.EventId] = cause;
            }
        }

        // UX contract: which step rejected the shown proposal (a Rejected General Manager step row, else the manager).
        var rejectedIds = linked.Where(x => x.Status == (int)AccountingJournalReversalProposalStatusV1.Rejected).Select(x => x.Id)
            .Concat(closedBySystem.Values.Select(x => x.ProposalId)).Distinct().ToArray();
        var rejectedByGeneralManager = rejectedIds.Length == 0
            ? []
            : await dbContext.JournalReversalGeneralManagerSteps.AsNoTracking()
                .Where(x => rejectedIds.Contains(x.ProposalId) && x.Status == (int)AccountingGeneralManagerStepStatusV1.Rejected)
                .Select(x => x.ProposalId).ToListAsync(cancellationToken);

        return new(linked.ToDictionary(x => x.Id, x => (x.Status, x.DecisionReason)), closedBySystem, reviewCause,
            rejectedByGeneralManager.ToHashSet());
    }

    private static string RejectedByStep(Guid proposalId, FinanceRejectionListFacts facts) =>
        facts.RejectedByGeneralManager.Contains(proposalId)
            ? AccountingFinanceRejectionRejectedByStepsV1.GeneralManager
            : AccountingFinanceRejectionRejectedByStepsV1.Manager;

    private static AccountingFinanceRejectionViewV1 FinanceRejectionView(AccountingFinanceRejectionReversalRow row,
        FinanceRejectionListFacts facts)
    {
        var view = FinanceRejectionView(row);
        if (row.ProposalId is { } proposalId && facts.Linked.TryGetValue(proposalId, out var proposal))
        {
            var rejected = proposal.Status == (int)AccountingJournalReversalProposalStatusV1.Rejected;
            var reviewReason = row.Status == (int)AccountingFinanceRejectionReversalStatusV1.ReversalRejected && rejected
                ? proposal.DecisionReason : null;
            return view with
            {
                ProposalStatus = ((AccountingJournalReversalProposalStatusV1)proposal.Status).ToString(),
                ReviewReason = reviewReason,
                ReviewReasonSource = reviewReason is null ? null : AccountingFinanceRejectionReviewReasonSourcesV1.Recorded,
                RejectedByStep = rejected ? RejectedByStep(proposalId, facts) : null,
            };
        }

        if (facts.ClosedBySystem.TryGetValue(row.EventId, out var closure))
            return view with
            {
                ProposalStatus = AccountingFinanceRejectionProposalStatusesV1.ClosedBySystem, ReviewReason = closure.Reason,
                ReviewReasonSource = AccountingFinanceRejectionReviewReasonSourcesV1.Recorded,
                RejectedByStep = RejectedByStep(closure.ProposalId, facts),
            };
        return facts.ReviewCause.TryGetValue(row.EventId, out var cause)
            ? view with { ReviewReason = cause, ReviewReasonSource = AccountingFinanceRejectionReviewReasonSourcesV1.Derived }
            : view;
    }
}
