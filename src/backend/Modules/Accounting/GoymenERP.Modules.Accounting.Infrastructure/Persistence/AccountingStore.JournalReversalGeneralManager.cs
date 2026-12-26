using System.Data;
using System.Text.Json;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// FNS-D238 (S26b): the General Manager step of a journal reversal proposal linked to a Finance rejection (a row of
/// <c>accounting.FinanceRejectionReversals</c> whose <c>ProposalId</c> is the proposal); S26c (FNS-D136) applies the same
/// step to every general reversal proposal (no rejection row: no rejection status changes). The Accounting Manager's approval
/// asks <see cref="AccountingGeneralManagerRequirementReaderV1"/> (S26.1–S26.3 through the Settings rule); when the General
/// Manager is required nothing is posted: the proposal waits (status 4) with one step row holding the facts. The General
/// Manager then approves (the reversal is posted through the same reversal path and delivery key as a one-step approval) or
/// rejects (no journal; the proposal is Rejected with its reason and the Finance rejection becomes
/// <see cref="AccountingFinanceRejectionReversalStatusV1.ReversalRejected"/>). Each decision is one transaction: proposal,
/// step, journal, rejection status, audit and the command receipt commit together.
/// </summary>
public sealed partial class AccountingStore : IAccountingJournalReversalGeneralManagerStoreV1
{
    private const string GeneralManagerStepEntityType = "Accounting.JournalReversalGeneralManagerStep";

    private AccountingGeneralManagerRequirementReaderV1? generalManagerRequirements;

    /// <summary>The shared FNS-D136/D238 reader of this store's company (S26c reuses it for the other journal approvals).</summary>
    internal AccountingGeneralManagerRequirementReaderV1 GeneralManagerRequirements =>
        generalManagerRequirements ??= new AccountingGeneralManagerRequirementReaderV1(dbContext, generalManagerLimits,
            generalManagerCurrencies);

