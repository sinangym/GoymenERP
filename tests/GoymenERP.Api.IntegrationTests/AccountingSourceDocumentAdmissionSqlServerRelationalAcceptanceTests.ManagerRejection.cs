using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// proje item A on real SQL Server: the first approver's rejection of a pending reversal proposal (Finance-linked and
/// general, including a proposal whose period has closed).
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Manager_rejection_of_a_finance_rejection_proposal_writes_no_journal_and_returns_the_rejection_for_a_new_proposal()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var (journal, proposal, eventId) = await FinanceRejectionProposalOnSql(run);
        foreach (var excluded in new[] { FinanceRejecter, FinanceRecorder })
            Assert.Equal(AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired,
                (await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(() => RejectAsManagerOnSql(run, proposal, excluded))).Code);

        var rejected = await RejectAsManagerOnSql(run, proposal, ReversalChecker);

        Assert.Equal((AccountingJournalReversalProposalStatusV1.Rejected, "SENTETIK muhasebe muduru reddi", 2),
            (rejected.Status, rejected.DecisionReason, rejected.Version));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=3 AND Version=2 " +
            "AND DecidedByUserId=@m AND ReversalJournalId IS NULL AND DecisionReason=N'SENTETIK muhasebe muduru reddi'",
            ("@c", CompanyA), ("@p", proposal), ("@m", ReversalChecker)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=5 AND ProposalId=@p",
            ("@c", CompanyA), ("@e", eventId), ("@p", proposal)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2 AND LinkedJournalId=@j", ("@c", CompanyA), ("@j", journal)));
        // One decision: a second rejection or an approval of the same proposal is refused and changes nothing.
        Assert.Equal(AccountingJournalReversalPolicyCodesV1.NotPending, (await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(
            () => RejectAsManagerOnSql(run, proposal, VoucherChecker, expectedVersion: 2))).Code);
        await Assert.ThrowsAsync<AccountingVersionConflictException>(() => RejectAsManagerOnSql(run, proposal, VoucherChecker));

        var again = Guid.NewGuid();
        var day = DateOnly.FromDateTime(await run.ScalarAsync<DateTime>("SELECT AccountingDate FROM accounting.Journals WHERE CompanyId=@c AND Id=@j",
            ("@c", CompanyA), ("@j", journal)));
        var period = await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.Journals WHERE CompanyId=@c AND Id=@j", ("@c", CompanyA), ("@j", journal));
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            var view = await ReversalPosting(scope.ServiceProvider).ProposeFinanceRejectionReversalAsync(eventId,
                new(again, period, day, day, null, "SENTETIK yeniden"), VoucherChecker, _ => Task.CompletedTask,
                VoucherMetadata(VoucherChecker) with { PermissionCode = AccountingJournalReversalPermissionNamesV1.Propose });
            Assert.Equal(("Proposed", again), (view.Status, view.ProposalId!.Value));
        }
    }

    [SqlServerFact]
    public async Task Manager_rejection_refuses_the_proposer_and_still_rejects_a_general_proposal_after_its_period_closed()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        // A general proposal by VoucherChecker; its period is then closed (seeded; close/carry has its own SQL facts).
        var (journal, period, day) = await PostedSourceOnSql(run, 1);
        var general = Guid.NewGuid();
        await ProposeGeneralReversalOnSql(run, general, journal, period, day);
        Assert.Equal(AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired,
            (await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(() => RejectAsManagerOnSql(run, general, VoucherChecker))).Code);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "UPDATE accounting.Periods SET Status=2, ClosedByUserId=@u, ClosedAtUtc=SYSUTCDATETIME(), Version=Version+1, UpdatedAtUtc=SYSUTCDATETIME() " +
            "WHERE CompanyId=@c AND Id=@p; SELECT @@ROWCOUNT;", ("@u", VoucherChecker), ("@c", CompanyA), ("@p", period)));
        var journals = await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c", ("@c", CompanyA));

        var rejected = await RejectAsManagerOnSql(run, general, ReversalChecker);

        Assert.Equal(AccountingJournalReversalProposalStatusV1.Rejected, rejected.Status);
        Assert.Equal(journals, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=3 AND DecidedByUserId=@m",
            ("@c", CompanyA), ("@p", general), ("@m", ReversalChecker)));
    }

    [SqlServerFact]
    public async Task Manager_rejection_of_a_proposal_awaiting_the_general_manager_is_refused_and_changes_nothing()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var (_, proposal, eventId) = await FinanceRejectionProposalOnSql(run);
        Assert.Equal(AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager,
            (await ApproveSourceReversalWithLimit(run, proposal, ReversalChecker, new SyntheticGmLimit(null))).Status);

        var refused = await Assert.ThrowsAsync<AccountingStoreException>(() => RejectAsManagerOnSql(run, proposal, VoucherChecker, expectedVersion: 2));

        Assert.Equal(AccountingJournalReversalStoreCodesV1.AwaitingGeneralManager, refused.Code);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=4 AND Version=2",
            ("@c", CompanyA), ("@p", proposal)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=3",
            ("@c", CompanyA), ("@e", eventId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p AND Status=1",
            ("@c", CompanyA), ("@p", proposal)));
    }

    private static async Task<AccountingJournalReversalProposalV1> RejectAsManagerOnSql(Run run, Guid id, Guid actor, int expectedVersion = 1)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope(); var store = ReversalPosting(scope.ServiceProvider);
        return await store.RejectAsync(id, expectedVersion, "SENTETIK muhasebe muduru reddi", actor, _ => Task.CompletedTask,
            VoucherMetadata(actor) with { PermissionCode = AccountingJournalReversalPermissionNamesV1.Approve });
    }
}
