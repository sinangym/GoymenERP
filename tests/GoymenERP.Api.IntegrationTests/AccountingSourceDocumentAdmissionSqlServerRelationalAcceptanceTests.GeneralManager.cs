using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S26b / FNS-D238 on real SQL Server: the Accounting Manager's approval of a Finance-rejection reversal without a recorded
/// limit waits for the General Manager (status 4, one step row, no journal); the General Manager posts one mirrored
/// reversal or rejects (no journal, Finance rejection 5, a new proposal may follow); the checks hold and the forward-fix
/// Down guard (THROW 52628) refuses while any General Manager fact exists.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private static readonly Guid GeneralManagerActor = Guid.Parse("e0420000-0000-4000-8000-0000000000f9");

    [SqlServerFact]
    public async Task General_manager_step_Down_passes_on_empty_refuses_while_a_step_exists_and_the_general_manager_posts_one_reversal()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var guard = Assert.IsType<SqlOperation>(
            new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddJournalReversalGeneralManagerStep().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        var (journal, proposal, _) = await FinanceRejectionProposalOnSql(run);
        var waiting = await ApproveSourceReversalWithLimit(run, proposal, ReversalChecker, new SyntheticGmLimit(null));
        Assert.Equal((AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager, 2), (waiting.Status, waiting.Version));
        var debit = await run.ScalarAsync<decimal>("SELECT SUM(Debit) FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j",
            ("@c", CompanyA), ("@j", journal));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p AND Status=1 " +
            "AND ManagerApprovedBy=@m AND LimitTl IS NULL AND LimitVersion=0 AND JournalIsTurkishLira=1 AND TotalDebit=@d",
            ("@c", CompanyA), ("@p", proposal), ("@m", ReversalChecker), ("@d", debit)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c", ("@c", CompanyA)));

        var kept = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52628, kept.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c",
            ("@c", CompanyA)));

        // The database refuses a General Manager decision by the first approver.
        var self = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE accounting.JournalReversalGeneralManagerSteps SET Status=2, DecidedBy=ManagerApprovedBy, DecidedAtUtc=SYSUTCDATETIME() " +
            "WHERE CompanyId='" + CompanyA.ToString("D") + "'"));
        Assert.Equal(547, self.Number);

        foreach (var excluded in new[] { FinanceRejecter, FinanceRecorder, ReversalChecker })
        {
            var refused = await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(() =>
                DecideAsGeneralManagerOnSql(run, proposal, excluded, null));
            Assert.Equal(AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired, refused.Code);
        }

        var approved = await DecideAsGeneralManagerOnSql(run, proposal, GeneralManagerActor, null);
        Assert.Equal((AccountingJournalReversalProposalStatusV1.Approved, GeneralManagerActor, 3),
            (approved.Status, approved.DecidedBy!.Value, approved.Version));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2 AND LinkedJournalId=@j AND Id=@r",
            ("@c", CompanyA), ("@j", journal), ("@r", approved.ReversalJournalId!.Value)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalLines a JOIN accounting.JournalLines b ON a.CompanyId=b.CompanyId AND a.LineNumber=b.LineNumber WHERE a.CompanyId=@c AND a.JournalId=@s AND b.JournalId=@r AND (a.AccountId<>b.AccountId OR a.Debit<>b.Credit OR a.Credit<>b.Debit)",
            ("@c", CompanyA), ("@s", journal), ("@r", approved.ReversalJournalId.Value)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p AND Status=2 AND DecidedBy=@g",
            ("@c", CompanyA), ("@p", proposal), ("@g", GeneralManagerActor)));
        var late = await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(() =>
            DecideAsGeneralManagerOnSql(run, proposal, Guid.NewGuid(), null, expectedVersion: 3));
        Assert.Equal(AccountingJournalReversalPolicyCodesV1.NotAwaitingGeneralManager, late.Code);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(52628, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
    }

    [SqlServerFact]
    public async Task General_manager_rejection_writes_no_journal_keeps_the_finance_rejection_unresolved_and_a_new_proposal_follows()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var (journal, proposal, eventId) = await FinanceRejectionProposalOnSql(run);
        var limit = await run.ScalarAsync<decimal>("SELECT SUM(Debit) FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j",
            ("@c", CompanyA), ("@j", journal)) - 0.01m;
        Assert.Equal(AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager,
            (await ApproveSourceReversalWithLimit(run, proposal, ReversalChecker, new SyntheticGmLimit(limit))).Status);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p AND LimitTl=@l AND LimitVersion=1",
            ("@c", CompanyA), ("@p", proposal), ("@l", limit)));

        var rejected = await DecideAsGeneralManagerOnSql(run, proposal, GeneralManagerActor, "SENTETIK GM reddi");
        Assert.Equal((AccountingJournalReversalProposalStatusV1.Rejected, "SENTETIK GM reddi"), (rejected.Status, rejected.DecisionReason));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=5 AND ProposalId=@p",
            ("@c", CompanyA), ("@e", eventId), ("@p", proposal)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=3 AND DecidedByUserId=@g AND ReversalJournalId IS NULL",
            ("@c", CompanyA), ("@p", proposal), ("@g", GeneralManagerActor)));
        var guard = Assert.IsType<SqlOperation>(
            new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddJournalReversalGeneralManagerStep().DownOperations[0]).Sql;
        Assert.Equal(52628, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        // Status 5 never loses its proposal.
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE accounting.FinanceRejectionReversals SET ProposalId=NULL WHERE CompanyId='" + CompanyA.ToString("D") + "'"))).Number);

        var again = Guid.NewGuid();
        var day = await run.ScalarAsync<DateTime>("SELECT AccountingDate FROM accounting.Journals WHERE CompanyId=@c AND Id=@j",
            ("@c", CompanyA), ("@j", journal));
        var period = await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.Journals WHERE CompanyId=@c AND Id=@j",
            ("@c", CompanyA), ("@j", journal));
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            var store = ReversalPosting(scope.ServiceProvider);
            var view = await store.ProposeFinanceRejectionReversalAsync(eventId, new(again, period, DateOnly.FromDateTime(day),
                    DateOnly.FromDateTime(day), null, "SENTETIK yeniden"), VoucherChecker, _ => Task.CompletedTask,
                VoucherMetadata(VoucherChecker) with { PermissionCode = AccountingJournalReversalPermissionNamesV1.Propose });
            Assert.Equal(("Proposed", again), (view.Status, view.ProposalId!.Value));
        }
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=3 AND ProposalId=@p",
            ("@c", CompanyA), ("@e", eventId), ("@p", again)));
    }

    [SqlServerFact]
    public async Task Correction_linked_after_the_manager_approval_closes_the_reversal_at_the_general_manager_approval_and_returns_it_to_review()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var (journal, proposal, eventId) = await FinanceRejectionProposalOnSql(run);
        Assert.Equal(AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager,
            (await ApproveSourceReversalWithLimit(run, proposal, ReversalChecker, new SyntheticGmLimit(null))).Status);
        // The read-only list of proposals waiting for the General Manager translates on SQL Server (company filter, joins).
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            var listed = await ReversalPosting(scope.ServiceProvider).ListAwaitingGeneralManagerAsync(GeneralManagerActor);
            var item = Assert.Single(listed.Items);
            Assert.Equal((proposal, eventId, ReversalChecker, true), (item.ProposalId, item.FinanceRejectionEventId!.Value, item.ManagerApprovedBy, item.CanDecide));
            Assert.Equal(await run.ScalarAsync<decimal>("SELECT SUM(Debit) FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j",
                ("@c", CompanyA), ("@j", journal)), decimal.Parse(item.TotalDebit, System.Globalization.CultureInfo.InvariantCulture));
            Assert.False(Assert.Single((await ReversalPosting(scope.ServiceProvider).ListAwaitingGeneralManagerAsync(FinanceRejecter)).Items).CanDecide);
        }
        var (period, day) = await JournalPeriodAndDayOnSql(run, journal);
        var correction = await CorrectOnSql(run, journal, period, day, 300m);

        var closed = await DecideAsGeneralManagerOnSql(run, proposal, GeneralManagerActor, null);

        Assert.Equal((AccountingJournalReversalProposalStatusV1.Rejected, 3, (Guid?)null), (closed.Status, closed.Version, closed.ReversalJournalId));
        await AssertClosedForCorrectionOnSql(run, proposal, eventId, GeneralManagerActor);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p AND Status=3 AND DecidedBy=@g AND DecisionReason=@r",
            ("@c", CompanyA), ("@p", proposal), ("@g", GeneralManagerActor),
            ("@r", GoymenERP.Modules.Accounting.Infrastructure.Persistence.AccountingStore.FinanceRejectionCorrectionLinkedReason)));
        await AssertNoReversalOnSql(run, journal, correction);
        await using (var scope = run.Factory.Services.CreateAsyncScope())
            Assert.Empty((await ReversalPosting(scope.ServiceProvider).ListAwaitingGeneralManagerAsync(GeneralManagerActor)).Items);
        var late = await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(() =>
            DecideAsGeneralManagerOnSql(run, proposal, Guid.NewGuid(), null, expectedVersion: 3));
        Assert.Equal(AccountingJournalReversalPolicyCodesV1.NotAwaitingGeneralManager, late.Code);
        await AssertNoReversalOnSql(run, journal, correction);
    }

    [SqlServerFact]
    public async Task General_manager_limit_one_kurus_below_the_journal_total_waits_for_the_general_manager_with_that_limit()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var (journal, proposal, _) = await FinanceRejectionProposalOnSql(run);
        var debit = await run.ScalarAsync<decimal>("SELECT SUM(Debit) FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j",
            ("@c", CompanyA), ("@j", journal));
        var limit = debit - 0.01m;

        var waiting = await ApproveSourceReversalWithLimit(run, proposal, ReversalChecker, new SyntheticGmLimit(limit));
        Assert.Equal((AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager, 2), (waiting.Status, waiting.Version));
        Assert.Null(waiting.ReversalJournalId);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p AND Status=1 " +
            "AND ManagerApprovedBy=@m AND LimitTl=@l AND LimitVersion=1 AND JournalIsTurkishLira=1 AND TotalDebit=@d",
            ("@c", CompanyA), ("@p", proposal), ("@m", ReversalChecker), ("@l", limit), ("@d", debit)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2 AND LinkedJournalId=@j", ("@c", CompanyA), ("@j", journal)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c", ("@c", CompanyA)));
    }

    /// <summary>A posted voucher journal, its Finance draft and a rejection that became the rejection-day proposal.</summary>
    private static async Task<(Guid Journal, Guid Proposal, Guid EventId)> FinanceRejectionProposalOnSql(Run run)
    {
        var admitted = await run.AdmitAsync(CompanyA, Request(CompanyA));
        var posted = await ApproveVoucher(run, admitted.VoucherDraftId!.Value, _ => Task.CompletedTask);
        var journal = posted.JournalId!.Value;
        var day = await run.ScalarAsync<DateTime>("SELECT AccountingDate FROM accounting.Journals WHERE CompanyId=@c AND Id=@j",
            ("@c", CompanyA), ("@j", journal));
        var payment = Guid.NewGuid();
        await SeedPostedNormalDraft(run, payment, journal, posted.PeriodId!.Value);
        var rejection = FinanceRejection(payment, DateOnly.FromDateTime(day));
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.Proposed, await AcceptFinanceRejection(run, rejection));
        var proposal = await run.ScalarAsync<Guid>("SELECT ProposalId FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e",
            ("@c", CompanyA), ("@e", rejection.EventId));
        return (journal, proposal, rejection.EventId);
    }

    private static async Task<AccountingJournalReversalProposalV1> ApproveSourceReversalWithLimit(Run run, Guid id, Guid actor,
        ISettingsAccountingJournalGmApprovalLimitProviderV1 limits)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope(); var posting = ReversalPosting(scope.ServiceProvider, limits);
        return await posting.ApproveAndReverseAsync(id, 1, actor, _ => Task.CompletedTask,
            VoucherMetadata(actor) with { PermissionCode = AccountingJournalReversalPermissionNamesV1.Approve });
    }

    private static async Task<AccountingJournalReversalProposalV1> DecideAsGeneralManagerOnSql(Run run, Guid id, Guid actor, string? rejection,
        int expectedVersion = 2)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope(); var posting = ReversalPosting(scope.ServiceProvider);
        var metadata = VoucherMetadata(actor) with { PermissionCode = AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove };
        return rejection is null
            ? await posting.ApproveAsGeneralManagerAsync(id, expectedVersion, actor, _ => Task.CompletedTask, metadata)
            : await posting.RejectAsGeneralManagerAsync(id, expectedVersion, rejection, actor, _ => Task.CompletedTask, metadata);
    }

    /// <summary>A synthetic company limit (null = none recorded, version 0).</summary>
    private sealed class SyntheticGmLimit(decimal? limit) : ISettingsAccountingJournalGmApprovalLimitProviderV1
    {
        public Task<SettingsAccountingJournalGmApprovalLimitV1> GetJournalGmApprovalLimitAsync(Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new SettingsAccountingJournalGmApprovalLimitV1(companyId, limit, limit is null ? 0 : 1));
    }
}