    /// <summary>
    /// Called inside the Accounting Manager's approval after the maker/checker checks. Answers null when the General Manager
    /// is not required (the caller then posts as today); otherwise it
    /// moves the proposal to <see cref="AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager"/>, writes the step
    /// and saves.
    /// </summary>
    private async Task<AccountingJournalReversalProposalV1?> AwaitGeneralManagerIfRequiredAsync(
        AccountingJournalReversalProposalRow row, AccountingJournalReversalProposalV1 before, int expectedVersion, Guid managerId,
        Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata, CancellationToken cancellationToken)
    {
        // S26c (FNS-D136): every reversal proposal asks the same rule, linked to a Finance rejection (S26b) or general.
        var linked = await dbContext.FinanceRejectionReversals.AsNoTracking()
            .AnyAsync(x => x.ProposalId == row.Id, cancellationToken);
        await JournalReversalApprovalFenceAsync(cancellationToken);
        // A reversal journal is never reversed (the ledger refuses it with reversal_of_reversal on the posting path below): it
        // does not wait for the General Manager only to be refused at the General Manager's approval.
        if (await dbContext.Journals.AsNoTracking().AnyAsync(x => x.Id == before.SourceJournalId && x.Kind == (int)JournalKind.Reversal,
                cancellationToken))
            return null;
        await JournalReversalApprovalFenceAsync(cancellationToken);
        // FNS-D264 A1: a reversal whose source document was not cancelled (no Finance rejection names it, no cancelled invoice
        // backs its source journal) is a manual reversal and always needs the General Manager; the automatic ones (B) keep
        // the amount and currency rule.
        var kind = linked || await SourceDocumentCancelledAsync(before.SourceJournalId, cancellationToken)
            ? AccountingGeneralManagerJournalKindV1.Other
            : AccountingGeneralManagerJournalKindV1.ManualReversal;
        await JournalReversalApprovalFenceAsync(cancellationToken);
        var requirement = await GeneralManagerRequirementAsync(row.CompanyId, before.SourceJournalId, kind, cancellationToken);
        await JournalReversalApprovalFenceAsync(cancellationToken);
        // FNS-D264 A2: a reversal into a closed-then-reopened period, automatic ones included, always waits for the General Manager.
        requirement = await WithReopenedPeriodAsync(requirement, before.PeriodId, cancellationToken);
        await JournalReversalApprovalFenceAsync(cancellationToken);
        RequireCompany(row.CompanyId);
        if (!requirement.Required) return null;

        var approvedAtUtc = timeProvider.GetUtcNow();
        var awaiting = AccountingJournalReversalPolicyV1.AwaitGeneralManager(before,
            new DecideAccountingJournalReversalV1(row.Id, expectedVersion), managerId, approvedAtUtc);
        await freshAuthorityFence(cancellationToken);
        ApplyReversalProposal(row, awaiting);
        var step = new AccountingJournalReversalGeneralManagerStepRow
        {
            CompanyId = row.CompanyId, ProposalId = row.Id, ManagerApprovedBy = managerId, ManagerApprovedAtUtc = approvedAtUtc,
            LimitTl = requirement.LimitTl, LimitVersion = requirement.LimitVersion,
            JournalIsTurkishLira = requirement.JournalIsTurkishLira, TotalDebit = requirement.TotalDebit,
            Status = (int)AccountingGeneralManagerStepStatusV1.Awaiting,
        };
        dbContext.JournalReversalGeneralManagerSteps.Add(step);
        Audit(metadata, row.CompanyId, ReversalProposalEntityType, row.Id.ToString("D"),
            "accounting.journal-reversal.awaiting-general-manager.v1", "ApproveAwaitingGeneralManager", before.Version, awaiting.Version,
            ReversalProposalAudit(before), ReversalProposalAudit(awaiting),
            (linked, requirement.AlwaysReason) switch
            {
                (_, AccountingAlwaysGeneralManagerReasonV1.ReopenedPeriod) =>
                    "Muhasebe müdürü kapanıp yeniden açılan döneme ters kaydı onayladı; tutardan bağımsız Genel Müdür onayı bekleniyor.",
                (true, _) => "Muhasebe müdürü Finans reddi ters kaydını onayladı; şirket limiti veya para birimi nedeniyle Genel Müdür onayı bekleniyor.",
                (false, AccountingAlwaysGeneralManagerReasonV1.ManualReversal) =>
                    "Muhasebe müdürü elle ters kayıt teklifini onayladı; kaynak belge iptal edilmediği için tutardan bağımsız Genel Müdür onayı bekleniyor.",
                _ => "Muhasebe müdürü ters kayıt teklifini onayladı; şirket limiti veya para birimi nedeniyle Genel Müdür onayı bekleniyor.",
            },
            GeneralManagerStepAudit(step, requirement.AlwaysReason));
        Complete(metadata, row.CompanyId, awaiting);
        await JournalReversalApprovalFenceAsync(cancellationToken);
        await SaveAsync(cancellationToken);
        return awaiting;
    }

    public Task<AccountingJournalReversalProposalV1> ApproveAsGeneralManagerAsync(Guid proposalId, int expectedVersion,
        Guid generalManagerId, Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default) =>
        DecideAsGeneralManagerAsync(proposalId, expectedVersion, null, generalManagerId, freshAuthorityFence, metadata, cancellationToken);

    public Task<AccountingJournalReversalProposalV1> RejectAsGeneralManagerAsync(Guid proposalId, int expectedVersion, string reason,
        Guid generalManagerId, Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return DecideAsGeneralManagerAsync(proposalId, expectedVersion, reason, generalManagerId, freshAuthorityFence, metadata,
            cancellationToken);
    }

