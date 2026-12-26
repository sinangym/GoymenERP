using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D252 on real SQL: a second person cancels an approved, unpaid advance with a reason, and reverses an approved cash payment
/// made from the wrong account while nothing of it was used. Accounts, people and amounts are SENTETIK.
/// </summary>
public sealed partial class FinanceExpenseClaimSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_second_person_cancels_an_approved_unpaid_advance_with_a_reason_and_it_leaves_the_open_balance_at_once()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("10000");
        var advance = await ApprovedAdvanceAsync(run, Clerk, "6000", "d252-c");

        // The preparer, the employee and a reason-less request never cancel; nothing is written.
        await using (var preparer = run.Open(FinanceUser, ApproveAdvance))
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.EarlierHandlerExcluded), Shape(await preparer.Advances.CancelAsync(
                preparer.Context, new("SENTETIK-d252-c-p"), new(advance, "2", "SENTETIK yanlış avans"), default)));
        await using (var employee = run.Open(ClerkUser, ApproveAdvance))
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.EarlierHandlerExcluded), Shape(await employee.Advances.CancelAsync(
                employee.Context, new("SENTETIK-d252-c-e"), new(advance, "2", "SENTETIK yanlış avans"), default)));
        // kural FNS-D282: the advance's own approver may cancel it (it replaces ASSUMPTION-FNSD252-1).
        await using (var approver = run.Open(ApproverA, ApproveAdvance))
        {
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RequestInvalid), Shape(await approver.Advances.CancelAsync(
                approver.Context, new("SENTETIK-d252-c-r"), new(advance, "2", "  "), default)));
            Assert.Equal(1, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvances WHERE Id = '{advance}' AND Status = 1"));

            // A limit of 10.000: a second 6.000 advance does not fit while the first is open.
            var second = await AdvanceDraftAsync(run, Clerk, "6000", "d252-c2");
            await using (var other = run.Open(ApproverB, ApproveAdvance))
                Assert.Equal(FinanceEmployeeAdvanceCodesV1.LimitExceeded, (await other.Advances.ApproveAsync(other.Context,
                    new("SENTETIK-d252-c2-a"), new(second, "1"), default)).Code);

            // Another approver is the second person: the cancellation keeps who, when and why, and replays without a second write.
            var request = new CancelFinanceEmployeeAdvanceV1(advance, "2", " SENTETIK yanlış çalışana açıldı ");
            var cancelled = await approver.Advances.CancelAsync(approver.Context, new("SENTETIK-d252-c-ok"), request, default);
            Assert.Equal((CommandOutcome.Succeeded, FinanceEmployeeAdvanceStatusV1.Cancelled, "3", "SENTETIK yanlış çalışana açıldı"),
                (cancelled.Outcome, cancelled.Resource!.Status, cancelled.Resource.Version, cancelled.Resource.Cancellation!.Reason));
            Assert.True((await approver.Advances.CancelAsync(approver.Context, new("SENTETIK-d252-c-ok"), request, default)).Replayed);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.StatusInvalid), Shape(await approver.Advances.CancelAsync(
                approver.Context, new("SENTETIK-d252-c-again"), new(advance, "3", "SENTETIK tekrar"), default)));
            var stage = Assert.Single((await approver.Advances.ListAsync(approver.Context, Clerk, default)).Value!, x => x.Advance.Id == advance);
            Assert.Equal(FinanceEmployeeAdvanceStageV1.Cancelled, stage.Stage);

            // It left the open balance at once: the second 6.000 now fits.
            await using (var other = run.Open(ApproverB, ApproveAdvance))
                Assert.Equal(CommandOutcome.Succeeded, (await other.Advances.ApproveAsync(other.Context, new("SENTETIK-d252-c2-b"),
                    new(second, "1"), default)).Outcome);
        }

        // A cancelled advance takes no money.
        var cash = await FundedCashAsync(run, "20000");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.PaymentStateInvalid, (await finance.Advances.RecordMovementAsync(finance.Context,
                new("SENTETIK-d252-c-pay"), Pay(advance, "3", cash, "6000", new DateOnly(2026, 12, 22)), default)).Code);
        Assert.Equal(("3", 1, 1), (await run.ScalarAsync<string>($"SELECT CONVERT(varchar(20), Version) FROM finance.EmployeeAdvances WHERE Id = '{advance}'"),
            await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvances WHERE Id = '{advance}' AND Status = 3 AND CancelledBy IS NOT NULL"),
            await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvanceCommands WHERE AdvanceId = '{advance}' AND CommandName = N'finance.employee-advance.cancel.v1'")));
        // The database holds the rule too: a cancelled row without its reason is refused.
        var bare = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            $"UPDATE finance.EmployeeAdvances SET CancelReason = NULL WHERE Id = '{advance}'"));
        Assert.Equal(547, bare.Number);
    }

    [SqlServerFact]
    public async Task A_paid_or_pending_advance_is_not_cancelled_and_a_rejected_payment_whose_money_stayed_keeps_it_uncancelled()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var day = new DateOnly(2026, 12, 22);
        var cash = await FundedCashAsync(run, "20000");
        var paid = await ApprovedAdvanceAsync(run, Clerk, "3000", "d252-l1");
        await PaidAsync(run, paid, "3000", cash, day, "d252-l1");
        var pending = await ApprovedAdvanceAsync(run, Clerk, "2000", "d252-l2");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-d252-l2-pay"),
                Pay(pending, "2", cash, "2000", day), default)).Outcome);

        await using (var approver = run.Open(ManagerUser, ApproveAdvance))
        {
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.CancelPaymentLive), Shape(await approver.Advances.CancelAsync(
                approver.Context, new("SENTETIK-d252-l1-c"), new(paid, "4", "SENTETIK iptal"), default)));
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.CancelPaymentLive), Shape(await approver.Advances.CancelAsync(
                approver.Context, new("SENTETIK-d252-l2-c"), new(pending, "3", "SENTETIK iptal"), default)));
        }

        // The pending payment is rejected — FNS-D284: its cash does not come back, the money stays with the employee, so the
        // advance stays open and is still not cancellable (the money comes back only by a refund).
        var movement = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{pending}'");
        await using (var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Advances.DecideMovementAsync(checker.Context, new("SENTETIK-d252-l2-no"),
                new(movement, "1", false, "SENTETIK yanlış"), default)).Outcome);
        await using (var approver = run.Open(ManagerUser, ApproveAdvance))
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.CancelPaymentLive), Shape(await approver.Advances.CancelAsync(
                approver.Context, new("SENTETIK-d252-l2-c2"), new(pending, "4", "SENTETIK iptal"), default)));
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal("15000", await BalanceAsync(finance, cash));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvances WHERE Status = 3"));
    }

    [SqlServerFact]
    public async Task A_paid_advance_is_never_reversed_and_its_money_comes_back_only_by_a_refund_an_independent_person_approves()
    {
        // kural: the cash or the bank rises only with money that really came back. The
        // D252 reversal put the cash back in the same save; it now refuses (422, no money effect) and names the refund.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var day = new DateOnly(2026, 12, 22);
        var wrong = await FundedCashAsync(run, "20000");
        var advance = await ApprovedAdvanceAsync(run, Clerk, "10000", "d252-r");
        await PaidAsync(run, advance, "10000", wrong, day, "d252-r");
        var payment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{advance}'");

        // Every person gets the same answer, nothing is written; another company does not find it.
        foreach (var (person, key) in new[] { (FinanceUser, "x"), (ApproverA, "a"), (ApproverB, "ok") })
            await using (var checker = run.Open(person, [ApprovePayment], ["SENTETIK"]))
                Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.ReversalUseRefund), MovementShape(await checker.Advances.ReversePaymentAsync(
                    checker.Context, new($"SENTETIK-d252-r-{key}"), new(payment, "2", "SENTETIK yanlış kasa"), default)));
        await using (var foreign = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"], OtherCompany))
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.NotFound), MovementShape(await foreign.Advances.ReversePaymentAsync(
                foreign.Context, new("SENTETIK-d252-r-f"), new(payment, "2", "SENTETIK yanlış kasa"), default)));
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RequestInvalid), MovementShape(await checker.Advances.ReversePaymentAsync(
                checker.Context, new("SENTETIK-d252-r-n"), new(payment, "2", ""), default)));
        await using (var finance = run.Open(FinanceUser, [RecordPayment, Manage], ["SENTETIK"]))
        {
            Assert.Equal("10000", await BalanceAsync(finance, wrong));
            var item = Assert.Single((await finance.Advances.ListAsync(finance.Context, null, default)).Value!);
            Assert.Equal(("10000", FinanceEmployeeAdvanceStageV1.Open), (item.Advance.Remaining, item.Stage));
        }
        Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements WHERE Id = '{payment}' AND Status <> 2"));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = N'finance.employee-advance.payment-reversed.v1'"));

        // The money comes back by a refund of 4.000: once an independent person approves it, the till holds +4.000 and 6.000 is open.
        var refund = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-d252-r-back"),
                Refund(advance, "4", wrong, "4000", day) with { MovementId = refund }, default)).Outcome);
        await using (var advanceApprover = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.EarlierHandlerExcluded, (await advanceApprover.Advances.DecideMovementAsync(
                advanceApprover.Context, new("SENTETIK-d252-r-back-a"), new(refund, "1", true, null), default)).Code);
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceMovementStatusV1.Approved, (await checker.Advances.DecideMovementAsync(checker.Context,
                new("SENTETIK-d252-r-back-ok"), new(refund, "1", true, null), default)).Resource!.Status);
        await using (var finance = run.Open(FinanceUser, [RecordPayment, Manage], ["SENTETIK"]))
        {
            Assert.Equal("14000", await BalanceAsync(finance, wrong));
            var item = Assert.Single((await finance.Advances.ListAsync(finance.Context, null, default)).Value!);
            Assert.Equal(("6000", FinanceEmployeeAdvanceStageV1.PartlySettled, "4000"), (item.Advance.Remaining, item.Stage, item.RefundTotal));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements WHERE Status = 4"));
    }

    [SqlServerFact]
    public async Task A_payment_from_the_wrong_till_is_fixed_by_a_refund_and_a_new_advance_from_the_right_till_counted_once()
    {
        // proje kuralı: no reversal; first the refund into till A, then a new advance paid from till B. The limit sees
        // the employee's 10.000 once (10.000 limit: the new advance fits only because the refunded one no longer counts).
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("10000");
        var day = new DateOnly(2026, 12, 22);
        var tillA = await FundedCashAsync(run, "20000");
        var tillB = await FundedCashAsync(run, "20000");
        var first = await ApprovedAdvanceAsync(run, Clerk, "10000", "d252-w1");
        await PaidAsync(run, first, "10000", tillA, day, "d252-w1");
        var payment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{first}'");
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.ReversalUseRefund), MovementShape(await checker.Advances.ReversePaymentAsync(
                checker.Context, new("SENTETIK-d252-w1-r"), new(payment, "2", "SENTETIK yanlış kasa"), default)));

        // Step 1: the refund into till A, approved by an independent person: till A +10.000, the first advance closes as refunded.
        var refund = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-d252-w1-back"),
                Refund(first, "4", tillA, "10000", day) with { MovementId = refund }, default)).Outcome);
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Advances.DecideMovementAsync(checker.Context, new("SENTETIK-d252-w1-back-ok"),
                new(refund, "1", true, null), default)).Outcome);

        // Step 2: a new 10.000 advance: its check sees 0 open (not 10.000), it is approved and paid from till B.
        var second = await AdvanceDraftAsync(run, Clerk, "10000", "d252-w2");
        await using (var approver = run.Open(ApproverA, ApproveAdvance))
        {
            var check = (await approver.Advances.ApprovalCheckAsync(approver.Context, second, default)).Value!;
            Assert.Equal(("0", false), (check.Limit!.OpenBalance, check.LimitExceeded));
            Assert.Equal(CommandOutcome.Succeeded, (await approver.Advances.ApproveAsync(approver.Context, new("SENTETIK-d252-w2-a"),
                new(second, "1"), default)).Outcome);
        }
        await PaidAsync(run, second, "10000", tillB, day, "d252-w2");
        await using (var finance = run.Open(FinanceUser, [RecordPayment, Manage], ["SENTETIK"]))
        {
            Assert.Equal(("20000", "10000"), (await BalanceAsync(finance, tillA), await BalanceAsync(finance, tillB)));
            var items = (await finance.Advances.ListAsync(finance.Context, null, default)).Value!;
            Assert.Equal(FinanceEmployeeAdvanceStageV1.Refunded, items.Single(x => x.Advance.Id == first).Stage);
            Assert.Equal(("10000", FinanceEmployeeAdvanceStageV1.Open), (items.Single(x => x.Advance.Id == second).Advance.Remaining,
                items.Single(x => x.Advance.Id == second).Stage));
        }
        Assert.Equal(10000m, await run.ScalarAsync<decimal>(
            "SELECT SUM(CAST(RemainingText AS decimal(19,4))) FROM finance.EmployeeAdvances WHERE Status = 1"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements WHERE Status = 4"));
    }

    [SqlServerFact]
    public async Task A_used_or_bank_payment_is_not_reversed_either_and_the_down_refuses_while_a_cancellation_exists()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var day = new DateOnly(2026, 12, 22);
        var cash = await FundedCashAsync(run, "20000");
        var guard = Assert.IsType<SqlOperation>(new AddEmployeeAdvanceCancellationAndReversal().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        // A used payment (a refund follows) and a bank payment: the same 422 to the refund, nothing written.
        var used = await ApprovedAdvanceAsync(run, Clerk, "4000", "d252-u");
        await PaidAsync(run, used, "4000", cash, day, "d252-u");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-d252-u-ref"),
                Refund(used, "4", cash, "100", day), default)).Outcome);
        var usedPayment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{used}' AND Kind = 1");
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.ReversalUseRefund), MovementShape(await checker.Advances.ReversePaymentAsync(
                checker.Context, new("SENTETIK-d252-u-r"), new(usedPayment, "2", "SENTETIK yanlış"), default)));
        var bankish = await ApprovedAdvanceAsync(run, Clerk, "1000", "d252-b");
        await PaidAsync(run, bankish, "1000", cash, day, "d252-b");
        var bankPayment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{bankish}' AND Kind = 1");
        await run.ExecuteAsync($"UPDATE finance.EmployeeAdvanceMovements SET SourceKind = {ExpensePaymentSourceKinds.Bank} WHERE Id = '{bankPayment}'");
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.ReversalUseRefund), MovementShape(await checker.Advances.ReversePaymentAsync(
                checker.Context, new("SENTETIK-d252-b-r"), new(bankPayment, "2", "SENTETIK yanlış"), default)));
        // A refund is no payment: not reversed either.
        var refundId = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{used}' AND Kind = 2");
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.ReversalNotAllowed), MovementShape(await checker.Advances.ReversePaymentAsync(
                checker.Context, new("SENTETIK-d252-rf-r"), new(refundId, "1", "SENTETIK yanlış"), default)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements WHERE Status = 4"));
        await run.ExecuteAsync(guard);

        // One cancelled advance holds the forward-fix guard.
        var unpaid = await ApprovedAdvanceAsync(run, Clerk, "500", "d252-g");
        await using (var approver = run.Open(ManagerUser, ApproveAdvance))
            Assert.Equal(CommandOutcome.Succeeded, (await approver.Advances.CancelAsync(approver.Context, new("SENTETIK-d252-g-c"),
                new(unpaid, "2", "SENTETIK iptal"), default)).Outcome);
        Assert.Equal(52735, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvances WHERE Status = 3"));
    }

    [SqlServerFact]
    public async Task A_cancellation_and_a_payment_of_one_advance_at_once_leave_either_a_cancelled_unpaid_advance_or_a_paid_one()
    {
        // inceleme (race): the two commands read the advance and its movements under SERIALIZABLE; never a cancelled advance
        // with a live payment, never cash out of a cancelled advance.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("10000");
        var cash = await FundedCashAsync(run, "20000");
        var advance = await ApprovedAdvanceAsync(run, Clerk, "5000", "d252-race");
        await using var canceller = run.Open(ManagerUser, ApproveAdvance);
        await using var payer = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]);
        var both = await Task.WhenAll(
            Task.Run(async () => (object)await canceller.Advances.CancelAsync(canceller.Context, new("SENTETIK-d252-race-c"),
                new(advance, "2", "SENTETIK iptal"), default)),
            Task.Run(async () => (object)await payer.Advances.RecordMovementAsync(payer.Context, new("SENTETIK-d252-race-p"),
                Pay(advance, "2", cash, "5000", new DateOnly(2026, 12, 22)), default)));
        var cancelled = Assert.IsType<FinanceEmployeeAdvanceCommandResultV1>(both[0]).Outcome == CommandOutcome.Succeeded;
        var paid = Assert.IsType<FinanceEmployeeAdvanceMovementResultV1>(both[1]).Outcome == CommandOutcome.Succeeded;
        Assert.True(cancelled ^ paid, $"cancelled={cancelled} paid={paid}");
        Assert.Equal(paid ? (0, 1, "15000") : (1, 0, "20000"), (
            await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvances WHERE Id = '{advance}' AND Status = 3"),
            await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{advance}'"),
            await BalanceAsync(payer, cash)));
    }

    private static (CommandOutcome, string?) Shape(FinanceEmployeeAdvanceCommandResultV1 result) => (result.Outcome, result.Code);

    private static (CommandOutcome, string?) MovementShape(FinanceEmployeeAdvanceMovementResultV1 result) => (result.Outcome, result.Code);
}
