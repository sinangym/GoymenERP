using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>FNS-D249 inceleme on real SQL: a claim's payment races its rejection, and two second payments race. SENTETIK.</summary>
public sealed partial class FinanceExpenseClaimSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_second_payment_racing_the_rejection_of_the_first_never_pays_while_the_receivable_opens_once()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var cash = await FundedCashAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);
        var claim = await ApprovedClaimAsync(run, "500", "rr-claim");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordClaimPaymentAsync(finance.Context, new("SENTETIK-rr-1"),
                ClaimPay(claim, cash, "500", day), default)).Outcome);
        var payment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.ExpenseClaimCashPayments WHERE ClaimId = '{claim}'");

        await using var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]);
        await using var finance2 = run.Open(ManagerUser, [RecordPayment], ["SENTETIK"]);
        var both = await Task.WhenAll(
            Task.Run(async () => (object)await checker.Advances.DecideClaimPaymentAsync(checker.Context, new("SENTETIK-rr-no"),
                new(payment, "1", false, "SENTETIK yanlış"), default)),
            Task.Run(async () => (object)await finance2.Advances.RecordClaimPaymentAsync(finance2.Context, new("SENTETIK-rr-2"),
                ClaimPay(claim, cash, "500", day), default)));
        // Whatever the order: the rejection stands, the second payment is refused (the first still waits, or the receivable is
        // open), one receivable of 500 exists and the cash paid out once.
        Assert.Equal(FinanceEmployeeAdvanceMovementStatusV1.Rejected, Assert.IsType<FinanceExpenseClaimPaymentResultV1>(both[0]).Resource!.Status);
        Assert.NotEqual(CommandOutcome.Succeeded, Assert.IsType<FinanceExpenseClaimPaymentResultV1>(both[1]).Outcome);
        Assert.Equal((1, 1), (await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.ExpenseClaimCashPayments WHERE ClaimId = '{claim}'"),
            await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvances WHERE ReceivableSourceId = '{payment}' AND RemainingText = '500'")));
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal("19500", await BalanceAsync(finance, cash));
    }

    [SqlServerFact]
    public async Task Two_second_payments_of_a_claim_whose_receivable_was_refunded_pay_it_exactly_once()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var cash = await FundedCashAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);
        var claim = await ApprovedClaimAsync(run, "500", "rr2-claim");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordClaimPaymentAsync(finance.Context, new("SENTETIK-rr2-1"),
                ClaimPay(claim, cash, "500", day), default)).Outcome);
        var payment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.ExpenseClaimCashPayments WHERE ClaimId = '{claim}'");
        await using (var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Advances.DecideClaimPaymentAsync(checker.Context, new("SENTETIK-rr2-no"),
                new(payment, "1", false, "SENTETIK yanlış"), default)).Outcome);
        var receivable = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvances WHERE ReceivableSourceId = '{payment}'");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-rr2-back"),
                Refund(receivable, "1", cash, "500", day), default)).Outcome);
        // kural: the receivable is paid back once an independent person approved the refund.
        await ApproveRefundAsync(run, receivable, "rr2");

        await using var first = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]);
        await using var second = run.Open(ManagerUser, [RecordPayment], ["SENTETIK"]);
        var answers = await Task.WhenAll(
            Task.Run(() => first.Advances.RecordClaimPaymentAsync(first.Context, new("SENTETIK-rr2-a"), ClaimPay(claim, cash, "500", day), default)),
            Task.Run(() => second.Advances.RecordClaimPaymentAsync(second.Context, new("SENTETIK-rr2-b"), ClaimPay(claim, cash, "500", day), default)));
        Assert.Single(answers, answer => answer.Outcome == CommandOutcome.Succeeded);
        Assert.Equal(2, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.ExpenseClaimCashPayments WHERE ClaimId = '{claim}'"));
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal("19500", await BalanceAsync(finance, cash));
    }
}
