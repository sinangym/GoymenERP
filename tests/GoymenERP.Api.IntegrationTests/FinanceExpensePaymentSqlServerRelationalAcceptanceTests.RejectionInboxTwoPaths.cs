using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S9a/S9b on real SQL Server: one Finance rejection reaching Accounting by two paths becomes one reversal. The dispatcher
/// delivers Finance's real virman counter event; the accountant's S9a-2 proposal for the same rejection is the other path.
/// Whichever comes first, there is one proposal for the rejection and, after another person's approval, exactly one reversal
/// journal; the rejecter and the recorder are refused as approvers (FNS-D237). SENTETIK.
/// </summary>
public sealed partial class FinanceExpensePaymentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Virman_rejection_proposed_by_the_dispatcher_refuses_the_accountants_second_proposal_and_one_approval_posts_one_reversal()
    {
        await using var run = await Run.StartAsync();
        var (period, day) = await InboxOpenBusinessMonthAsync(run);
        var virman = await InboxRecordedVirmanAsync(run, "two-paths-dispatcher");
        var journal = await InboxPostOriginalAsync(run, virman.Id, period, day);
        await InboxRejectTransferAsync(run, virman, "two-paths-dispatcher-reject");
        var counter = await InboxCounterEventAsync(run, virman.Id, FinanceFinancialMovementEventsV1.CashTransferRejectionReversed);
        var reversalOn = await InboxReversalDayAsync(run, virman.Id);

        await InboxDispatcher(run).RunOnceAsync(default);
        var proposal = await run.ScalarAsync<Guid>(
            "SELECT ProposalId FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=@s",
            ("@c", CompanyA), ("@e", counter), ("@s", (int)AccountingFinanceRejectionReversalStatusV1.Proposed));

        // The accountant's path for the same rejection is refused while the dispatcher's proposal stands, also when it races
        // a redelivery of the same event.
        Assert.Equal(AccountingFinanceRejectionCodesV1.NotWaitingForPeriod,
            (await Assert.ThrowsAsync<AccountingStoreException>(() => InboxAccountantProposesAsync(run, counter, period, reversalOn))).Code);
        var raced = await Task.WhenAll(
            InboxAttempt(() => InboxAccountantProposesAsync(run, counter, period, reversalOn)),
            InboxAttempt(() => InboxRedeliverAsync(run, counter)));
        Assert.IsType<AccountingStoreException>(raced[0]);
        await AssertOneProposal(null);

        foreach (var excluded in new[] { InboxRejecter, InboxRecorder })
            Assert.Equal(AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired, (await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(
                () => InboxApproveReversalAsync(run, proposal, excluded))).Code);
        var approved = await InboxApproveReversalAsync(run, proposal, InboxReversalChecker);
        Assert.Equal(AccountingJournalReversalProposalStatusV1.Approved, approved.Status);
        await AssertOneProposal(approved.ReversalJournalId);

        // After the approval neither path adds anything.
        await Assert.ThrowsAsync<AccountingStoreException>(() => InboxAccountantProposesAsync(run, counter, period, reversalOn));
        await InboxRedeliverAsync(run, counter);
        await InboxDispatcher(run).RunOnceAsync(default);
        await AssertOneProposal(approved.ReversalJournalId);

        async Task AssertOneProposal(Guid? reversal)
        {
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals"));
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND SourceJournalId=@j " +
                "AND ProposedByUserId=@x AND AccountingDate=@d", ("@c", CompanyA), ("@p", proposal), ("@j", journal), ("@x", InboxRejecter),
                ("@d", reversalOn.ToDateTime(TimeOnly.MinValue))));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals"));
            Assert.Equal(reversal is null ? 0 : 1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2", ("@c", CompanyA)));
            if (reversal is { } id)
                Assert.Equal(1, await run.ScalarAsync<int>(
                    "SELECT COUNT(*) FROM accounting.Journals j JOIN accounting.JournalReversalProposals p ON p.CompanyId=j.CompanyId " +
                    "AND p.ReversalJournalId=j.Id WHERE j.CompanyId=@c AND j.Id=@r AND j.Kind=2 AND j.LinkedJournalId=@j AND p.Id=@p AND p.Status=2",
                    ("@c", CompanyA), ("@r", id), ("@j", journal), ("@p", proposal)));
        }
    }

    [SqlServerFact]
    public async Task Virman_rejection_waiting_for_a_period_is_proposed_by_the_accountant_once_and_a_redelivery_adds_no_second_proposal_or_reversal()
    {
        // FNS-D235: the original is posted in the previous month (November 2026); the rejection day's month (December 2026) has no period when the event is
        // delivered, so the rejection waits for the accountant, who opens the month and proposes. The dispatcher's retry and
        // a direct redelivery of the same event then find the rejection already proposed.
        await using var run = await Run.StartAsync();
        var previousStart = InboxPreviousMonthStart;
        var previous = await InboxOpenPeriodAsync(run, previousStart, previousStart.AddMonths(1).AddDays(-1));
        var virman = await InboxRecordedVirmanAsync(run, "two-paths-accountant");
        var journal = await InboxPostOriginalAsync(run, virman.Id, previous, previousStart.AddDays(4));
        await InboxRejectTransferAsync(run, virman, "two-paths-accountant-reject");
        var counter = await InboxCounterEventAsync(run, virman.Id, FinanceFinancialMovementEventsV1.CashTransferRejectionReversed);
        var reversalOn = await InboxReversalDayAsync(run, virman.Id);

        await InboxDispatcher(run).RunOnceAsync(default);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=@s AND ProposalId IS NULL",
            ("@c", CompanyA), ("@e", counter), ("@s", (int)AccountingFinanceRejectionReversalStatusV1.WaitingPeriod)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals"));

        var (current, _) = await InboxOpenBusinessMonthAsync(run);
        var view = await InboxAccountantProposesAsync(run, counter, current, reversalOn);
        Assert.Equal("Proposed", view.Status);
        var proposal = view.ProposalId!.Value;

        await InboxRedeliverAsync(run, counter);
        await InboxDispatcher(run).RunOnceAsync(default);
        await AssertOneProposal(null);

        var approved = await InboxApproveReversalAsync(run, proposal, InboxReversalChecker);
        Assert.Equal(AccountingJournalReversalProposalStatusV1.Approved, approved.Status);
        await InboxRedeliverAsync(run, counter);
        await AssertOneProposal(approved.ReversalJournalId);

        async Task AssertOneProposal(Guid? reversal)
        {
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals"));
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=@s AND ProposalId=@p",
                ("@c", CompanyA), ("@e", counter), ("@s", (int)AccountingFinanceRejectionReversalStatusV1.Proposed), ("@p", proposal)));
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND SourceJournalId=@j " +
                "AND ProposedByUserId=@a AND PeriodId=@period", ("@c", CompanyA), ("@p", proposal), ("@j", journal), ("@a", InboxAccountant),
                ("@period", current)));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals"));
            Assert.Equal(reversal is null ? 0 : 1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2 AND LinkedJournalId=@j", ("@c", CompanyA), ("@j", journal)));
            Assert.Equal(reversal is null ? 0 : 1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2", ("@c", CompanyA)));
        }
    }

    /// <summary>Runs one path and keeps its failure (if any) for the assertion.</summary>
    private static Task<Exception?> InboxAttempt(Func<Task> path) => Task.Run(async () =>
    {
        try { await path(); return (Exception?)null; }
        catch (Exception exception) { return exception; }
    });
}
