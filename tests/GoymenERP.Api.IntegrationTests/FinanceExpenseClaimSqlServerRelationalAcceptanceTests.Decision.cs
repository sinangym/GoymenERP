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

    [SqlServerFact]
    public async Task A_second_step_whose_recorded_matrix_ended_or_changed_waits_first_approved_and_the_day_is_the_Istanbul_business_day()
    {
        await using var run = await Run.StartAsync();
        run.Matrix = Matrix(("SENTETIK-MUDUR", 2, "10"));
        var claimId = await SubmittedOwnClaimAsync(run, "basis");
        // Submitted at 1 January 2027 00:15 Istanbul = 31 December 2026 21:15 UTC: the matrix is read for 1 January.
        await run.ExecuteAsync($"UPDATE finance.ExpenseClaims SET SubmittedAtUtc = '2026-12-31T21:15:00+00:00' WHERE Id = '{claimId}'");
        await using (var first = run.Open(ApproverA, [Approve], ["SENTETIK"]))
            Assert.Equal(FinanceExpenseClaimStatusV1.FirstApproved, (await first.Service.DecideAsync(first.Context,
                new("SENTETIK-b1"), new(claimId, "2", true, null), default)).Resource!.Status);
        Assert.Equal(new DateOnly(2027, 1, 1), Assert.Single(run.AskedDays.Distinct()));
        const string events = "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.expense-claim.approved.v1'";
        const string decided = "SELECT COUNT(*) FROM finance.ExpenseClaimCommands WHERE CommandName = N'finance.expense-claim.decide.v1'";
        var (eventsBefore, decidedBefore) = (await run.ScalarAsync<int>(events), await run.ScalarAsync<int>(decided));

        // The recorded matrix ended the same day (not configured), was re-versioned, was replaced by another policy or no
        // longer asks for step 2 by this total: the named role still cannot complete it, nothing is stored or published.
        var notConfigured = new SettingsFinanceApprovalPolicyReadV1(SettingsFinancePolicyReadOutcomeV1.Unavailable, null, [],
            SettingsFinancePolicyCodesV1.NotConfigured);
        var basis = run.Matrix;
        foreach (var (name, changed) in new[]
                 {
                     ("ended", notConfigured), ("version", Matrix(4, null, ("SENTETIK-MUDUR", 2, "10"))),
                     ("replaced", Matrix(3, Guid.Parse("f3850000-0000-4000-8000-000000000042"), ("SENTETIK-MUDUR", 2, "10"))),
                     ("threshold", Matrix(("SENTETIK-MUDUR", 2, "100"))),
                 })
        {
            run.Matrix = changed;
            await using var manager = run.Open(ManagerUser, [Approve], ["SENTETIK-MUDUR"]);
            var answer = await manager.Service.DecideAsync(manager.Context, new($"SENTETIK-c-{name}"), new(claimId, "3", true, null), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.SecondStepUnverifiable), (answer.Outcome, answer.Code));
        }
        Assert.Equal((eventsBefore, decidedBefore), (await run.ScalarAsync<int>(events), await run.ScalarAsync<int>(decided)));
        Assert.Equal(("FirstApproved", 3L, ApproverA.ToString("D"), "f3850000-0000-4000-8000-000000000041", 3L), (
            await run.ScalarAsync<string>($"SELECT CASE Status WHEN 3 THEN 'FirstApproved' ELSE 'other' END FROM finance.ExpenseClaims WHERE Id = '{claimId}'"),
            await run.ScalarAsync<long>($"SELECT Version FROM finance.ExpenseClaims WHERE Id = '{claimId}'"),
            await run.ScalarAsync<string>($"SELECT FirstApprovedBy FROM finance.ExpenseClaims WHERE Id = '{claimId}'"),
            await run.ScalarAsync<string>($"SELECT LOWER(CONVERT(nvarchar(36), ApprovalPolicyId)) FROM finance.ExpenseClaims WHERE Id = '{claimId}'"),
            await run.ScalarAsync<long>($"SELECT ApprovalPolicyVersion FROM finance.ExpenseClaims WHERE Id = '{claimId}'")));

        // A second-step rejection is held the same way (Sinan, 20 December: only the rule's role, approval and rejection);
        // with the recorded matrix back, the named role completes it.
        run.Matrix = notConfigured;
        await using (var manager = run.Open(ManagerUser, [Approve], ["SENTETIK-MUDUR"]))
        {
            var answer = await manager.Service.DecideAsync(manager.Context, new("SENTETIK-c-reject"), new(claimId, "3", false, "SENTETIK ret"), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.SecondStepUnverifiable), (answer.Outcome, answer.Code));
        }
        await using (var wrongRole = run.Open(ApproverB, [Approve], ["SENTETIK"]))
        {
            var answer = await wrongRole.Service.DecideAsync(wrongRole.Context, new("SENTETIK-c-wrong"), new(claimId, "3", true, null), default);
            Assert.Equal(FinanceExpenseClaimCodesV1.SecondStepUnverifiable, answer.Code);
        }
        run.Matrix = basis;
        await using (var manager = run.Open(ManagerUser, [Approve], ["SENTETIK-MUDUR"]))
            Assert.Equal(FinanceExpenseClaimStatusV1.Approved, (await manager.Service.DecideAsync(manager.Context,
                new("SENTETIK-c-ok"), new(claimId, "3", true, null), default)).Resource!.Status);
        Assert.Equal(eventsBefore + 1, await run.ScalarAsync<int>(events));
    }

    [SqlServerFact]
    public async Task The_first_step_takes_any_holder_and_the_second_step_rejection_only_the_rule_role_with_an_inclusive_threshold()
    {
        await using var run = await Run.StartAsync();
        // A step-1 rule names a role; the first step still takes any holder (Sinan, 20 December: "Hayır, herkes").
        run.Matrix = Matrix(("SENTETIK-MUDUR", 1, "0"));
        var anyone = await SubmittedOwnClaimAsync(run, "anyone");
        await using (var first = run.Open(ApproverA, [Approve], ["SENTETIK"]))
            Assert.Equal(FinanceExpenseClaimStatusV1.Approved, (await first.Service.DecideAsync(first.Context, new("SENTETIK-any"),
                new(anyone, "2", true, null), default)).Resource!.Status);

        // The threshold is inclusive at any scale: total 12.5 reaches "12.50" (two steps) and not "12.51" (one step).
        run.Matrix = Matrix(("SENTETIK-MUDUR", 2, "12.51"));
        var below = await SubmittedOwnClaimAsync(run, "below");
        await using (var first = run.Open(ApproverA, [Approve], ["SENTETIK"]))
            Assert.Equal(FinanceExpenseClaimStatusV1.Approved, (await first.Service.DecideAsync(first.Context, new("SENTETIK-below"),
                new(below, "2", true, null), default)).Resource!.Status);
        run.Matrix = Matrix(("SENTETIK-MUDUR", 2, "12.50"));
        var equal = await SubmittedOwnClaimAsync(run, "equal");
        await using (var first = run.Open(ApproverA, [Approve], ["SENTETIK"]))
            Assert.Equal(FinanceExpenseClaimStatusV1.FirstApproved, (await first.Service.DecideAsync(first.Context, new("SENTETIK-equal"),
                new(equal, "2", true, null), default)).Resource!.Status);

        // At the second step a rejection is the rule role's too; an unreadable matrix refuses it (503) and stores nothing.
        const string rejected = "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.expense-claim.rejected.v1'";
        await using (var wrongRole = run.Open(ApproverB, [Approve], ["SENTETIK"]))
        {
            var answer = await wrongRole.Service.DecideAsync(wrongRole.Context, new("SENTETIK-rw"), new(equal, "3", false, "SENTETIK ret"), default);
            Assert.Equal((CommandOutcome.Denied, FinanceExpenseClaimCodesV1.ApproverRoleMismatch), (answer.Outcome, answer.Code));
        }
        var basis = run.Matrix;
        run.Matrix = new(SettingsFinancePolicyReadOutcomeV1.Unavailable, null, [], SettingsFinancePolicyCodesV1.Unavailable);
        await using (var manager = run.Open(ManagerUser, [Approve], ["SENTETIK-MUDUR"]))
        {
            var answer = await manager.Service.DecideAsync(manager.Context, new("SENTETIK-ru"), new(equal, "3", false, "SENTETIK ret"), default);
            Assert.Equal((CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable), (answer.Outcome, answer.Code));
        }
        Assert.Equal(0, await run.ScalarAsync<int>(rejected));
        run.Matrix = basis;
        await using (var manager = run.Open(ManagerUser, [Approve], ["SENTETIK-MUDUR"]))
            Assert.Equal(FinanceExpenseClaimStatusV1.Rejected, (await manager.Service.DecideAsync(manager.Context, new("SENTETIK-rok"),
                new(equal, "3", false, "SENTETIK ret"), default)).Resource!.Status);
        Assert.Equal(1, await run.ScalarAsync<int>(rejected));
    }

    [SqlServerFact]
    public async Task A_user_linked_to_the_employee_after_the_draft_cannot_decide_and_the_inbox_excludes_or_fails_closed()
    {
        await using var run = await Run.StartAsync();
        var claimId = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, Manage))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Service.SaveDraftAsync(finance.Context, new("SENTETIK-l1"),
                Draft(claimId, null, receipt: true) with { EmployeeId = Driver }, default)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Service.SubmitAsync(finance.Context, new("SENTETIK-l2"),
                new(claimId, "1", "SENTETIK gönder"), default)).Outcome);
        }
        Assert.Equal(1, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.ExpenseClaims WHERE Id = '{claimId}' AND EmployeeUserId IS NULL"));

        // The driver is linked to ApproverA after the draft: ApproverA is excluded in the command and in the inbox.
        run.DriverUser = ApproverA;
        await using (var linked = run.Open(ApproverA, [Approve], ["SENTETIK"]))
        {
            var answer = await linked.Service.DecideAsync(linked.Context, new("SENTETIK-l3"), new(claimId, "2", true, null), default);
            Assert.Equal((CommandOutcome.Denied, FinanceExpenseClaimCodesV1.DeciderExcluded), (answer.Outcome, answer.Code));
            var inbox = new GoymenERP.BuildingBlocks.Work.WorkInboxSourceContextV1(Company, ApproverA.ToString("D"), "SENTETIK-inbox", null);
            var list = await linked.Inbox.ListPendingAsync(inbox, 10, default);
            Assert.True(Assert.Single(list.Items!).Excludes(ApproverA.ToString("D")));
            var snapshot = await linked.Inbox.ReadDecisionAsync(inbox, claimId, default);
            Assert.True(snapshot!.Item.Excludes(ApproverA.ToString("D")));

            // When the Organization owner cannot answer, the inbox is unavailable and the command refuses (503).
            run.EmployeesAnswer = false;
            Assert.Equal(GoymenERP.BuildingBlocks.Work.NativeApprovalQueueOutcomeV1.Unavailable,
                (await linked.Inbox.ListPendingAsync(inbox, 10, default)).Outcome);
            await Assert.ThrowsAsync<InvalidOperationException>(() => linked.Inbox.ReadDecisionAsync(inbox, claimId, default));
            run.EmployeesAnswer = true;
        }
        await using (var other = run.Open(ApproverB, [Approve], ["SENTETIK"]))
        {
            run.EmployeesAnswer = false;
            var answer = await other.Service.DecideAsync(other.Context, new("SENTETIK-l4"), new(claimId, "2", true, null), default);
            Assert.Equal((CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable), (answer.Outcome, answer.Code));
            run.EmployeesAnswer = true;
        }

        // Relinked to ApproverB: ApproverB is now excluded and ApproverA (no longer linked, never stored) may decide.
        run.DriverUser = ApproverB;
        await using (var relinked = run.Open(ApproverB, [Approve], ["SENTETIK"]))
            Assert.Equal(FinanceExpenseClaimCodesV1.DeciderExcluded, (await relinked.Service.DecideAsync(relinked.Context,
                new("SENTETIK-l5"), new(claimId, "2", true, null), default)).Code);
        await using (var former = run.Open(ApproverA, [Approve], ["SENTETIK"]))
            Assert.Equal(FinanceExpenseClaimStatusV1.Approved, (await former.Service.DecideAsync(former.Context,
                new("SENTETIK-l6"), new(claimId, "2", true, null), default)).Resource!.Status);
    }

    [SqlServerFact]
    public async Task Losing_the_rule_role_before_the_save_refuses_the_second_step_and_stores_nothing()
    {
        await using var run = await Run.StartAsync();
        run.Matrix = Matrix(("SENTETIK-MUDUR", 2, "10"));
        var claimId = await SubmittedOwnClaimAsync(run, "late-role");
        await using (var first = run.Open(ApproverA, [Approve], ["SENTETIK"]))
            Assert.Equal(FinanceExpenseClaimStatusV1.FirstApproved, (await first.Service.DecideAsync(first.Context,
                new("SENTETIK-lr-1"), new(claimId, "2", true, null), default)).Resource!.Status);
        const string decided = "SELECT COUNT(*) FROM finance.ExpenseClaimCommands WHERE CommandName = N'finance.expense-claim.decide.v1'";
        var before = await run.ScalarAsync<int>(decided);

        // The first measurement carries the rule role; the one right before the save does not (approve and reject).
        foreach (var approve in new[] { true, false })
        {
            await using var manager = run.OpenWithRolesLater(ManagerUser, [Approve], ["SENTETIK-MUDUR"], ["SENTETIK"], 1);
            var answer = await manager.Service.DecideAsync(manager.Context, new($"SENTETIK-lr-{approve}"),
                new(claimId, "3", approve, approve ? null : "SENTETIK ret"), default);
            Assert.Equal((CommandOutcome.Denied, FinanceExpenseClaimCodesV1.ApproverRoleMismatch), (answer.Outcome, answer.Code));
        }
        Assert.Equal(before, await run.ScalarAsync<int>(decided));
        Assert.Equal(3L, await run.ScalarAsync<long>($"SELECT Version FROM finance.ExpenseClaims WHERE Id = '{claimId}'"));
    }

    [SqlServerFact]
    public async Task The_approver_reads_the_lines_of_a_waiting_claim_only_and_writes_nothing()
    {
        await using var run = await Run.StartAsync();
        var claimId = await SubmittedOwnClaimAsync(run, "view");
        const string commands = "SELECT COUNT(*) FROM finance.ExpenseClaimCommands";
        var before = await run.ScalarAsync<int>(commands);
        await using (var approver = run.Open(ApproverA, [Approve], ["SENTETIK"]))
        {
            var view = await approver.Service.GetForDecisionAsync(approver.Context, claimId, default);
            Assert.Equal(ReadOutcome.Found, view.Outcome);
            var line = Assert.Single(view.Value!.Claim.Lines);
            Assert.Equal(("12.5", FinanceExpenseClaimStatusV1.Submitted), (view.Value.Claim.Total, view.Value.Claim.Status));
            Assert.NotNull(line.Receipt);
            Assert.Equal(line.ExpenseItemId, Assert.Single(view.Value.ExpenseItems).Id);
            Assert.Equal(line.CostCenterId, Assert.Single(view.Value.CostCenters).Id);
            // The approver's ordinary claim read stays closed (no own/manage name).
            Assert.Equal(ReadOutcome.Denied, (await approver.Service.GetAsync(approver.Context, claimId, default)).Outcome);
        }

        // No approve name → Denied; the claim's own employee user (excluded) → NotFound; another company → NotFound.
        await using (var noName = run.Open(ApproverB, Manage))
            Assert.Equal(ReadOutcome.Denied, (await noName.Service.GetForDecisionAsync(noName.Context, claimId, default)).Outcome);
        await using (var maker = run.Open(ClerkUser, [Own, Approve], ["SENTETIK"]))
            Assert.Equal(ReadOutcome.NotFound, (await maker.Service.GetForDecisionAsync(maker.Context, claimId, default)).Outcome);
        await using (var foreign = run.Open(ApproverA, [Approve], ["SENTETIK"], OtherCompany))
            Assert.Equal(ReadOutcome.NotFound, (await foreign.Service.GetForDecisionAsync(foreign.Context, claimId, default)).Outcome);
        // Losing the approve name before the answer → Denied.
        await using (var losing = run.Open(ApproverA, [Approve], [], 1))
            Assert.Equal(ReadOutcome.Denied, (await losing.Service.GetForDecisionAsync(losing.Context, claimId, default)).Outcome);

        // A draft or a decided claim is not a decision view.
        var draftId = Guid.NewGuid();
        await using (var clerk = run.Open(ClerkUser, Own))
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-v-1"),
                Draft(draftId, null, receipt: true), default)).Outcome);
        await using (var approver = run.Open(ApproverA, [Approve], ["SENTETIK"]))
        {
            Assert.Equal(ReadOutcome.NotFound, (await approver.Service.GetForDecisionAsync(approver.Context, draftId, default)).Outcome);
            Assert.Equal(FinanceExpenseClaimStatusV1.Approved, (await approver.Service.DecideAsync(approver.Context,
                new("SENTETIK-v-2"), new(claimId, "2", true, null), default)).Resource!.Status);
        }
        await using (var other = run.Open(ApproverB, [Approve], ["SENTETIK"]))
            Assert.Equal(ReadOutcome.NotFound, (await other.Service.GetForDecisionAsync(other.Context, claimId, default)).Outcome);
        Assert.Equal(before + 2, await run.ScalarAsync<int>(commands)); // the draft save and the decision only
    }

    [SqlServerFact]
    public async Task A_first_approved_claim_is_viewed_and_offered_only_to_the_rule_role_of_its_recorded_matrix()
    {
        await using var run = await Run.StartAsync();
        run.Matrix = Matrix(("SENTETIK-MUDUR", 2, "10"));
        var claimId = await SubmittedOwnClaimAsync(run, "step-view");
        await using (var first = run.Open(ApproverA, [Approve], ["SENTETIK"]))
            Assert.Equal(FinanceExpenseClaimStatusV1.FirstApproved, (await first.Service.DecideAsync(first.Context,
                new("SENTETIK-sv-1"), new(claimId, "2", true, null), default)).Resource!.Status);
        var otherInbox = new GoymenERP.BuildingBlocks.Work.WorkInboxSourceContextV1(Company, ApproverB.ToString("D"), "SENTETIK-inbox", null);
        var managerInbox = new GoymenERP.BuildingBlocks.Work.WorkInboxSourceContextV1(Company, ManagerUser.ToString("D"), "SENTETIK-inbox", null);

        // A holder of approve without the rule role neither sees nor is offered the second step.
        await using (var other = run.Open(ApproverB, [Approve], ["SENTETIK"]))
        {
            Assert.Equal(ReadOutcome.NotFound, (await other.Service.GetForDecisionAsync(other.Context, claimId, default)).Outcome);
            Assert.Empty((await other.Inbox.ListPendingAsync(otherInbox, 10, default)).Items!);
            Assert.Null(await other.Inbox.ReadDecisionAsync(otherInbox, claimId, default));
        }
        await using (var manager = run.Open(ManagerUser, [Approve], ["SENTETIK-MUDUR"]))
        {
            Assert.Equal(ReadOutcome.Found, (await manager.Service.GetForDecisionAsync(manager.Context, claimId, default)).Outcome);
            Assert.Equal(claimId, Assert.Single((await manager.Inbox.ListPendingAsync(managerInbox, 10, default)).Items!).ItemId);
            Assert.NotNull(await manager.Inbox.ReadDecisionAsync(managerInbox, claimId, default));
        }

        // The recorded matrix changed: nobody is offered or shown the waiting second step; an unreadable matrix is unavailable.
        run.Matrix = Matrix(4, null, ("SENTETIK-MUDUR", 2, "10"));
        await using (var manager = run.Open(ManagerUser, [Approve], ["SENTETIK-MUDUR"]))
        {
            Assert.Equal(ReadOutcome.NotFound, (await manager.Service.GetForDecisionAsync(manager.Context, claimId, default)).Outcome);
            Assert.Empty((await manager.Inbox.ListPendingAsync(managerInbox, 10, default)).Items!);
        }
        run.Matrix = new(SettingsFinancePolicyReadOutcomeV1.Unavailable, null, [], SettingsFinancePolicyCodesV1.Unavailable);
        await using (var manager = run.Open(ManagerUser, [Approve], ["SENTETIK-MUDUR"]))
        {
            Assert.Equal(ReadOutcome.Unavailable, (await manager.Service.GetForDecisionAsync(manager.Context, claimId, default)).Outcome);
            Assert.Equal(GoymenERP.BuildingBlocks.Work.NativeApprovalQueueOutcomeV1.Unavailable,
                (await manager.Inbox.ListPendingAsync(managerInbox, 10, default)).Outcome);
        }
    }

    [SqlServerFact]
    public async Task A_decision_key_reused_by_another_actor_is_an_idempotency_conflict_and_stores_nothing()
    {
        await using var run = await Run.StartAsync();
        var claimId = await SubmittedOwnClaimAsync(run, "key");
        await using (var first = run.Open(ApproverA, [Approve], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await first.Service.DecideAsync(first.Context, new("SENTETIK-shared-key"),
                new(claimId, "2", true, null), default)).Outcome);
        await using (var other = run.Open(ApproverB, [Approve], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.IdempotencyConflict, (await other.Service.DecideAsync(other.Context, new("SENTETIK-shared-key"),
                new(claimId, "2", true, null), default)).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimCommands WHERE CommandName = N'finance.expense-claim.decide.v1'"));
    }

    [SqlServerFact]
    public async Task Two_concurrent_approvals_of_the_same_claim_store_one_decision()
    {
        await using var run = await Run.StartAsync();
        var claimId = await SubmittedOwnClaimAsync(run, "race");
        await using var first = run.Open(ApproverA, [Approve], ["SENTETIK"]);
        await using var second = run.Open(ApproverB, [Approve], ["SENTETIK"]);
        var answers = await Task.WhenAll(
            Task.Run(() => first.Service.DecideAsync(first.Context, new("SENTETIK-race-a"), new(claimId, "2", true, null), default)),
            Task.Run(() => second.Service.DecideAsync(second.Context, new("SENTETIK-race-b"), new(claimId, "2", true, null), default)));
        Assert.Single(answers, answer => answer.Outcome == CommandOutcome.Succeeded);
        Assert.All(answers.Where(answer => answer.Outcome != CommandOutcome.Succeeded),
            answer => Assert.Contains(answer.Outcome, new[] { CommandOutcome.VersionConflict, CommandOutcome.Unavailable }));
        Assert.Equal((1, 1, 3L), (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimCommands WHERE CommandName = N'finance.expense-claim.decide.v1'"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.expense-claim.approved.v1'"),
            await run.ScalarAsync<long>($"SELECT Version FROM finance.ExpenseClaims WHERE Id = '{claimId}'")));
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

    private static SettingsFinanceApprovalPolicyReadV1 Matrix(params (string Role, int Step, string Threshold)[] rules) =>
        Matrix(3, null, rules);

    private static SettingsFinanceApprovalPolicyReadV1 Matrix(long version, Guid? id, params (string Role, int Step, string Threshold)[] rules)
    {
        var policyId = id ?? Guid.Parse("f3850000-0000-4000-8000-000000000041");
        var rows = rules.Select((rule, index) => new SettingsFinanceApprovalRuleV1(Guid.NewGuid(), Approve, Currency,
            Guid.Parse($"f3850000-0000-4000-8000-0000000000{50 + index}"), rule.Role, "1", rule.Step, rule.Threshold)).ToArray();
        var policy = new SettingsFinanceApprovalPolicyV1(Company, policyId, version, 1, SettingsFinancePolicyStateV1.Published,
            new(2026, 1, 1), null, null, "SENTETIK", DateTimeOffset.UnixEpoch, "SENTETIK", DateTimeOffset.UnixEpoch, "SENTETIK", rows);
        return new(SettingsFinancePolicyReadOutcomeV1.Available, policy, rows, null);
    }
}
