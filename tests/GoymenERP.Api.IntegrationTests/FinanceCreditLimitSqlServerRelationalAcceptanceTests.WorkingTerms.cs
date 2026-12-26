using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Peşin müşteri kuralı, Adım 1
/// against a REAL SQL Server: the account's working terms (NotSelected / Credit / Cash; no default), its one-step change by an
/// approver and its proposal decided by another person, the credit limit writes refused on a NotSelected or Cash account (and
/// re-checked at approval), Credit → Cash refused while a live limit or a pending limit proposal exists, a limit write and a
/// change to Cash racing on two connections (one wins), company isolation, the Sales read port and the forward-fix Down
/// (52654). <c>TermsAccount</c> starts NotSelected. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class FinanceCreditLimitSqlServerRelationalAcceptanceTests
{
    private const int TermsDownGuardNumber = 52654;
    private const string TermsReason = "SENTETIK çalışma şekli gerekçesi";

    [SqlServerFact]
    public async Task Working_terms_start_not_selected_an_approver_sets_them_in_one_save_and_a_proposal_needs_another_person()
    {
        await using var run = await Run.StartAsync();
        await using (var a = run.Open(CompanyA, Approver))
        {
            var view = await a.Terms.GetAccountAsync(a.Context, Party, TermsAccount, CancellationToken.None);
            Assert.Equal((ReadOutcome.Found, PartyWorkingTerms.NotSelected, "0"), (view.Outcome, view.Resource!.Terms, view.Resource.Revision));

            // NotSelected is not a choice; a reason is mandatory.
            var notSelected = await a.Terms.SetAsync(a.Context, Key("wt-ns"),
                new PartyWorkingTermsSetRequest(Party, TermsAccount, PartyWorkingTerms.NotSelected, TermsReason, "0"), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, PartyWorkingTermsCodesV1.TermsInvalid),
                (notSelected.Outcome, Assert.Single(notSelected.Issues).Code));

            var set = await a.Terms.SetAsync(a.Context, Key("wt-1"),
                new PartyWorkingTermsSetRequest(Party, TermsAccount, PartyWorkingTerms.Credit, TermsReason, "0"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, set.Outcome);
            Assert.Equal((PartyWorkingTerms.Credit, PartyWorkingTermsStatus.Approved, PartyWorkingTermsSource.Direct, "1"),
                (set.Resource!.Terms, set.Resource.Status, set.Resource.Source, set.Resource.Revision));
            var replay = await a.Terms.SetAsync(a.Context, Key("wt-1"),
                new PartyWorkingTermsSetRequest(Party, TermsAccount, PartyWorkingTerms.Credit, TermsReason, "0"), CancellationToken.None);
            Assert.Equal((true, set.Resource.Id), (replay.IsReplay, replay.Resource!.Id));
            var stale = await a.Terms.SetAsync(a.Context, Key("wt-stale"),
                new PartyWorkingTermsSetRequest(Party, TermsAccount, PartyWorkingTerms.Cash, TermsReason, "0"), CancellationToken.None);
            Assert.Equal(CommandOutcome.VersionConflict, stale.Outcome);
        }

        Guid proposal;
        string proposalVersion;
        await using (var p = run.Open(CompanyA, Proposer))
        {
            var proposed = await p.Terms.ProposeAsync(p.Context, Key("wt-p"),
                new PartyWorkingTermsProposeRequest(Party, TermsAccount, PartyWorkingTerms.Cash, TermsReason, "1"), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, PartyWorkingTermsStatus.Proposed), (proposed.Outcome, proposed.Resource!.Status));
            proposal = proposed.Resource.Id;
            proposalVersion = proposed.Resource.Version;
            // The proposer never decides their own proposal.
            var own = await p.Terms.ApproveAsync(p.Context, Key("wt-own"),
                new PartyWorkingTermsApproveRequest(proposal, proposalVersion), CancellationToken.None);
            Assert.Equal(CommandOutcome.Denied, own.Outcome);
        }

        await using (var b = run.Open(CompanyA, Approver))
        {
            var approved = await b.Terms.ApproveAsync(b.Context, Key("wt-a"),
                new PartyWorkingTermsApproveRequest(proposal, proposalVersion), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, PartyWorkingTerms.Cash, "2"),
                (approved.Outcome, approved.Resource!.Terms, approved.Resource.Revision));
        }

        Assert.Equal("1|4;2|2", await run.ScalarAsync<string>(
            "SELECT STRING_AGG(CONCAT(Terms, '|', Status), ';') WITHIN GROUP (ORDER BY AccountRevision) FROM finance.PartyWorkingTerms "
            + "WHERE CompanyAccountId = @a AND CompanyId = @c", ("@a", TermsAccount), ("@c", CompanyA)));
        // The database refuses a self-decision too (binary collation).
        await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.PartyWorkingTerms SET DecidedBy = ProposedBy WHERE Id = @id", ("@id", proposal)));
        Assert.Equal(3, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType = N'Finance.PartyWorkingTerms' AND CompanyId = @c "
            + "AND Reason LIKE N'%' + @r + N'%'", ("@c", CompanyA), ("@r", TermsReason)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
    }

    [SqlServerFact]
    public async Task A_credit_limit_is_written_only_on_a_credit_account_on_every_path_and_again_at_approval()
    {
        await using var run = await Run.StartAsync();
        await using (var a = run.Open(CompanyA, Approver))
        {
            // NotSelected: direct set and proposal refuse.
            var direct = await a.Limits.SetAsync(a.Context, Key("ns-set"),
                new PartyCreditLimitSetRequest(Party, TermsAccount, Currency, "100", "0"), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, PartyWorkingTermsCodesV1.LimitWorkingTermsNotSelected),
                (direct.Outcome, Assert.Single(direct.Issues).Code));
        }

        await using (var p = run.Open(CompanyA, Proposer))
        {
            var proposed = await p.Limits.ProposeAsync(p.Context, Key("ns-prop"),
                new PartyCreditLimitProposeRequest(Party, TermsAccount, PartyCreditLimitKind.Set, Currency, "100", "0"), CancellationToken.None);
            Assert.Equal(PartyWorkingTermsCodesV1.LimitWorkingTermsNotSelected, Assert.Single(proposed.Issues).Code);
        }

        // Cash: refuse too.
        await run.SeedWorkingTermsAsync(CompanyA, TermsAccount, FinancePartyWorkingTermsStore.Cash);
        await using (var a = run.Open(CompanyA, Approver))
        {
            var direct = await a.Limits.SetAsync(a.Context, Key("cash-set"),
                new PartyCreditLimitSetRequest(Party, TermsAccount, Currency, "100", "0"), CancellationToken.None);
            Assert.Equal(PartyWorkingTermsCodesV1.LimitWorkingTermsCash, Assert.Single(direct.Issues).Code);
        }

        // Approval re-checks: a proposal made while Credit is not approved once the account is Cash (a legacy change).
        await run.ExecuteAsync("UPDATE finance.PartyWorkingTerms SET Terms = 1 WHERE CompanyAccountId = @a", ("@a", TermsAccount));
        PartyCreditLimitRecordView proposal;
        await using (var p = run.Open(CompanyA, Proposer))
        {
            var proposed = await p.Limits.ProposeAsync(p.Context, Key("cr-prop"),
                new PartyCreditLimitProposeRequest(Party, TermsAccount, PartyCreditLimitKind.Set, Currency, "100", "0"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome);
            proposal = proposed.Resource!;
        }

        Assert.Equal(1L, await run.ScalarAsync<long>(
            "SELECT LimitFence FROM finance.PartyWorkingTerms WHERE CompanyAccountId = @a AND CompanyId = @c AND Status = 2",
            ("@a", TermsAccount), ("@c", CompanyA)));
        await run.ExecuteAsync("UPDATE finance.PartyWorkingTerms SET Terms = 2 WHERE CompanyAccountId = @a", ("@a", TermsAccount));
        await using (var a = run.Open(CompanyA, Approver))
        {
            var approved = await a.Limits.ApproveAsync(a.Context, Key("cash-approve"),
                new PartyCreditLimitApproveRequest(proposal.Id, proposal.Version), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, PartyWorkingTermsCodesV1.LimitWorkingTermsCash),
                (approved.Outcome, Assert.Single(approved.Issues).Code));
        }

        Assert.Equal(FinancePartyCreditLimitService.Proposed, await run.ScalarAsync<int>(
            "SELECT Status FROM finance.PartyCreditLimits WHERE Id = @id", ("@id", proposal.Id)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.PartyCreditLimits WHERE CompanyAccountId = @a AND Status = 2", ("@a", TermsAccount)));
        // A removal is always allowed ("no limit" is never more permissive): the Credit account's limit is removed.
        await using (var a = run.Open(CompanyA, Approver))
        {
            await a.Limits.SetAsync(a.Context, Key("credit-set"),
                new PartyCreditLimitSetRequest(Party, Account, Currency, "100", "0"), CancellationToken.None);
            await run.ExecuteAsync("UPDATE finance.PartyWorkingTerms SET Terms = 2 WHERE CompanyAccountId = @a AND CompanyId = @c",
                ("@a", Account), ("@c", CompanyA));
            var removed = await a.Limits.RemoveAsync(a.Context, Key("cash-remove"),
                new PartyCreditLimitRemoveRequest(Party, Account, "1"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, removed.Outcome);
        }
    }

    [SqlServerFact]
    public async Task Credit_to_cash_is_refused_while_a_live_limit_or_a_pending_limit_proposal_exists()
    {
        await using var run = await Run.StartAsync();
        await using (var a = run.Open(CompanyA, Approver))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await a.Limits.SetAsync(a.Context, Key("live"),
                new PartyCreditLimitSetRequest(Party, Account, Currency, "100", "0"), CancellationToken.None)).Outcome);
            var refused = await a.Terms.SetAsync(a.Context, Key("to-cash-1"),
                new PartyWorkingTermsSetRequest(Party, Account, PartyWorkingTerms.Cash, TermsReason, "1"), CancellationToken.None);
            Assert.Equal(PartyWorkingTermsCodesV1.CashHasCreditLimit, Assert.Single(refused.Issues).Code);
            // The limit is removed first by its own command; a proposal then blocks the change too.
            Assert.Equal(CommandOutcome.Succeeded, (await a.Limits.RemoveAsync(a.Context, Key("remove"),
                new PartyCreditLimitRemoveRequest(Party, Account, "1"), CancellationToken.None)).Outcome);
        }

        await using (var p = run.Open(CompanyA, Proposer))
            Assert.Equal(CommandOutcome.Succeeded, (await p.Limits.ProposeAsync(p.Context, Key("pending"),
                new PartyCreditLimitProposeRequest(Party, Account, PartyCreditLimitKind.Set, Currency, "50", "2"), CancellationToken.None)).Outcome);
        await using (var a = run.Open(CompanyA, Approver))
        {
            var refused = await a.Terms.SetAsync(a.Context, Key("to-cash-2"),
                new PartyWorkingTermsSetRequest(Party, Account, PartyWorkingTerms.Cash, TermsReason, "1"), CancellationToken.None);
            Assert.Equal(PartyWorkingTermsCodesV1.CashHasLimitProposal, Assert.Single(refused.Issues).Code);
        }

        Assert.Equal(FinancePartyWorkingTermsStore.Credit, await run.ScalarAsync<int>(
            "SELECT Terms FROM finance.PartyWorkingTerms WHERE CompanyAccountId = @a AND CompanyId = @c AND Status = 2",
            ("@a", Account), ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task A_limit_write_and_a_change_to_cash_racing_on_two_connections_leave_one_winner()
    {
        await using var run = await Run.StartAsync();
        using var barrier = new Barrier(2);
        await using var limitWriter = run.Open(CompanyA, Approver, new BarrierInterceptor(barrier));
        await using var termsWriter = run.Open(CompanyA, SecondApprover, new BarrierInterceptor(barrier));
        var limit = Task.Run(() => limitWriter.Limits.SetAsync(limitWriter.Context, Key("race-limit"),
            new PartyCreditLimitSetRequest(Party, Account, Currency, "100", "0"), CancellationToken.None));
        var terms = Task.Run(() => termsWriter.Terms.SetAsync(termsWriter.Context, Key("race-cash"),
            new PartyWorkingTermsSetRequest(Party, Account, PartyWorkingTerms.Cash, TermsReason, "1"), CancellationToken.None));
        var results = (await limit, await terms);
        Assert.True((results.Item1.Outcome == CommandOutcome.Succeeded) ^ (results.Item2.Outcome == CommandOutcome.Succeeded),
            $"{results.Item1.Outcome} / {results.Item2.Outcome}");
        var loser = results.Item1.Outcome == CommandOutcome.Succeeded ? results.Item2.Issues : results.Item1.Issues;
        Assert.Equal("concurrent_change", Assert.Single(loser).Code);

        // Never a cash account with a live limit.
        var cash = await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.PartyWorkingTerms WHERE CompanyAccountId = @a AND CompanyId = @c AND Status = 2 AND Terms = 2",
            ("@a", Account), ("@c", CompanyA));
        var liveLimit = await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.PartyCreditLimits WHERE CompanyAccountId = @a AND CompanyId = @c AND Status = 2 AND Kind = 1",
            ("@a", Account), ("@c", CompanyA));
        Assert.Equal(1, cash + liveLimit);
    }

    [SqlServerFact]
    public async Task Working_terms_and_the_sales_read_port_stay_in_their_company()
    {
        await using var run = await Run.StartAsync();
        await using (var a = run.Open(CompanyA, Approver))
            Assert.Equal(CommandOutcome.Succeeded, (await a.Terms.SetAsync(a.Context, Key("iso"),
                new PartyWorkingTermsSetRequest(Party, TermsAccount, PartyWorkingTerms.Cash, TermsReason, "0"), CancellationToken.None)).Outcome);

        await using (var a = run.Open(CompanyA, Approver))
        {
            var port = new FinancePartyWorkingTermsReadV1(a.Db, CompanyContextOf(CompanyA));
            var answer = await port.ReadAsync(CompanyA, TermsAccount, CancellationToken.None);
            Assert.Equal((FinancePartyWorkingTermsV1.Cash, 1L), (answer!.Terms, answer.Version));
            Assert.NotNull(answer.DecidedAtUtc);
            // Another company, an empty id or an account Finance's records do not know: null.
            Assert.Null(await port.ReadAsync(CompanyB, TermsAccount, CancellationToken.None));
            Assert.Null(await port.ReadAsync(CompanyA, Guid.Empty, CancellationToken.None));
            Assert.Null(await port.ReadAsync(CompanyA, Guid.NewGuid(), CancellationToken.None));
            // No resolved company: fail-closed.
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new FinancePartyWorkingTermsReadV1(a.Db, new CompanyContext()).ReadAsync(CompanyA, TermsAccount, CancellationToken.None));
        }

        await using (var b = run.Open(CompanyB, Approver))
        {
            var view = await b.Terms.GetAccountAsync(b.Context, Party, TermsAccount, CancellationToken.None);
            Assert.Equal((PartyWorkingTerms.NotSelected, "0"), (view.Resource!.Terms, view.Resource.Revision));
            var port = new FinancePartyWorkingTermsReadV1(b.Db, CompanyContextOf(CompanyB));
            // In company B nothing names TermsAccount: unknown there (null), whatever company A recorded.
            Assert.Null(await port.ReadAsync(CompanyB, TermsAccount, CancellationToken.None));
            Assert.Equal(FinancePartyWorkingTermsV1.Credit, (await port.ReadAsync(CompanyB, Account, CancellationToken.None))!.Terms);
            // Company B's limit write on the same account id is refused (NotSelected there), whatever company A recorded.
            var refused = await b.Limits.SetAsync(b.Context, Key("iso-b"),
                new PartyCreditLimitSetRequest(Party, TermsAccount, Currency, "1", "0"), CancellationToken.None);
            Assert.Equal(PartyWorkingTermsCodesV1.LimitWorkingTermsNotSelected, Assert.Single(refused.Issues).Code);
        }

        // A known account (a removed limit names it) without working terms: NotSelected, version 0, no decision time.
        await run.ExecuteAsync("""
            INSERT INTO finance.PartyCreditLimits (Id, CompanyId, PartyId, CompanyAccountId, Kind, CurrencyId, AmountText, Status,
                IsDirect, BaseRevision, AccountRevision, Version, ProposedBy, ProposedAtUtc, DecidedBy, DecidedAtUtc, UpdatedAtUtc)
            VALUES (NEWID(), @company, @party, @account, 2, NULL, NULL, 2, 1, 0, 1, 1, N'SENTETIK-kart', SYSDATETIMEOFFSET(),
                N'SENTETIK-kart', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
            """, ("@company", CompanyB), ("@party", Party), ("@account", TermsAccount));
        await using (var b = run.Open(CompanyB, Approver))
        {
            var known = await new FinancePartyWorkingTermsReadV1(b.Db, CompanyContextOf(CompanyB))
                .ReadAsync(CompanyB, TermsAccount, CancellationToken.None);
            Assert.Equal((FinancePartyWorkingTermsV1.NotSelected, 0L, (DateTimeOffset?)null),
                (known!.Terms, known.Version, known.DecidedAtUtc));
        }
    }

    [SqlServerFact]
    public async Task The_working_terms_migrations_Down_passes_on_an_empty_store_and_refuses_while_a_record_exists()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddPartyWorkingTerms().DownOperations[0]).Sql;
        // The run's seed is the only content: without it the guard passes.
        await run.ExecuteAsync("DELETE FROM finance.PartyWorkingTerms");
        await run.ExecuteAsync(guard);

        await run.SeedWorkingTermsAsync(CompanyA, TermsAccount, FinancePartyWorkingTermsStore.Credit);
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(TermsDownGuardNumber, refused.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PartyWorkingTerms"));
    }

    private static CompanyContext CompanyContextOf(Guid company)
    {
        var context = new CompanyContext();
        context.Set(company);
        return context;
    }
}
