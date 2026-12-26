namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// The first approver's (Accounting Manager's) rejection body: the reason is required and kept with the
/// decision, as for the General Manager's rejection.
/// </summary>
public sealed record RejectAccountingJournalReversalRequestV1(int ExpectedVersion, string? Reason);

/// <summary>
/// proje item A: the first approver rejects a <see cref="AccountingJournalReversalProposalStatusV1.Pending"/> journal
/// reversal proposal under the existing approval permission (<see cref="AccountingJournalReversalPermissionNamesV1.Approve"/>;
/// no new name). It writes no journal and reads no period, so a proposal whose period has since closed is still rejectable.
/// The same people are refused as at approval (403 maker/checker): the proposer, for a cancelled invoice's reversal its
/// source actor (KLN-D17), and for a Finance-linked proposal the Finance rejecter and recorder (FNS-D237). A proposal waiting
/// for the General Manager is refused with <see cref="AccountingJournalReversalStoreCodesV1.AwaitingGeneralManager"/>. A
/// linked Finance rejection becomes <see cref="AccountingFinanceRejectionReversalStatusV1.ReversalRejected"/>, so the S9a-2
/// command may open a new proposal (as after a General Manager rejection).
/// </summary>
public interface IAccountingJournalReversalRejectionStoreV1
{
    Task<AccountingJournalReversalProposalV1> RejectAsync(
        Guid proposalId,
        int expectedVersion,
        string reason,
        Guid checkerId,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

public interface IAccountingJournalReversalRejectionV1
{
    Task<AccountingApiResult<AccountingJournalReversalProposalViewV1>> RejectAsync(
        Guid proposalId,
        RejectAccountingJournalReversalRequestV1? request,
        string idempotencyKey,
        CancellationToken cancellationToken = default);
}

public sealed partial class AccountingJournalReversalServiceV1 : IAccountingJournalReversalRejectionV1
{
    // The owner store implements both the proposal store and the General Manager step store; either carries the rejection.
    private IAccountingJournalReversalRejectionStoreV1? RejectionStore =>
        proposals as IAccountingJournalReversalRejectionStoreV1 ?? generalManagerSteps as IAccountingJournalReversalRejectionStoreV1;

    public Task<AccountingApiResult<AccountingJournalReversalProposalViewV1>> RejectAsync(
        Guid proposalId,
        RejectAccountingJournalReversalRequestV1? request,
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
            AccountingJournalReversalPermissionNamesV1.Approve,
            AccountingJournalReversalCommandNamesV1.Reject,
            idempotencyKey,
            new { proposalId, expectedVersion, reason },
            AccountingApiStatus.Ok,
            async (metadata, actor, boundCompany, boundActorId) =>
            {
                if (RejectionStore is not { } store)
                    return new AccountingApiResult<AccountingJournalReversalProposalViewV1>(AccountingApiStatus.Unavailable, null, false, null);
                var stored = await store.RejectAsync(proposalId, expectedVersion, reason, actor,
                    token => FenceAsync(AccountingJournalReversalPermissionNamesV1.Approve, boundCompany, actor, boundActorId, token),
                    metadata, cancellationToken);
                return new AccountingApiResult<AccountingJournalReversalProposalViewV1>(AccountingApiStatus.Ok, View(stored), false, null);
            },
            stored => View((AccountingJournalReversalProposalV1)stored),
            cancellationToken);
    }
}
