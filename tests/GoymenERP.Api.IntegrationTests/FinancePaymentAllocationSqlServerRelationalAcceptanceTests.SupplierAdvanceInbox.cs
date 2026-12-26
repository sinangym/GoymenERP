using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-043 Onaylarım source over real SQL (SENTETIK data only): the offset proposed by an invoice admission is listed for the
/// approve name with the admission's actor as maker and the advance's preparer as an excluded decider, links to the supplier
/// advances screen, and leaves the list (screen and follow-up) once it is approved; the follow-up answers the stored decision.
/// </summary>
public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task AG043_the_onaylarim_source_lists_a_pending_offset_with_maker_and_excluded_preparer_and_drops_it_once_approved()
    {
        await using var run = await Run.StartAsync();
        var advance = await LinkedAdvanceAsync(run, "200000.00", "ag043-inbox");
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder], "500000.00");
        var proposal = await ProposalAsync(run, advance, invoice.Installments[0].OpenItemId);

        var (screen, followUp) = await run.SupplierAdvanceInboxAsync();
        var item = Assert.Single(screen.Items!);
        Assert.Equal((proposal, "/finans/tedarikci-avanslari", Actor), (item.ItemId, item.Link, item.PreparedBy));
        Assert.Equal(["SENTETIK-preparer"], item.ExcludedDeciders);
        Assert.True(item.Excludes(Actor) && item.Excludes("SENTETIK-preparer") && !item.Excludes(Accountant));
        Assert.Equal([proposal], followUp.Items!.Select(entry => entry.ItemId));
        Assert.Equal(WorkInboxDecisionAnswerV1.StillPending(),
            await run.SupplierAdvanceDecisionAsync(proposal, item.WaitingSinceUtc));

        Assert.Equal((CommandOutcome.Succeeded, (string?)null),
            await DecideAsync(run, Accountant, proposal, "ag043-inbox-approve", "1", approve: true));
        (screen, followUp) = await run.SupplierAdvanceInboxAsync();
        Assert.Empty(screen.Items!);
        Assert.Empty(followUp.Items!);
        var decided = await run.SupplierAdvanceDecisionAsync(proposal, item.WaitingSinceUtc);
        Assert.Equal((WorkInboxDecisionOutcomeV1.Decided, WorkInboxDecisionsV1.Approved), (decided.Outcome, decided.Decision));
    }

    private sealed partial class Run
    {
        private FinanceSupplierAdvanceOffsetWorkInboxSourceV1 SupplierAdvanceSource(FinanceDbContext db, CompanyContext company) =>
            new(db, new FinanceWorkInboxFence(company, new FixedCurrentUser(Accountant, CompanyA), new ApproveOnlyAuthority()));

        public async Task<(WorkInboxSourceResultV1 Screen, WorkInboxSourceResultV1 FollowUp)> SupplierAdvanceInboxAsync()
        {
            var (company, _) = Scope(CompanyA);
            await using var db = Context(CompanyA, null);
            var source = SupplierAdvanceSource(db, company);
            var screen = await source.ListPendingAsync(new WorkInboxSourceContextV1(CompanyA, Accountant, "SENTETIK-inbox", null), 10,
                CancellationToken.None);
            var followUp = await source.ListPendingForFollowUpAsync(CompanyA, 10, CancellationToken.None);
            Assert.Equal((NativeApprovalQueueOutcomeV1.Found, NativeApprovalQueueOutcomeV1.Found), (screen.Outcome, followUp.Outcome));
            return (screen, followUp);
        }

        public async Task<WorkInboxDecisionAnswerV1> SupplierAdvanceDecisionAsync(Guid proposal, DateTimeOffset since)
        {
            var (company, _) = Scope(CompanyA);
            await using var db = Context(CompanyA, null);
            return await SupplierAdvanceSource(db, company).ReadDecisionAsync(CompanyA, proposal, since, CancellationToken.None);
        }
    }

    /// <summary>SENTETIK fresh authority: the offset approve name, company-wide (not a grant).</summary>
    private sealed class ApproveOnlyAuthority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) => Task.FromResult(permission == FinanceSupplierAdvancePermissionsV1.ApproveOffset
            ? new PermissionScope(true, true, new HashSet<string>(["SENTETIK-FINANCE"], StringComparer.Ordinal), new HashSet<Guid>(),
                new HashSet<Guid>(), new HashSet<Guid>())
            : PermissionScope.Denied);
    }
}
