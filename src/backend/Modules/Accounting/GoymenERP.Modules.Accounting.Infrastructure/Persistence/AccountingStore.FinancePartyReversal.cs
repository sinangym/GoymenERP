using System.Text.Json;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// S9p: a Finance party payment reversal rides the S9a rejection reversal machinery. Its original is the source voucher
/// Accounting's party movement admission made for the original movement (document kind = row kind, <c>InvoiceId</c> = the
/// original movement id, <c>FinalizedVersion</c> = its version); a posted original (status 2) has its journal id. The
/// admission keeps the reversal itself as <c>finance_reversal_pending</c> without a draft, so only this path writes the
/// reversal journal (one reversal, one journal; <c>UX_Journals_Reversal</c> stays the database backstop).
/// S9p part 2: a cash receipt reversal follows the same source voucher path. A bank receipt's original is the person-prepared
/// normal journal draft of the receipt id (Accounting keeps no source version for it); its approval advances a waiting row in
/// <see cref="AdvanceWaitingFinanceRejectionsAsync"/>. Every party original is compared with the reversal's amount and
/// currency first: a partial reversal is never turned around in full, it waits for review.
/// </summary>
public sealed partial class AccountingStore : IAccountingFinancePartyReversalLinkReaderV1
{
    private const int PostedSourceVoucherStatus = 2;
    private const int ClosedSourceVoucherStatus = 3;

    internal const string AdvanceNeverPostedReason =
        "Çalışan avansı, fişi onaylanmadan reddedildi ve taslağı kapandı; kesinleşmiş fiş olmadığı için ters fiş önerilmez.";

    internal const string PartyOriginalVersionReviewReason =
        "Terslenen cari hareketin kesinleşmiş muhasebe fişi başka bir sürüme ait; sistem seçmez, muhasebe incelemesi bekliyor.";

    /// <summary>
    /// S9p part 2b / FNS-D237: the Finance person who recorded a bank receipt is not kept anywhere in Accounting, so the third
    /// excluded person is unknown: the row waits visibly and nothing is proposed or approved (never released silently).
    /// </summary>
    internal const string PartyRecorderUnknownReviewReason =
        "Asıl Finans kaydedeni bilinmiyor; onay kapalı (banka tahsilatını Finans'ta kaydeden kişi muhasebeye taşınmıyor).";

    /// <summary>
    /// FNS-D237 ruling: for a payment or an offset the preparer/proposer of the original and of the reversal are excluded too.
    /// Until Finance sends them (<c>reversesPreparedBy</c>, <c>preparedBy</c>) approval stays open for everyone not known to be
    /// excluded, and the proposal's reason says so visibly.
    /// </summary>
    internal const string PartyPeopleMissingNotice = "[Finans hazırlayan/öneren alanı yok; yalnız bilinen kişiler dışlandı.]";

    internal static bool PartyPeopleMissing(AccountingFinanceRejectionReversalRow row) =>
        row.SourceKind is AccountingFinanceRejectionReversalInboxV1.PartyPaymentKind or AccountingFinanceRejectionReversalInboxV1.PartyOffsetKind
        && (row.ReversesPreparedBy is null || row.ReversalPreparedBy is null);

    internal const string PartyAmountReviewReason =
        "Ters kaydın tutarı veya para birimi asıl hareketin kesinleşmiş fişinden farklı (kısmi ters kayıt); tam ters fiş önerilmez, muhasebe incelemesi bekliyor.";

    /// <summary>
    /// One posted original of a party reversal: its journal, the source version it was booked from (null for a bank receipt's
    /// normal draft, which keeps none), the Finance person who recorded it (FNS-D237; null when Accounting does not know it), the
    /// amount and currency it booked, and for a bank receipt the draft's preparer.
    /// </summary>
    private sealed record PartyPostedOriginal(Guid JournalId, long? Version, Guid? Recorder, decimal Amount, Guid CurrencyId,
        Guid? Preparer = null);

    private static bool SameAmount(AccountingFinanceRejectionReversalRow row, PartyPostedOriginal original) =>
        row.ReversalAmount == original.Amount && row.ReversalCurrencyId == original.CurrencyId;

    private static bool IsBankReceiptKind(string sourceKind) =>
        sourceKind == AccountingFinanceRejectionReversalInboxV1.PartyBankReceiptKind;

