using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// kural FNS-D284 (FNS-D249) on real SQL: a bank advance payment rejected after its confirmed bank number
/// keeps its money with the employee. SENTETIK.
/// </summary>
public sealed partial class FinanceExpenseClaimSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_bank_advance_payment_rejected_after_its_confirmed_number_keeps_ten_thousand_open_once_and_is_not_paid_again()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("30000");
        var advance = await ApprovedAdvanceAsync(run, Clerk, "10000", "d284-k");
        var bank = await FundedBankAsync(run, "20000");
        var cash = await FundedCashAsync(run, "1000");
        var day = new DateOnly(2026, 12, 22);
        var movement = Guid.NewGuid();
        var number = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Confirmations.RecordAsync(finance.Context, new("SENTETIK-d284-k-n"), new(number,
                FinanceBankSourceV1.EmployeeAdvanceMovement, movement, bank, "AVN-KEPT", null, day, Amount: "10000",
                Direction: FinanceBankDirectionV1.Outgoing), default)).Outcome);
        await using (var third = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await third.Confirmations.DecideAsync(third.Context, new("SENTETIK-d284-k-c"),
                new(number, "1", true, null), default)).Outcome);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-d284-k-p"),
                Pay(advance, "2", bank, "10000", day) with { MovementId = movement, SourceKind = ExpensePaymentSourceKind.Bank }, default)).Outcome);

        // The rejection: rejected with its reason, the money kept (no reversal day), the advance's remainder unchanged.
        FinanceEmployeeAdvanceMovementResultV1 rejected;
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            rejected = await checker.Advances.DecideMovementAsync(checker.Context, new("SENTETIK-d284-k-x"),
                new(movement, "1", false, "SENTETIK banka iade etmedi"), default);
        Assert.Equal(CommandOutcome.Succeeded, rejected.Outcome);
        Assert.Equal((FinanceEmployeeAdvanceMovementStatusV1.Rejected, (DateOnly?)null, "10000"),
            (rejected.Resource!.Status, rejected.Resource.ReversalOn, rejected.Advance!.Remaining));
        Assert.Equal(FinanceEmployeeAdvanceMoneyKeptBasisV1.BankNumberConfirmed, rejected.Resource.MoneyKept!.Basis);
        Assert.Equal(1, await run.ScalarAsync<int>(
            $"SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements WHERE Id = '{movement}' AND Status = 5 AND ReversalOn IS NULL AND MoneyKeptOn >= OccurredOn"));

        // The money left once: the bank does not rise; no new receivable is opened; the one advance holds the 10.000.
        await using (var finance = run.Open(FinanceUser, [RecordPayment, Manage], ["SENTETIK"]))
        {
            Assert.Equal("10000", await BankBalanceAsync(finance, bank));
            var item = Assert.Single((await finance.Advances.ListAsync(finance.Context, null, default)).Value!);
            Assert.Equal((advance, "10000", FinanceEmployeeAdvanceStageV1.Open), (item.Advance.Id, item.Advance.Remaining, item.Stage));
            var row = Assert.Single((await finance.Advances.ListMovementsAsync(finance.Context, advance, default)).Value!);
            Assert.Equal(("AVN-KEPT", rejected.Resource.MoneyKept), (row.BankReferenceNo, row.MoneyKept));

            // Not payable again: the kept payment is its live payment.
            var again = await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-d284-k-p2"),
                Pay(advance, item.Advance.Version, cash, "10000", day), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.PaymentStateInvalid), (again.Outcome, again.Code));
        }
        Assert.Equal((1, 0), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvances"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvances WHERE ReceivableSourceKind IS NOT NULL")));
        Assert.Equal(10000m, await run.ScalarAsync<decimal>("SELECT SUM(CAST(RemainingText AS decimal(19,4))) FROM finance.EmployeeAdvances"));

        // The limit check of the employee's next advance sees 10.000 open, never 20.000.
        var next = await AdvanceDraftAsync(run, Clerk, "20000", "d284-k-next");
        await using (var approver = run.Open(ApproverB, ApproveAdvance))
        {
            var check = (await approver.Advances.ApprovalCheckAsync(approver.Context, next, default)).Value!;
            Assert.Equal(("10000", false), (check.Limit!.OpenBalance, check.LimitExceeded));
        }

        // One event, the money-kept one, at the movement's version 2; never the reversal counter.
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = "
            + $"N'finance.employee-advance.payment-rejected-money-kept.v1' AND AggregateId = '{movement}' AND AggregateVersion = 2 "
            + "AND PayloadJson LIKE N'%\"moneyKept\":{%\"basis\":\"BankNumberConfirmed\"%'"));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = N'finance.employee-advance.movement-rejection-reversed.v1'"));

        // It closes like a paid advance: a refund brings 4.000 back (6.000 still open) — kural: at its independent approval.
        await using (var finance = run.Open(FinanceUser, [RecordPayment, Manage], ["SENTETIK"]))
        {
            var version = Assert.Single((await finance.Advances.ListAsync(finance.Context, null, default)).Value!, x => x.Advance.Id == advance)
                .Advance.Version;
            var back = await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-d284-k-r"),
                Refund(advance, version, cash, "4000", day) with { Reason = "SENTETIK çalışan 4.000 getirdi" }, default);
            Assert.Equal((CommandOutcome.Succeeded, "10000"), (back.Outcome, back.Advance!.Remaining));
        }
        Assert.Equal("6000", (await ApproveRefundAsync(run, advance, "d284-k")).Advance!.Remaining);

        // The bank number still stands: the day's reconciliation lists it until the statement shows it (the existing warning),
        // and it is not a confirmation without its record.
        await using (var reader = run.Open(ApproverB, [FinanceBankStatementPermissionsV1.Read], ["SENTETIK"]))
        {
            var list = (await reader.Confirmations.ReconcileAsync(reader.Context, bank, day, day, default)).Value!;
            Assert.Contains(list.Unmatched, x => x.ConfirmationId == number && x.SourceId == movement);
            Assert.DoesNotContain(list.WithoutRecord, x => x.ConfirmationId == number);
        }

        // FNS-D284 migration: forward fix while a payment with its money kept exists.
        var guard = Assert.IsType<SqlOperation>(new AddEmployeeAdvancePaymentMoneyKept().DownOperations[0]).Sql;
        Assert.Equal(52768, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements WHERE Status = 5"));
    }

    [SqlServerFact]
    public async Task A_cash_advance_payment_rejected_keeps_ten_thousand_open_once_and_the_cash_comes_back_only_by_a_refund_with_its_reason()
    {
        // FNS-D284 (FNS-D249): the cash left at its record; the rejection brings nothing back and offers no
        // "given / not given" choice. "Para verilmedi" is corrected by a refund with its reason, approved by an independent person.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("30000");
        var advance = await ApprovedAdvanceAsync(run, Clerk, "10000", "d284-c");
        var cash = await FundedCashAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-d284-c-p"),
                Pay(advance, "2", cash, "10000", day), default)).Outcome);
        var payment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{advance}' AND Kind = 1");
        FinanceEmployeeAdvanceMovementResultV1 rejected;
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            rejected = await checker.Advances.DecideMovementAsync(checker.Context, new("SENTETIK-d284-c-x"),
                new(payment, "1", false, "SENTETIK kayıt hatalı"), default);
        Assert.Equal((CommandOutcome.Succeeded, FinanceEmployeeAdvanceMovementStatusV1.Rejected, (DateOnly?)null, "10000"),
            (rejected.Outcome, rejected.Resource!.Status, rejected.Resource.ReversalOn, rejected.Advance!.Remaining));
        Assert.Equal(FinanceEmployeeAdvanceMoneyKeptBasisV1.CashPaymentRecorded, rejected.Resource.MoneyKept!.Basis);

        // The till does not rise; the 10.000 is open once on the one advance; no receivable; not paid again.
        string version;
        await using (var finance = run.Open(FinanceUser, [RecordPayment, Manage], ["SENTETIK"]))
        {
            Assert.Equal("10000", await BalanceAsync(finance, cash));
            var item = Assert.Single((await finance.Advances.ListAsync(finance.Context, null, default)).Value!);
            Assert.Equal(("10000", FinanceEmployeeAdvanceStageV1.Open), (item.Advance.Remaining, item.Stage));
            version = item.Advance.Version;
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.PaymentStateInvalid, (await finance.Advances.RecordMovementAsync(finance.Context,
                new("SENTETIK-d284-c-p2"), Pay(advance, version, cash, "10000", day), default)).Code);

            // The correction: a refund needs its reason here; a reason on a payment is malformed.
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RefundReasonRequired), await Outcome(
                finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-d284-c-r0"), Refund(advance, version, cash, "10000", day), default)));
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RequestInvalid), await Outcome(
                finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-d284-c-p3"),
                    Pay(advance, version, cash, "10000", day) with { Reason = "SENTETIK" }, default)));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvances"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = "
            + $"N'finance.employee-advance.payment-rejected-money-kept.v1' AND AggregateId = '{payment}' "
            + "AND PayloadJson LIKE N'%\"basis\":\"CashPaymentRecorded\"%'"));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = N'finance.employee-advance.movement-rejection-reversed.v1'"));

        var refund = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var back = await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-d284-c-r"),
                Refund(advance, version, cash, "10000", day) with { MovementId = refund, Reason = "  SENTETIK para verilmedi  " }, default);
            // kural: the correction enters nothing until it is approved: the till and the remainder stay.
            Assert.Equal((CommandOutcome.Succeeded, "10000", "SENTETIK para verilmedi"), (back.Outcome, back.Advance!.Remaining, back.Resource!.RecordReason));
            Assert.Equal("10000", await BalanceAsync(finance, cash));
        }
        // Not the recorder, not the advance's approver: an independent person checks the till and approves.
        await using (var recorder = run.Open(FinanceUser, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.ActorExcluded, (await recorder.Advances.DecideMovementAsync(recorder.Context,
                new("SENTETIK-d284-c-r-own"), new(refund, "1", true, null), default)).Code);
        await using (var approver = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.EarlierHandlerExcluded, (await approver.Advances.DecideMovementAsync(approver.Context,
                new("SENTETIK-d284-c-r-adv"), new(refund, "1", true, null), default)).Code);
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceMovementStatusV1.Approved, (await checker.Advances.DecideMovementAsync(checker.Context,
                new("SENTETIK-d284-c-r-ok"), new(refund, "1", true, null), default)).Resource!.Status);
        await using (var finance = run.Open(FinanceUser, [RecordPayment, Manage], ["SENTETIK"]))
        {
            Assert.Equal("20000", await BalanceAsync(finance, cash));
            var item = Assert.Single((await finance.Advances.ListAsync(finance.Context, null, default)).Value!);
            Assert.Equal(("0", FinanceEmployeeAdvanceStageV1.Refunded, "10000"), (item.Advance.Remaining, item.Stage, item.RefundTotal));
            Assert.Equal("SENTETIK para verilmedi", (await finance.Advances.ListMovementsAsync(finance.Context, advance, default)).Value!
                .Single(x => x.Id == refund).RecordReason);
        }
        Assert.Equal(1, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId = '{refund}' "
            + "AND EventType = N'finance.employee-advance.refund-recorded.v1' AND PayloadJson LIKE N'%\"receivableSource\":{\"kind\":\"EmployeeAdvance\"%'"));

        // The forward fix also holds the refund's reason.
        var guard = Assert.IsType<SqlOperation>(new AddEmployeeAdvancePaymentMoneyKept().DownOperations[0]).Sql;
        Assert.Equal(52768, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
    }

    [SqlServerFact]
    public async Task A_claim_is_offset_against_an_advance_whose_cash_payment_was_rejected_with_its_money_kept()
    {
        // inceleme (FNS-D284): the kept payment stands as paid — a 4.000 claim must first be offset against the 10.000 the
        // employee still holds (not paid in cash again), leaving 6.000 open on the advance.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("30000");
        var advance = await ApprovedAdvanceAsync(run, Clerk, "10000", "d284-o");
        var cash = await FundedCashAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-d284-o-p"),
                Pay(advance, "2", cash, "10000", day), default)).Outcome);
        var payment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{advance}' AND Kind = 1");
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.NotNull((await checker.Advances.DecideMovementAsync(checker.Context, new("SENTETIK-d284-o-x"),
                new(payment, "1", false, "SENTETIK kayıt hatalı"), default)).Resource!.MoneyKept);
        var claim = await ApprovedClaimAsync(run, "4000", "d284-o-claim");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.ClaimOffsetFirst, (await finance.Advances.RecordClaimPaymentAsync(finance.Context,
                new("SENTETIK-d284-o-cp"), ClaimPay(claim, cash, "4000", day), default)).Code);
            var offset = await finance.Advances.OffsetClaimAsync(finance.Context, new("SENTETIK-d284-o-off"), new(claim, "3"), default);
            Assert.Equal((CommandOutcome.Succeeded, "4000", "0"), (offset.Outcome, offset.Resource!.Offset, offset.Resource.Unoffset));
            var part = Assert.Single(offset.Resource.Parts);
            Assert.Equal((advance, "4000", "6000"), (part.AdvanceId, part.Amount, part.RemainingAfter));
            Assert.Equal("10000", await BalanceAsync(finance, cash));
        }
    }

    private static async Task<(CommandOutcome, string?)> Outcome(Task<FinanceEmployeeAdvanceMovementResultV1> call)
    {
        var result = await call;
        return (result.Outcome, result.Code);
    }
}
