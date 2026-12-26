using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// kural on real SQL: an employee advance refund enters the cash only at its independent
/// approval ("Banka veya kasa yalnız doğrulanmış gerçek para dönüşüyle artsın"). SENTETIK.
/// </summary>
public sealed partial class FinanceExpenseClaimSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_advance_refund_moves_the_cash_the_remainder_and_its_event_only_at_its_independent_approval_once()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var day = new DateOnly(2026, 12, 22);
        var cash = await FundedCashAsync(run, "20000");
        var advance = await ApprovedAdvanceAsync(run, Clerk, "10000", "k102-a");
        await PaidAsync(run, advance, "10000", cash, day, "k102-a");

        // Record 4.000: the till, the remainder and the events stay; the 4.000 is reserved (4.000 waiting + 7.000 is refused).
        var first = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, [RecordPayment, Manage], ["SENTETIK"]))
        {
            var recorded = await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-k102-r1"),
                Refund(advance, "4", cash, "4000", day) with { MovementId = first }, default);
            Assert.Equal((CommandOutcome.Succeeded, "10000", FinanceEmployeeAdvanceMovementStatusV1.Pending),
                (recorded.Outcome, recorded.Advance!.Remaining, recorded.Resource!.Status));
            Assert.Equal("10000", await BalanceAsync(finance, cash));
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.MovementAmountInvalid), RefundShape(
                await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-k102-r7"),
                    Refund(advance, recorded.Advance.Version, cash, "7000", day), default)));
            var item = Assert.Single((await finance.Advances.ListAsync(finance.Context, null, default)).Value!);
            Assert.Equal(("10000", "0", "4000", FinanceEmployeeAdvanceStageV1.Open),
                (item.Advance.Remaining, item.RefundTotal, item.PendingRefundTotal, item.Stage));
        }
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = N'finance.employee-advance.refund-recorded.v1'"));

        // The limit: the waiting refund is not money back — 10.000 stays open (10.001 more is over 20.000).
        var next = await AdvanceDraftAsync(run, Clerk, "10001", "k102-next");
        await using (var approver = run.Open(ApproverB, ApproveAdvance))
            Assert.Equal(("10000", true), ((await approver.Advances.ApprovalCheckAsync(approver.Context, next, default)).Value!.Limit!.OpenBalance,
                (await approver.Advances.ApprovalCheckAsync(approver.Context, next, default)).Value!.LimitExceeded));

        // The independent approval: the till +4.000, 6.000 open, the event once; the same approval again and a late rejection
        // move nothing more.
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
        {
            var approved = await checker.Advances.DecideMovementAsync(checker.Context, new("SENTETIK-k102-ok"), new(first, "1", true, null), default);
            Assert.Equal((CommandOutcome.Succeeded, "6000"), (approved.Outcome, approved.Advance!.Remaining));
            Assert.True((await checker.Advances.DecideMovementAsync(checker.Context, new("SENTETIK-k102-ok"), new(first, "1", true, null), default)).Replayed);
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.StatusInvalid, (await checker.Advances.DecideMovementAsync(checker.Context,
                new("SENTETIK-k102-ok2"), new(first, "2", true, null), default)).Code);
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.StatusInvalid, (await checker.Advances.DecideMovementAsync(checker.Context,
                new("SENTETIK-k102-no-late"), new(first, "2", false, "SENTETIK geç ret"), default)).Code);
        }
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal("14000", await BalanceAsync(finance, cash));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = "
            + $"N'finance.employee-advance.refund-recorded.v1' AND AggregateId = '{first}' AND AggregateVersion = 2"));

        // A second refund of 2.000 rejected: nothing moved and nothing is reversed; its reservation is released (6.000 fits again).
        var second = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-k102-r2"),
                Refund(advance, "6", cash, "2000", day) with { MovementId = second }, default)).Outcome);
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
        {
            var no = await checker.Advances.DecideMovementAsync(checker.Context, new("SENTETIK-k102-no"), new(second, "1", false, "SENTETIK para gelmedi"), default);
            Assert.Equal((CommandOutcome.Succeeded, FinanceEmployeeAdvanceMovementStatusV1.Rejected, (DateOnly?)null, "6000"),
                (no.Outcome, no.Resource!.Status, no.Resource.ReversalOn, no.Advance!.Remaining));
        }
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            Assert.Equal("14000", await BalanceAsync(finance, cash));
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-k102-r3"),
                Refund(advance, "8", cash, "6000", day), default)).Outcome);
        }
        Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId = '{second}'"));

        // A refund approved and rejected at once: exactly one decision, and the till moves at most once.
        var third = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{advance}' AND Kind = 2 AND Status = 1");
        await using var a = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]);
        await using var b = run.Open(ManagerUser, [ApprovePayment], ["SENTETIK"]);
        var answers = await Task.WhenAll(
            Task.Run(() => a.Advances.DecideMovementAsync(a.Context, new("SENTETIK-k102-race-a"), new(third, "1", true, null), default)),
            Task.Run(() => b.Advances.DecideMovementAsync(b.Context, new("SENTETIK-k102-race-b"), new(third, "1", false, "SENTETIK yarış"), default)));
        Assert.Single(answers, x => x.Outcome == CommandOutcome.Succeeded);
        var won = answers.Single(x => x.Outcome == CommandOutcome.Succeeded).Resource!.Status;
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(won == FinanceEmployeeAdvanceMovementStatusV1.Approved ? "20000" : "14000", await BalanceAsync(finance, cash));
        Assert.Equal(won == FinanceEmployeeAdvanceMovementStatusV1.Approved ? 1 : 0,
            await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId = '{third}'"));
    }

    [SqlServerFact]
    public async Task A_waiting_refund_is_kept_out_of_the_claim_offset_and_is_approved_after_it()
    {
        // inceleme: 10.000 paid, 4.000 refund waiting, an 8.000 claim — the offset takes at most 6.000 (2.000 stays
        // unoffset) and the 4.000 refund is still approvable afterwards (6.000 - 6.000 + nothing left over).
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var day = new DateOnly(2026, 12, 22);
        var cash = await FundedCashAsync(run, "20000");
        var advance = await ApprovedAdvanceAsync(run, Clerk, "10000", "k102-off");
        await PaidAsync(run, advance, "10000", cash, day, "k102-off");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-k102-off-r"),
                Refund(advance, "4", cash, "4000", day), default)).Outcome);
        var claim = await ApprovedClaimAsync(run, "8000", "k102-off-claim");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var offset = await finance.Advances.OffsetClaimAsync(finance.Context, new("SENTETIK-k102-off-o"), new(claim, "3"), default);
            Assert.Equal((CommandOutcome.Succeeded, "6000", "2000"), (offset.Outcome, offset.Resource!.Offset, offset.Resource.Unoffset));
            var part = Assert.Single(offset.Resource.Parts);
            Assert.Equal((advance, "6000", "4000"), (part.AdvanceId, part.Amount, part.RemainingAfter));
        }

        var approved = await ApproveRefundAsync(run, advance, "k102-off");
        Assert.Equal("0", approved.Advance!.Remaining);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal("14000", await BalanceAsync(finance, cash));
    }

    [SqlServerFact]
    public async Task A_refund_approval_checks_the_period_of_the_day_the_money_was_received_not_today()
    {
        // inceleme: the refund was received on 21 December; that day's period is closed while today (22 December) is
        // open — the approval is refused and moves nothing; once 21 December is open again it is approved, dated 21 December.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var received = new DateOnly(2026, 12, 21);
        var cash = await FundedCashAsync(run, "20000");
        var advance = await ApprovedAdvanceAsync(run, Clerk, "10000", "k102-day");
        await PaidAsync(run, advance, "10000", cash, received, "k102-day");
        var refund = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-k102-day-r"),
                Refund(advance, "4", cash, "4000", received) with { MovementId = refund }, default)).Outcome);

        run.ClosedDay = received;
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal((CommandOutcome.ValidationFailed, RecordPeriodAnswer.PeriodNotOpenCode), RefundShape(
                await checker.Advances.DecideMovementAsync(checker.Context, new("SENTETIK-k102-day-closed"), new(refund, "1", true, null), default)));
        Assert.Equal((1, "10000"), (await run.ScalarAsync<int>($"SELECT Status FROM finance.EmployeeAdvanceMovements WHERE Id = '{refund}'"),
            await run.ScalarAsync<string>($"SELECT RemainingText FROM finance.EmployeeAdvances WHERE Id = '{advance}'")));
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal("10000", await BalanceAsync(finance, cash));
        Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId = '{refund}'"));

        run.ClosedDay = null;
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
        {
            var approved = await checker.Advances.DecideMovementAsync(checker.Context, new("SENTETIK-k102-day-ok"), new(refund, "1", true, null), default);
            Assert.Equal((CommandOutcome.Succeeded, "6000", received), (approved.Outcome, approved.Advance!.Remaining, approved.Resource!.OccurredOn));
        }
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal("14000", await BalanceAsync(finance, cash));
    }

    /// <summary>kural: the waiting refund of an advance (the latest) approved by an independent person — the moment money enters.</summary>
    private static async Task<FinanceEmployeeAdvanceMovementResultV1> ApproveRefundAsync(Run run, Guid advance, string key, Guid? approver = null)
    {
        var refund = await run.ScalarAsync<Guid>("SELECT TOP 1 Id FROM finance.EmployeeAdvanceMovements "
            + $"WHERE AdvanceId = '{advance}' AND Kind = 2 AND Status = 1 ORDER BY RecordedAtUtc DESC, Id");
        await using var checker = run.Open(approver ?? ApproverB, [ApprovePayment], ["SENTETIK"]);
        var approved = await checker.Advances.DecideMovementAsync(checker.Context, new($"SENTETIK-{key}-rok"), new(refund, "1", true, null), default);
        Assert.True(approved.Outcome == CommandOutcome.Succeeded, $"{approved.Outcome} {approved.Code}");
        return approved;
    }

    private static (CommandOutcome, string?) RefundShape(FinanceEmployeeAdvanceMovementResultV1 result) => (result.Outcome, result.Code);
}