    /// <summary>
    /// The posted originals of a party reversal. A payment or cash receipt: the posted source vouchers of the same document kind
    /// and movement id (amount = <c>DocumentPayable</c> in <c>CurrencyId</c>, both from the original Finance event; recorder = the
    /// voucher's source actor). A bank receipt: the approved normal drafts of the receipt id (amount = the credit side of its
    /// lines, i.e. the gross collected; preparer = the draft's preparer; recorder unknown: the Finance recorder is not kept in
    /// Accounting).
    /// </summary>
    private async Task<List<PartyPostedOriginal>> PartyPostedOriginalsAsync(string sourceKind, Guid sourceId, CancellationToken cancellationToken)
    {
        if (!IsBankReceiptKind(sourceKind))
        {
            return await dbContext.SourceDocumentVoucherDrafts.AsNoTracking()
                .Where(x => x.DocumentKind == sourceKind && x.InvoiceId == sourceId && x.Status == PostedSourceVoucherStatus && x.JournalId != null)
                .Select(x => new PartyPostedOriginal(x.JournalId!.Value, x.FinalizedVersion, x.SourceActorId, x.DocumentPayable, x.CurrencyId))
                .ToListAsync(cancellationToken);
        }

        var drafts = await dbContext.NormalJournalDrafts.AsNoTracking()
            .Where(x => x.SourceId == sourceId && x.Status == (int)NormalJournalDraftStatusV1.Approved && x.PostedJournalId != null)
            .Select(x => new { x.Id, JournalId = x.PostedJournalId!.Value, x.PreparedByUserId, x.CurrencyId }).ToListAsync(cancellationToken);
        if (drafts.Count == 0) return [];
        var ids = drafts.Select(x => x.Id).ToArray();
        var credits = await dbContext.NormalJournalDraftLines.AsNoTracking()
            .Where(x => ids.Contains(x.DraftId) && x.Side == (int)PostingSide.Credit)
            .Select(x => new { x.DraftId, x.Amount }).ToListAsync(cancellationToken);
        return [.. drafts.Select(x => new PartyPostedOriginal(x.JournalId, null, null,
            credits.Where(c => c.DraftId == x.Id).Sum(c => c.Amount), x.CurrencyId, x.PreparedByUserId))];
    }

    /// <summary>
    /// Where a party reversal stands against its posted originals: another version or several originals → review; one original
    /// of another amount or currency → review (no full reversal of a partial one); one equal original → proposal or period
    /// wait; none → it keeps waiting, visibly.
    /// </summary>
    private async Task PlacePartyReversalOnAsync(AccountingFinanceRejectionReversalRow row, IReadOnlyList<PartyPostedOriginal> posted,
        FinanceRejectionActor actor, CancellationToken cancellationToken)
    {
        if (posted.Any(x => x.Version is { } version && version != row.OriginalSourceVersion))
            MarkFinanceRejectionForReview(row, actor, PartyOriginalVersionReviewReason);
        else if (posted.Count > 1)
            MarkFinanceRejectionForReview(row, actor, MoreThanOnePostedReason);
        else if (posted is [var original] && !SameAmount(row, original))
            MarkFinanceRejectionForReview(row, actor, PartyAmountReviewReason);
        else if (posted is [var same])
        {
            row.OriginalPreparedBy = same.Preparer;
            // A bank receipt's Finance recorder comes only from the event's optional reversesRecordedBy.
            row.OriginalRecordedBy ??= same.Recorder ?? row.ReversesRecordedBy;
            // FNS-D237: all excluded people must be known before anything is proposed.
            if (row.OriginalRecordedBy is null) MarkFinanceRejectionForReview(row, actor, PartyRecorderUnknownReviewReason);
            else await AdvanceFinanceRejectionAsync(row, same.JournalId, actor, cancellationToken);
        }
    }

    /// <summary>
    /// FNS-D236/D235 for a party reversal: the posted original of exactly the reversed version becomes a proposal (or waits for
    /// a period); a posted original of another version waits for review (fail-closed); otherwise (no voucher yet, a draft, a
    /// mapping or TL wait) the row waits for the original. The original's draft is never touched.
    /// </summary>
    private async Task PlacePartyReversalAsync(AccountingFinanceRejectionReversalRow row, FinanceRejectionActor actor,
        CancellationToken cancellationToken)
    {
        var posted = await PartyPostedOriginalsAsync(row.SourceKind, row.SourceId, cancellationToken);
        RequireCompany(row.CompanyId);
        // FNS-D236 for a bank receipt: an unposted normal draft of the receipt keeps the row waiting; its approval decides.
        if (IsBankReceiptKind(row.SourceKind) && await dbContext.NormalJournalDrafts.AsNoTracking()
                .AnyAsync(x => x.SourceId == row.SourceId && (x.Status == (int)NormalJournalDraftStatusV1.Draft
                    || x.Status == (int)NormalJournalDraftStatusV1.AwaitingGeneralManager), cancellationToken))
            return;
        RequireCompany(row.CompanyId);
        await PlacePartyReversalOnAsync(row, posted, actor, cancellationToken);
    }

