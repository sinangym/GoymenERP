using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Periods;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// FNS-D224/D235/D236/D237: a Finance rejection becomes a journal reversal proposal through the existing proposal row and
/// the existing approval (which posts the reversal). The proposal's preparer is the rejecter (FNS-D237); the rejecter,
/// the recorder and the proposer are refused at approval (<see cref="FinanceRejectionExcludedAsAsync"/>).
/// The reversal is dated on the rejection day (FNS-D223) only when that day's period is open; the system never opens a
/// period or picks another date (FNS-D112/D235).
/// </summary>
public sealed partial class AccountingStore : IAccountingFinanceRejectionReversalStoreV1, IAccountingFinanceRejectionStoreV1
{
    private const string FinanceRejectionEntityType = "Accounting.FinanceRejectionReversal";
    private const string FinanceRejectionPermission = "inbox." + AccountingFinanceRejectionReversalInboxV1.ConsumerName;

    public async Task<AccountingFinanceRejectionReversalStatusV1> AcceptAsync(AccountingFinanceRejectionV1 rejection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rejection);
        RequireCompany(rejection.CompanyId);
        if (dbContext.ChangeTracker.HasChanges() || dbContext.Database.CurrentTransaction is not null || ownedNormalApproval is not null)
            throw new InvalidOperationException("Finans ret kabulü başka bir bekleyen yazıyla birleştirilemez.");
        var hash = FinanceRejectionHash(rejection);
        var bookValueRowId = rejection.ReversedBookValueId is { } bookValueId ? BookValueRowId(rejection.EventId, bookValueId) : (Guid?)null;

        // Serializable: this read of the source's drafts and the approval's save of the same draft row cannot both miss
        // each other (the approval's draft row version is moved below while the draft is unposted).
        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var prior = await dbContext.FinanceRejectionReversals
                .Where(x => x.EventId == rejection.EventId || x.ParentEventId == rejection.EventId
                    || (x.SourceKind == rejection.SourceKind && x.SourceId == rejection.SourceId)
                    || (rejection.ReversalSourceId != null && x.ReversalSourceId == rejection.ReversalSourceId)
                    || (bookValueRowId != null && (x.EventId == bookValueRowId || (x.SourceKind == AccountingFinanceRejectionReversalInboxV1.CashExchangeBookValueKind
                        && x.SourceId == rejection.ReversedBookValueId))))
                .Take(3).ToListAsync(cancellationToken);
            RequireCompany(rejection.CompanyId);
            // S9p: the same Finance reversal movement under another event id (a republish) is a replay of its one row.
            if (rejection.ReversalSourceId is { } reversalSource && prior.Count == 1 && prior[0].ReversalSourceId == reversalSource
                && prior[0].RequestHash == hash)
            {
                await transaction.CommitAsync(cancellationToken);
                return (AccountingFinanceRejectionReversalStatusV1)prior[0].Status;
            }
            if (prior.SingleOrDefault(x => x.EventId == rejection.EventId) is { } same && same.RequestHash == hash
                && prior.All(x => x.EventId == rejection.EventId || x.ParentEventId == rejection.EventId && x.EventId == bookValueRowId))
            {
                // A replay (the dispatcher and the S9b re-read may both hand the same event): nothing changes.
                await transaction.CommitAsync(cancellationToken);
                return (AccountingFinanceRejectionReversalStatusV1)same.Status;
            }
            if (prior.Count > 0)
                throw new OutboxPermanentFailureException("finance_rejection_conflict",
                    "Aynı Finans reddi veya aynı kaynak başka içerikle kaydedilmiş.");

            var now = timeProvider.GetUtcNow();
            var row = NewFinanceRejectionRow(rejection, rejection.EventId, null, rejection.SourceKind, rejection.SourceId, hash, now);
            dbContext.FinanceRejectionReversals.Add(row);
            var actor = SystemActor(rejection);
            AuditFinanceRejection(actor, row, "Receive", null, "Finans reddi alındı; asıl muhasebe fişi ters fiş önerisine bağlanacak.");
            await PlaceFinanceRejectionAsync(row, actor, now, cancellationToken);
            if (bookValueRowId is { } childId)
            {
                // FNS-D223: the approved book value Finance turned around is a second original of the same rejection; it gets
                // its own row (and so its own proposal), never a share of the exchange's row.
                var child = NewFinanceRejectionRow(rejection, childId, rejection.EventId,
                    AccountingFinanceRejectionReversalInboxV1.CashExchangeBookValueKind, rejection.ReversedBookValueId!.Value,
                    FinanceRejectionPartHash(rejection, childId), now);
                dbContext.FinanceRejectionReversals.Add(child);
                AuditFinanceRejection(actor, child, "Receive", null,
                    "Finans reddi onaylı defter değerini de geri aldı; defter değeri fişi ayrı ters fiş önerisine bağlanacak.");
                await PlaceFinanceRejectionAsync(child, actor, now, cancellationToken);
            }