    private async Task<AccountingJournalReversalProposalV1> DecideAsGeneralManagerAsync(Guid proposalId, int expectedVersion,
        string? rejectionReason, Guid generalManagerId, Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireMetadata(metadata);
        var companyId = RequireResolvedCompany();
        if (proposalId == Guid.Empty || expectedVersion <= 0 || generalManagerId == Guid.Empty)
            throw new ArgumentException("Teklif, sürüm ve Genel Müdür kimliği zorunludur.", nameof(proposalId));
        if (!Guid.TryParse(metadata.ActorId, out var auditActor) || auditActor != generalManagerId)
            throw Refused(AccountingStoreCodes.CompanyContextMismatch, "Karar veren kullanıcı komut kaydıyla uyuşmuyor.");
        if (dbContext.ChangeTracker.HasChanges() || dbContext.Database.CurrentTransaction is not null || ownedNormalApproval is not null)
            throw new InvalidOperationException("Genel Müdür kararı başka bir bekleyen yazıyla birleştirilemez.");

        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var row = await dbContext.JournalReversalProposals.SingleOrDefaultAsync(x => x.Id == proposalId, cancellationToken)
                ?? throw Refused(AccountingJournalReversalStoreCodesV1.NotFound, "Bu şirketin böyle bir ters kayıt teklifi yok.");
            if (row.Version != expectedVersion) throw new AccountingVersionConflictException(expectedVersion, row.Version);
            var before = RestoreReversalProposal(row);
            var step = await dbContext.JournalReversalGeneralManagerSteps.SingleOrDefaultAsync(x => x.ProposalId == proposalId,
                cancellationToken);
            var rejection = await dbContext.FinanceRejectionReversals.SingleOrDefaultAsync(x => x.ProposalId == proposalId,
                cancellationToken);
            RequireCompany(companyId);

            var decidedAtUtc = timeProvider.GetUtcNow();
            var request = new DecideAccountingJournalReversalV1(proposalId, expectedVersion, rejectionReason);
            var reversalJournalId = Guid.NewGuid();
            // The policy refuses first what is not waiting for the General Manager (409) and the proposer (403).
            // S9p lockout: an excluded General Manager (the proposer included) gets the coded refusal, after the 409s. S26c: a
            // general reversal (no Finance rejection names the proposal) excludes the proposer and the first approver.
            var excludedAs = step is null ? null : AccountingJournalReversalDecisionEligibilityV1.ExcludedAs(generalManagerId,
                rejection is null
                    ? GeneralReversalDeciders(before.ProposedBy, step.ManagerApprovedBy)
                    : FinanceRejectionDeciders(rejection, before.ProposedBy, step.ManagerApprovedBy));
            AccountingJournalReversalProposalV1 decided;
            try
            {
                decided = rejectionReason is null
                    ? AccountingJournalReversalPolicyV1.ApproveAsGeneralManager(before, request, generalManagerId, reversalJournalId, decidedAtUtc)
                    : AccountingJournalReversalPolicyV1.RejectAsGeneralManager(before, request, generalManagerId, decidedAtUtc);
            }
            catch (AccountingJournalReversalPolicyExceptionV1 refusal) when (
                refusal.Code == AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired && excludedAs is not null)
            {
                throw ExcludedActorRefusal(excludedAs);
            }
            // S26c: a general reversal has no rejection row; a linked one must still be Proposed.
            if (step is null || step.Status != (int)AccountingGeneralManagerStepStatusV1.Awaiting
                || rejection is not null && rejection.Status != (int)AccountingFinanceRejectionReversalStatusV1.Proposed)
                throw Refused(AccountingJournalReversalStoreCodesV1.GeneralManagerRuleUnavailable,
                    "Genel Müdür adımının kayıtları tutarsız; hiçbir şey kaydedilmedi.");
            // FNS-D237/D238/S26c: the General Manager is none of the proposer, the first approver and, for a Finance-linked
            // proposal, the Finance rejecter and recorder (and the S9p actors): coded refusal.
            if (excludedAs is not null) throw ExcludedActorRefusal(excludedAs);
            // FNS-D249: the receivable of a rejected expense may have closed the voucher since the manager's approval.
            if (rejectionReason is null) await RefuseClosedByReceivableAsync(companyId, before.SourceJournalId, cancellationToken);
            // KLN-D17 (as at the manager's approval): the cancelled invoice's source actor never decides; code-less as there.
            if (!AccountingGeneralManagerApprovalPolicyV1.MayDecide(generalManagerId,
                    await CancelledInvoiceSourceActorsAsync(before.SourceJournalId, cancellationToken)))
                throw new AccountingJournalReversalPolicyExceptionV1(AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired, "checkerId");
            // S9a/S26b approval-time re-check: a correction linked to the source journal since the manager's approval closes
            // the proposal instead of posting it; the rejection returns to review. A General Manager rejection writes no
            // journal and keeps its own outcome.
            if (rejectionReason is null && await CloseIfFinanceRejectionCorrectedAsync(row, before, expectedVersion, generalManagerId,
                    rejection, step, freshAuthorityFence, metadata, cancellationToken) is { } closed)
            {
                await transaction.CommitAsync(cancellationToken);
                return closed;
            }

            await freshAuthorityFence(cancellationToken);
            RequireCompany(companyId);
            var stepBefore = GeneralManagerStepAudit(step);
            if (rejectionReason is null)
            {
                // FNS-D264 A2: the General Manager's decision is the release a reopened period waits for.
                var outcome = await ReleasedByGeneralManagerAsync(() => PrepareReversalAsync(ReversalApprovalConsumer,
                    proposalId.ToString("D"), before.SourceJournalId, reversalJournalId,
                    new PostingDates(before.TransactionDate, before.AccountingDate, before.ValueDate, decidedAtUtc),
                    before.PeriodId, metadata, cancellationToken));
                if (outcome.Kind != PostingOutcomeKind.Posted || outcome.Journal?.Id != reversalJournalId)
                    throw Refused(AccountingJournalReversalStoreCodesV1.PostingConflict,
                        "Ters kayıt teklifi yeni ve tek bir ters fiş üretmedi.");
                await freshAuthorityFence(cancellationToken);
                RequireCompany(companyId);
            }

            ApplyReversalProposal(row, decided);
            step.Status = (int)(rejectionReason is null ? AccountingGeneralManagerStepStatusV1.Approved : AccountingGeneralManagerStepStatusV1.Rejected);
            step.DecidedBy = generalManagerId;
            step.DecidedAtUtc = decidedAtUtc;
            step.DecisionReason = decided.DecisionReason;
            Audit(metadata, companyId, ReversalProposalEntityType, proposalId.ToString("D"),
                rejectionReason is null ? "accounting.journal-reversal.approved.v1" : "accounting.journal-reversal.rejected.v1",
                rejectionReason is null ? "GeneralManagerApprove" : "GeneralManagerReject", before.Version, decided.Version,
                ReversalProposalAudit(before), ReversalProposalAudit(decided), (rejectionReason is null, rejection is null) switch
                {
                    (true, false) => "Genel Müdür Finans reddi ters kaydını onayladı; ters fiş kesinleşti.",
                    (false, false) => "Genel Müdür Finans reddi ters kaydını reddetti; ters fiş yazılmadı.",
                    (true, true) => "Genel Müdür ters kayıt teklifini onayladı; ters fiş kesinleşti.",
                    (false, true) => "Genel Müdür ters kayıt teklifini reddetti; ters fiş yazılmadı.",
                },
                GeneralManagerStepAudit(step));
            Audit(metadata, companyId, GeneralManagerStepEntityType, proposalId.ToString("D"),
                "accounting.journal-reversal-general-manager-step.decided.v1", rejectionReason is null ? "Approve" : "Reject",
                (int)AccountingGeneralManagerStepStatusV1.Awaiting, step.Status, stepBefore, GeneralManagerStepAudit(step),
                rejectionReason is null ? "Genel Müdür onayı verildi." : "Genel Müdür onayı verilmedi: " + decided.DecisionReason);
            if (rejectionReason is not null && rejection is not null)
            {
                var rejectionBefore = rejection.Status;
                rejection.Status = (int)AccountingFinanceRejectionReversalStatusV1.ReversalRejected;
                rejection.UpdatedAtUtc = decidedAtUtc;
                AuditFinanceRejection(new FinanceRejectionActor(AuditActorTypes.User, metadata.ActorId, metadata.PermissionCode,
                        metadata.RoleCodes, metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent, metadata.CorrelationId,
                        metadata.CausationId, metadata.IdempotencyKey), rejection, "GeneralManagerReject", rejectionBefore,
                    "Genel Müdür ters fişi reddetti; Finans reddi çözülmedi, muhasebe yeni bir ters fiş önerebilir.");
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

    /// <summary>KLN-D17: the source actor of the cancelled invoice whose voucher is the journal (same predicate as the approval).</summary>
    private async Task<Guid[]> CancelledInvoiceSourceActorsAsync(Guid journalId, CancellationToken cancellationToken) =>
        [.. await dbContext.SourceDocumentVoucherDrafts.AsNoTracking()
            .Where(voucher => voucher.Status == 2 && voucher.JournalId == journalId
                && dbContext.SourceInvoiceCancellations.Any(cancellation => cancellation.SourceDocumentId == voucher.SourceDocumentId
                    && cancellation.InvoiceId == voucher.InvoiceId && cancellation.FinalizedVersion == voucher.FinalizedVersion))
            .Select(voucher => voucher.SourceActorId).Distinct().ToListAsync(cancellationToken)];

    /// <summary>
    /// S26c: the people a general (not Finance-linked) reversal's General Manager decision excludes: the proposer and the first
    /// approver. No Finance role applies (an empty id never matches an actor).
    /// </summary>
    internal static AccountingJournalReversalDecidersV1 GeneralReversalDeciders(Guid proposedBy, Guid? firstApprover) =>
        new(proposedBy, firstApprover, Guid.Empty, Guid.Empty, null, null, null, null, null);

    /// <summary>
    /// FNS-D264 B: whether the reversed journal belongs to a source document that was officially cancelled: the posted source
    /// voucher of a cancelled invoice (the KLN-D17 predicate) or a Sales invoice line COGS journal of the cancelled invoice's
    /// finalized version. Anything else is a manual reversal (the fail-safe direction: it waits for the General Manager).
    /// </summary>
    private async Task<bool> SourceDocumentCancelledAsync(Guid journalId, CancellationToken cancellationToken)
    {
        if (await dbContext.SourceDocumentVoucherDrafts.AsNoTracking().AnyAsync(voucher => voucher.Status == 2
                && voucher.JournalId == journalId
                && dbContext.SourceInvoiceCancellations.Any(cancellation => cancellation.SourceDocumentId == voucher.SourceDocumentId
                    && cancellation.InvoiceId == voucher.InvoiceId && cancellation.FinalizedVersion == voucher.FinalizedVersion),
                cancellationToken))
            return true;
        var journal = await dbContext.Journals.AsNoTracking().Where(x => x.Id == journalId)
            .Select(x => new { x.SourceId, x.PostingPurpose }).SingleOrDefaultAsync(cancellationToken);
        if (journal is null || !journal.PostingPurpose.StartsWith(InvoiceLineCogsPostingTraceV1.Purpose + ":", StringComparison.Ordinal))
            return false;
        var versions = await dbContext.SourceInvoiceCancellations.AsNoTracking()
            .Where(x => x.InvoiceId == journal.SourceId && x.DocumentKind == AccountingSourceDocumentKindsV1.SalesInvoice)
            .Select(x => x.FinalizedVersion).ToListAsync(cancellationToken);
        return versions.Any(version => journal.PostingPurpose.EndsWith(
            ":" + version.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
    }

    private async Task<AccountingGeneralManagerRequirementV1> GeneralManagerRequirementAsync(Guid companyId, Guid journalId,
        AccountingGeneralManagerJournalKindV1 kind, CancellationToken cancellationToken)
    {
        try
        {
            return await GeneralManagerRequirements.EvaluateJournalAsync(companyId, journalId, kind, cancellationToken);
        }
        catch (AccountingGeneralManagerRuleUnavailableException exception)
        {
            throw Refused(AccountingJournalReversalStoreCodesV1.GeneralManagerRuleUnavailable,
                "Genel Müdür onay kuralı cevaplanamadı; hiçbir şey kaydedilmedi.", exception);
        }
    }

    private static string GeneralManagerStepAudit(AccountingJournalReversalGeneralManagerStepRow step,
        AccountingAlwaysGeneralManagerReasonV1? alwaysReason = null) =>
        alwaysReason is null
            ? JsonSerializer.Serialize(new
            {
                step.ProposalId, step.ManagerApprovedBy, step.LimitTl, step.LimitVersion, step.JournalIsTurkishLira, step.TotalDebit,
                status = ((AccountingGeneralManagerStepStatusV1)step.Status).ToString(), step.DecidedBy, step.DecisionReason,
                policy = "FNS-D238",
            }, Json)
            : JsonSerializer.Serialize(new
            {
                step.ProposalId, step.ManagerApprovedBy, step.LimitTl, step.LimitVersion, step.JournalIsTurkishLira, step.TotalDebit,
                status = ((AccountingGeneralManagerStepStatusV1)step.Status).ToString(), step.DecidedBy, step.DecisionReason,
                policy = "FNS-D238", alwaysReason = alwaysReason.Value.ToString(), alwaysPolicy = "FNS-D264",
            }, Json);
}
