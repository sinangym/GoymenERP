using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>kural FNS-D286 on real SQL: the advance limit counts the open debt once. SENTETIK.</summary>
public sealed partial class FinanceExpenseClaimSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_open_receivable_and_a_waiting_refund_count_toward_the_limit_once()
    {
        // 20.000 limit; a 6.000 claim payment rejected while the money was out is owed: 14.000 is left. A paid 3.000 advance
        // with a 1.000 refund still waiting for its approval still counts 3.000.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var cash = await FundedCashAsync(run, "30000");
        var day = new DateOnly(2026, 12, 22);
        var claim = await ApprovedClaimAsync(run, "6000", "d286-claim");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordClaimPaymentAsync(finance.Context, new("SENTETIK-d286-p"),
                ClaimPay(claim, cash, "6000", day), default)).Outcome);
        var payment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.ExpenseClaimCashPayments WHERE ClaimId = '{claim}'");
        await using (var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceMovementStatusV1.Rejected, (await checker.Advances.DecideClaimPaymentAsync(checker.Context,
                new("SENTETIK-d286-x"), new(payment, "1", false, "SENTETIK yanlış"), default)).Resource!.Status);

        // 6.000 owed + 14.001 is over the limit; 14.000 fits (the check shows the open balance with the debt).
        var over = await AdvanceDraftAsync(run, Clerk, "14001", "d286-over");
        await using (var approver = run.Open(ApproverB, ApproveAdvance))
        {
            var check = (await approver.Advances.ApprovalCheckAsync(approver.Context, over, default)).Value!;
            Assert.Equal(("6000", true), (check.Limit!.OpenBalance, check.LimitExceeded));
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.LimitExceeded, (await approver.Advances.ApproveAsync(approver.Context,
                new("SENTETIK-d286-over-a"), new(over, "1"), default)).Code);
        }
        var fits = await AdvanceDraftAsync(run, Clerk, "3000", "d286-fit");
        await using (var approver = run.Open(ApproverB, ApproveAdvance))
            Assert.Equal(CommandOutcome.Succeeded, (await approver.Advances.ApproveAsync(approver.Context, new("SENTETIK-d286-fit-a"),
                new(fits, "1"), default)).Outcome);
        await PaidAsync(run, fits, "3000", cash, day, "d286-fit");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-d286-r"),
                Refund(fits, "4", cash, "1000", day), default)).Outcome);

        // Open risk now 6.000 + 3.000 (the waiting 1.000 refund still counts): 11.001 is over, 11.000 fits.
        var next = await AdvanceDraftAsync(run, Clerk, "11001", "d286-next");
        await using (var approver = run.Open(ApproverB, ApproveAdvance))
        {
            var check = (await approver.Advances.ApprovalCheckAsync(approver.Context, next, default)).Value!;
            Assert.Equal(("9000", true), (check.Limit!.OpenBalance, check.LimitExceeded));
        }
        var last = await AdvanceDraftAsync(run, Clerk, "11000", "d286-last");
        await using (var approver = run.Open(ApproverB, ApproveAdvance))
        {
            var check = (await approver.Advances.ApprovalCheckAsync(approver.Context, last, default)).Value!;
            Assert.Equal(("9000", false), (check.Limit!.OpenBalance, check.LimitExceeded));
        }
    }
}
