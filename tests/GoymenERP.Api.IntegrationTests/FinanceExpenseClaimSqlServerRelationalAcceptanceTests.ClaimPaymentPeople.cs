using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// inceleme (İP-15 ba10b56c) on real SQL. P2-1: the four people of a claim's cash payment (the employee never records or
/// decides it, its recorder never decides it, a fourth person does). P3-1 (FNS-D142; S28/S34 say nothing of it): a claim's
/// cash waits while an advance payment of the employee waits for its decision. P3-3: the offset is dated on the business day
/// and refused in a closed period. Accounts, people and amounts are SENTETIK.
/// </summary>
public sealed partial class FinanceExpenseClaimSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_claim_cash_payment_is_never_recorded_or_decided_by_its_employee_nor_decided_by_its_recorder_and_a_fourth_person_approves_it()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var cash = await FundedCashAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);
        var claim = await ApprovedClaimAsync(run, "700", "people-claim");

        // The employee (Clerk, linked to ClerkUser) does not record the payment of their own claim.
        await using (var employee = run.Open(ClerkUser, [RecordPayment, ApprovePayment], ["SENTETIK"]))
        {
            var own = await employee.Advances.RecordClaimPaymentAsync(employee.Context, new("SENTETIK-people-emp-r"), ClaimPay(claim, cash, "700", day), default);
            Assert.Equal((CommandOutcome.Denied, FinanceEmployeeAdvanceCodesV1.ActorExcluded), (own.Outcome, own.Code));
        }
        Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.ExpenseClaimCashPayments WHERE ClaimId = '{claim}'"));

        Guid payment;
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var paid = await finance.Advances.RecordClaimPaymentAsync(finance.Context, new("SENTETIK-people-r"), ClaimPay(claim, cash, "700", day), default);
            Assert.Equal((CommandOutcome.Succeeded, FinanceEmployeeAdvanceMovementStatusV1.Pending), (paid.Outcome, paid.Resource!.Status));
            payment = paid.Resource.Id;
        }

        // Its recorder decides it neither way; the employee decides it neither way.
        foreach (var (actor, name) in new[] { (FinanceUser, "recorder"), (ClerkUser, "employee") })
        {
            await using var scope = run.Open(actor, [ApprovePayment], ["SENTETIK"]);
            var approve = await scope.Advances.DecideClaimPaymentAsync(scope.Context, new($"SENTETIK-people-{name}-a"), new(payment, "1", true, null), default);
            var reject = await scope.Advances.DecideClaimPaymentAsync(scope.Context, new($"SENTETIK-people-{name}-n"),
                new(payment, "1", false, "SENTETIK ret"), default);
            Assert.Equal((CommandOutcome.Denied, FinanceEmployeeAdvanceCodesV1.ActorExcluded), (approve.Outcome, approve.Code));
            Assert.Equal((CommandOutcome.Denied, FinanceEmployeeAdvanceCodesV1.ActorExcluded), (reject.Outcome, reject.Code));
        }
        Assert.Equal(1, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.ExpenseClaimCashPayments WHERE Id = '{payment}'"
            + " AND Version = 1 AND DecidedBy IS NULL AND ReversalOn IS NULL"));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = N'finance.expense-claim.payment-rejection-reversed.v1'"));
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal("19300", await BalanceAsync(finance, cash));

        // A fourth person (neither the employee, the recorder nor the claim's own people) approves it.
        await using (var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
        {
            var approved = await checker.Advances.DecideClaimPaymentAsync(checker.Context, new("SENTETIK-people-ok"), new(payment, "1", true, null), default);
            Assert.Equal((CommandOutcome.Succeeded, FinanceEmployeeAdvanceMovementStatusV1.Approved), (approved.Outcome, approved.Resource!.Status));
        }
        Assert.Equal(ApproverA.ToString("D"), await run.ScalarAsync<string>($"SELECT DecidedBy FROM finance.ExpenseClaimCashPayments WHERE Id = '{payment}'"));
    }

    [SqlServerFact]
    public async Task A_claim_cash_payment_waits_while_an_advance_payment_of_the_employee_waits_and_goes_on_once_it_is_decided()
    {
        // inceleme: 5.000 advance payment waiting + 5.500 claim paid in full in cash would give the employee 10.500.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var cash = await FundedCashAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);
        var advance = await ApprovedAdvanceAsync(run, Clerk, "5000", "wait-adv");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-wait-pay"),
                Pay(advance, "2", cash, "5000", day), default)).Outcome);
        var claim = await ApprovedClaimAsync(run, "5500", "wait-claim");

        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var early = await finance.Advances.RecordClaimPaymentAsync(finance.Context, new("SENTETIK-wait-cp"), ClaimPay(claim, cash, "5500", day), default);
            Assert.Equal((CommandOutcome.VersionConflict, FinanceEmployeeAdvanceCodesV1.ClaimAdvancePaymentPending), (early.Outcome, early.Code));
            Assert.Equal("15000", await BalanceAsync(finance, cash));
        }
        Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.ExpenseClaimCashPayments WHERE ClaimId = '{claim}'"));

        // The advance payment is approved: offset first, then the 500 rest; 5.500 out of the cash in all, never 10.500.
        var movement = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{advance}' AND Kind = 1");
        await using (var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Advances.DecideMovementAsync(checker.Context, new("SENTETIK-wait-pay-ok"),
                new(movement, "1", true, null), default)).Outcome);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.ClaimOffsetFirst, (await finance.Advances.RecordClaimPaymentAsync(finance.Context,
                new("SENTETIK-wait-cp2"), ClaimPay(claim, cash, "5500", day), default)).Code);
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.OffsetClaimAsync(finance.Context, new("SENTETIK-wait-off"),
                new(claim, "3"), default)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordClaimPaymentAsync(finance.Context, new("SENTETIK-wait-cp3"),
                ClaimPay(claim, cash, "500", day), default)).Outcome);
            Assert.Equal("14500", await BalanceAsync(finance, cash));
        }

        // Another employee: the waiting advance payment is rejected — FNS-D284 (FNS-D249's rule): the cash left, the employee keeps
        // the 1.000, so the claim is offset first against that open advance and nothing more leaves the cash.
        var other = await ApprovedAdvanceAsync(run, Colleague, "1000", "wait-adv-2");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-wait-pay-2"),
                Pay(other, "2", cash, "1000", day), default)).Outcome);
        var small = await ApprovedClaimAsync(run, "300", "wait-claim-2", OtherUser);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.ClaimAdvancePaymentPending, (await finance.Advances.RecordClaimPaymentAsync(finance.Context,
                new("SENTETIK-wait-cp4"), ClaimPay(small, cash, "300", day), default)).Code);
        var otherMovement = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{other}' AND Kind = 1");
        await using (var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Advances.DecideMovementAsync(checker.Context, new("SENTETIK-wait-pay-no"),
                new(otherMovement, "1", false, "SENTETIK yanlış kasa"), default)).Outcome);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.ClaimOffsetFirst, (await finance.Advances.RecordClaimPaymentAsync(finance.Context,
                new("SENTETIK-wait-cp5"), ClaimPay(small, cash, "300", day), default)).Code);
            var offset = await finance.Advances.OffsetClaimAsync(finance.Context, new("SENTETIK-wait-off2"), new(small, "3"), default);
            Assert.Equal((CommandOutcome.Succeeded, "300", "0"), (offset.Outcome, offset.Resource!.Offset, offset.Resource.Unoffset));
            Assert.Equal("13500", await BalanceAsync(finance, cash));
        }
        Assert.Equal("700", await run.ScalarAsync<string>($"SELECT RemainingText FROM finance.EmployeeAdvances WHERE Id = '{other}'"));
    }

    [SqlServerFact]
    public async Task An_advance_payment_decided_while_the_claim_cash_payment_is_recorded_never_lets_the_claim_be_paid_in_full()
    {
        // inceleme race: whichever runs first, the claim payment sees either the waiting advance payment (wait) or the paid
        // open advance (offset first); never the full 5.500 on top of the 5.000 advance.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var cash = await FundedCashAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);
        var advance = await ApprovedAdvanceAsync(run, Clerk, "5000", "race-adv");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-race-pay"),
                Pay(advance, "2", cash, "5000", day), default)).Outcome);
        var movement = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{advance}' AND Kind = 1");
        var claim = await ApprovedClaimAsync(run, "5500", "race-claim-full");

        await using var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]);
        await using var finance2 = run.Open(ManagerUser, [RecordPayment], ["SENTETIK"]);
        var both = await Task.WhenAll(
            Task.Run(async () => (object)await checker.Advances.DecideMovementAsync(checker.Context, new("SENTETIK-race-pay-ok"),
                new(movement, "1", true, null), default)),
            Task.Run(async () => (object)await finance2.Advances.RecordClaimPaymentAsync(finance2.Context, new("SENTETIK-race-cp"),
                ClaimPay(claim, cash, "5500", day), default)));
        var paid = Assert.IsType<FinanceExpenseClaimPaymentResultV1>(both[1]);
        Assert.NotEqual(CommandOutcome.Succeeded, paid.Outcome);
        Assert.True(paid.Code is FinanceEmployeeAdvanceCodesV1.ClaimAdvancePaymentPending or FinanceEmployeeAdvanceCodesV1.ClaimOffsetFirst
            || paid.Outcome == CommandOutcome.Unavailable, paid.Code);
        Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.ExpenseClaimCashPayments WHERE ClaimId = '{claim}'"));
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal("15000", await BalanceAsync(finance, cash));
    }

    [SqlServerFact]
    public async Task An_offset_is_dated_on_the_business_day_in_its_event_and_is_refused_in_a_closed_period()
    {
        // inceleme: 09:00 UTC on 22 December 2026 is 12:00 in Istanbul, the business day 22 December.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var cash = await FundedCashAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);
        var advance = await ApprovedAdvanceAsync(run, Clerk, "5000", "dated-adv");
        await PaidAsync(run, advance, "5000", cash, day, "dated");
        var claim = await ApprovedClaimAsync(run, "1200", "dated-claim");

        run.ClosedDay = day;
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var closed = await finance.Advances.OffsetClaimAsync(finance.Context, new("SENTETIK-dated-closed"), new(claim, "3"), default);
            Assert.Equal((CommandOutcome.ValidationFailed, RecordPeriodAnswer.PeriodNotOpenCode), (closed.Outcome, closed.Code));
        }
        Assert.Contains(day, run.PeriodDays);
        Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvanceOffsets WHERE ClaimId = '{claim}'"));
        Assert.Equal("5000", await run.ScalarAsync<string>($"SELECT RemainingText FROM finance.EmployeeAdvances WHERE Id = '{advance}'"));

        run.ClosedDay = null;
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var offset = await finance.Advances.OffsetClaimAsync(finance.Context, new("SENTETIK-dated-open"), new(claim, "3"), default);
            Assert.Equal((CommandOutcome.Succeeded, (DateOnly?)day), (offset.Outcome, offset.Resource!.OffsetOn));
            Assert.Equal((DateOnly?)day, (await finance.Advances.OffsetClaimAsync(finance.Context, new("SENTETIK-dated-open"), new(claim, "3"), default))
                .Resource!.OffsetOn);
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = N'finance.employee-advance.claim-offset.v1'"
            + " AND JSON_VALUE(PayloadJson, '$.offset.offsetOn') = N'2026-12-22'"));
    }
}
