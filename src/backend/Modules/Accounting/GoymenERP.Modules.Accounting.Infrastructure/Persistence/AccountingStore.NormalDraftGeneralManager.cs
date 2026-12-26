using System.Data;
using System.Text.Json;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Posting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// S26c (FNS-D136): the General Manager step of a normal journal draft. Only two kinds of draft take it
/// (<see cref="NormalDraftRequiresGeneralManagerScope"/>): a manual draft a person enters through the public route that no
/// Finance source backs, and the virman journal (the Finance cash-transfer draft). Every other normal draft (Finance source
/// drafts: manual receipt, expense payment, cash exchange book value, credit movement; any other source) keeps the one-step
/// approval and never reads the rule. For a draft in scope, at the Accounting Manager's approval the store asks
/// <see cref="AccountingGeneralManagerRequirementReaderV1"/> for the draft's currency and total debit (S26.1 no limit, S26.2 strictly greater, S26.3 not TRY, through the Settings
/// rule); when the General Manager is required nothing is posted: the draft waits (4) with one step row holding the facts
/// and the period the manager chose. The General Manager then approves (the draft is posted through the same ledger path
/// and delivery key as the one-step approval, into that period) or rejects (no journal; the draft is Rejected (3) and the
/// reason stays on the step). Each decision is one transaction.
/// </summary>
public sealed partial class AccountingStore : IAccountingNormalJournalDraftGeneralManagerStoreV1
{
    private const string NormalDraftGeneralManagerStepEntityType = "Accounting.NormalJournalDraftGeneralManagerStep";

    private async Task<NormalJournalDraftRecordV1?> AwaitNormalDraftGeneralManagerIfRequiredAsync(NormalJournalDraftRow row,
        IReadOnlyList<NormalJournalDraftLineRow> lineRows, Guid periodId, Guid managerId,
        Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata, CancellationToken cancellationToken)
    {
        // Out of scope: the manager approves and posts in one step; the Settings rule is not even read, so a missing limit or an
        // unreadable Settings cannot refuse such a draft.
        if (!NormalDraftRequiresGeneralManagerScope(row)) return null;
        AccountingGeneralManagerRequirementV1 requirement;
        try
        {
            requirement = await GeneralManagerRequirements.EvaluateAsync(row.CompanyId, row.CurrencyId,
                AccountingGeneralManagerApprovalPolicyV1.TotalDebit(lineRows.Where(line => line.Side == (int)PostingSide.Debit)
                    .Select(line => line.Amount)), row.PostingPurpose, NormalDraftGeneralManagerKind(row), cancellationToken);
        }
        catch (AccountingGeneralManagerRuleUnavailableException exception)
        {
            throw Refused(NormalJournalDraftStoreCodesV1.GeneralManagerRuleUnavailable,
                "Genel Müdür onay kuralı cevaplanamadı; hiçbir şey kaydedilmedi.", exception);
        }

        RequireCompany(row.CompanyId);
        // FNS-D264 A2: a draft approved into a closed-then-reopened period always waits for the General Manager.
        requirement = await WithReopenedPeriodAsync(requirement, periodId, cancellationToken);
        if (!requirement.Required) return null;
        // FNS-D264 C: the General Manager step needs the preparer's reason; for the amount limit and the reopened period this
        // is known only now, so a draft without one is refused here (400 reason) and nothing is saved.
        if (row.Reason is null)
            throw Refused(NormalJournalDraftStoreCodesV1.ReasonRequired,
                "Genel Müdür onayı gereken normal fiş taslağında gerekçe zorunludur; hiçbir şey kaydedilmedi.");
        // The General Manager posts into this period later: it must be one of the company's periods now (query filter).
        if (!await dbContext.Periods.AsNoTracking().AnyAsync(period => period.Id == periodId, cancellationToken))
            throw Refused(AccountingStoreCodes.PeriodNotFound, "Bu şirketin seçilen dönemi yok.");

        var before = RestoreNormalDraft(row, lineRows);
        var now = timeProvider.GetUtcNow();
        await freshAuthorityFence(cancellationToken);
        RequireCompany(row.CompanyId);
        var versionBefore = row.Version;
        row.Status = (int)NormalJournalDraftStatusV1.AwaitingGeneralManager;
        row.Version = checked(versionBefore + 1);
        row.UpdatedAtUtc = now;
        var step = new AccountingNormalJournalDraftGeneralManagerStepRow
        {
            CompanyId = row.CompanyId, DraftId = row.Id, ManagerApprovedBy = managerId, ManagerApprovedAtUtc = now,
            PeriodId = periodId, LimitTl = requirement.LimitTl, LimitVersion = requirement.LimitVersion,
            JournalIsTurkishLira = requirement.JournalIsTurkishLira, TotalDebit = requirement.TotalDebit,
            Status = (int)AccountingGeneralManagerStepStatusV1.Awaiting,
        };
        dbContext.NormalJournalDraftGeneralManagerSteps.Add(step);
        var record = RestoreNormalDraft(row, lineRows);
        Audit(metadata, row.CompanyId, NormalDraftEntityType, row.Id.ToString("D"),
            "accounting.normal-journal-draft.awaiting-general-manager.v1", "ApproveAwaitingGeneralManager", versionBefore, row.Version,
            NormalDraftAudit(before), NormalDraftAudit(record),
            requirement.AlwaysReason switch
            {
                AccountingAlwaysGeneralManagerReasonV1.ManualJournalWithoutSupportingDocument =>
                    "Muhasebe müdürü dayanak belgesiz elle fiş taslağını onayladı; tutardan bağımsız Genel Müdür onayı bekleniyor.",
                AccountingAlwaysGeneralManagerReasonV1.ReopenedPeriod =>
                    "Muhasebe müdürü kapanıp yeniden açılan döneme fiş taslağını onayladı; tutardan bağımsız Genel Müdür onayı bekleniyor.",
                AccountingAlwaysGeneralManagerReasonV1.PostingPurpose =>
                    "Muhasebe müdürü fiş taslağını onayladı; bu kayıt amacı tutardan bağımsız her zaman Genel Müdür onayı ister, onay bekleniyor.",
                _ => "Muhasebe müdürü normal fiş taslağını onayladı; şirket limiti veya para birimi nedeniyle Genel Müdür onayı bekleniyor.",
            },
            NormalDraftGeneralManagerStepAudit(step, requirement.AlwaysReason));
        Complete(metadata, row.CompanyId, record);
        await SaveAsync(cancellationToken);
        return record;
    }

