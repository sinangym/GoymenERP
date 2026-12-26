using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

namespace GoymenERP.Api.WorkRuntime;

/// <summary>
/// WRK-03 slice 3 (KLN-D124, KLN-D129, KLN-D136): the General Manager decides a journal reversal proposal or a normal journal
/// draft waiting at the General Manager step directly from its Onaylarım row. Composition only: approve and reject call the
/// owner's existing General Manager commands (<c>POST /accounting/journal-reversal-proposals/{id}/general-manager-*</c> and
/// <c>POST /accounting/normal-journal-drafts/{id}/general-manager-*</c>), which keep the permission
/// (<c>accounting.journal.gm-approve</c>, company-wide), expected version, idempotency, maker/checker exclusions, audit and
/// the one journal. The preview shows the owner's General Manager list item of the certified cycle.
/// </summary>
public sealed partial class WorkDecisionHostV1
{
    public const string JournalReversalGeneralManager = AccountingGeneralManagerDecisionBindingV1.JournalReversalKind;
    public const string NormalJournalDraftGeneralManager = AccountingGeneralManagerDecisionBindingV1.NormalJournalDraftKind;

    private static bool IsGeneralManagerJournalKind(string kind) =>
        kind is JournalReversalGeneralManager or NormalJournalDraftGeneralManager;

    /// <summary>Approve carries no reason; reject needs one (trimmed, within the Work bound). Version in the owner's type; no selection.</summary>
    private static bool ValidGeneralManagerJournalRequest(string kind, WorkDecisionRequestV1 request) =>
        (request.Approve ? request.Reason is null
            : !string.IsNullOrWhiteSpace(request.Reason) && request.Reason == request.Reason.Trim()
            && request.Reason.Length <= AccountingJournalReversalPolicyV1.ReasonMaximumLength)
        && (kind == JournalReversalGeneralManager ? JournalReversalVersion(request.ExpectedVersion, out _)
            : NormalJournalVersion(request.ExpectedVersion, out var version) && version < int.MaxValue)
        && request.NormalJournalDraft is null && request.AccountingPeriodReopening is null && request.ManufacturingPlanReapproval is null
        && request.InventoryTransferLoss is null && request.LogisticsPlanExcess is null && request.InventoryTransferOverage is null
        && request.SupplierReturnCostException is null && request.LogisticsCustomerReturn is null && request.ProductPackageStandard is null
        && request.ApprovedSourceCatalogSelection is null && request.PostingAccountMappingSelection is null
        && request.InventoryCostCancellation is null && request.IdentityAccessGrant is null && request.SalesQuoteConversion is null
        && request.SalesPriceFloor is null && request.SalesDiscount is null;

    /// <summary>
    /// The private proof of the two kinds: the scalar record facts and the step digest
    /// (<see cref="AccountingGeneralManagerDecisionBindingV1.StepDigest"/>), with the item exactly as the source formats it.
    /// </summary>
    private static bool ValidGeneralManagerJournalProof(string kind, WorkApprovalDecisionSnapshotV1 snapshot)
    {
        var item = snapshot.Item; var id = item.ItemId;
        if (kind == JournalReversalGeneralManager)
            return snapshot.NormalJournalDraftProof is null && snapshot.JournalReversalProof is { } p
                && p.CompanyId == snapshot.CompanyId && p.ProposalId == id && id != Guid.Empty && p.SourceJournalId != Guid.Empty
                && p.PeriodId != Guid.Empty && p.ProposedBy != Guid.Empty && item.PreparedBy == p.ProposedBy.ToString("D")
                && p.ProposedAtUtc.Offset == TimeSpan.Zero && p.Version > 0
                && snapshot.SourceVersion == p.Version.ToString(CultureInfo.InvariantCulture)
                && (snapshot.Pending ? p.Status == "AwaitingGeneralManager" : p.Status is "Approved" or "Rejected")
                && p.CancellationSourceActorId is null && NormalJournalDigest(p.SourceFactsDigest) && p.PreviewDigest == p.SourceFactsDigest
                && item.Link == AccountingGeneralManagerDecisionBindingV1.JournalReversalLink(id)
                && item.Rules is [{ RuleCode: AccountingGeneralManagerDecisionBindingV1.JournalReversalRule } rule] && Bare(rule)
                && item.References is [{ Role: "journal" } journal, { Role: "period" } period]
                && journal.RecordId == p.SourceJournalId && period.RecordId == p.PeriodId;
        if (kind == NormalJournalDraftGeneralManager)
            return snapshot.JournalReversalProof is null && snapshot.NormalJournalDraftProof is { } d
                && d.CompanyId == snapshot.CompanyId && d.DraftId == id && id != Guid.Empty && d.PreparedBy != Guid.Empty
                && item.PreparedBy == d.PreparedBy.ToString("D") && d.PreparedAtUtc.Offset == TimeSpan.Zero
                && d.Version is > 0 and < int.MaxValue && snapshot.SourceVersion == d.Version.ToString(CultureInfo.InvariantCulture)
                && (snapshot.Pending ? d.Status == "AwaitingGeneralManager" : d.Status is "Approved" or "Rejected")
                && NormalJournalDigest(d.SourceFactsDigest) && d.PreviewDigest == d.SourceFactsDigest
                && item.Link == AccountingGeneralManagerDecisionBindingV1.NormalJournalDraftLink(id)
                && item.Rules is [{ RuleCode: AccountingGeneralManagerDecisionBindingV1.NormalJournalDraftRule } draftRule] && Bare(draftRule)
                && item.References is [{ Role: "source-record", RecordId: { } source }, { Role: "currency" }, { Role: "period" }]
                && source != Guid.Empty;
        return true;
        static bool Bare(WorkApprovalRuleResultV1 rule) =>
            rule.Actual is null && rule.Threshold is null && rule.Deviation is null && rule.Unit is null;
    }

