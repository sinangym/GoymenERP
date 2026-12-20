using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-15 3a-2 (Sinan #1189 7874130749) on real SQL: the decision of a submitted claim. Approvers, roles and the Settings
/// matrix are SENTETIK test inputs (no grant, no real role or person).
/// </summary>
public sealed partial class FinanceExpenseClaimSqlServerRelationalAcceptanceTests
{
    private static readonly Guid ReviserUser = Guid.Parse("f3850000-0000-4000-8000-000000000014");
    private static readonly Guid ApproverA = Guid.Parse("f3850000-0000-4000-8000-000000000015");
    private static readonly Guid ApproverB = Guid.Parse("f3850000-0000-4000-8000-000000000016");
    private static readonly Guid ManagerUser = Guid.Parse("f3850000-0000-4000-8000-000000000017");
    private static readonly string Approve = FinanceExpenseClaimPermissionsV1.Approve;

    [SqlServerFact]
    public async Task The_employee_user_the_enterer_and_a_reviser_cannot_decide_and_another_holder_makes_the_claim_ready_for_payment_once()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddExpenseClaimApproval().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard); // no decision yet: the step rolls back freely
        var claimId = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, Manage))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Service.SaveDraftAsync(finance.Context, new("SENTETIK-d1"),
                Draft(claimId, null, receipt: true) with { EmployeeId = Colleague }, default)).Outcome);
        await using (var reviser = run.Open(ReviserUser, Manage))
            Assert.Equal(CommandOutcome.Succeeded, (await reviser.Service.SaveDraftAsync(reviser.Context, new("SENTETIK-d2"),
                Draft(claimId, "1", receipt: true, amounts: ["12.5", "2"]), default)).Outcome);
        await using (var finance = run.Open(FinanceUser, Manage))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Service.SubmitAsync(finance.Context, new("SENTETIK-d3"),
                new(claimId, "2", "SENTETIK gönder"), default)).Outcome);

        // Maker ≠ checker: the employee's own user, the enterer and the reviser hold the approve name and are still refused.
        foreach (var excluded in new[] { OtherUser, FinanceUser, ReviserUser })
        {
            await using var scope = run.Open(excluded, [Approve, Manage], ["SENTETIK"]);
            var refused = await scope.Service.DecideAsync(scope.Context, new($"SENTETIK-x-{excluded:N}"), new(claimId, "3", true, null), default);
            Assert.Equal((CommandOutcome.Denied, FinanceExpenseClaimCodesV1.DeciderExcluded), (refused.Outcome, refused.Code));
        }
        await using (var noName = run.Open(ApproverA, Manage))
            Assert.Equal(CommandOutcome.Denied, (await noName.Service.DecideAsync(noName.Context, new("SENTETIK-n"), new(claimId, "3", true, null), default)).Outcome);
        await using (var approver = run.Open(ApproverA, Approve))
        {
            var withReason = await approver.Service.DecideAsync(approver.Context, new("SENTETIK-r"), new(claimId, "3", true, "SENTETIK"), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.RequestInvalid), (withReason.Outcome, withReason.Code));
            Assert.Equal(CommandOutcome.VersionConflict,
                (await approver.Service.DecideAsync(approver.Context, new("SENTETIK-v"), new(claimId, "2", true, null), default)).Outcome);
            var approved = await approver.Service.DecideAsync(approver.Context, new("SENTETIK-ok"), new(claimId, "3", true, null), default);
            Assert.Equal((CommandOutcome.Succeeded, FinanceExpenseClaimStatusV1.Approved, "4", "14.5"),
                (approved.Outcome, approved.Resource!.Status, approved.Resource.Version, approved.Resource.Total));
            var replay = await approver.Service.DecideAsync(approver.Context with { CorrelationId = "SENTETIK-retry" },
                new("SENTETIK-ok"), new(claimId, "3", true, null), default);
            Assert.True(replay.Replayed);
        }
        await using (var other = run.Open(ApproverB, Approve))
        {
            var again = await other.Service.DecideAsync(other.Context, new("SENTETIK-b"), new(claimId, "4", false, "SENTETIK"), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.StatusInvalid), (again.Outcome, again.Code));
        }
        await using (var finance = run.Open(FinanceUser, Manage))
        {
            var withdraw = await finance.Service.WithdrawAsync(finance.Context, new("SENTETIK-w"), new(claimId, "4", "SENTETIK"), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.StatusInvalid), (withdraw.Outcome, withdraw.Code));
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimCommands WHERE CommandName = N'finance.expense-claim.decide.v1'"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.expense-claim.approved.v1'"));
        Assert.Equal(ApproverA.ToString("D"), await run.ScalarAsync<string>("SELECT ApprovedBy FROM finance.ExpenseClaims"));
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.ExpenseClaims SET ApprovedBy = NULL"))).Number);
        Assert.Equal(52615, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
    }

    [SqlServerFact]
    public async Task The_settings_matrix_asks_for_a_second_step_by_its_role_and_an_unavailable_matrix_refuses_instead_of_one_step()
    {
        await using var run = await Run.StartAsync();
        run.Matrix = Matrix(("SENTETIK-MUDUR", 2, "10"));

        // Total 12.5 reaches the step-2 threshold (inclusive): a first approval, then the named role.
        var twoStep = await SubmittedOwnClaimAsync(run, "two");
        await using (var first = run.Open(ApproverA, [Approve], ["SENTETIK"]))
        {
            var answer = await first.Service.DecideAsync(first.Context, new("SENTETIK-2a"), new(twoStep, "2", true, null), default);
            Assert.Equal((CommandOutcome.Succeeded, FinanceExpenseClaimStatusV1.FirstApproved), (answer.Outcome, answer.Resource!.Status));
            var twice = await first.Service.DecideAsync(first.Context, new("SENTETIK-2b"), new(twoStep, "3", true, null), default);
            Assert.Equal((CommandOutcome.Denied, FinanceExpenseClaimCodesV1.DeciderExcluded), (twice.Outcome, twice.Code));
        }
        await using (var wrongRole = run.Open(ApproverB, [Approve], ["SENTETIK"]))
        {
            var answer = await wrongRole.Service.DecideAsync(wrongRole.Context, new("SENTETIK-2c"), new(twoStep, "3", true, null), default);
            Assert.Equal((CommandOutcome.Denied, FinanceExpenseClaimCodesV1.ApproverRoleMismatch), (answer.Outcome, answer.Code));
        }
        await using (var manager = run.Open(ManagerUser, [Approve], ["SENTETIK-MUDUR"]))
        {
            var answer = await manager.Service.DecideAsync(manager.Context, new("SENTETIK-2d"), new(twoStep, "3", true, null), default);
            Assert.Equal((CommandOutcome.Succeeded, FinanceExpenseClaimStatusV1.Approved, "4"), (answer.Outcome, answer.Resource!.Status, answer.Resource.Version));
        }
        Assert.Equal((ApproverA.ToString("D"), ManagerUser.ToString("D"), 3L), (
            await run.ScalarAsync<string>($"SELECT FirstApprovedBy FROM finance.ExpenseClaims WHERE Id = '{twoStep}'"),
            await run.ScalarAsync<string>($"SELECT ApprovedBy FROM finance.ExpenseClaims WHERE Id = '{twoStep}'"),
            await run.ScalarAsync<long>($"SELECT ApprovalPolicyVersion FROM finance.ExpenseClaims WHERE Id = '{twoStep}'")));

        // Below the threshold the same matrix asks for one step.
        run.Matrix = Matrix(("SENTETIK-MUDUR", 2, "100"));
        var oneStep = await SubmittedOwnClaimAsync(run, "one");
        await using (var first = run.Open(ApproverA, [Approve], ["SENTETIK"]))
            Assert.Equal(FinanceExpenseClaimStatusV1.Approved, (await first.Service.DecideAsync(first.Context, new("SENTETIK-1a"),
                new(oneStep, "2", true, null), default)).Resource!.Status);

        // A first-approved claim can still be withdrawn; its decision is then closed.
        run.Matrix = Matrix(("SENTETIK-MUDUR", 2, "10"));
        var withdrawn = await SubmittedOwnClaimAsync(run, "withdrawn");
        await using (var first = run.Open(ApproverA, [Approve], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await first.Service.DecideAsync(first.Context, new("SENTETIK-wa"), new(withdrawn, "2", true, null), default)).Outcome);
        await using (var clerk = run.Open(ClerkUser, Own))
            Assert.Equal(FinanceExpenseClaimStatusV1.Withdrawn, (await clerk.Service.WithdrawAsync(clerk.Context, new("SENTETIK-ww"),
                new(withdrawn, "3", "SENTETIK vazgeç"), default)).Resource!.Status);

        // Any unavailable answer other than "not configured" refuses the approval (503) and stores nothing; a rejection
        // needs no matrix.
        run.Matrix = new(SettingsFinancePolicyReadOutcomeV1.Unavailable, null, [], SettingsFinancePolicyCodesV1.Unavailable);
        var unavailable = await SubmittedOwnClaimAsync(run, "unavailable");
        var decided = await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimCommands WHERE CommandName = N'finance.expense-claim.decide.v1'");
        await using (var first = run.Open(ApproverA, [Approve], ["SENTETIK"]))
        {
            var answer = await first.Service.DecideAsync(first.Context, new("SENTETIK-ua"), new(unavailable, "2", true, null), default);
            Assert.Equal((CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable), (answer.Outcome, answer.Code));
            Assert.Equal(decided, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimCommands WHERE CommandName = N'finance.expense-claim.decide.v1'"));
            var rejected = await first.Service.DecideAsync(first.Context, new("SENTETIK-ur"), new(unavailable, "2", false, "SENTETIK fiş okunmuyor"), default);
            Assert.Equal((CommandOutcome.Succeeded, FinanceExpenseClaimStatusV1.Rejected), (rejected.Outcome, rejected.Resource!.Status));
        }
        Assert.Equal("SENTETIK fiş okunmuyor",
            await run.ScalarAsync<string>($"SELECT RejectionReason FROM finance.ExpenseClaims WHERE Id = '{unavailable}'"));
    }

    private static async Task<Guid> SubmittedOwnClaimAsync(Run run, string name)
    {
        var claimId = Guid.NewGuid();
        await using var clerk = run.Open(ClerkUser, Own);
        Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SaveDraftAsync(clerk.Context, new($"SENTETIK-{name}-s"),
            Draft(claimId, null, receipt: true), default)).Outcome);
        Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SubmitAsync(clerk.Context, new($"SENTETIK-{name}-u"),
            new(claimId, "1", "SENTETIK gönder"), default)).Outcome);
        return claimId;
    }

    private static SettingsFinanceApprovalPolicyReadV1 Matrix(params (string Role, int Step, string Threshold)[] rules)
    {
        var policyId = Guid.Parse("f3850000-0000-4000-8000-000000000041");
        var rows = rules.Select((rule, index) => new SettingsFinanceApprovalRuleV1(Guid.NewGuid(), Approve, Currency,
            Guid.Parse($"f3850000-0000-4000-8000-0000000000{50 + index}"), rule.Role, "1", rule.Step, rule.Threshold)).ToArray();
        var policy = new SettingsFinanceApprovalPolicyV1(Company, policyId, 3, 1, SettingsFinancePolicyStateV1.Published,
            new(2026, 1, 1), null, null, "SENTETIK", DateTimeOffset.UnixEpoch, "SENTETIK", DateTimeOffset.UnixEpoch, "SENTETIK", rows);
        return new(SettingsFinancePolicyReadOutcomeV1.Available, policy, rows, null);
    }
}