    /// <summary>
    /// AG-078: a rejected advance is taken back whole, by its own movement id, so there is no second amount to compare. Exactly one posted
    /// voucher of the recorded movement becomes a proposal (or a period wait); anything else is reviewed; none keeps it waiting.
    /// </summary>
    private async Task PlaceAdvanceRejectionOnAsync(AccountingFinanceRejectionReversalRow row, IReadOnlyList<PartyPostedOriginal> posted,
        FinanceRejectionActor actor, CancellationToken cancellationToken)
    {
        if (posted.Any(x => x.Version != AccountingEmployeeAdvanceRejectionReaderV1.OriginalVersion))
            MarkFinanceRejectionForReview(row, actor, PartyOriginalVersionReviewReason);
        else if (posted.Count > 1)
            MarkFinanceRejectionForReview(row, actor, MoreThanOnePostedReason);
        else if (posted is [var original])
            await AdvanceFinanceRejectionAsync(row, original.JournalId, actor, cancellationToken);
        else
            await FinishUnpostedAdvanceRejectionAsync(row, actor, cancellationToken);
    }

    /// <summary>
    /// AG-078: the admission of the same rejection already closed the advance's draft and nothing was posted, so there is no journal to
    /// turn around, and there never will be: that admission also refuses a later draft. Read in the caller's Serializable transaction, so
    /// an approval cannot post in between. An open or missing draft keeps the row waiting; closing the draft finishes it
    /// (<see cref="FinishClosedAdvanceRejections"/>).
    /// </summary>
    private async Task FinishUnpostedAdvanceRejectionAsync(AccountingFinanceRejectionReversalRow row, FinanceRejectionActor actor,
        CancellationToken cancellationToken)
    {
        if (row.Status != (int)AccountingFinanceRejectionReversalStatusV1.WaitingOriginal) return;
        var statuses = await dbContext.SourceDocumentVoucherDrafts.AsNoTracking()
            .Where(x => x.DocumentKind == row.SourceKind && x.InvoiceId == row.SourceId).Select(x => x.Status).ToListAsync(cancellationToken);
        RequireCompany(row.CompanyId);
        if (statuses.Count == 0 || statuses.Any(status => status != ClosedSourceVoucherStatus)) return;
        row.Status = (int)AccountingFinanceRejectionReversalStatusV1.NoOriginalJournal;
        row.UpdatedAtUtc = timeProvider.GetUtcNow();
        AuditFinanceRejection(actor, row, "Advance", (int)AccountingFinanceRejectionReversalStatusV1.WaitingOriginal, AdvanceNeverPostedReason);
    }

    /// <summary>AG-078: called by the admission that closes the open draft, in its transaction, with the rejections that waited for it.</summary>
    internal static void FinishClosedAdvanceRejections(IReadOnlyCollection<AccountingFinanceRejectionReversalRow> waiting,
        IAuditEventCollector audit, AccountingCommandMetadata metadata, DateTimeOffset now)
    {
        var actor = new FinanceRejectionActor(AuditActorTypes.User, metadata.ActorId, metadata.PermissionCode, metadata.RoleCodes,
            metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent, metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey);
        foreach (var row in waiting)
        {
            row.Status = (int)AccountingFinanceRejectionReversalStatusV1.NoOriginalJournal;
            row.UpdatedAtUtc = now;
            audit.Enqueue(FinanceRejectionAudit(actor, row, "Advance", (int)AccountingFinanceRejectionReversalStatusV1.WaitingOriginal, AdvanceNeverPostedReason));
        }
    }

