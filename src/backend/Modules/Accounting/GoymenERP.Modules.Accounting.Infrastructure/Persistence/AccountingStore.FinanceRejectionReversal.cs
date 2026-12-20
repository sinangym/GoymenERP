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
/// the recorder and the proposer are refused at approval (<see cref="FinanceRejectionExcludedApproverAsync"/>).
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
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            rejection.CompanyId, rejection.EventId, rejection.SourceKind, rejection.SourceId, rejection.RejectedBy,
            rejection.RecordedBy, rejection.RejectedAtUtc, rejection.ReversalOn, rejection.Reason,
        }, Json))));

        // Serializable: this read of the source's drafts and the approval's save of the same draft row cannot both miss
        // each other (the approval's draft row version is moved below while the draft is unposted).
        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var prior = await dbContext.FinanceRejectionReversals
                .Where(x => x.EventId == rejection.EventId
                    || (x.SourceKind == rejection.SourceKind && x.SourceId == rejection.SourceId))
                .Take(2).ToListAsync(cancellationToken);
            RequireCompany(rejection.CompanyId);
            if (prior.Count > 1 || prior.SingleOrDefault() is { } conflict && (conflict.EventId != rejection.EventId || conflict.RequestHash != hash))
                throw new OutboxPermanentFailureException("finance_rejection_conflict",
                    "Aynı Finans reddi veya aynı kaynak başka içerikle kaydedilmiş.");
            if (prior.SingleOrDefault() is { } same)
            {
                await transaction.CommitAsync(cancellationToken);
                return (AccountingFinanceRejectionReversalStatusV1)same.Status;
            }

            var now = timeProvider.GetUtcNow();
            var row = new AccountingFinanceRejectionReversalRow
            {
                CompanyId = rejection.CompanyId, EventId = rejection.EventId, SourceKind = rejection.SourceKind,
                SourceId = rejection.SourceId, RejectedBy = rejection.RejectedBy, RecordedBy = rejection.RecordedBy,
                RejectedAtUtc = rejection.RejectedAtUtc, ReversalOn = rejection.ReversalOn, Reason = rejection.Reason,
                RequestHash = hash, CorrelationId = rejection.CorrelationId, ReceivedAtUtc = now,
                Status = (int)AccountingFinanceRejectionReversalStatusV1.WaitingOriginal, UpdatedAtUtc = now,
            };
            dbContext.FinanceRejectionReversals.Add(row);
            var drafts = await dbContext.NormalJournalDrafts.Where(x => x.SourceId == rejection.SourceId).ToListAsync(cancellationToken);
            RequireCompany(rejection.CompanyId);
            var posted = drafts.Where(x => x.Status == (int)NormalJournalDraftStatusV1.Approved && x.PostedJournalId is not null).ToList();
            var pending = drafts.Where(x => x.Status == (int)NormalJournalDraftStatusV1.Draft).ToList();
            if (posted.Count > 1)
                throw new OutboxPermanentFailureException("finance_rejection_source_ambiguous",
                    "Reddedilen işlemin birden çok kesinleşmiş muhasebe fişi var; ters fiş önerisi kendiliğinden seçilemez.");
            foreach (var draft in pending)
            {
                // FNS-D236: the draft is neither cancelled nor changed; only its row version moves, so an approval that
                // read it before this rejection retries and then sees the waiting rejection.
                draft.UpdatedAtUtc = now;
            }

            var actor = SystemActor(rejection);
            AuditFinanceRejection(actor, row, "Receive", null, "Finans reddi alındı; asıl muhasebe fişi ters fiş önerisine bağlanacak.");
            if (pending.Count == 0 && posted.Count == 1)
                await AdvanceFinanceRejectionAsync(row, posted[0].PostedJournalId!.Value, actor, cancellationToken);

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
    /// FNS-D236: called inside the normal draft approval, after its journal is posted and before its save. A rejection of
    /// this source that waited for the original becomes a proposal in the same transaction (or waits for a period).
    /// </summary>
    private async Task AdvanceWaitingFinanceRejectionsAsync(NormalJournalDraftRow draft, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        if (draft.PostedJournalId is not { } journalId) return;
        var waiting = await dbContext.FinanceRejectionReversals
            .Where(x => x.SourceId == draft.SourceId && x.Status == (int)AccountingFinanceRejectionReversalStatusV1.WaitingOriginal)
            .ToListAsync(cancellationToken);
        if (waiting.Count == 0) return;
        var others = await dbContext.NormalJournalDrafts.AsNoTracking()
            .AnyAsync(x => x.SourceId == draft.SourceId && x.Id != draft.Id, cancellationToken);
        // Another draft of the same source keeps the choice open; nothing is picked for the user.
        if (others) return;
        var actor = new FinanceRejectionActor(AuditActorTypes.User, metadata.ActorId, metadata.PermissionCode, metadata.RoleCodes,
            metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent, metadata.CorrelationId, metadata.CausationId,
            metadata.IdempotencyKey);
        foreach (var row in waiting)
            await AdvanceFinanceRejectionAsync(row, journalId, actor, cancellationToken);
    }

    private async Task AdvanceFinanceRejectionAsync(AccountingFinanceRejectionReversalRow row, Guid journalId, FinanceRejectionActor actor,
        CancellationToken cancellationToken)
    {
        var before = row.Status;
        var existing = await dbContext.JournalReversalProposals.AsNoTracking()
            .Where(x => x.SourceJournalId == journalId && (x.Status == (int)AccountingJournalReversalProposalStatusV1.Pending
                || x.Status == (int)AccountingJournalReversalProposalStatusV1.Approved))
            .Select(x => (Guid?)x.Id).FirstOrDefaultAsync(cancellationToken);
        var reversed = await dbContext.Journals.AsNoTracking()
            .AnyAsync(x => x.Kind == (int)JournalKind.Reversal && x.LinkedJournalId == journalId, cancellationToken);
        RequireCompany(row.CompanyId);
        if (existing is { } proposalId)
        {
            // A proposal for this journal already stands: the rejection joins it, so its excluded approvers apply there.
            row.ProposalId = proposalId;
            row.Status = (int)AccountingFinanceRejectionReversalStatusV1.Proposed;
        }
        else if (reversed)
        {
            throw new OutboxPermanentFailureException("finance_rejection_already_reversed",
                "Reddedilen işlemin muhasebe fişi başka bir yoldan terslenmiş; ikinci ters fiş üretilmez.");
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
                : "Finans reddi ters fiş önerisine bağlandı.");
        }
    }

    public async Task<IReadOnlyList<AccountingFinanceRejectionViewV1>> ListFinanceRejectionsAsync(CancellationToken cancellationToken = default)
    {
        var companyId = RequireResolvedCompany();
        var rows = await dbContext.FinanceRejectionReversals.AsNoTracking()
            .OrderBy(x => x.Status == (int)AccountingFinanceRejectionReversalStatusV1.Proposed)
            .ThenByDescending(x => x.ReceivedAtUtc).ThenBy(x => x.EventId)
            .Take(MaximumPageSize).ToListAsync(cancellationToken);
        RequireCompany(companyId);
        return [.. rows.Select(FinanceRejectionView)];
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
            if (row.Status != (int)AccountingFinanceRejectionReversalStatusV1.WaitingPeriod)
                throw Refused(AccountingFinanceRejectionCodesV1.NotWaitingForPeriod, "Bu Finans reddi dönem seçimi beklemiyor.");
            var drafts = await dbContext.NormalJournalDrafts.AsNoTracking().Where(x => x.SourceId == row.SourceId).ToListAsync(cancellationToken);
            var posted = drafts.Where(x => x.Status == (int)NormalJournalDraftStatusV1.Approved && x.PostedJournalId is not null).ToList();
            if (posted.Count != 1 || drafts.Count != 1)
                throw Refused(AccountingFinanceRejectionCodesV1.OriginalUnavailable, "Reddedilen işlemin tek kesinleşmiş muhasebe fişi yok.");
            var journalId = posted[0].PostedJournalId!.Value;
            var standing = await dbContext.JournalReversalProposals.AsNoTracking().AnyAsync(x => x.SourceJournalId == journalId
                && (x.Status == (int)AccountingJournalReversalProposalStatusV1.Pending
                    || x.Status == (int)AccountingJournalReversalProposalStatusV1.Approved), cancellationToken)
                || await dbContext.Journals.AsNoTracking().AnyAsync(x => x.Kind == (int)JournalKind.Reversal && x.LinkedJournalId == journalId,
                    cancellationToken);
            if (standing)
                throw Refused(AccountingFinanceRejectionCodesV1.OriginalUnavailable, "Fişin zaten bir ters kaydı veya bekleyen önerisi var.");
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
                metadata.CausationId, metadata.IdempotencyKey), row, "Propose", before, "Muhasebe yetkilisi açık dönem seçerek ters fiş önerdi.");
            var view = FinanceRejectionView(row);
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
        ((AccountingFinanceRejectionReversalStatusV1)row.Status).ToString(), row.ProposalId, row.ReceivedAtUtc);

    /// <summary>FNS-D237/D235: the rejecter and the recorder of a rejected source never approve its reversal.</summary>
    private async Task<bool> FinanceRejectionExcludedApproverAsync(Guid proposalId, Guid checkerId, CancellationToken cancellationToken) =>
        await dbContext.FinanceRejectionReversals.AsNoTracking()
            .AnyAsync(x => x.ProposalId == proposalId && (x.RejectedBy == checkerId || x.RecordedBy == checkerId), cancellationToken);

    private static string ProposalReason(AccountingFinanceRejectionReversalRow row)
    {
        var reason = "Finans reddi: " + row.Reason;
        return reason.Length <= AccountingJournalReversalPolicyV1.ReasonMaximumLength
            ? reason : reason[..AccountingJournalReversalPolicyV1.ReasonMaximumLength];
    }

    private void AuditFinanceRejection(FinanceRejectionActor actor, AccountingFinanceRejectionReversalRow row, string operation,
        int? statusBefore, string reason) =>
        auditEvents.Enqueue(Draft(actor, row.CompanyId, FinanceRejectionEntityType, row.EventId.ToString("D"),
            "accounting.finance-rejection-reversal." + (statusBefore is null ? "received" : "advanced") + ".v1", operation,
            statusBefore, row.Status, statusBefore is null ? "{}" : JsonSerializer.Serialize(new { status = statusBefore }, Json),
            JsonSerializer.Serialize(new
            {
                row.EventId, row.SourceKind, row.SourceId, row.RejectedBy, row.RecordedBy, row.RejectedAtUtc, row.ReversalOn,
                status = ((AccountingFinanceRejectionReversalStatusV1)row.Status).ToString(), row.ProposalId,
            }, Json), reason, null));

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