    public Task<NormalJournalDraftGeneralManagerDecisionRecordV1> ApproveNormalDraftAsGeneralManagerAsync(Guid draftId,
        long expectedVersion, Guid generalManagerId, Func<CancellationToken, Task> freshAuthorityFence,
        Func<NormalJournalDraftRecordV1, CancellationToken, Task> beforePosting, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(beforePosting);
        return DecideNormalDraftAsGeneralManagerAsync(draftId, expectedVersion, null, generalManagerId, freshAuthorityFence, metadata,
            cancellationToken, beforePosting);
    }

    public Task<NormalJournalDraftGeneralManagerDecisionRecordV1> RejectNormalDraftAsGeneralManagerAsync(Guid draftId,
        long expectedVersion, string reason, Guid generalManagerId, Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return DecideNormalDraftAsGeneralManagerAsync(draftId, expectedVersion, reason.Trim(), generalManagerId, freshAuthorityFence,
            metadata, cancellationToken);
    }

    private async Task<NormalJournalDraftGeneralManagerDecisionRecordV1> DecideNormalDraftAsGeneralManagerAsync(Guid draftId,
        long expectedVersion, string? rejectionReason, Guid generalManagerId, Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata, CancellationToken cancellationToken,
        Func<NormalJournalDraftRecordV1, CancellationToken, Task>? beforePosting = null)
    {
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireMetadata(metadata);
        var companyId = RequireResolvedCompany();
        if (draftId == Guid.Empty || expectedVersion <= 0 || generalManagerId == Guid.Empty)
            throw new ArgumentException("Taslak, sürüm ve Genel Müdür kimliği zorunludur.", nameof(draftId));
        if (!Guid.TryParse(metadata.ActorId, out var auditActor) || auditActor != generalManagerId)
            throw Refused(AccountingStoreCodes.CompanyContextMismatch, "Karar veren kullanıcı komut kaydıyla uyuşmuyor.");
        if (dbContext.ChangeTracker.HasChanges() || dbContext.Database.CurrentTransaction is not null || ownedNormalApproval is not null)
            throw new InvalidOperationException("Genel Müdür kararı başka bir bekleyen yazıyla birleştirilemez.");

        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var row = await dbContext.NormalJournalDrafts.SingleOrDefaultAsync(x => x.Id == draftId, cancellationToken)
                ?? throw Refused(NormalJournalDraftStoreCodesV1.NotFound, "Bu şirketin böyle bir normal fiş taslağı yok.");
            if (row.Version != expectedVersion) throw new AccountingVersionConflictException(expectedVersion, row.Version);
            if (row.Status != (int)NormalJournalDraftStatusV1.AwaitingGeneralManager)
                throw Refused(NormalJournalDraftStoreCodesV1.NotAwaitingGeneralManager, "Normal fiş taslağı Genel Müdür onayı beklemiyor.");
            var step = await dbContext.NormalJournalDraftGeneralManagerSteps.SingleOrDefaultAsync(x => x.DraftId == draftId,
                cancellationToken);
            RequireCompany(companyId);
            if (step is null || step.Status != (int)AccountingGeneralManagerStepStatusV1.Awaiting)
                throw Refused(NormalJournalDraftStoreCodesV1.GeneralManagerRuleUnavailable,
                    "Genel Müdür adımının kayıtları tutarsız; hiçbir şey kaydedilmedi.");
            // FNS-D136: the General Manager is neither the preparer nor the Accounting Manager who approved first; the S9p
            // lockout names the excluded role by a fixed code (excluded_actor:proposer / excluded_actor:first_approver).
            // FNS-D248: the virman's Finance recorder is excluded too (excluded_actor:recorder).
            var recorder = await CashTransferRecorderAsync(dbContext, row, cancellationToken, cashTransferRecorders);
            RequireCompany(companyId);
            if (!recorder.Available)
                throw Refused(NormalJournalDraftStoreCodesV1.GeneralManagerRuleUnavailable,
                    "Virmanı kaydeden kişi okunamadı; hiçbir şey kaydedilmedi.");
            if (AccountingJournalReversalDecisionEligibilityV1.ExcludedAs(generalManagerId,
                    NormalDraftDeciders(row.PreparedByUserId, step.ManagerApprovedBy, recorder)) is { } excludedAs)
                throw new NormalJournalDraftExcludedActorException(excludedAs);

            var lineRows = await dbContext.NormalJournalDraftLines.Where(line => line.DraftId == draftId)
                .OrderBy(line => line.LineNumber).ToListAsync(cancellationToken);
            RequireCompany(companyId);
            var before = RestoreNormalDraft(row, lineRows);
            if (beforePosting is not null)
            {
                // The opening gate: this decision writes the journal, so the facts are judged again here, under the fences.
                await beforePosting(before, cancellationToken);
                RequireCompany(companyId);
            }

            var now = timeProvider.GetUtcNow();
            await freshAuthorityFence(cancellationToken);
            RequireCompany(companyId);
            if (rejectionReason is null)
            {
                PostingOutcome outcome;
                // kural: this decision never completes a missing rate.
                var foreign = ForeignParts(lineRows);
                var posting = InTl(before.Request, foreign);
                try
                {
                    // FNS-D264 A2: the General Manager's decision is the release a reopened period waits for.
                    outcome = await ReleasedByGeneralManagerAsync(() =>
                        ReceiveAsync(posting, step.PeriodId, metadata with { Completion = null }, foreign, cancellationToken));
                }
                catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.JournalIdTaken)
                {
                    throw Refused(NormalJournalDraftStoreCodesV1.PostingConflict, exception.Message, exception);
                }

                if (outcome.Kind != PostingOutcomeKind.Posted || outcome.Journal is null || outcome.Journal.Id != draftId)
                    throw Refused(NormalJournalDraftStoreCodesV1.PostingConflict,
                        "Taslak mevcut defter gerçeklerinden yeni ve tek bir fiş olarak kaydedilemedi.");
                await freshAuthorityFence(cancellationToken);
                RequireCompany(companyId);
                row.Status = (int)NormalJournalDraftStatusV1.Approved;
                row.ApprovedByUserId = generalManagerId;
                row.ApprovedAtUtc = now;
                row.PeriodId = step.PeriodId;
                row.PostedJournalId = outcome.Journal.Id;
            }
            else
            {
                row.Status = (int)NormalJournalDraftStatusV1.Rejected;
            }

