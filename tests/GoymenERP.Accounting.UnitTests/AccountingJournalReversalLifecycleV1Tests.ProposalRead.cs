using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// IP-27 (Issue #1189 7740303026 item 3): the reopen read of one reversal proposal under the approval screen's own
/// approve permission. It writes nothing and answers only the context company's proposal.
/// </summary>
public sealed partial class AccountingJournalReversalLifecycleV1Tests
{
    [Fact]
    public async Task Proposal_read_returns_the_pending_proposal_under_the_approve_permission_and_writes_nothing()
    {
        var store = new MemoryStore(Pending());
        var service = Service(store, Checker, new FixedAuthority(Granted()));

        var result = await service.GetAsync(Proposal);

        Assert.Equal(AccountingApiStatus.Ok, result.Status);
        Assert.False(result.IsReplay);
        Assert.Equal(Proposal, result.Resource!.ProposalId);
        Assert.Equal(Company, result.Resource.CompanyId);
        Assert.Equal("Pending", result.Resource.Status);
        Assert.Null(result.Resource.DecidedBy);
        Assert.Null(result.Resource.ReversalJournalId);
        Assert.Equal(0, store.ProposalsWritten);
        Assert.Equal(0, store.ReversalsWritten);
        Assert.Equal(0, store.CommandsRecorded);
    }

    [Fact]
    public async Task Proposal_read_without_the_approve_permission_or_revoked_at_the_final_fence_is_denied()
    {
        var store = new MemoryStore(Pending());

        var denied = await Service(store, Checker, new FixedAuthority(PermissionScope.Denied)).GetAsync(Proposal);
        var revoked = await Service(store, Checker, new SequencedAuthority(Granted(), PermissionScope.Denied)).GetAsync(Proposal);

        Assert.Equal(AccountingApiStatus.Denied, denied.Status);
        Assert.Null(denied.Resource);
        Assert.Equal(AccountingApiStatus.Denied, revoked.Status);
        Assert.Null(revoked.Resource);
        Assert.Equal(0, store.CommandsRecorded);
    }

    [Fact]
    public async Task Proposal_read_of_a_missing_or_foreign_company_proposal_is_not_found_and_an_empty_id_is_invalid()
    {
        var missing = await Service(new MemoryStore(), Checker, new FixedAuthority(Granted())).GetAsync(Proposal);
        var foreign = AccountingJournalReversalPolicyV1.Propose(
            Guid.Parse("a1000000-0000-4000-8000-0000000000ff"), Maker, Request(), Now);
        var other = await Service(new MemoryStore(foreign), Checker, new FixedAuthority(Granted())).GetAsync(Proposal);
        var empty = await Service(new MemoryStore(Pending()), Checker, new FixedAuthority(Granted())).GetAsync(Guid.Empty);

        Assert.Equal(AccountingApiStatus.NotFound, missing.Status);
        Assert.Null(missing.Resource);
        Assert.Equal(AccountingApiStatus.NotFound, other.Status);
        Assert.Null(other.Resource);
        Assert.Equal(AccountingApiStatus.Invalid, empty.Status);
        Assert.Equal("proposalId", empty.Field);
    }
}
