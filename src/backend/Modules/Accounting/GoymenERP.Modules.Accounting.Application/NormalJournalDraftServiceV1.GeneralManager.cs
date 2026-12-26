namespace GoymenERP.Modules.Accounting.Application;

/// <summary>S26c: the General Manager's approval body of a normal journal draft.</summary>
public sealed record ApproveNormalJournalDraftAsGeneralManagerRequestV1(long ExpectedVersion);

/// <summary>S26c: the General Manager's rejection body; the reason is kept on the step row.</summary>
public sealed record RejectNormalJournalDraftAsGeneralManagerRequestV1(long ExpectedVersion, string? Reason);

/// <summary>
/// S26c (FNS-D136): the General Manager step of one normal journal draft, written when the Accounting Manager approved a
/// draft whose journal needs the General Manager. <c>PeriodId</c> is the period the manager chose; the General Manager's
/// approval posts into it. <c>Status</c> is <c>Awaiting</c>, <c>Approved</c> or <c>Rejected</c>.
/// </summary>
public sealed record NormalJournalDraftGeneralManagerStepViewV1(
    string Status,
    Guid ManagerApprovedBy,
    DateTimeOffset ManagerApprovedAtUtc,
    Guid PeriodId,
    string? LimitTl,
    long LimitVersion,
    bool JournalIsTurkishLira,
    string TotalDebit,
    Guid? DecidedBy,
    DateTimeOffset? DecidedAtUtc,
    string? DecisionReason);

/// <summary>S26c: the draft after a General Manager decision together with its step.</summary>
public sealed record NormalJournalDraftGeneralManagerDecisionViewV1(
    NormalJournalDraftViewV1 Draft,
    NormalJournalDraftGeneralManagerStepViewV1 GeneralManagerStep);

/// <summary>S26c: the store's answer of a General Manager decision (the draft and its decided step).</summary>
public sealed record NormalJournalDraftGeneralManagerDecisionRecordV1(
    NormalJournalDraftRecordV1 Draft,
    NormalJournalDraftGeneralManagerStepViewV1 GeneralManagerStep);

/// <summary>
/// S26c (FNS-D136): decides a normal journal draft waiting for the General Manager (only a manual draft or the virman journal
/// ever waits; any other draft answers not-awaiting). Approval posts the draft through the same
/// ledger path and delivery key as the one-step approval into the period the Accounting Manager chose; rejection writes no
/// journal and keeps the reason. The General Manager is neither the preparer nor the Accounting Manager who approved first.
/// </summary>
public interface IAccountingNormalJournalDraftGeneralManagerStoreV1
{
    /// <param name="beforePosting">
    /// Runs inside the decision's transaction, after the actor and state checks and before the ledger is read; what it throws leaves
    /// nothing stored.
    /// </param>
    Task<NormalJournalDraftGeneralManagerDecisionRecordV1> ApproveNormalDraftAsGeneralManagerAsync(
        Guid draftId, long expectedVersion, Guid generalManagerId, Func<CancellationToken, Task> freshAuthorityFence,
        Func<NormalJournalDraftRecordV1, CancellationToken, Task> beforePosting, AccountingCommandMetadata metadata, CancellationToken cancellationToken = default);

    Task<NormalJournalDraftGeneralManagerDecisionRecordV1> RejectNormalDraftAsGeneralManagerAsync(
        Guid draftId, long expectedVersion, string reason, Guid generalManagerId, Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata, CancellationToken cancellationToken = default);
}

public sealed partial class NormalJournalDraftServiceV1
{
    /// <summary>The longest General Manager rejection reason (the step column).</summary>
    public const int GeneralManagerReasonMaximumLength = AccountingJournalReversalPolicyV1.ReasonMaximumLength;

    private const string GeneralManagerPermission = AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove;