    /// <summary>
    /// FNS-D236 hook of the source voucher approval (after its journal is posted, before its one save): a party reversal that
    /// waited for this original becomes exactly one proposal in the same transaction; another version goes to review.
    /// </summary>
    internal async Task AdvanceWaitingPartyReversalsAsync(AccountingSourceDocumentVoucherDraftRow voucher, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        if (voucher.Status != PostedSourceVoucherStatus || voucher.JournalId is not { } journalId
            || !AccountingFinanceRejectionReversalInboxV1.HasSourceVoucherOriginal(voucher.DocumentKind)) return;
        var advance = voucher.DocumentKind == AccountingFinanceRejectionReversalInboxV1.EmployeeAdvanceKind;
        var rows = await dbContext.FinanceRejectionReversals
            .Where(x => x.SourceKind == voucher.DocumentKind && x.SourceId == voucher.InvoiceId && (advance || x.ReversalSourceId != null)
                && x.Status == (int)AccountingFinanceRejectionReversalStatusV1.WaitingOriginal)
            .ToListAsync(cancellationToken);
        RequireCompany(voucher.CompanyId);
        if (rows.Count == 0) return;
        var actor = new FinanceRejectionActor(AuditActorTypes.User, metadata.ActorId, metadata.PermissionCode, metadata.RoleCodes,
            metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent, metadata.CorrelationId, metadata.CausationId,
            metadata.IdempotencyKey);
        var posted = new PartyPostedOriginal(journalId, voucher.FinalizedVersion, voucher.SourceActorId, voucher.DocumentPayable,
            voucher.CurrencyId);
        foreach (var row in rows)
        {
            if (advance) await PlaceAdvanceRejectionOnAsync(row, [posted], actor, cancellationToken);
            else await PlacePartyReversalOnAsync(row, [posted], actor, cancellationToken);
        }
    }

    /// <summary>
    /// FNS-D236 hook of the normal draft approval for a bank receipt reversal that waited for this receipt's draft: another
    /// unposted draft keeps it waiting; another posted one (or several waiting reversals) goes to review; otherwise the
    /// same placement as at admission, in the approval's transaction.
    /// </summary>
    private async Task AdvanceWaitingBankReceiptReversalsAsync(NormalJournalDraftRow draft, FinanceRejectionActor actor,
        CancellationToken cancellationToken)
    {
        var rows = await dbContext.FinanceRejectionReversals
            .Where(x => x.SourceId == draft.SourceId && x.SourceKind == AccountingFinanceRejectionReversalInboxV1.PartyBankReceiptKind
                && x.Status == (int)AccountingFinanceRejectionReversalStatusV1.WaitingOriginal)
            .ToListAsync(cancellationToken);
        if (rows.Count == 0) return;
        if (await dbContext.NormalJournalDrafts.AsNoTracking()
                .AnyAsync(x => x.SourceId == draft.SourceId && x.Id != draft.Id && (x.Status == (int)NormalJournalDraftStatusV1.Draft
                    || x.Status == (int)NormalJournalDraftStatusV1.AwaitingGeneralManager), cancellationToken))
            return;
        var posted = await PartyPostedOriginalsAsync(AccountingFinanceRejectionReversalInboxV1.PartyBankReceiptKind, draft.SourceId, cancellationToken);
        // The draft being approved is saved later in this transaction; it counts as posted here.
        if (posted.All(x => x.JournalId != draft.PostedJournalId))
        {
            var lines = await dbContext.NormalJournalDraftLines.AsNoTracking()
                .Where(x => x.DraftId == draft.Id && x.Side == (int)PostingSide.Credit).Select(x => x.Amount).ToListAsync(cancellationToken);
            posted.Add(new(draft.PostedJournalId!.Value, null, null, lines.Sum(), draft.CurrencyId, draft.PreparedByUserId));
        }

        foreach (var row in rows)
        {
            if (rows.Count > 1) MarkFinanceRejectionForReview(row, actor, MoreThanOnePostedReason);
            else await PlacePartyReversalOnAsync(row, posted, actor, cancellationToken);
        }
    }

    /// <summary>The source voucher approval's borrowed call (same context, collector, writer and owned command only).</summary>
    internal Task AdvanceOwnedSourceVoucherPartyReversalsAsync(AccountingSourceVoucherStoreV1 caller, AccountingDbContext candidateDb,
        IAuditEventCollector candidateCollector, IAuditTransactionWriterV1 candidateWriter, AccountingSourceDocumentVoucherDraftRow voucher,
        AccountingCommandMetadata metadata, CancellationToken cancellationToken)
    {
        RequireOwnedSourceVoucherApproval(caller, candidateDb, candidateCollector, candidateWriter);
        return AdvanceWaitingPartyReversalsAsync(voucher, metadata, cancellationToken);
    }

    /// <summary>The posted journals of a party reversal's original movement (every version).</summary>
    private async Task<List<Guid>> PartyOriginalJournalIdsAsync(string sourceKind, Guid sourceId, CancellationToken cancellationToken) =>
        [.. (await PartyPostedOriginalsAsync(sourceKind, sourceId, cancellationToken)).Select(x => x.JournalId)];

