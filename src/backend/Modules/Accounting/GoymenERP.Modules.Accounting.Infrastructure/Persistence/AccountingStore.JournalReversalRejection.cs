using System.Data;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// proje item A: the first approver's (Accounting Manager's) rejection of a pending journal reversal proposal, the
/// General Manager rejection's skeleton (serializable transaction, expected version, one decision, audit, recorded answer,
/// single save). No journal is written and no period is read: a proposal whose period has closed is still rejectable. The
/// refused people are those refused at approval. A linked Finance rejection becomes <c>ReversalRejected</c> (5).
/// </summary>
public sealed partial class AccountingStore : IAccountingJournalReversalRejectionStoreV1
{
    public async Task<AccountingJournalReversalProposalV1> RejectAsync(Guid proposalId, int expectedVersion, string reason,
        Guid checkerId, Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reason);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireMetadata(metadata);
        var companyId = RequireResolvedCompany();
        if (proposalId == Guid.Empty || expectedVersion <= 0 || checkerId == Guid.Empty)
            throw new ArgumentException("Teklif, sürüm ve reddeden kimliği zorunludur.", nameof(proposalId));
        if (!Guid.TryParse(metadata.ActorId, out var auditActor) || auditActor != checkerId)
            throw Refused(AccountingStoreCodes.CompanyContextMismatch, "Reddeden kullanıcı komut kaydıyla uyuşmuyor.");
        if (dbContext.ChangeTracker.HasChanges() || dbContext.Database.CurrentTransaction is not null || ownedNormalApproval is not null)
            throw new InvalidOperationException("Ters kayıt reddi başka bir bekleyen yazıyla birleştirilemez.");

        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var row = await dbContext.JournalReversalProposals.SingleOrDefaultAsync(x => x.Id == proposalId, cancellationToken)
                ?? throw Refused(AccountingJournalReversalStoreCodesV1.NotFound, "Bu şirketin böyle bir ters kayıt teklifi yok.");
            // FNS-D238 (S26b): the Accounting Manager already approved; only the General Manager decides now.
            if (row.Status == (int)AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager)
                throw Refused(AccountingJournalReversalStoreCodesV1.AwaitingGeneralManager,
                    "Ters kayıt teklifi muhasebe müdürünce onaylandı; Genel Müdür onayını bekliyor.");
            if (row.Version != expectedVersion) throw new AccountingVersionConflictException(expectedVersion, row.Version);
            var before = RestoreReversalProposal(row);
            // The same exclusions as the approval: the cancelled invoice's source actor (KLN-D17), the Finance rejecter and
            // recorder (FNS-D237); the proposer is refused by the policy below.
            var ownCancelledInvoice = await dbContext.SourceDocumentVoucherDrafts.AsNoTracking().AnyAsync(voucher =>
                voucher.Status == 2 && voucher.JournalId == before.SourceJournalId && voucher.SourceActorId == checkerId
                && dbContext.SourceInvoiceCancellations.Any(cancellation => cancellation.SourceDocumentId == voucher.SourceDocumentId
                    && cancellation.InvoiceId == voucher.InvoiceId && cancellation.FinalizedVersion == voucher.FinalizedVersion), cancellationToken);
            var rejection = await dbContext.FinanceRejectionReversals.SingleOrDefaultAsync(x => x.ProposalId == proposalId,
                cancellationToken);
            RequireCompany(companyId);
            if (ownCancelledInvoice)
                throw new AccountingJournalReversalPolicyExceptionV1(AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired, "checkerId");
            // S9p lockout: a Finance-rejection reversal's excluded people (its proposer included) get the coded refusal.
            if (rejection is not null && AccountingJournalReversalDecisionEligibilityV1.ExcludedAs(checkerId,
                    FinanceRejectionDeciders(rejection, before.ProposedBy, null)) is { } excludedAs)
                throw ExcludedActorRefusal(excludedAs);

            var decidedAtUtc = timeProvider.GetUtcNow();
            // Pending only (NotPending 409), version, proposer != checker (403), reason required.
            var decided = AccountingJournalReversalPolicyV1.Reject(before,
                new DecideAccountingJournalReversalV1(proposalId, expectedVersion, reason), checkerId, decidedAtUtc);
            if (rejection is not null && rejection.Status != (int)AccountingFinanceRejectionReversalStatusV1.Proposed)
                throw Refused(AccountingStoreCodes.ConcurrentChange, "Finans reddi ters kayıt önerisine bağlı değil; hiçbir şey kaydedilmedi.");
            await freshAuthorityFence(cancellationToken);
            RequireCompany(companyId);

            ApplyReversalProposal(row, decided);
            Audit(metadata, companyId, ReversalProposalEntityType, proposalId.ToString("D"), "accounting.journal-reversal.rejected.v1",
                "Reject", before.Version, decided.Version, ReversalProposalAudit(before), ReversalProposalAudit(decided),
                "Muhasebe fişi ters kayıt teklifi ilk onaylayan tarafından reddedildi; ters fiş yazılmadı: " + decided.DecisionReason);
            if (rejection is not null)
            {
                var rejectionBefore = rejection.Status;
                rejection.Status = (int)AccountingFinanceRejectionReversalStatusV1.ReversalRejected;
                rejection.UpdatedAtUtc = decidedAtUtc;
                AuditFinanceRejection(new FinanceRejectionActor(AuditActorTypes.User, metadata.ActorId, metadata.PermissionCode,
                        metadata.RoleCodes, metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent, metadata.CorrelationId,
                        metadata.CausationId, metadata.IdempotencyKey), rejection, "Reject", rejectionBefore,
                    "Muhasebe müdürü ters fişi reddetti; Finans reddi çözülmedi, muhasebe yeni bir ters fiş önerebilir.");
            }

            Complete(metadata, companyId, decided);
            await freshAuthorityFence(cancellationToken);
            RequireCompany(companyId);
            await SaveAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return decided;
        }
        catch (Exception exception) when (exception is DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } }
            || IsPeriodTransactionDeadlock(exception))
        {
            await RollbackQuietlyAsync(transaction);
            throw Refused(AccountingStoreCodes.ConcurrentChange, "Ters kayıt teklifi başka bir yazmayla değişti; hiçbir şey kaydedilmedi.");
        }
        catch
        {
            await RollbackQuietlyAsync(transaction);
            throw;
        }
    }
}
