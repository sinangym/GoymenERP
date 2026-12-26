using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>FNS-D249 inceleme on real SQL: a receivable blocks the claim's second payment until its last kuruş is refunded. SENTETIK.</summary>
public sealed partial class FinanceExpenseClaimSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_receivable_refunded_but_one_kurus_still_blocks_the_claims_second_payment_and_the_last_kurus_frees_it()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var cash = await FundedCashAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);
        var claim = await ApprovedClaimAsync(run, "500", "k-claim");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordClaimPaymentAsync(finance.Context, new("SENTETIK-k-1"),
                ClaimPay(claim, cash, "500", day), default)).Outcome);
        var payment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.ExpenseClaimCashPayments WHERE ClaimId = '{claim}'");
        await using (var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceMovementStatusV1.Rejected, (await checker.Advances.DecideClaimPaymentAsync(checker.Context,
                new("SENTETIK-k-no"), new(payment, "1", false, "SENTETIK yanlış"), default)).Resource!.Status);
        var receivable = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvances WHERE ReceivableSourceId = '{payment}'");

        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-k-r1"),
                Refund(receivable, "1", cash, "499.99", day), default)).Outcome);
            // kural: it counts once an independent person approved it.
            await ApproveRefundAsync(run, receivable, "k-r1");
            Assert.Equal("0.01", await run.ScalarAsync<string>($"SELECT RemainingText FROM finance.EmployeeAdvances WHERE Id = '{receivable}'"));
            // One kuruş still owed: the claim is not paid a second time.
            Assert.Equal((CommandOutcome.VersionConflict, FinanceEmployeeAdvanceCodesV1.ClaimReceivableOpen),
                await RecordClaimPaymentOutcomeAsync(finance, "SENTETIK-k-2", ClaimPay(claim, cash, "500", day)));
            Assert.Equal(1, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.ExpenseClaimCashPayments WHERE ClaimId = '{claim}'"));
            // The last kuruş comes back: the claim is paid once more, for its whole amount.
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-k-r2"),
                Refund(receivable, "3", cash, "0.01", day), default)).Outcome);
            await ApproveRefundAsync(run, receivable, "k-r2");
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordClaimPaymentAsync(finance.Context, new("SENTETIK-k-3"),
                ClaimPay(claim, cash, "500", day), default)).Outcome);
            // 20.000 − 500 (rejected, owed) + 499,99 + 0,01 (refunded) − 500 (paid again).
            // The ledger keeps the scale of the kuruş movements.
            Assert.Equal("19500.00", await BalanceAsync(finance, cash));
        }
        Assert.Equal(2, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.ExpenseClaimCashPayments WHERE ClaimId = '{claim}'"));
    }
}