            var versionBefore = row.Version;
            row.Version = checked(versionBefore + 1);
            row.UpdatedAtUtc = now;
            var stepBefore = NormalDraftGeneralManagerStepAudit(step);
            step.Status = (int)(rejectionReason is null ? AccountingGeneralManagerStepStatusV1.Approved : AccountingGeneralManagerStepStatusV1.Rejected);
            step.DecidedBy = generalManagerId;
            step.DecidedAtUtc = now;
            step.DecisionReason = rejectionReason;
            // FNS-D236: a Finance rejection that waited for this journal becomes its reversal proposal in this transaction.
            if (rejectionReason is null) await AdvanceWaitingFinanceRejectionsAsync(row, metadata, cancellationToken);
            RequireCompany(companyId);

            var record = RestoreNormalDraft(row, lineRows);
            Audit(metadata, companyId, NormalDraftEntityType, draftId.ToString("D"),
                rejectionReason is null ? "accounting.normal-journal-draft.approved.v1" : "accounting.normal-journal-draft.rejected.v1",
                rejectionReason is null ? "GeneralManagerApprove" : "GeneralManagerReject", versionBefore, row.Version,
                NormalDraftAudit(before), NormalDraftAudit(record), rejectionReason is null
                    ? "Genel Müdür normal fiş taslağını onayladı; fiş mevcut defter yolunda kaydedildi."
                    : "Genel Müdür normal fiş taslağını reddetti; fiş yazılmadı.",
                NormalDraftGeneralManagerStepAudit(step));
            Audit(metadata, companyId, NormalDraftGeneralManagerStepEntityType, draftId.ToString("D"),
                "accounting.normal-journal-draft-general-manager-step.decided.v1", rejectionReason is null ? "Approve" : "Reject",
                (int)AccountingGeneralManagerStepStatusV1.Awaiting, step.Status, stepBefore, NormalDraftGeneralManagerStepAudit(step),
                rejectionReason is null ? "Genel Müdür onayı verildi." : "Genel Müdür onayı verilmedi: " + rejectionReason);
            var decided = new NormalJournalDraftGeneralManagerDecisionRecordV1(record, NormalDraftGeneralManagerStepView(step));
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
            throw Refused(AccountingStoreCodes.ConcurrentChange, "Normal fiş taslağı başka bir yazmayla değişti; hiçbir şey kaydedilmedi.");
        }
        catch (Exception exception) when (beforePosting is not null && IsCommandTimeout(exception))
        {
            await RollbackQuietlyAsync(transaction);
            throw Refused(AccountingStoreCodes.ProviderUnavailable, "Başka bir yazma beklenenden uzun sürdü; hiçbir şey kaydedilmedi.", exception);
        }
        catch
        {
            await RollbackQuietlyAsync(transaction);
            throw;
        }
    }

    /// <summary>
    /// S26c scope of the FNS-D136 General Manager step for normal drafts: the virman journal
    /// (<see cref="FinanceNormalJournalRulePlanV1.CashTransferPurpose"/>) and a manual draft a person entered through the public
    /// route (<see cref="NormalJournalDraftPublicServiceV1.Consumer"/>) whose posting purpose is not a Finance source's. A Finance
    /// source draft prepared through the same public route (manual receipt, expense payment, cash exchange book value, credit
    /// movement) and every draft of another consumer stay out: the manager alone approves and posts them.
    /// </summary>
    internal static bool NormalDraftRequiresGeneralManagerScope(NormalJournalDraftRow row) =>
        string.Equals(row.PostingPurpose, FinanceNormalJournalRulePlanV1.CashTransferPurpose, StringComparison.Ordinal)
        || (string.Equals(row.Consumer, NormalJournalDraftPublicServiceV1.Consumer, StringComparison.Ordinal)
            && !FinanceNormalJournalRulePlanV1.IsFinanceSourcePurpose(row.PostingPurpose));

    /// <summary>
    /// FNS-D264 A4: a manual draft in scope (not the virman journal) without a supporting document (type, number and date, or
    /// an in-app reference) always needs the General Manager; one with a support and the virman journal keep the amount rule.
    /// </summary>
    internal static AccountingGeneralManagerJournalKindV1 NormalDraftGeneralManagerKind(NormalJournalDraftRow row) =>
        !string.Equals(row.PostingPurpose, FinanceNormalJournalRulePlanV1.CashTransferPurpose, StringComparison.Ordinal)
        && NormalDraftSupport(row) is not { IsSupport: true }
            ? AccountingGeneralManagerJournalKindV1.ManualJournalWithoutSupportingDocument
            : AccountingGeneralManagerJournalKindV1.Other;

    /// <summary>
    /// FNS-D264 C: at create, the reason is required for a draft that will always need the General Manager whatever the amount:
    /// a manual draft in scope (not the virman journal, not a Finance source) without a supporting document, or a posting
    /// purpose in <see cref="AccountingAlwaysGeneralManagerPurposesV1.Purposes"/>. The same facts as
    /// <see cref="NormalDraftGeneralManagerKind"/>; the amount limit and the reopened period are checked at approval.
    /// </summary>
    internal static bool NormalDraftReasonRequiredAtCreate(NormalJournalDraftV1 draft)
    {
        var purpose = draft.Request.Source.PostingPurpose;
        return AccountingAlwaysGeneralManagerPurposesV1.Purposes.Contains(purpose)
            || (string.Equals(draft.Request.Consumer, NormalJournalDraftPublicServiceV1.Consumer, StringComparison.Ordinal)
                && !FinanceNormalJournalRulePlanV1.IsFinanceSourcePurpose(purpose)
                && !string.Equals(purpose, FinanceNormalJournalRulePlanV1.CashTransferPurpose, StringComparison.Ordinal)
                && draft.SupportingDocument is not { IsSupport: true });
    }

    internal static NormalJournalDraftGeneralManagerStepViewV1 NormalDraftGeneralManagerStepView(
        AccountingNormalJournalDraftGeneralManagerStepRow step) =>
        new(((AccountingGeneralManagerStepStatusV1)step.Status).ToString(), step.ManagerApprovedBy, step.ManagerApprovedAtUtc,
            step.PeriodId, step.LimitTl is { } limit ? Canonical(limit) : null, step.LimitVersion, step.JournalIsTurkishLira,
            Canonical(step.TotalDebit), step.DecidedBy, step.DecidedAtUtc, step.DecisionReason);

    private static string NormalDraftGeneralManagerStepAudit(AccountingNormalJournalDraftGeneralManagerStepRow step,
        AccountingAlwaysGeneralManagerReasonV1? alwaysReason = null) =>
        alwaysReason is null
            ? JsonSerializer.Serialize(new
            {
                step.DraftId, step.ManagerApprovedBy, step.PeriodId, step.LimitTl, step.LimitVersion, step.JournalIsTurkishLira,
                step.TotalDebit, status = ((AccountingGeneralManagerStepStatusV1)step.Status).ToString(), step.DecidedBy,
                step.DecisionReason, policy = "FNS-D136",
            }, Json)
            : JsonSerializer.Serialize(new
            {
                step.DraftId, step.ManagerApprovedBy, step.PeriodId, step.LimitTl, step.LimitVersion, step.JournalIsTurkishLira,
                step.TotalDebit, status = ((AccountingGeneralManagerStepStatusV1)step.Status).ToString(), step.DecidedBy,
                step.DecisionReason, policy = "FNS-D136", alwaysReason = alwaysReason.Value.ToString(), alwaysPolicy = "FNS-D264",
            }, Json);

    /// <summary>
    /// S26c: the people a normal draft's General Manager decision excludes: its preparer (named <c>proposer</c>) and the
    /// Accounting Manager who approved first. The same shape as a general reversal's (<see cref="GeneralReversalDeciders"/>).
    /// </summary>
    internal static AccountingJournalReversalDecidersV1 NormalDraftDeciders(Guid preparedBy, Guid managerApprovedBy) =>
        GeneralReversalDeciders(preparedBy, managerApprovedBy);
}