    public Task<AccountingApiResult<NormalJournalDraftGeneralManagerDecisionViewV1>> ApproveAsGeneralManagerAsync(
        Guid draftId, ApproveNormalJournalDraftAsGeneralManagerRequestV1? request, string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (request is null) return Task.FromResult(InvalidDecision("request"));
        if (draftId == Guid.Empty) return Task.FromResult(InvalidDecision("draftId"));
        if (request.ExpectedVersion <= 0) return Task.FromResult(InvalidDecision("expectedVersion"));
        var expectedVersion = request.ExpectedVersion;
        var stockFence = new ApprovalHold();
        return stockFence.WhileHeldAsync(RunAsync(GeneralManagerPermission, idempotencyKey, NormalJournalCommandNamesV1.GeneralManagerApproveDraft,
            new { draftId, expectedVersion }, AccountingApiStatus.Ok,
            async (metadata, actor) =>
            {
                if (drafts is not IAccountingNormalJournalDraftGeneralManagerStoreV1 steps) return UnavailableDecision();
                // AG-078: the source is read again exactly as at the manager's approval; a changed source posts nothing.
                if (await drafts.FindNormalDraftAsync(draftId, cancellationToken) is { } snapshot
                    && NormalJournalDraftApprovalSourceV1.Applies(snapshot)
                    && await SourceRefusalAsync(snapshot, stockFence, cancellationToken) is { } refusal)
                    return new AccountingApiResult<NormalJournalDraftGeneralManagerDecisionViewV1>(refusal.Status, null, false,
                        refusal.Code, refusal.Field);
                await FenceAsync(GeneralManagerPermission, actor, cancellationToken);
                NormalJournalDraftGeneralManagerDecisionRecordV1 stored;
                try
                {
                    stored = await steps.ApproveNormalDraftAsGeneralManagerAsync(draftId, expectedVersion, actor,
                        token => FenceAsync(GeneralManagerPermission, actor, token),
                        async (draft, token) =>
                        {
                            if (await OpeningRefusalAsync(draft, GeneralManagerPermission, actor, draft.CompanyId, stockFence, token) is { } closed)
                                throw new OpeningRefusedException(closed);
                        }, metadata, cancellationToken);
                }
                catch (OpeningRefusedException refused)
                {
                    return new AccountingApiResult<NormalJournalDraftGeneralManagerDecisionViewV1>(refused.Answer.Status, null, false,
                        refused.Answer.Code) { OpeningRefusal = refused.Answer.OpeningRefusal };
                }

                return new AccountingApiResult<NormalJournalDraftGeneralManagerDecisionViewV1>(AccountingApiStatus.Ok,
                    DecisionView(stored), false, null);
            },
            stored => DecisionView((NormalJournalDraftGeneralManagerDecisionRecordV1)stored), cancellationToken));
    }

    public Task<AccountingApiResult<NormalJournalDraftGeneralManagerDecisionViewV1>> RejectAsGeneralManagerAsync(
        Guid draftId, RejectNormalJournalDraftAsGeneralManagerRequestV1? request, string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (request is null) return Task.FromResult(InvalidDecision("request"));
        if (draftId == Guid.Empty) return Task.FromResult(InvalidDecision("draftId"));
        if (request.ExpectedVersion <= 0) return Task.FromResult(InvalidDecision("expectedVersion"));
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > GeneralManagerReasonMaximumLength)
            return Task.FromResult(InvalidDecision("reason"));
        var expectedVersion = request.ExpectedVersion;
        var reason = request.Reason.Trim();
        return RunAsync(GeneralManagerPermission, idempotencyKey, NormalJournalCommandNamesV1.GeneralManagerRejectDraft,
            new { draftId, expectedVersion, reason }, AccountingApiStatus.Ok,
            async (metadata, actor) =>
            {
                if (drafts is not IAccountingNormalJournalDraftGeneralManagerStoreV1 steps) return UnavailableDecision();
                var stored = await steps.RejectNormalDraftAsGeneralManagerAsync(draftId, expectedVersion, reason, actor,
                    token => FenceAsync(GeneralManagerPermission, actor, token), metadata, cancellationToken);
                return new AccountingApiResult<NormalJournalDraftGeneralManagerDecisionViewV1>(AccountingApiStatus.Ok,
                    DecisionView(stored), false, null);
            },
            stored => DecisionView((NormalJournalDraftGeneralManagerDecisionRecordV1)stored), cancellationToken);
    }

    private static NormalJournalDraftGeneralManagerDecisionViewV1 DecisionView(NormalJournalDraftGeneralManagerDecisionRecordV1 record) =>
        new(View(record.Draft), record.GeneralManagerStep);

    private static AccountingApiResult<NormalJournalDraftGeneralManagerDecisionViewV1> InvalidDecision(string field) =>
        new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid, field);

    private static AccountingApiResult<NormalJournalDraftGeneralManagerDecisionViewV1> UnavailableDecision() =>
        new(AccountingApiStatus.Unavailable, null, false, null);
}
