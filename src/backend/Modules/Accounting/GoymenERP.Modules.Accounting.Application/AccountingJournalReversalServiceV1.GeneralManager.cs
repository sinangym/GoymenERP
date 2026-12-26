namespace GoymenERP.Modules.Accounting.Application;

/// <summary>FNS-D238 (S26b): the General Manager's rejection body; the reason is kept with the decision.</summary>
public sealed record RejectAccountingJournalReversalAsGeneralManagerRequestV1(int ExpectedVersion, string? Reason);

/// <summary>
/// FNS-D238 (S26b): the General Manager step of a journal reversal linked to a Finance rejection. Only a proposal in
/// <see cref="AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager"/> is decided here. The General Manager is a
/// different person from the Finance rejecter and recorder, the proposer and the Accounting Manager who approved first;
/// otherwise the answer is the same maker/checker 403 as the first approval.
/// </summary>
public interface IAccountingJournalReversalGeneralManagerStoreV1
{
    Task<AccountingJournalReversalProposalV1> ApproveAsGeneralManagerAsync(
        Guid proposalId,
        int expectedVersion,
        Guid generalManagerId,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    Task<AccountingJournalReversalProposalV1> RejectAsGeneralManagerAsync(
        Guid proposalId,
        int expectedVersion,
        string reason,
        Guid generalManagerId,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

public interface IAccountingJournalReversalGeneralManagerV1
{
    Task<AccountingApiResult<AccountingJournalReversalProposalViewV1>> ApproveAsGeneralManagerAsync(
        Guid proposalId,
        ApproveAccountingJournalReversalRequestV1? request,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<AccountingApiResult<AccountingJournalReversalProposalViewV1>> RejectAsGeneralManagerAsync(
        Guid proposalId,
        RejectAccountingJournalReversalAsGeneralManagerRequestV1? request,
        string idempotencyKey,
        CancellationToken cancellationToken = default);
}

public sealed partial class AccountingJournalReversalServiceV1 : IAccountingJournalReversalGeneralManagerV1
{
    private IAccountingJournalReversalGeneralManagerStoreV1? GeneralManagerSteps =>
        generalManagerSteps ?? proposals as IAccountingJournalReversalGeneralManagerStoreV1;

    public Task<AccountingApiResult<AccountingJournalReversalProposalViewV1>> ApproveAsGeneralManagerAsync(
        Guid proposalId,
        ApproveAccountingJournalReversalRequestV1? request,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (request is null) return Task.FromResult(Invalid("request"));
        if (proposalId == Guid.Empty) return Task.FromResult(Invalid("proposalId"));
        if (request.ExpectedVersion <= 0) return Task.FromResult(Invalid("expectedVersion"));
        var expectedVersion = request.ExpectedVersion;
        return RunAsync(
            AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove,
            AccountingJournalReversalCommandNamesV1.GeneralManagerApprove,
            idempotencyKey,
            new { proposalId, expectedVersion },
            AccountingApiStatus.Ok,
            async (metadata, actor, boundCompany, boundActorId) =>
            {
                if (GeneralManagerSteps is not { } steps)
                    return new AccountingApiResult<AccountingJournalReversalProposalViewV1>(AccountingApiStatus.Unavailable, null, false, null);
                var stored = await steps.ApproveAsGeneralManagerAsync(proposalId, expectedVersion, actor,
                    token => FenceAsync(AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove,
                        boundCompany, actor, boundActorId, token),
                    metadata, cancellationToken);
                return ApprovalAnswer(View(stored));
            },
            stored => View((AccountingJournalReversalProposalV1)stored),
            cancellationToken, answer: ApprovalAnswer);
    }

    public Task<AccountingApiResult<AccountingJournalReversalProposalViewV1>> RejectAsGeneralManagerAsync(
        Guid proposalId,
        RejectAccountingJournalReversalAsGeneralManagerRequestV1? request,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (request is null) return Task.FromResult(Invalid("request"));
        if (proposalId == Guid.Empty) return Task.FromResult(Invalid("proposalId"));
        if (request.ExpectedVersion <= 0) return Task.FromResult(Invalid("expectedVersion"));
        if (string.IsNullOrWhiteSpace(request.Reason)
            || request.Reason.Trim().Length > AccountingJournalReversalPolicyV1.ReasonMaximumLength)
            return Task.FromResult(Invalid("reason"));
        var expectedVersion = request.ExpectedVersion;
        var reason = request.Reason.Trim();
        return RunAsync(
            AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove,
            AccountingJournalReversalCommandNamesV1.GeneralManagerReject,
            idempotencyKey,
            new { proposalId, expectedVersion, reason },
            AccountingApiStatus.Ok,
            async (metadata, actor, boundCompany, boundActorId) =>
            {
                if (GeneralManagerSteps is not { } steps)
                    return new AccountingApiResult<AccountingJournalReversalProposalViewV1>(AccountingApiStatus.Unavailable, null, false, null);
                var stored = await steps.RejectAsGeneralManagerAsync(proposalId, expectedVersion, reason, actor,
                    token => FenceAsync(AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove,
                        boundCompany, actor, boundActorId, token),
                    metadata, cancellationToken);
                return new AccountingApiResult<AccountingJournalReversalProposalViewV1>(AccountingApiStatus.Ok, View(stored), false, null);
            },
            stored => View((AccountingJournalReversalProposalV1)stored),
            cancellationToken);
    }
}