    /// <summary>
    /// The owner's General Manager list item of the certified waiting cycle (amount, source, first approver, CanDecide). A
    /// decided cycle has no waiting item: no human facts (the row is no longer decidable).
    /// </summary>
    private async Task<WorkGeneralManagerJournalDecisionPreviewV1?> GeneralManagerJournalHumanPreviewAsync(string kind,
        WorkApprovalDecisionSnapshotV1 snapshot, string actor, CancellationToken token)
    {
        if (!snapshot.Pending) return null;
        if (generalManagerJournals is null) throw new WorkDecisionException(503);
        AccountingApiResult<AccountingJournalReversalAwaitingGeneralManagerListV1> answer;
        try { answer = await generalManagerJournals.ListAwaitingGeneralManagerAsync(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch { await GeneralManagerJournalFenceAsync(kind, snapshot, actor, token); throw new WorkDecisionException(503); }
        await GeneralManagerJournalFenceAsync(kind, snapshot, actor, token);
        if (answer is null) throw new WorkDecisionException(503);
        if (answer.Status == AccountingApiStatus.Denied && answer.Resource is null) throw new WorkDecisionException(403);
        if (answer.Status != AccountingApiStatus.Ok || answer.IsReplay || answer.Code is not null || answer.Field is not null
            || answer.Resource is not { } list || list.CompanyId != snapshot.CompanyId || list.Items is null
            || list.Items.Where(row => row.ProposalId == snapshot.Item.ItemId).ToArray() is not [var item])
            throw new WorkDecisionException(503);
        Guid preparedBy, sourceDocument;
        if (kind == JournalReversalGeneralManager)
        {
            var p = snapshot.JournalReversalProof!;
            (preparedBy, sourceDocument) = (p.ProposedBy, p.SourceJournalId);
            if (item.Kind is not (AccountingJournalReversalAwaitingGeneralManagerKindsV1.FinanceRejectionReversal
                    or AccountingJournalReversalAwaitingGeneralManagerKindsV1.GeneralReversal)
                || item.Version != p.Version || item.Reason is null
                || (item.Kind == AccountingJournalReversalAwaitingGeneralManagerKindsV1.FinanceRejectionReversal) != item.FinanceRejectionEventId.HasValue
                || item.ManagerApprovedAtUtc.ToUniversalTime() != snapshot.Item.WaitingSinceUtc) throw new WorkDecisionException(503);
        }
        else
        {
            var d = snapshot.NormalJournalDraftProof!;
            (preparedBy, sourceDocument) = (d.PreparedBy, snapshot.Item.References[0].RecordId!.Value);
            if (item.Kind is not (AccountingJournalReversalAwaitingGeneralManagerKindsV1.NormalJournalDraft
                    or AccountingJournalReversalAwaitingGeneralManagerKindsV1.CashTransferJournal)
                || item.Version != d.Version || item.Reason is not null || item.FinanceRejectionEventId is not null
                || item.CurrencyId != snapshot.Item.References[1].RecordId
                || item.ManagerApprovedAtUtc.ToUniversalTime() != snapshot.Item.WaitingSinceUtc) throw new WorkDecisionException(503);
        }
        var digest = kind == JournalReversalGeneralManager ? snapshot.JournalReversalProof!.SourceFactsDigest
            : snapshot.NormalJournalDraftProof!.SourceFactsDigest;
        if (item.ProposedBy != preparedBy || item.ManagerApprovedBy == Guid.Empty || item.ManagerApprovedBy == preparedBy
            || item.CurrencyId == Guid.Empty || string.IsNullOrWhiteSpace(item.TotalDebit)
            || AccountingGeneralManagerDecisionBindingV1.StepDigest(snapshot.CompanyId, item.ProposalId, item.Version, item.ProposedBy,
                item.ManagerApprovedBy, item.ManagerApprovedAtUtc) != digest
            // S9p: only the owner's fixed codes pass; an unknown code is a broken owner answer (fail closed).
            || item.CanDecide != (item.CannotDecideReason is null)
            || item.CannotDecideReason is { } reason && !AccountingJournalReversalDecisionEligibilityV1.ExcludedActorCodes.Contains(reason)
            || item.LockoutReason is not (null or AccountingJournalReversalDecisionEligibilityV1.NoEligibleApprover))
            throw new WorkDecisionException(503);
        // The source refuses an excluded person the owner names by no code (KLN-D17); an item still excluding a caller the owner
        // calls decidable is an inconsistent answer.
        if (snapshot.Item.Excludes(actor) && item.CanDecide) throw new WorkDecisionException(503);
        return new(item.Kind, item.ProposalId, item.Version, item.AccountingDate, item.TransactionDate, item.TotalDebit, item.CurrencyId,
            item.CurrencyCode, item.Reason, sourceDocument, item.ProposedBy, item.ManagerApprovedBy, item.ManagerApprovedAtUtc.ToUniversalTime(),
            item.FinanceRejectionEventId, item.CanDecide, item.CannotDecideReason, item.LockoutReason);
    }

    private async Task GeneralManagerJournalFenceAsync(string kind, WorkApprovalDecisionSnapshotV1 snapshot, string actor,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await RequireDecisionAuthorityAsync(kind, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove, snapshot.CompanyId,
            actor, token);
        token.ThrowIfCancellationRequested();
    }

    private async Task<WorkDecisionResultV1> DecideGeneralManagerJournalAsync(string kind, Guid id, WorkDecisionRequestV1 request,
        string key, WorkApprovalDecisionSnapshotV1 snapshot, string actor, CancellationToken token)
    {
        // A caller the certified item excludes reaches the owner's command only for its coded refusal (422). Before that call the
        // owner's own list must agree (CanDecide false): an owner that calls an excluded caller decidable is inconsistent, and
        // the host answers 503 without asking it to decide (fail closed).
        if (snapshot.Pending && snapshot.Item.Excludes(actor)
            && (await GeneralManagerJournalHumanPreviewAsync(kind, snapshot, actor, token))?.CanDecide != false)
            throw new WorkDecisionException(503);
        return kind == JournalReversalGeneralManager
            ? await DecideJournalReversalGeneralManagerAsync(id, request, key, snapshot, actor, token)
            : await DecideNormalJournalDraftGeneralManagerAsync(id, request, key, snapshot, actor, token);
    }

    /// <summary>
    /// The owner's General Manager approval or rejection of the proposal. The answer must be the actor's decision at the next
    /// version: an approval posts one reversal journal (the S9a close of a corrected Finance rejection is the owner's 409); a
    /// rejection keeps the reason and writes no journal. A replay names the first attempt's correlation.
    /// </summary>
    private async Task<WorkDecisionResultV1> DecideJournalReversalGeneralManagerAsync(Guid id, WorkDecisionRequestV1 request,
        string key, WorkApprovalDecisionSnapshotV1 snapshot, string actor, CancellationToken token)
    {
        if (accountingJournalReversals is null) throw new WorkDecisionException(503);
        var expected = int.Parse(request.ExpectedVersion, CultureInfo.InvariantCulture);
        AccountingApiResult<AccountingJournalReversalProposalViewV1> answer;
        try
        {
            answer = request.Approve
                ? await accountingJournalReversals.ApproveAsGeneralManagerAsync(id, new(expected), key, token)
                : await accountingJournalReversals.RejectAsGeneralManagerAsync(id, new(expected, request.Reason), key, token);
        }
        catch (Exception error) when (error is InvalidOperationException or JsonException) { throw new WorkDecisionException(503); }
        await GeneralManagerJournalFenceAsync(JournalReversalGeneralManager, snapshot, actor, token);
        RequireAccountingPeriodAnswer(answer);
        var p = snapshot.JournalReversalProof!;
        if (answer.Resource is not { } view
            || view.ProposalId != id || view.CompanyId != snapshot.CompanyId || view.SourceJournalId != p.SourceJournalId
            || view.PeriodId != p.PeriodId || view.ProposedBy != p.ProposedBy || view.ProposedAtUtc != p.ProposedAtUtc
            || view.Version != expected + 1
            || !(view.Status == "Approved" && request.Approve && view.DecisionReason is null
                    && view.ReversalJournalId is { } reversal && reversal != Guid.Empty && reversal != view.SourceJournalId
                || view.Status == "Rejected" && view.ReversalJournalId is null && !string.IsNullOrWhiteSpace(view.DecisionReason)
                    && !request.Approve && view.DecisionReason == request.Reason)
            || !Guid.TryParse(actor, out var generalManager) || generalManager == Guid.Empty || generalManager == p.ProposedBy
            // As on the normal draft: the decider is never the certified cycle's first approver (the Accounting Manager whose
            // stored approval the step digest binds; the proposal answer carries no step, so the digest names them).
            || AccountingGeneralManagerDecisionBindingV1.StepDigest(snapshot.CompanyId, id, p.Version, p.ProposedBy, generalManager,
                snapshot.Item.WaitingSinceUtc) == p.SourceFactsDigest
            || view.DecidedBy != generalManager || view.DecidedAtUtc is not { } decided || decided.Offset != TimeSpan.Zero
            || (answer.IsReplay ? string.IsNullOrWhiteSpace(answer.OriginalCorrelationId)
                : answer.OriginalCorrelationId is not null || !snapshot.Pending || snapshot.SourceVersion != request.ExpectedVersion)
            || !snapshot.Pending && (p.Status != view.Status || p.Version != view.Version)) throw new WorkDecisionException(503);
        return new(snapshot.CompanyId, JournalReversalGeneralManager, id, view.Status, answer.IsReplay,
            answer.OriginalCorrelationId ?? correlation.CorrelationId);
    }

    /// <summary>
    /// The owner's General Manager approval or rejection of the draft: an approval posts the draft as its one journal into the
    /// period the Accounting Manager chose; a rejection keeps the reason on the step and writes no journal.
    /// </summary>
    private async Task<WorkDecisionResultV1> DecideNormalJournalDraftGeneralManagerAsync(Guid id, WorkDecisionRequestV1 request,
        string key, WorkApprovalDecisionSnapshotV1 snapshot, string actor, CancellationToken token)
    {
        if (normalJournalDrafts is null) throw new WorkDecisionException(503);
        var expected = long.Parse(request.ExpectedVersion, CultureInfo.InvariantCulture);
        AccountingApiResult<NormalJournalDraftGeneralManagerDecisionViewV1> answer;
        try
        {
            answer = request.Approve
                ? await normalJournalDrafts.ApproveAsGeneralManagerAsync(id, new(expected), key, token)
                : await normalJournalDrafts.RejectAsGeneralManagerAsync(id, new(expected, request.Reason), key, token);
        }
        catch (Exception error) when (error is InvalidOperationException or JsonException) { throw new WorkDecisionException(503); }
        await GeneralManagerJournalFenceAsync(NormalJournalDraftGeneralManager, snapshot, actor, token);
        RequireAccountingPeriodAnswer(answer);
        var d = snapshot.NormalJournalDraftProof!;
        if (answer.Resource is not { Draft: { } view, GeneralManagerStep: { } step }
            || view.DraftId != id || view.CompanyId != snapshot.CompanyId || view.Version != expected + 1
            || view.PreparedByUserId != d.PreparedBy || view.PreparedAtUtc != d.PreparedAtUtc
            || !Guid.TryParse(actor, out var generalManager) || generalManager == Guid.Empty || generalManager == d.PreparedBy
            || step.ManagerApprovedBy == generalManager || step.ManagerApprovedAtUtc.ToUniversalTime() != snapshot.Item.WaitingSinceUtc
            || step.DecidedBy != generalManager || step.DecidedAtUtc is not { } decided || decided.Offset != TimeSpan.Zero
            || !(request.Approve
                ? view.Status == "Approved" && step.Status == "Approved" && step.DecisionReason is null && view.PostedJournalId == id
                    && view.PeriodId == step.PeriodId && view.ApprovedByUserId == generalManager
                : view.Status == "Rejected" && step.Status == "Rejected" && step.DecisionReason == request.Reason
                    && view.PostedJournalId is null)
            || (answer.IsReplay ? string.IsNullOrWhiteSpace(answer.OriginalCorrelationId)
                : answer.OriginalCorrelationId is not null || !snapshot.Pending || snapshot.SourceVersion != request.ExpectedVersion)
            || !snapshot.Pending && (d.Status != view.Status || d.Version != view.Version)) throw new WorkDecisionException(503);
        return new(snapshot.CompanyId, NormalJournalDraftGeneralManager, id, view.Status, answer.IsReplay,
            answer.OriginalCorrelationId ?? correlation.CorrelationId);
    }
}