            await SaveAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (AccountingFinanceRejectionReversalStatusV1)row.Status;
        }
        catch (Exception exception) when (exception is AccountingStoreException { Code: AccountingStoreCodes.ConcurrentChange }
            || exception is DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } }
            || IsPeriodTransactionDeadlock(exception))
        {
            await RollbackQuietlyAsync(transaction);
            throw new AccountingInvoiceJournalRetryException("finance_rejection_concurrent_change",
                "Finans reddi başka bir muhasebe yazmasıyla çakıştı; aynı olayla yeniden denenecek.");
        }
        catch
        {
            await RollbackQuietlyAsync(transaction);
            throw;
        }
    }

    /// <summary>
    /// Where a new row stands from the current books: drafts of its source id (FNS-D236), a single posted journal (proposal or
    /// period wait), several (review). S9b: an exchange's own source with no draft at all has nothing to turn around
    /// (recording an exchange alone is not postable; FNS-D226 for an undecided book value).
    /// </summary>
    private async Task PlaceFinanceRejectionAsync(AccountingFinanceRejectionReversalRow row, FinanceRejectionActor actor,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (row.ReversalSourceId is not null)
        {
            await PlacePartyReversalAsync(row, actor, cancellationToken);
            return;
        }

        if (row.SourceKind == AccountingFinanceRejectionReversalInboxV1.EmployeeAdvanceKind)
        {
            var vouchers = await PartyPostedOriginalsAsync(row.SourceKind, row.SourceId, cancellationToken);
            RequireCompany(row.CompanyId);
            await PlaceAdvanceRejectionOnAsync(row, vouchers, actor, cancellationToken);
            return;
        }

        var drafts = await dbContext.NormalJournalDrafts.Where(x => x.SourceId == row.SourceId).ToListAsync(cancellationToken);
        RequireCompany(row.CompanyId);
        var posted = drafts.Where(x => x.Status == (int)NormalJournalDraftStatusV1.Approved && x.PostedJournalId is not null).ToList();
        // S26c: a draft waiting for the General Manager is unposted too (FNS-D236 keeps the rejection waiting).
        var pending = drafts.Where(x => x.Status is (int)NormalJournalDraftStatusV1.Draft or (int)NormalJournalDraftStatusV1.AwaitingGeneralManager).ToList();
        foreach (var draft in pending)
        {
            // FNS-D236: the draft is neither cancelled nor changed; only its row version moves, so an approval that
            // read it before this rejection retries and then sees the waiting rejection.
            draft.UpdatedAtUtc = now;
        }

        if (pending.Count == 0 && posted.Count == 1)
            await AdvanceFinanceRejectionAsync(row, posted[0].PostedJournalId!.Value, actor, cancellationToken);
        else if (pending.Count == 0 && posted.Count > 1)
            MarkFinanceRejectionForReview(row, actor, MoreThanOnePostedReason);
        else if (drafts.Count == 0 && row.SourceKind == AccountingFinanceRejectionReversalInboxV1.CashExchangeKind)
        {
            row.Status = (int)AccountingFinanceRejectionReversalStatusV1.NoOriginalJournal;
            AuditFinanceRejection(actor, row, "Advance", (int)AccountingFinanceRejectionReversalStatusV1.WaitingOriginal,
                "Döviz bozdurmanın kendi muhasebe fişi yok (kayıt tek başına fişe dönmez); bu kaynak için ters fiş önerilmez.");
        }
    }

    private AccountingFinanceRejectionReversalRow NewFinanceRejectionRow(AccountingFinanceRejectionV1 rejection, Guid eventId,
        Guid? parentEventId, string kind, Guid sourceId, string hash, DateTimeOffset now) => new()
        {
            CompanyId = rejection.CompanyId, EventId = eventId, ParentEventId = parentEventId, SourceKind = kind,
            SourceId = sourceId, RejectedBy = rejection.RejectedBy, RecordedBy = rejection.RecordedBy,
            RejectedAtUtc = rejection.RejectedAtUtc, ReversalOn = rejection.ReversalOn, Reason = rejection.Reason,
            RequestHash = hash, CorrelationId = rejection.CorrelationId, ReceivedAtUtc = now,
            Status = (int)AccountingFinanceRejectionReversalStatusV1.WaitingOriginal, UpdatedAtUtc = now,
            ReversalSourceId = parentEventId is null ? rejection.ReversalSourceId : null,
            ReversalSourceVersion = parentEventId is null ? rejection.ReversalSourceVersion : null,
            OriginalSourceVersion = parentEventId is null ? rejection.OriginalSourceVersion : null,
            ReversalAmount = parentEventId is null ? rejection.ReversalAmount : null,
            ReversalCurrencyId = parentEventId is null ? rejection.ReversalCurrencyId : null,
            ReversesRecordedBy = parentEventId is null ? rejection.ReversesRecordedBy : null,
            ReversesPreparedBy = parentEventId is null ? rejection.ReversesPreparedBy : null,
            ReversalPreparedBy = parentEventId is null ? rejection.ReversalPreparedBy : null,
        };

    /// <summary>
    /// The S9a hash; the book value id enters it only when present, so an expense or virman event stored before S9b still
    /// replays to the same hash.
    /// </summary>
    private static string FinanceRejectionHash(AccountingFinanceRejectionV1 rejection) => rejection.ReversalSourceId is not null
        ? PartyReversalHash(rejection)
        : Sha256Hex(rejection.ReversedBookValueId is { } bookValue
        ? JsonSerializer.Serialize(new
        {
            rejection.CompanyId, rejection.EventId, rejection.SourceKind, rejection.SourceId, rejection.RejectedBy,
            rejection.RecordedBy, rejection.RejectedAtUtc, rejection.ReversalOn, rejection.Reason, ReversedBookValueId = bookValue,
        }, Json)
        : JsonSerializer.Serialize(new
        {
            rejection.CompanyId, rejection.EventId, rejection.SourceKind, rejection.SourceId, rejection.RejectedBy,
            rejection.RecordedBy, rejection.RejectedAtUtc, rejection.ReversalOn, rejection.Reason,
        }, Json));

    private static string FinanceRejectionPartHash(AccountingFinanceRejectionV1 rejection, Guid rowId) => Sha256Hex(JsonSerializer.Serialize(new
    {
        Parent = FinanceRejectionHash(rejection), RowId = rowId, Kind = AccountingFinanceRejectionReversalInboxV1.CashExchangeBookValueKind,
        rejection.ReversedBookValueId,
    }, Json));

    private static string Sha256Hex(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>
    /// The stable row id of an exchange rejection's book value part: a name-based (SHA-256, RFC 9562 version 8) id of the
    /// Finance event and the book value. It is not a Finance event id; <c>ParentEventId</c> names the event.
    /// </summary>
    internal static Guid BookValueRowId(Guid eventId, Guid bookValueId)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes("accounting.finance-rejection-reversal/book-value/"
            + eventId.ToString("D") + "/" + bookValueId.ToString("D")));
        var id = bytes[..16];
        id[6] = (byte)((id[6] & 0x0F) | 0x80);
        id[8] = (byte)((id[8] & 0x3F) | 0x80);
        return new Guid(id, bigEndian: true);
    }

    /// <summary>
    /// FNS-D236: called inside the normal draft approval, after its journal is posted and before its save. A rejection of
    /// this source that waited for the original becomes a proposal in the same transaction (or waits for a period).
    /// </summary>
    private async Task AdvanceWaitingFinanceRejectionsAsync(NormalJournalDraftRow draft, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        if (draft.PostedJournalId is not { } journalId) return;
        // S9p part 2: a bank receipt reversal that waited for this receipt's draft (party rows never join the S9a rows below).
        await AdvanceWaitingBankReceiptReversalsAsync(draft, new FinanceRejectionActor(AuditActorTypes.User, metadata.ActorId,
            metadata.PermissionCode, metadata.RoleCodes, metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent,
            metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey), cancellationToken);
        var rows = await dbContext.FinanceRejectionReversals
            .Where(x => x.SourceId == draft.SourceId && x.ReversalSourceId == null
                && x.SourceKind != AccountingFinanceRejectionReversalInboxV1.EmployeeAdvanceKind
                && (x.Status == (int)AccountingFinanceRejectionReversalStatusV1.WaitingOriginal
                || x.Status == (int)AccountingFinanceRejectionReversalStatusV1.NoOriginalJournal))
            .ToListAsync(cancellationToken);
        if (rows.Count == 0) return;
        var actor = new FinanceRejectionActor(AuditActorTypes.User, metadata.ActorId, metadata.PermissionCode, metadata.RoleCodes,
            metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent, metadata.CorrelationId, metadata.CausationId,
            metadata.IdempotencyKey);
        // S9b fail-closed: an exchange rejection found without any journal of its own now has one posted; the system does
        // not decide what that journal is, an accountant reviews it.
        foreach (var unexpected in rows.Where(x => x.Status == (int)AccountingFinanceRejectionReversalStatusV1.NoOriginalJournal))
            MarkFinanceRejectionForReview(unexpected, actor, ExchangeJournalAppearedReason);
        var waiting = rows.Where(x => x.Status == (int)AccountingFinanceRejectionReversalStatusV1.WaitingOriginal).ToList();
        if (waiting.Count == 0) return;
        var others = await dbContext.NormalJournalDrafts.AsNoTracking()
            .Where(x => x.SourceId == draft.SourceId && x.Id != draft.Id)
            .Select(x => new { x.Status, x.PostedJournalId }).ToListAsync(cancellationToken);
        // FNS-D236: another unposted draft of the same source keeps the rejection waiting; its approval decides again.
        if (others.Any(x => x.Status is (int)NormalJournalDraftStatusV1.Draft or (int)NormalJournalDraftStatusV1.AwaitingGeneralManager)) return;
        // S9a review P2-1: with another posted journal of the same source, or several rejections of it, nothing is picked:
        // the rejection becomes visible as waiting for review and an accountant names the journal.
        if (waiting.Count > 1 || others.Any(x => x.Status == (int)NormalJournalDraftStatusV1.Approved && x.PostedJournalId is not null))
        {
            foreach (var row in waiting)
                MarkFinanceRejectionForReview(row, actor, MoreThanOnePostedReason);
            return;
        }

        await AdvanceFinanceRejectionAsync(waiting[0], journalId, actor, cancellationToken);
    }

    private async Task AdvanceFinanceRejectionAsync(AccountingFinanceRejectionReversalRow row, Guid journalId, FinanceRejectionActor actor,
        CancellationToken cancellationToken)
    {
        var before = row.Status;
        var existing = await dbContext.JournalReversalProposals.AsNoTracking()
            .Where(x => x.SourceJournalId == journalId && (x.Status == (int)AccountingJournalReversalProposalStatusV1.Pending
                || x.Status == (int)AccountingJournalReversalProposalStatusV1.Approved
                || x.Status == (int)AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager))
            .Select(x => new { x.Id, x.Status, x.ProposedByUserId, x.DecidedByUserId }).FirstOrDefaultAsync(cancellationToken);
        var reversed = await dbContext.Journals.AsNoTracking()
            .AnyAsync(x => x.Kind == (int)JournalKind.Reversal && x.LinkedJournalId == journalId, cancellationToken);
        // Fail closed (S9a review): an effective (not reversed) correction linked to the original means its amount may differ
        // from what Finance rejected; an accountant reviews it. No amount rule is coded here. A correction already reversed
        // by a posted reversal journal no longer counts (Q1: the accountant's path is to reverse the correction first).
        var corrected = await FinanceRejectionCorrectionLinkedAsync(journalId, cancellationToken);
        // S9a review P3-1: one proposal carries at most one rejection (unique ProposalId); a second rejection that would
        // join it is not retried forever but waits visibly for review.
        var heldByAnother = existing is { Id: var held } && await dbContext.FinanceRejectionReversals.AsNoTracking()
            .AnyAsync(x => x.ProposalId == held && x.EventId != row.EventId, cancellationToken);
        string? linkNote = null, linkContext = null;
        RequireCompany(row.CompanyId);
        if (corrected)
        {
            MarkFinanceRejectionForReview(row, actor, CorrectionLinkedAtAdmissionReason);
            return;
        }
        else if (heldByAnother)
        {
            MarkFinanceRejectionForReview(row, actor, ProposalHeldByAnotherReason);
            return;
        }
        else if (existing is { Id: var proposalId })
        {
            // The standing proposal keeps its own period and dates; they may differ from this rejection's day (FNS-D223
            // applies only to a proposal the rejection creates). The audit row records the join.
            // A proposal for this journal already stands: the rejection joins it, so its excluded approvers apply there.
            row.ProposalId = proposalId;
            row.Status = (int)AccountingFinanceRejectionReversalStatusV1.Proposed;
            // S9 review: a proposal approved before this link was decided without this rejection's FNS-D237 exclusions. The
            // link keeps its status (no new status or column); the audit note names the case and whether the stored approver
            // is a person those exclusions name, so an accountant can see it.
            if (existing.Status == (int)AccountingJournalReversalProposalStatusV1.Approved)
            {
                var excludedAs = existing.DecidedByUserId is { } approver
                    ? AccountingJournalReversalDecisionEligibilityV1.ExcludedAs(approver,
                        FinanceRejectionDeciders(row, existing.ProposedByUserId, null))
                    : null;
                linkNote = excludedAs is null ? ApprovedBeforeLinkReason : ApprovedBeforeLinkByExcludedReason;
                linkContext = JsonSerializer.Serialize(new
                {
                    proposal = proposalId, proposalStatus = nameof(AccountingJournalReversalProposalStatusV1.Approved),
                    approvedBy = existing.DecidedByUserId, approverExcludedAs = excludedAs, policy = "FNS-D237",
                }, Json);
            }
        }
        else if (reversed)
        {
            // S9 inceleme: the original was reversed another way. No second reversal is written, but the rejection is
            // kept (WaitingReview with its fixed reason) instead of a permanent refusal that left no Accounting row.
            MarkFinanceRejectionForReview(row, actor, AlreadyReversedElsewhereReason);
            return;
        }
        else
        {
            var period = await dbContext.Periods.AsNoTracking()
                .Where(x => x.StartsOn <= row.ReversalOn && x.EndsOn >= row.ReversalOn)
                .Take(2).ToListAsync(cancellationToken);
            RequireCompany(row.CompanyId);
            if (period.Count != 1 || period[0].Status != (int)AccountingPeriodStatus.Open)
            {
                // FNS-D235: no proposal by itself; an accountant chooses an open period and date.
                row.Status = (int)AccountingFinanceRejectionReversalStatusV1.WaitingPeriod;
            }
            else
            {
                var proposal = AccountingJournalReversalPolicyV1.Propose(row.CompanyId, row.RejectedBy,
                    new ProposeAccountingJournalReversalV1(Guid.NewGuid(), journalId, period[0].Id, row.ReversalOn, row.ReversalOn,
                        row.ReversalOn, ProposalReason(row)), timeProvider.GetUtcNow());
                dbContext.JournalReversalProposals.Add(ToReversalProposalRow(proposal));
                auditEvents.Enqueue(Draft(actor, row.CompanyId, ReversalProposalEntityType, proposal.ProposalId.ToString("D"),
                    "accounting.journal-reversal.proposed.v1", "Propose", null, proposal.Version, "{}", ReversalProposalAudit(proposal),
                    "Finans reddi için ret gününe tarihli ters fiş önerisi oluştu; reddeden kişi hazırlayan sayılır.",
                    JsonSerializer.Serialize(new { financeRejection = row.EventId, row.RejectedBy, row.RecordedBy, policy = "FNS-D237" }, Json)));
                row.ProposalId = proposal.ProposalId;
                row.Status = (int)AccountingFinanceRejectionReversalStatusV1.Proposed;
            }
        }

        if (row.Status != before)
        {
            row.UpdatedAtUtc = timeProvider.GetUtcNow();
            AuditFinanceRejection(actor, row, "Advance", before, row.Status == (int)AccountingFinanceRejectionReversalStatusV1.WaitingPeriod
                ? "Ret gününün dönemi kapalı veya yok; ters fiş önerisi muhasebe yetkilisinin açık dönem seçimini bekliyor."
                : linkNote ?? "Finans reddi ters fiş önerisine bağlandı.", linkContext);
        }
    }

    internal const string ApprovedBeforeLinkReason =
        "Finans reddi, bağlanmadan önce onaylanmış ters fiş önerisine bağlandı; öneri bu reddin dışlanan kişilerine (FNS-D237) "
        + "bakılmadan onaylanmıştı.";

    internal const string ApprovedBeforeLinkByExcludedReason =
        "Finans reddi, bağlanmadan önce onaylanmış ters fiş önerisine bağlandı; öneriyi onaylayan kişi bu reddin dışlanan "
        + "kişilerinden (FNS-D237); muhasebe yetkilisi incelemeli.";

    private const string MoreThanOnePostedReason =
        "Reddedilen işlemin birden çok kesinleşmiş muhasebe fişi var; sistem seçmez, muhasebe yetkilisi tersleyeceği fişi seçer.";

    private void MarkFinanceRejectionForReview(AccountingFinanceRejectionReversalRow row, FinanceRejectionActor actor, string reason)
    {
        var before = row.Status;
        if (before == (int)AccountingFinanceRejectionReversalStatusV1.WaitingReview) return;
        row.Status = (int)AccountingFinanceRejectionReversalStatusV1.WaitingReview;
        row.UpdatedAtUtc = timeProvider.GetUtcNow();
        AuditFinanceRejection(actor, row, "Review", before, reason);
    }

    public async Task<IReadOnlyList<AccountingFinanceRejectionViewV1>> ListFinanceRejectionsAsync(CancellationToken cancellationToken = default)
    {
        var companyId = RequireResolvedCompany();
        var booked = AccountingWaitingAdmissionsV1.OffsetsBookedByAllocation(dbContext, companyId);
        var listed = await dbContext.FinanceRejectionReversals.AsNoTracking()
            .Select(x => new { Row = x, Booked = x.SourceKind == AccountingFinanceRejectionReversalInboxV1.PartyOffsetKind
                && x.Status == (int)AccountingFinanceRejectionReversalStatusV1.WaitingOriginal && booked.Contains(x.SourceId) })
            .OrderBy(x => x.Row.Status == (int)AccountingFinanceRejectionReversalStatusV1.Proposed
                || x.Row.Status == (int)AccountingFinanceRejectionReversalStatusV1.NoOriginalJournal || x.Booked)
            .ThenByDescending(x => x.Row.ReceivedAtUtc).ThenBy(x => x.Row.EventId)
            .Take(MaximumPageSize).ToListAsync(cancellationToken);
        var rows = listed.Select(x => x.Row).ToList();
        // The list says what is true now; the stored row, which nothing waits for any more, is not written.
        foreach (var item in listed.Where(x => x.Booked))
            item.Row.Status = (int)AccountingFinanceRejectionReversalStatusV1.NoOriginalJournal;
        var facts = await FinanceRejectionListFactsAsync(rows, cancellationToken);
        RequireCompany(companyId);
        return [.. rows.Select(row => FinanceRejectionView(row, facts))];
    }

    /// <summary>
    /// FNS-D235: an accountant turns a rejection that waits for a period into a proposal on an existing open period and a
    /// date inside it. The system neither opens the period nor picks the date. Proposal, rejection status, audit and the
    /// command receipt commit together.
    /// </summary>
    public async Task<AccountingFinanceRejectionViewV1> ProposeFinanceRejectionReversalAsync(Guid eventId,
        ProposeAccountingFinanceRejectionReversalV1 request, Guid actorId, Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireMetadata(metadata);
        var companyId = RequireResolvedCompany();
        if (actorId == Guid.Empty || !Guid.TryParse(metadata.ActorId, out var auditActor) || auditActor != actorId)
            throw Refused(AccountingStoreCodes.CompanyContextMismatch, "Öneriyi yapan kullanıcı komut kaydıyla uyuşmuyor.");
        if (dbContext.ChangeTracker.HasChanges() || dbContext.Database.CurrentTransaction is not null || ownedNormalApproval is not null)
            throw new InvalidOperationException("Finans ret önerisi başka bir bekleyen yazıyla birleştirilemez.");

        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var row = await dbContext.FinanceRejectionReversals.SingleOrDefaultAsync(x => x.EventId == eventId, cancellationToken)
                ?? throw Refused(AccountingFinanceRejectionCodesV1.NotFound, "Bu şirketin böyle bir Finans reddi yok.");
            // FNS-D238 (S26b): after the General Manager rejected the reversal the accountant may propose again.
            if (row.Status is not ((int)AccountingFinanceRejectionReversalStatusV1.WaitingPeriod
                or (int)AccountingFinanceRejectionReversalStatusV1.WaitingReview
                or (int)AccountingFinanceRejectionReversalStatusV1.ReversalRejected))
                throw Refused(AccountingFinanceRejectionCodesV1.NotWaitingForPeriod, "Bu Finans reddi dönem veya inceleme seçimi beklemiyor.");
            var posted = await FinanceRejectionPostedJournalIdsAsync(row.SourceKind, row.SourceId, cancellationToken);
            // S9a review P2-1: the accountant names the journal; without a name only a single posted journal is accepted.
            var journalId = request.JournalId ?? (posted.Count == 1 ? posted[0] : Guid.Empty);
            if (journalId == Guid.Empty || !posted.Contains(journalId))
                throw Refused(AccountingFinanceRejectionCodesV1.OriginalUnavailable, request.JournalId is null
                    ? "Reddedilen işlemin tek kesinleşmiş muhasebe fişi yok; tersleyeceğiniz fişi seçin."
                    : "Seçilen fiş bu işlemin kesinleşmiş muhasebe fişi değil.");
            if (await JournalReversalStandsAsync(journalId, cancellationToken))
                throw Refused(AccountingFinanceRejectionCodesV1.OriginalUnavailable, "Fişin zaten bir ters kaydı veya bekleyen önerisi var.");
            // S9p / FNS-D237: the recorder of the chosen original never approves its reversal.
            if (row.ReversalSourceId is not null)
                (row.OriginalRecordedBy, row.OriginalPreparedBy) = await PartyOriginalRecorderAsync(row, journalId, cancellationToken);
            var period = await dbContext.Periods.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.PeriodId, cancellationToken);
            if (period is null || period.Status != (int)AccountingPeriodStatus.Open
                || request.AccountingDate < period.StartsOn || request.AccountingDate > period.EndsOn)
                throw Refused(AccountingFinanceRejectionCodesV1.PeriodNotOpen, "Seçilen dönem açık değil veya tarih dönemin içinde değil.");
            if (await dbContext.JournalReversalProposals.AsNoTracking().AnyAsync(x => x.Id == request.ProposalId, cancellationToken))
                throw Refused(AccountingJournalReversalStoreCodesV1.ContentConflict, "Aynı ters kayıt teklif kimliği kullanılmış.");
            await freshAuthorityFence(cancellationToken);
            RequireCompany(companyId);

            var proposal = AccountingJournalReversalPolicyV1.Propose(companyId, actorId,
                new ProposeAccountingJournalReversalV1(request.ProposalId, journalId, request.PeriodId, request.TransactionDate,
                    request.AccountingDate, request.ValueDate, request.Reason), timeProvider.GetUtcNow());
            dbContext.JournalReversalProposals.Add(ToReversalProposalRow(proposal));
            Audit(metadata, companyId, ReversalProposalEntityType, proposal.ProposalId.ToString("D"),
                "accounting.journal-reversal.proposed.v1", "Propose", null, proposal.Version, "{}", ReversalProposalAudit(proposal),
                "Finans reddi için muhasebe yetkilisinin seçtiği açık dönemde ters fiş önerildi.",
                JsonSerializer.Serialize(new { financeRejection = row.EventId, row.RejectedBy, row.RecordedBy, policy = "FNS-D235" }, Json));
            var before = row.Status;
            row.Status = (int)AccountingFinanceRejectionReversalStatusV1.Proposed;
            row.ProposalId = proposal.ProposalId;
            row.UpdatedAtUtc = timeProvider.GetUtcNow();
            AuditFinanceRejection(new FinanceRejectionActor(AuditActorTypes.User, metadata.ActorId, metadata.PermissionCode,
                metadata.RoleCodes, metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent, metadata.CorrelationId,
                metadata.CausationId, metadata.IdempotencyKey), row, "Propose", before, before switch
                {
                    (int)AccountingFinanceRejectionReversalStatusV1.WaitingReview =>
                        "Muhasebe yetkilisi incelemede tersleyeceği fişi, açık dönemi ve tarihi seçerek ters fiş önerdi.",
                    (int)AccountingFinanceRejectionReversalStatusV1.ReversalRejected =>
                        "Genel Müdürün reddettiği ters fişin yerine muhasebe yetkilisi yeni bir ters fiş önerdi; reddedilen öneri kayıtta kalır.",
                    _ => "Muhasebe yetkilisi açık dönem seçerek ters fiş önerdi.",
                });
            var view = FinanceRejectionView(row) with
            {
                ProposalStatus = nameof(AccountingJournalReversalProposalStatusV1.Pending),
            };
            Complete(metadata, companyId, view);
            await freshAuthorityFence(cancellationToken);
            RequireCompany(companyId);
            await SaveAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return view;
        }
        catch (Exception exception) when (exception is DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } }
            || IsPeriodTransactionDeadlock(exception))
        {
            await RollbackQuietlyAsync(transaction);
            throw Refused(AccountingStoreCodes.ConcurrentChange, "Finans reddi başka bir yazmayla değişti; hiçbir şey kaydedilmedi.");
        }
        catch
        {
            await RollbackQuietlyAsync(transaction);
            throw;
        }
    }

    private static AccountingFinanceRejectionViewV1 FinanceRejectionView(AccountingFinanceRejectionReversalRow row) => new(row.EventId,
        row.CompanyId, row.SourceKind, row.SourceId, row.RejectedBy, row.RecordedBy, row.RejectedAtUtc, row.ReversalOn, row.Reason,
        ((AccountingFinanceRejectionReversalStatusV1)row.Status).ToString(), row.ProposalId, row.ReceivedAtUtc, row.ParentEventId);

    /// <summary>FNS-D237/D235: the rejecter and the recorder of a rejected source never approve its reversal.</summary>
    /// <summary>
    /// The <c>excluded_actor:&lt;qualifier&gt;</c> code of <paramref name="checkerId"/> on a Finance-rejection reversal (the proposer
    /// included, so the refusal is coded), or null when the proposal is no Finance-rejection reversal or does not exclude them.
    /// </summary>
    private async Task<string?> FinanceRejectionExcludedAsAsync(Guid proposalId, Guid proposedBy, Guid checkerId,
        CancellationToken cancellationToken)
    {
        var rejection = await dbContext.FinanceRejectionReversals.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ProposalId == proposalId, cancellationToken);
        return rejection is null ? null
            : AccountingJournalReversalDecisionEligibilityV1.ExcludedAs(checkerId, FinanceRejectionDeciders(rejection, proposedBy, null));
    }

    internal static AccountingJournalReversalDecidersV1 FinanceRejectionDeciders(AccountingFinanceRejectionReversalRow rejection,
        Guid proposedBy, Guid? firstApprover) =>
        new(proposedBy, firstApprover, rejection.RejectedBy, rejection.RecordedBy, rejection.OriginalRecordedBy,
            rejection.OriginalPreparedBy, rejection.ReversesRecordedBy, rejection.ReversesPreparedBy, rejection.ReversalPreparedBy);

    /// <summary>The coded refusal of an excluded actor (422, never the code-less permission 403).</summary>
    private static AccountingJournalReversalPolicyExceptionV1 ExcludedActorRefusal(string excludedAs) =>
        new(AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired, excludedAs);

    private static string ProposalReason(AccountingFinanceRejectionReversalRow row)
    {
        var reason = "Finans reddi: " + row.Reason + (PartyPeopleMissing(row) ? " " + PartyPeopleMissingNotice : "");
        return reason.Length <= AccountingJournalReversalPolicyV1.ReasonMaximumLength
            ? reason : reason[..AccountingJournalReversalPolicyV1.ReasonMaximumLength];
    }

    private void AuditFinanceRejection(FinanceRejectionActor actor, AccountingFinanceRejectionReversalRow row, string operation,
        int? statusBefore, string reason, string? approvalContext = null) =>
        auditEvents.Enqueue(FinanceRejectionAudit(actor, row, operation, statusBefore, reason, approvalContext));

    private static AuditEventDraft FinanceRejectionAudit(FinanceRejectionActor actor, AccountingFinanceRejectionReversalRow row, string operation,
        int? statusBefore, string reason, string? approvalContext = null) =>
        Draft(actor, row.CompanyId, FinanceRejectionEntityType, row.EventId.ToString("D"),
            "accounting.finance-rejection-reversal." + (statusBefore is null ? "received" : "advanced") + ".v1", operation,
            statusBefore, row.Status, statusBefore is null ? "{}" : JsonSerializer.Serialize(new { status = statusBefore }, Json),
            JsonSerializer.Serialize(new
            {
                row.EventId, row.ParentEventId, row.SourceKind, row.SourceId, row.RejectedBy, row.RecordedBy, row.RejectedAtUtc,
                row.ReversalOn, status = ((AccountingFinanceRejectionReversalStatusV1)row.Status).ToString(), row.ProposalId,
            }, Json), reason, approvalContext);

    private static AuditEventDraft Draft(FinanceRejectionActor actor, Guid companyId, string entityType, string entityId, string eventType,
        string operation, long? before, long? after, string beforeJson, string afterJson, string reason, string? approvalContext) =>
        new(companyId, eventType, entityType, entityId, operation, before, after, actor.Type, actor.Id, actor.Permission, actor.Roles,
            beforeJson, afterJson, reason, approvalContext, AuditAiInvolvement.None, null, actor.Channel, actor.ClientIp, actor.UserAgent,
            actor.CorrelationId, actor.CausationId, actor.IdempotencyKey);

    private static FinanceRejectionActor SystemActor(AccountingFinanceRejectionV1 rejection) => new(AuditActorTypes.System,
        AccountingFinanceRejectionReversalInboxV1.ActorId, FinanceRejectionPermission, [], SourceChannels.System, null, null,
        rejection.CorrelationId, rejection.CausationId, rejection.EventId.ToString("D"));

    private async Task RollbackQuietlyAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction)
    {
        try { await transaction.RollbackAsync(CancellationToken.None); }
        catch (InvalidOperationException) { /* already completed by the server (deadlock victim) */ }
        catch (SqlException) { /* the server already aborted it */ }
        dbContext.ChangeTracker.Clear();
        normalApprovalAuditWriter?.DiscardPending();
    }

    private sealed record FinanceRejectionActor(string Type, string Id, string Permission, IReadOnlyCollection<string> Roles, string Channel,
        string? ClientIp, string? UserAgent, string CorrelationId, string? CausationId, string IdempotencyKey);
}
