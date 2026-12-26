using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-15 3b-2 on real SQL: the employee work advance — draft, approval (S28.1 independent approver, S28.2 missing policy,
/// S34 total limit with a concurrent approval) and withdrawal (kural ve
/// ~20.17 UTC). Users, employees, permissions and the policy values are SENTETIK test inputs (no grant, no real person).
/// </summary>
public sealed partial class FinanceExpenseClaimSqlServerRelationalAcceptanceTests
{
    private static readonly string ApproveAdvance = FinanceExpenseClaimPermissionsV1.Approve;
    private static readonly DateTimeOffset AdvanceNow = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
    private const string AdvanceCommands = "SELECT COUNT(*) FROM finance.EmployeeAdvanceCommands";

    private static SettingsEmployeeAdvancePolicyReadV1 AdvancePolicy(string limit = "10000", int days = 30, Guid? currency = null) =>
        new(SettingsEmployeeAdvancePolicyOutcomeV1.Available, currency ?? Currency, limit, days, 3);

    [SqlServerFact]
    public async Task An_advance_draft_is_saved_while_the_policy_is_missing_and_approval_names_what_is_missing()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        var advanceId = await AdvanceDraftAsync(run, Driver, "2500", "adv-missing");

        await using (var approver = run.Open(ApproverA, ApproveAdvance))
        {
            var missing = await approver.Advances.ApproveAsync(approver.Context, new("SENTETIK-adv-m-1"), new(advanceId, "1"), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.PolicyMissing), (missing.Outcome, missing.Code));
            Assert.Equal([FinanceEmployeeAdvanceSettingsV1.Currency, FinanceEmployeeAdvanceSettingsV1.Limit, FinanceEmployeeAdvanceSettingsV1.OpenDays],
                missing.MissingSettings);

            // A policy in another currency gives no limit for this one; an unreadable policy is unavailable. Nothing is defaulted.
            run.AdvancePolicy = AdvancePolicy(currency: NoProfileCurrency);
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.PolicyCurrencyMismatch,
                (await approver.Advances.ApproveAsync(approver.Context, new("SENTETIK-adv-m-2"), new(advanceId, "1"), default)).Code);
            run.AdvancePolicy = new(SettingsEmployeeAdvancePolicyOutcomeV1.Unavailable, null, null, null, 0);
            Assert.Equal(CommandOutcome.Unavailable,
                (await approver.Advances.ApproveAsync(approver.Context, new("SENTETIK-adv-m-3"), new(advanceId, "1"), default)).Outcome);
        }

        Assert.Equal((1, 0), (await run.ScalarAsync<int>(AdvanceCommands),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvances WHERE Status <> 0")));
        var guard = Assert.IsType<SqlOperation>(new AddEmployeeAdvances().DownOperations[0]).Sql;
        Assert.Equal(52617, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvances"));
    }

    [SqlServerFact]
    public async Task The_preparer_a_reviser_and_the_employee_user_cannot_approve_and_an_independent_holder_approves_once()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy();
        var advanceId = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, [Manage, ApproveAdvance], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.SaveDraftAsync(finance.Context, new("SENTETIK-adv-i-1"),
                new(advanceId, null, Driver, Currency, "1500", "SENTETIK iş avansı"), default)).Outcome);
        await using (var reviser = run.Open(ManagerUser, [Manage, ApproveAdvance], ["SENTETIK"]))
            Assert.Equal("2", (await reviser.Advances.SaveDraftAsync(reviser.Context, new("SENTETIK-adv-i-2"),
                new(advanceId, "1", Driver, Currency, "2000", "SENTETIK iş avansı"), default)).Resource!.Version);
        // The employee's user is linked after the draft: still excluded (S28.1, read now).
        run.DriverUser = ApproverB;

        foreach (var excluded in new[] { FinanceUser, ManagerUser, ApproverB })
        {
            await using var person = run.Open(excluded, [Manage, ApproveAdvance], ["SENTETIK"]);
            var refused = await person.Advances.ApproveAsync(person.Context, new($"SENTETIK-adv-x-{excluded:N}"), new(advanceId, "2"), default);
            Assert.Equal((CommandOutcome.Denied, FinanceEmployeeAdvanceCodesV1.DeciderExcluded), (refused.Outcome, refused.Code));
        }
        await using (var manageOnly = run.Open(OtherUser, Manage))
            Assert.Equal(CommandOutcome.Denied,
                (await manageOnly.Advances.ApproveAsync(manageOnly.Context, new("SENTETIK-adv-i-m"), new(advanceId, "2"), default)).Outcome);

        await using (var approver = run.Open(ApproverA, ApproveAdvance))
        {
            var approved = await approver.Advances.ApproveAsync(approver.Context, new("SENTETIK-adv-i-a"), new(advanceId, "2"), default);
            Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
            var view = approved.Resource!;
            Assert.Equal((FinanceEmployeeAdvanceStatusV1.Approved, "3", "2000", "2000", new DateOnly(2026, 12, 22), new DateOnly(2027, 1, 21),
                "3", "10000", "0"), (view.Status, view.Version, view.Amount, view.Remaining, view.ApprovedOn, view.DueOn, view.PolicyVersion,
                view.PolicyLimit, view.OpenBalanceAtApproval));
            var replay = await approver.Advances.ApproveAsync(approver.Context, new("SENTETIK-adv-i-a"), new(advanceId, "2"), default);
            Assert.Equal((CommandOutcome.Succeeded, true, approved.OriginalCorrelationId), (replay.Outcome, replay.Replayed, replay.OriginalCorrelationId));
        }
        await using (var finance = run.Open(FinanceUser, Manage))
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.StatusInvalid, (await finance.Advances.WithdrawAsync(finance.Context,
                new("SENTETIK-adv-i-w"), new(advanceId, "3", "SENTETIK geri çek"), default)).Code);

        Assert.Equal((3, 3), (await run.ScalarAsync<int>(AdvanceCommands),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType = N'Finance.EmployeeAdvance'")));
    }

    [SqlServerFact]
    public async Task The_limit_takes_the_open_balance_and_the_new_amount_once_and_equal_passes()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("10000");
        await ApprovedAdvanceAsync(run, Clerk, "6000", "adv-l-open");
        // Another employee's open advance is not this employee's balance.
        await ApprovedAdvanceAsync(run, Colleague, "9000", "adv-l-other");

        var over = await AdvanceDraftAsync(run, Clerk, "5000", "adv-l-over");
        await using (var approver = run.Open(ApproverA, ApproveAdvance))
        {
            var refused = await approver.Advances.ApproveAsync(approver.Context, new("SENTETIK-adv-l-1"), new(over, "1"), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.LimitExceeded), (refused.Outcome, refused.Code));
            Assert.Equal(new FinanceEmployeeAdvanceLimitCheckV1("6000", "5000", "10000", "11000", "1000"), refused.Limit);
        }
        Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvanceCommands WHERE AdvanceId = '{over}' AND CommandName = N'finance.employee-advance.approve.v1'"));

        var equal = await AdvanceDraftAsync(run, Clerk, "4000", "adv-l-equal");
        await using (var approver = run.Open(ApproverA, ApproveAdvance))
        {
            var passed = await approver.Advances.ApproveAsync(approver.Context, new("SENTETIK-adv-l-2"), new(equal, "1"), default);
            Assert.Equal((CommandOutcome.Succeeded, "6000"), (passed.Outcome, passed.Resource!.OpenBalanceAtApproval));
        }
        Assert.Equal(10000m, await run.ScalarAsync<decimal>(
            $"SELECT SUM(CAST(RemainingText AS decimal(38, 10))) FROM finance.EmployeeAdvances WHERE EmployeeId = '{Clerk}' AND Status = 1"));
    }

    [SqlServerFact]
    public async Task Two_concurrent_approvals_of_one_employee_never_pass_the_limit_together()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("10000");
        await ApprovedAdvanceAsync(run, Clerk, "6000", "adv-r-open");
        var first = await AdvanceDraftAsync(run, Clerk, "4000", "adv-r-1");
        var second = await AdvanceDraftAsync(run, Clerk, "4000", "adv-r-2");

        await using var a = run.Open(ApproverA, ApproveAdvance);
        await using var b = run.Open(ApproverB, ApproveAdvance);
        var answers = await Task.WhenAll(
            Task.Run(() => a.Advances.ApproveAsync(a.Context, new("SENTETIK-adv-r-a"), new(first, "1"), default)),
            Task.Run(() => b.Advances.ApproveAsync(b.Context, new("SENTETIK-adv-r-b"), new(second, "1"), default)));
        Assert.Single(answers, answer => answer.Outcome == CommandOutcome.Succeeded);
        var loser = Assert.Single(answers, answer => answer.Outcome != CommandOutcome.Succeeded);
        Assert.True(loser.Code == FinanceEmployeeAdvanceCodesV1.LimitExceeded || loser.Outcome == CommandOutcome.Unavailable,
            $"{loser.Outcome} {loser.Code}");
        Assert.Equal(10000m, await run.ScalarAsync<decimal>(
            $"SELECT SUM(CAST(RemainingText AS decimal(38, 10))) FROM finance.EmployeeAdvances WHERE EmployeeId = '{Clerk}' AND Status = 1"));

        // The loser's retry with its own key sees the first approval: refused by the limit, nothing more stored.
        var (scope, id, key) = answers[0].Outcome == CommandOutcome.Succeeded ? (b, second, "SENTETIK-adv-r-b") : (a, first, "SENTETIK-adv-r-a");
        var retry = await scope.Advances.ApproveAsync(scope.Context, new(key), new(id, "1"), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.LimitExceeded, "10000"),
            (retry.Outcome, retry.Code, retry.Limit!.OpenBalance));
        Assert.Equal(2, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvances WHERE EmployeeId = '{Clerk}' AND Status = 1"));
    }

    [SqlServerFact]
    public async Task A_draft_is_revised_and_withdrawn_once_and_an_invalid_or_foreign_input_stores_nothing()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        var advanceId = await AdvanceDraftAsync(run, Driver, "100.50", "adv-w");
        await using (var finance = run.Open(FinanceUser, Manage))
        {
            foreach (var (key, body) in new (string, SaveFinanceEmployeeAdvanceDraftV1)[]
            {
                ("adv-w-0", new(Guid.NewGuid(), null, Driver, Currency, "0", "SENTETIK")),
                ("adv-w-neg", new(Guid.NewGuid(), null, Driver, Currency, "-5", "SENTETIK")),
                ("adv-w-currency", new(Guid.NewGuid(), null, Driver, NoProfileCurrency, "10", "SENTETIK")),
                // The money rule of a claim line: TRY at scale 2 (SENTETIK profile) refuses a third decimal, never rounds it.
                ("adv-w-scale", new(Guid.NewGuid(), null, Driver, Currency, "10.005", "SENTETIK")),
                ("adv-w-employee", new(Guid.NewGuid(), null, Guid.NewGuid(), Currency, "10", "SENTETIK")),
                ("adv-w-other-employee", new(advanceId, "1", Clerk, Currency, "10", "SENTETIK")),
            })
                Assert.Equal(CommandOutcome.ValidationFailed,
                    (await finance.Advances.SaveDraftAsync(finance.Context, new($"SENTETIK-{key}"), body, default)).Outcome);
            Assert.Equal(CommandOutcome.VersionConflict, (await finance.Advances.WithdrawAsync(finance.Context, new("SENTETIK-adv-w-stale"),
                new(advanceId, "2", "SENTETIK geri çek"), default)).Outcome);
            var withdrawn = await finance.Advances.WithdrawAsync(finance.Context, new("SENTETIK-adv-w-1"),
                new(advanceId, "1", "SENTETIK geri çek"), default);
            Assert.Equal(FinanceEmployeeAdvanceStatusV1.Withdrawn, withdrawn.Resource!.Status);
            Assert.Equal(CommandOutcome.IdempotencyConflict, (await finance.Advances.WithdrawAsync(finance.Context, new("SENTETIK-adv-w-1"),
                new(advanceId, "1", "SENTETIK başka gerekçe"), default)).Outcome);
        }
        await using (var foreign = run.Open(FinanceUser, Manage, OtherCompany))
            Assert.Equal(ReadOutcome.NotFound, (await foreign.Advances.GetAsync(foreign.Context, advanceId, default)).Outcome);
        await using (var none = run.Open(OtherUser))
            Assert.Equal(CommandOutcome.Denied, (await none.Advances.SaveDraftAsync(none.Context, new("SENTETIK-adv-w-none"),
                new(Guid.NewGuid(), null, Driver, Currency, "10", "SENTETIK"), default)).Outcome);
        Assert.Equal((2, "100.5"), (await run.ScalarAsync<int>(AdvanceCommands),
            await run.ScalarAsync<string>($"SELECT AmountText FROM finance.EmployeeAdvances WHERE Id = '{advanceId}'")));
    }

    [SqlServerFact]
    public async Task An_overdue_open_balance_is_shown_to_the_approver_as_a_warning_and_only_the_limit_refuses()
    {
        // S28.4 + S34 example: 6.000 open and overdue; 4.000 shows the delay and passes; 5.000 is refused.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("10000", 30);
        await ApprovedAdvanceAsync(run, Clerk, "6000", "adv-o-open");
        var four = await AdvanceDraftAsync(run, Clerk, "4000", "adv-o-4");
        var five = await AdvanceDraftAsync(run, Clerk, "5000", "adv-o-5");
        run.Now = new DateTimeOffset(2027, 2, 1, 9, 0, 0, TimeSpan.Zero); // due 2027-01-21: 11 days late

        await using (var finance = run.Open(FinanceUser, Manage))
        {
            var list = (await finance.Advances.ListAsync(finance.Context, Clerk, default)).Value!;
            Assert.Equal(11, Assert.Single(list, item => item.Advance.Status == FinanceEmployeeAdvanceStatusV1.Approved).OverdueDays);
            Assert.All(list.Where(item => item.Advance.Status == FinanceEmployeeAdvanceStatusV1.Draft), item => Assert.Null(item.OverdueDays));
        }
        await using (var approver = run.Open(ApproverA, ApproveAdvance))
        {
            var check = (await approver.Advances.ApprovalCheckAsync(approver.Context, five, default)).Value!;
            Assert.Equal(("6000", 11, true, "1000"), (check.OverdueBalance, check.OverdueDays, check.LimitExceeded, check.Limit!.Excess));
            check = (await approver.Advances.ApprovalCheckAsync(approver.Context, four, default)).Value!;
            Assert.Equal(("6000", 11, false, "10000"), (check.OverdueBalance, check.OverdueDays, check.LimitExceeded, check.Limit!.Total));
            Assert.Empty(check.MissingSettings);
            Assert.Equal(CommandOutcome.Succeeded,
                (await approver.Advances.ApproveAsync(approver.Context, new("SENTETIK-adv-o-a4"), new(four, "1"), default)).Outcome);
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.LimitExceeded,
                (await approver.Advances.ApproveAsync(approver.Context, new("SENTETIK-adv-o-a5"), new(five, "1"), default)).Code);
            run.AdvancePolicy = new(SettingsEmployeeAdvancePolicyOutcomeV1.Missing, null, null, null, 0);
            check = (await approver.Advances.ApprovalCheckAsync(approver.Context, five, default)).Value!;
            Assert.Equal((3, (FinanceEmployeeAdvanceLimitCheckV1?)null), (check.MissingSettings.Count, check.Limit));
        }
        await using (var none = run.Open(OtherUser))
            Assert.Equal(ReadOutcome.Denied, (await none.Advances.ListAsync(none.Context, null, default)).Outcome);
    }

    private static async Task<Guid> AdvanceDraftAsync(Run run, Guid employee, string amount, string key)
    {
        var advanceId = Guid.NewGuid();
        await using var finance = run.Open(FinanceUser, Manage);
        Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.SaveDraftAsync(finance.Context, new($"SENTETIK-{key}-s"),
            new(advanceId, null, employee, Currency, amount, "SENTETIK iş avansı"), default)).Outcome);
        return advanceId;
    }

    private static async Task<Guid> ApprovedAdvanceAsync(Run run, Guid employee, string amount, string key)
    {
        var advanceId = await AdvanceDraftAsync(run, employee, amount, key);
        await using var approver = run.Open(ApproverA, ApproveAdvance);
        Assert.Equal(CommandOutcome.Succeeded, (await approver.Advances.ApproveAsync(approver.Context, new($"SENTETIK-{key}-a"),
            new(advanceId, "1"), default)).Outcome);
        return advanceId;
    }
}
