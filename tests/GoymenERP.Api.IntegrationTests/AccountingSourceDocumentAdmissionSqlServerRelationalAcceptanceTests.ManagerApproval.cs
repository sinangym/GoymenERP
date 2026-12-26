using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// The Accounting Manager's approval of a Finance-rejection reversal proposal on real SQL Server: the
/// proposer is refused (maker/checker), and two concurrent approvals of one proposal give exactly one outcome.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Manager_approval_of_a_finance_rejection_proposal_refuses_its_proposer_and_changes_nothing()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var (first, period, day) = await PostedSourceOnSql(run, 1);
        var (second, _, _) = await PostedSourceOnSql(run, 2);
        var payment = Guid.NewGuid();
        await SeedPostedNormalDraft(run, payment, first, period);
        await SeedPostedNormalDraft(run, payment, second, period);
        var rejection = FinanceRejection(payment, day);
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingReview, await AcceptFinanceRejection(run, rejection));
        // The accountant (VoucherChecker) proposes through S9a-2 and is the proposer.
        var view = await ProposeFinanceRejectionOnSql(run, CompanyA, rejection.EventId, second, period, day);
        var proposal = view.ProposalId!.Value;

        var own = await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(() => ApproveSourceReversal(run, proposal, VoucherChecker));

        Assert.Equal(AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired, own.Code);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=1 AND Version=1 " +
            "AND DecidedByUserId IS NULL AND ReversalJournalId IS NULL AND ProposedByUserId=@m",
            ("@c", CompanyA), ("@p", proposal), ("@m", VoucherChecker)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2", ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=3 AND ProposalId=@p",
            ("@c", CompanyA), ("@e", rejection.EventId), ("@p", proposal)));

        // Another person approves it: one reversal.
        Assert.Equal(AccountingJournalReversalProposalStatusV1.Approved, (await ApproveSourceReversal(run, proposal, ReversalChecker)).Status);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task Two_concurrent_manager_approvals_of_one_finance_rejection_proposal_give_exactly_one_outcome_and_at_most_one_reversal()
    {
        // Below the limit: one approval posts; with no limit: one approval sends it to the General Manager. One database each.
        foreach (var limit in new decimal?[] { 9_999_999_999m, null })
        {
            await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
            var (journal, proposal, _) = await FinanceRejectionProposalOnSql(run);
            var gm = limit is null;
            var outcomes = await Task.WhenAll(Attempt(ReversalChecker), Attempt(VoucherChecker));

            var winners = outcomes.Where(x => x.Proposal is not null).ToArray();
            var winner = Assert.Single(winners).Proposal!;
            Assert.Equal(gm ? AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager : AccountingJournalReversalProposalStatusV1.Approved,
                winner.Status);
            var loser = Assert.Single(outcomes, x => x.Proposal is null).Error!;
            Assert.True(loser is AccountingVersionConflictException
                    || loser is AccountingStoreException { Code: AccountingStoreCodes.ConcurrentChange }
                    || loser is AccountingStoreException { Code: AccountingJournalReversalStoreCodesV1.AwaitingGeneralManager },
                "Unexpected loser: " + loser);

            Assert.Equal(gm ? 0 : 1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2 AND LinkedJournalId=@j", ("@c", CompanyA), ("@j", journal)));
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Version=2 AND Status=@s",
                ("@c", CompanyA), ("@p", proposal), ("@s", gm ? 4 : 2)));
            Assert.Equal(gm ? 1 : 0, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p AND Status=1",
                ("@c", CompanyA), ("@p", proposal)));

            Task<(AccountingJournalReversalProposalV1? Proposal, Exception? Error)> Attempt(Guid actor) => Task.Run(async () =>
            {
                try { return ((AccountingJournalReversalProposalV1?)await ApproveSourceReversalWithLimit(run, proposal, actor, new SyntheticGmLimit(limit)), (Exception?)null); }
                catch (Exception exception) when (exception is AccountingVersionConflictException or AccountingStoreException)
                { return (null, exception); }
            });
        }
    }
}
