namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// IP-27 (Sinan, Issue #1189 comment 7740303026 item 3: "Eksik okuma servisi eklenir ve ekran kendi rotasıyla açılır"):
/// the reopen read of one journal reversal proposal that the M-04 reversal approval screen stands on
/// (<c>GET /api/v1/accounting/journal-reversal-proposals/{proposalId}</c>). It reads under the approval screen's own
/// permission (<see cref="AccountingJournalReversalPermissionNamesV1.Approve"/>), company-wide, in the context company
/// only; no new permission name and no grant. Read-only: no command record, no audit row, no outbox message.
/// </summary>
public interface IAccountingJournalReversalProposalReadV1
{
    Task<AccountingApiResult<AccountingJournalReversalProposalViewV1>> GetAsync(
        Guid proposalId,
        CancellationToken cancellationToken = default);
}

public sealed partial class AccountingJournalReversalServiceV1 : IAccountingJournalReversalProposalReadV1
{
    public async Task<AccountingApiResult<AccountingJournalReversalProposalViewV1>> GetAsync(
        Guid proposalId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (proposalId == Guid.Empty)
        {
            return Invalid("proposalId");
        }

        if (!HasContext() || ActorGuid() is not { } actor)
        {
            return Denied<AccountingJournalReversalProposalViewV1>();
        }

        var company = companyContext.CompanyId;
        var actorId = currentUser.UserId!;
        try
        {
            await FenceAsync(AccountingJournalReversalPermissionNamesV1.Approve, company, actor, actorId, cancellationToken);
            var proposal = await proposals.FindAsync(proposalId, cancellationToken);
            // The final native check follows the last store await: a revocation that completes during the read
            // releases nothing.
            await FenceAsync(AccountingJournalReversalPermissionNamesV1.Approve, company, actor, actorId, cancellationToken);
            return proposal is null || proposal.CompanyId != company || proposal.ProposalId != proposalId
                ? new AccountingApiResult<AccountingJournalReversalProposalViewV1>(AccountingApiStatus.NotFound, null, false, null)
                : new AccountingApiResult<AccountingJournalReversalProposalViewV1>(AccountingApiStatus.Ok, View(proposal), false, null);
        }
        catch (AccountingJournalReversalAuthorityDeniedException)
        {
            return Denied<AccountingJournalReversalProposalViewV1>();
        }
    }
}