    /// <summary>
    /// The Finance recorder (and for a bank receipt the draft preparer) of the chosen posted original; once known they never
    /// change (FNS-D237). An unknown recorder is refused (approval stays closed), and so is an original of another amount or
    /// currency: an accountant does not turn a partial reversal into a full one either.
    /// </summary>
    private async Task<(Guid Recorder, Guid? Preparer)> PartyOriginalRecorderAsync(AccountingFinanceRejectionReversalRow row, Guid journalId,
        CancellationToken cancellationToken)
    {
        var original = (await PartyPostedOriginalsAsync(row.SourceKind, row.SourceId, cancellationToken))
            .SingleOrDefault(x => x.JournalId == journalId);
        if (original is null || original.Recorder == Guid.Empty || original.Preparer == Guid.Empty
            || row.OriginalRecordedBy is { } stored && (original.Recorder ?? row.ReversesRecordedBy) is { } recorded && stored != recorded
            || row.OriginalPreparedBy is { } prepared && prepared != original.Preparer)
            throw Refused(AccountingFinanceRejectionCodesV1.OriginalUnavailable, "Seçilen fiş terslenen cari hareketin kesinleşmiş fişi değil.");
        if ((row.OriginalRecordedBy ?? original.Recorder ?? row.ReversesRecordedBy) is not { } recorder)
            throw Refused(AccountingFinanceRejectionCodesV1.OriginalUnavailable, PartyRecorderUnknownReviewReason);
        if (!SameAmount(row, original))
            throw Refused(AccountingFinanceRejectionCodesV1.OriginalUnavailable,
                "Ters kaydın tutarı veya para birimi seçilen fişten farklı; kısmi ters kayıt için tam ters fiş önerilmez.");
        return (recorder, original.Preparer);
    }

    /// <summary>
    /// S9p: the content of a party reversal, without its event id, so a republish under a new event id replays. A published event
    /// never changes, so the optional Finance people are content too: the same event (or reversal) with other people, also one
    /// without them against one with them, is refused permanently as a content conflict (the dispatcher logs it), never swallowed.
    /// </summary>
    private static string PartyReversalHash(AccountingFinanceRejectionV1 rejection) => Sha256Hex(JsonSerializer.Serialize(new
    {
        rejection.CompanyId, rejection.SourceKind, rejection.SourceId, rejection.OriginalSourceVersion, rejection.ReversalSourceId,
        rejection.ReversalSourceVersion, rejection.RejectedBy, rejection.RecordedBy, rejection.ReversalOn, rejection.Reason,
        rejection.ReversalAmount, rejection.ReversalCurrencyId, rejection.ReversesRecordedBy, rejection.ReversesPreparedBy,
        rejection.ReversalPreparedBy,
    }, Json));

    public async Task<IReadOnlyList<AccountingFinancePartyReversalLinkV1>> ReadPartyReversalLinksAsync(
        IReadOnlyCollection<Guid> reversalSourceIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reversalSourceIds);
        var companyId = RequireResolvedCompany();
        var ids = reversalSourceIds.Where(x => x != Guid.Empty).Distinct().ToArray();
        if (ids.Length == 0) return [];
        var rows = await dbContext.FinanceRejectionReversals.AsNoTracking()
            .Where(x => x.ReversalSourceId != null && ids.Contains(x.ReversalSourceId.Value))
            .Select(x => new
            {
                x.CompanyId, ReversalSourceId = x.ReversalSourceId!.Value, x.ReversalSourceVersion, x.SourceKind, x.SourceId,
                x.OriginalSourceVersion, x.EventId, x.Status, x.ProposalId,
            }).ToListAsync(cancellationToken);
        var proposalIds = rows.Where(x => x.ProposalId != null).Select(x => x.ProposalId!.Value).ToArray();
        var proposals = proposalIds.Length == 0
            ? []
            : await dbContext.JournalReversalProposals.AsNoTracking().Where(x => proposalIds.Contains(x.Id))
                .Select(x => new { x.Id, x.Status, x.ReversalJournalId }).ToListAsync(cancellationToken);
        RequireCompany(companyId);
        return [.. rows.OrderBy(x => x.ReversalSourceId).Select(x =>
        {
            var proposal = proposals.SingleOrDefault(p => p.Id == x.ProposalId);
            var approved = proposal?.Status == (int)AccountingJournalReversalProposalStatusV1.Approved;
            return new AccountingFinancePartyReversalLinkV1(x.CompanyId, x.ReversalSourceId, x.ReversalSourceVersion!.Value, x.SourceKind,
                x.SourceId, x.OriginalSourceVersion!.Value, x.EventId, ((AccountingFinanceRejectionReversalStatusV1)x.Status).ToString(),
                x.ProposalId, proposal is null ? null : ((AccountingJournalReversalProposalStatusV1)proposal.Status).ToString(),
                approved ? proposal!.ReversalJournalId : null);
        })];
    }
}
