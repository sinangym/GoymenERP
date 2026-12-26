using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D259 on real SQL for the claim and advance records: the same command is refused while its book day is the opening cut-off
/// and passes the day after it. Headers, commands and bank numbers move no money and are never judged. SENTETIK data only.
/// </summary>
public sealed partial class FinanceExpenseClaimSqlServerRelationalAcceptanceTests
{
    private static readonly DateOnly CutoffDay = new(2026, 12, 22);

    [SqlServerFact]
    public async Task Spending_on_the_cutoff_is_refused_with_the_draft_kept_and_the_other_lines_are_saved_without_it()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        var claimId = Guid.NewGuid();
        var spent = new DateOnly(2026, 12, 1);
        await using (var clerk = run.Open(ClerkUser, Own))
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-cut-1"),
                Draft(claimId, null), default)).Outcome);

        var two = Draft(claimId, "1", amounts: ["12.5", "30"]);
        two = two with { Lines = [two.Lines[0] with { SpentOn = spent }, two.Lines[1] with { SpentOn = spent.AddDays(1) }] };
        run.Cutoff = spent;
        await using (var clerk = run.Open(ClerkUser, Own))
        {
            var refused = await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-cut-2"), two, default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.SpentBeforeOpeningCutoff), (refused.Outcome, refused.Code));
        }
        // The stored draft is untouched and the refused key is free.
        Assert.Equal((1L, 1, 1), (await run.ScalarAsync<long>($"SELECT Version FROM finance.ExpenseClaims WHERE Id = '{claimId}'"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimLines"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimCommands")));

        // Without that line the rest is saved with the same key; the earlier revision's own line is not judged again.
        await using (var clerk = run.Open(ClerkUser, Own))
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-cut-2"),
                two with { Lines = [two.Lines[1]] }, default)).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimLines WHERE Revision = 2 AND AmountText = '30'"));
    }

    [SqlServerFact]
    public async Task Spending_on_the_cutoff_is_refused_by_the_guard_when_the_claim_service_did_not_see_the_date()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.Cutoff = new DateOnly(2026, 12, 1);
        run.ServiceReadsCutoff = false;
        await using (var clerk = run.Open(ClerkUser, Own))
            await SyntheticFinanceOpeningCutoffGuard.RefusedAsync(nameof(FinanceExpenseClaimLineRow), "spentOn", () =>
                clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-cut-g"), Draft(Guid.NewGuid(), null), default));
        Assert.Equal((0, 0), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaims"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimCommands")));
        run.Cutoff = new DateOnly(2026, 11, 30);
        await using (var clerk = run.Open(ClerkUser, Own))
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-cut-g"),
                Draft(Guid.NewGuid(), null), default)).Outcome);
    }

    [SqlServerFact]
    public async Task An_advance_payment_its_kept_money_and_its_refund_are_refused_on_the_cutoff_and_pass_the_day_after()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("10000");
        // The advance header and its approval carry no money: they pass on the cut-off day itself.
        run.Cutoff = CutoffDay;
        var advance = await ApprovedAdvanceAsync(run, Clerk, "3000", "cut-a");
        run.Cutoff = SyntheticFinanceOpeningCutoffDate.DefaultCutoff;
        var cash = await FundedCashAsync(run, "20000");

        await OnCutoffThenAfterAsync(run, FinanceUser, RecordPayment, nameof(FinanceEmployeeAdvanceMovementRow), "occurredOn",
            async scope => (await scope.Advances.RecordMovementAsync(scope.Context, new("SENTETIK-cut-a-1"),
                Pay(advance, "2", cash, "3000", CutoffDay), default)).Outcome,
            () => run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements"));
        var payment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{advance}'");

        // The rejection keeps the money with the employee on the rejection day: a changed row is judged by the date it gets.
        await OnCutoffThenAfterAsync(run, ApproverA, ApprovePayment, nameof(FinanceEmployeeAdvanceMovementRow), "moneyKeptOn",
            async scope => (await scope.Advances.DecideMovementAsync(scope.Context, new("SENTETIK-cut-a-no"),
                new(payment, "1", false, "SENTETIK yanlış kasa"), default)).Outcome,
            () => run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements WHERE Status = 5"));

        var version = await run.ScalarAsync<long>($"SELECT Version FROM finance.EmployeeAdvances WHERE Id = '{advance}'");
        await OnCutoffThenAfterAsync(run, FinanceUser, RecordPayment, nameof(FinanceEmployeeAdvanceMovementRow), "occurredOn",
            async scope => (await scope.Advances.RecordMovementAsync(scope.Context, new("SENTETIK-cut-a-r"),
                Refund(advance, version.ToString(System.Globalization.CultureInfo.InvariantCulture), cash, "1000", CutoffDay)
                    with { Reason = "SENTETIK iade" }, default)).Outcome,
            () => run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements WHERE Kind = 2"));
    }

    [SqlServerFact]
    public async Task An_advance_offset_and_a_claim_payment_with_its_rejection_are_refused_on_the_cutoff_and_pass_the_day_after()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var cash = await FundedCashAsync(run, "20000");
        var advance = await ApprovedAdvanceAsync(run, Clerk, "5000", "cut-o");
        await PaidAsync(run, advance, "5000", cash, CutoffDay, "cut-o");
        var claim = await ApprovedClaimAsync(run, "5500", "cut-o-claim");

        // An offset has no date of its own: it is judged by the Istanbul business day it is recorded on.
        await OnCutoffThenAfterAsync(run, FinanceUser, RecordPayment, nameof(FinanceEmployeeAdvanceOffsetRow), "recordedAtUtc",
            async scope => (await scope.Advances.OffsetClaimAsync(scope.Context, new("SENTETIK-cut-o-1"), new(claim, "3"), default)).Outcome,
            () => run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvanceOffsets"));
        await OnCutoffThenAfterAsync(run, FinanceUser, RecordPayment, nameof(FinanceExpenseClaimCashPaymentRow), "occurredOn",
            async scope => (await scope.Advances.RecordClaimPaymentAsync(scope.Context, new("SENTETIK-cut-o-2"),
                ClaimPay(claim, cash, "500", CutoffDay), default)).Outcome,
            () => run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimCashPayments"));

        // The rejection opens the employee's receivable: the payment's own date and the receivable's movement are both of that day.
        var payment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.ExpenseClaimCashPayments WHERE ClaimId = '{claim}'");
        run.Cutoff = CutoffDay;
        await using (var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
        {
            var refused = await Assert.ThrowsAsync<GoymenERP.Modules.Finance.Infrastructure.FinanceOpeningCutoffViolationException>(() =>
                checker.Advances.DecideClaimPaymentAsync(checker.Context, new("SENTETIK-cut-o-no"),
                    new(payment, "1", false, "SENTETIK yanlış kasa"), default));
            Assert.False(refused.IsUnavailable);
            Assert.Contains((refused.Row, refused.Field), new (string?, string?)[]
            {
                (nameof(FinanceExpenseClaimCashPaymentRow), "receivableOn"), (nameof(FinanceEmployeeAdvanceMovementRow), "occurredOn"),
            });
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimCashPayments WHERE Status = 3"));
        run.Cutoff = CutoffDay.AddDays(-1);
        await using (var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Advances.DecideClaimPaymentAsync(checker.Context, new("SENTETIK-cut-o-no"),
                new(payment, "1", false, "SENTETIK yanlış kasa"), default)).Outcome);
    }

    [SqlServerFact]
    public async Task A_bank_number_and_its_confirmation_are_evidence_and_pass_on_the_cutoff_day()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        var bank = await FundedBankAsync(run, "20000");
        run.Cutoff = CutoffDay;
        var number = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Confirmations.RecordAsync(finance.Context, new("SENTETIK-cut-b-n"), new(number,
                FinanceBankSourceV1.EmployeeAdvanceMovement, Guid.NewGuid(), bank, "AVN-CUT", null, CutoffDay, Amount: "100",
                Direction: FinanceBankDirectionV1.Outgoing), default)).Outcome);
        await using (var third = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await third.Confirmations.DecideAsync(third.Context, new("SENTETIK-cut-b-c"),
                new(number, "1", true, null), default)).Outcome);
    }

    /// <summary>The command on the cut-off is refused and stores nothing; the same key passes once the cut-off is the day before.</summary>
    private static async Task OnCutoffThenAfterAsync(Run run, Guid actor, string permission, string row, string field,
        Func<Scope, Task<CommandOutcome>> command, Func<Task<int>> stored)
    {
        var before = await stored();
        run.Cutoff = CutoffDay;
        await using (var refused = run.Open(actor, [permission], ["SENTETIK"]))
            await SyntheticFinanceOpeningCutoffGuard.RefusedAsync(row, field, () => command(refused));
        Assert.Equal(before, await stored());
        run.Cutoff = CutoffDay.AddDays(-1);
        await using (var passed = run.Open(actor, [permission], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, await command(passed));
        Assert.True(await stored() > before);
    }
}
