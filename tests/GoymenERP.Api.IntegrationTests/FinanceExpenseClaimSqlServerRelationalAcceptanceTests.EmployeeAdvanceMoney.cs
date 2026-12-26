using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-15 3b-2 c on real SQL: an approved advance paid from a cash account and refunded into it, record-first with another
/// person's approval or rejection, read by the treasury ledger once. Accounts, people and amounts are SENTETIK.
/// </summary>
public sealed partial class FinanceExpenseClaimSqlServerRelationalAcceptanceTests
{
    private static readonly string RecordPayment = FinancePermissionNames.ExpensePaymentRecord;
    private static readonly string ApprovePayment = FinancePermissionNames.ExpensePaymentApprove;

    [SqlServerFact]
    public async Task An_advance_is_paid_from_cash_once_approved_by_another_person_and_a_partial_refund_moves_cash_back()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("10000");
        var advance = await ApprovedAdvanceAsync(run, Clerk, "5000", "adv-p");
        var cash = await FundedCashAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);

        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.MovementAmountInvalid, (await finance.Advances.RecordMovementAsync(finance.Context,
                new("SENTETIK-adv-p-partial"), Pay(advance, "2", cash, "4000", day), default)).Code);
            var pay = Pay(advance, "2", cash, "5000", day);
            var paid = await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-p-1"), pay, default);
            Assert.Equal((CommandOutcome.Succeeded, FinanceEmployeeAdvanceMovementStatusV1.Pending, "SNT-000001", true, "3"),
                (paid.Outcome, paid.Resource!.Status, paid.Resource.DocumentNumber, paid.Resource.AccountingPending, paid.Advance!.Version));
            Assert.True((await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-p-1"), pay, default)).Replayed);
            Assert.Equal(CommandOutcome.IdempotencyConflict, (await finance.Advances.RecordMovementAsync(finance.Context,
                new("SENTETIK-adv-p-1"), Pay(advance, "2", cash, "5000", day), default)).Outcome);
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.PaymentStateInvalid, (await finance.Advances.RecordMovementAsync(finance.Context,
                new("SENTETIK-adv-p-2"), Pay(advance, "3", cash, "5000", day), default)).Code);
            Assert.Equal("15000", await BalanceAsync(finance, cash));
        }
        // The employee receiving the advance never records or decides its money; the recorder never decides it.
        await using (var employee = run.Open(ClerkUser, [RecordPayment, ApprovePayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.ActorExcluded, (await employee.Advances.RecordMovementAsync(employee.Context,
                new("SENTETIK-adv-p-emp"), Refund(advance, "3", cash, "100", day), default)).Code);
        var paymentId = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{advance}'");
        await using (var recorder = run.Open(FinanceUser, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.ActorExcluded, (await recorder.Advances.DecideMovementAsync(recorder.Context,
                new("SENTETIK-adv-p-self"), new(paymentId, "1", true, null), default)).Code);
        await using (var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceMovementStatusV1.Approved, (await checker.Advances.DecideMovementAsync(checker.Context,
                new("SENTETIK-adv-p-ok"), new(paymentId, "1", true, null), default)).Resource!.Status);

        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var refund = await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-p-r1"), Refund(advance, "4", cash, "800", day), default);
            // kural: the record reserves the 800 (4.200 is left to refund) and moves nothing yet.
            Assert.Equal((CommandOutcome.Succeeded, "5000"), (refund.Outcome, refund.Advance!.Remaining));
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.MovementAmountInvalid, (await finance.Advances.RecordMovementAsync(finance.Context,
                new("SENTETIK-adv-p-r2"), Refund(advance, "5", cash, "4200.01", day), default)).Code);
            Assert.Equal("15000", await BalanceAsync(finance, cash));
        }
        Assert.Equal("4200", (await ApproveRefundAsync(run, advance, "adv-p")).Advance!.Remaining);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal("15800", await BalanceAsync(finance, cash));

        Assert.Equal((2, 2), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType LIKE N'finance.employee-advance.%'")));
        // FNS-D249 (e): the refund (closing) names its source explicitly, with a null payment id; the payment names none.
        Assert.Equal((1, 0), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = N'finance.employee-advance.refund-recorded.v1' "
                + "AND JSON_VALUE(PayloadJson, '$.receivableSource.kind') = N'EmployeeAdvance' AND JSON_PATH_EXISTS(PayloadJson, '$.receivableSource.paymentId') = 1 "
                + "AND JSON_VALUE(PayloadJson, '$.receivableSource.paymentId') IS NULL"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = N'finance.employee-advance.payment-recorded.v1' "
                + "AND JSON_PATH_EXISTS(PayloadJson, '$.receivableSource') = 1")));
        var guard = Assert.IsType<SqlOperation>(new AddEmployeeAdvanceMovements().DownOperations[0]).Sql;
        Assert.Equal(52653, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
    }

    [SqlServerFact]
    public async Task An_uncovered_payment_an_undefined_series_and_a_bank_payment_on_a_cash_account_are_refused_and_store_nothing()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("10000");
        var advance = await ApprovedAdvanceAsync(run, Clerk, "5000", "adv-n");
        var poor = await FundedCashAsync(run, "1000");
        var rich = await FundedCashAsync(run, "9000");
        var day = new DateOnly(2026, 12, 22);
        await using var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]);
        Assert.Equal(FinanceEmployeeAdvanceCodesV1.BalanceInsufficient, (await finance.Advances.RecordMovementAsync(finance.Context,
            new("SENTETIK-adv-n-1"), Pay(advance, "2", poor, "5000", day), default)).Code);
        // FNS-D258: a bank movement names a bank account (a cash account is no bank account).
        Assert.Equal(FinanceEmployeeAdvanceCodesV1.TreasuryAccountInvalid, (await finance.Advances.RecordMovementAsync(finance.Context,
            new("SENTETIK-adv-n-2"), Pay(advance, "2", rich, "5000", day) with { SourceKind = ExpensePaymentSourceKind.Bank }, default)).Code);
        Assert.Equal(FinanceEmployeeAdvanceCodesV1.PaymentStateInvalid, (await finance.Advances.RecordMovementAsync(finance.Context,
            new("SENTETIK-adv-n-3"), Refund(advance, "2", rich, "100", day), default)).Code);
        Assert.Equal("cash_movement_future_dated", (await finance.Advances.RecordMovementAsync(finance.Context,
            new("SENTETIK-adv-n-4"), Pay(advance, "2", rich, "5000", day.AddDays(1)), default)).Code);
        run.SeriesDefined = false;
        var unnumbered = await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-n-5"), Pay(advance, "2", rich, "5000", day), default);
        Assert.Equal((CommandOutcome.Unavailable, "settings_number_series_format_missing"), (unnumbered.Outcome, unnumbered.Code));
        Assert.Equal((0, 0, "2"), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType LIKE N'finance.employee-advance.%'"),
            (await finance.Advances.GetAsync(finance.Context, advance, default)).Value?.Version ?? "2"));
    }

    [SqlServerFact]
    public async Task A_rejected_cash_payment_keeps_its_money_with_the_employee_and_two_concurrent_refunds_never_pass_the_remainder()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("10000");
        var rejected = await ApprovedAdvanceAsync(run, Clerk, "3000", "adv-j");
        var raced = await ApprovedAdvanceAsync(run, Colleague, "5000", "adv-k");
        var cash = await FundedCashAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-j-1"),
                Pay(rejected, "2", cash, "3000", day), default)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-k-1"),
                Pay(raced, "2", cash, "5000", day), default)).Outcome);
            Assert.Equal("12000", await BalanceAsync(finance, cash));
        }
        var payment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{rejected}'");
        await using (var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
        {
            var no = await checker.Advances.DecideMovementAsync(checker.Context, new("SENTETIK-adv-j-no"),
                new(payment, "1", false, "SENTETIK yanlış kasa"), default);
            // FNS-D284 (FNS-D249's rule): rejected with no reversal day; the money stays with the employee on the rejection day.
            Assert.Equal((FinanceEmployeeAdvanceMovementStatusV1.Rejected, (DateOnly?)null, day), (no.Resource!.Status, no.Resource.ReversalOn,
                no.Resource.MoneyKept!.On));
        }
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            Assert.Equal("12000", await BalanceAsync(finance, cash));
            // The kept payment stays the advance's live payment: no new payment.
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.PaymentStateInvalid, (await finance.Advances.RecordMovementAsync(finance.Context,
                new("SENTETIK-adv-j-2"), Pay(rejected, "4", cash, "3000", day), default)).Code);
        }

        // A refund follows an approved payment only.
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.PaymentStateInvalid, (await finance.Advances.RecordMovementAsync(finance.Context,
                new("SENTETIK-adv-k-pending"), Refund(raced, "3", cash, "100", day), default)).Code);
        var racedPayment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{raced}'");
        await using (var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Advances.DecideMovementAsync(checker.Context, new("SENTETIK-adv-k-ok"),
                new(racedPayment, "1", true, null), default)).Outcome);
            // An approved payment is never rejected (its refund or offset may follow).
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.StatusInvalid, (await checker.Advances.DecideMovementAsync(checker.Context,
                new("SENTETIK-adv-k-no"), new(racedPayment, "2", false, "SENTETIK geç ret"), default)).Code);
        }

        await using var a = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]);
        await using var b = run.Open(ManagerUser, [RecordPayment], ["SENTETIK"]);
        var answers = await Task.WhenAll(
            Task.Run(() => a.Advances.RecordMovementAsync(a.Context, new("SENTETIK-adv-k-ra"), Refund(raced, "4", cash, "3000", day), default)),
            Task.Run(() => b.Advances.RecordMovementAsync(b.Context, new("SENTETIK-adv-k-rb"), Refund(raced, "4", cash, "3000", day), default)));
        Assert.Single(answers, answer => answer.Outcome == CommandOutcome.Succeeded);
        Assert.Single(answers, answer => answer.Outcome is CommandOutcome.VersionConflict or CommandOutcome.Unavailable);
        // kural: the one recorded refund is reserved; the remainder drops only at its independent approval.
        Assert.Equal("5000", await run.ScalarAsync<string>($"SELECT RemainingText FROM finance.EmployeeAdvances WHERE Id = '{raced}'"));
        Assert.Equal(1, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{raced}' AND Kind = 2"));
        Assert.Equal("2000", (await ApproveRefundAsync(run, raced, "adv-k")).Advance!.Remaining);
    }

    [SqlServerFact]
    public async Task An_approved_claim_is_offset_oldest_paid_advance_first_and_the_rest_is_refunded_with_no_money_moved_by_the_offset()
    {
        // S28.3 example (3.000 old + 5.000 new, 4.000 claim) and the proje example (5.000 / 4.200 / 800).
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var old = await ApprovedAdvanceAsync(run, Clerk, "3000", "adv-s-old");
        run.Now = AdvanceNow.AddMinutes(5);
        var newer = await ApprovedAdvanceAsync(run, Clerk, "5000", "adv-s-new");
        var unpaid = await ApprovedAdvanceAsync(run, Clerk, "700", "adv-s-unpaid");
        var cash = await FundedCashAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);
        await PaidAsync(run, old, "3000", cash, day, "old");
        await PaidAsync(run, newer, "5000", cash, day, "new");

        var claim = await ApprovedClaimAsync(run, "4000", "s-claim");
        await using (var employee = run.Open(ClerkUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.ActorExcluded, (await employee.Advances.OffsetClaimAsync(employee.Context,
                new("SENTETIK-adv-s-emp"), new(claim, "3"), default)).Code);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var offset = await finance.Advances.OffsetClaimAsync(finance.Context, new("SENTETIK-adv-s-1"), new(claim, "3"), default);
            Assert.Equal((CommandOutcome.Succeeded, "4000", "0"), (offset.Outcome, offset.Resource!.Offset, offset.Resource.Unoffset));
            // FNS-D249 (e): every part names what it closes; a work advance closes the employee advance (no payment id).
            var work = new FinanceEmployeeAdvanceClosingSourceV1(FinanceEmployeeAdvanceClosingSourceKindV1.EmployeeAdvance, null);
            Assert.Equal([new FinanceEmployeeAdvanceOffsetPartV1(old, "3000", "0", work), new FinanceEmployeeAdvanceOffsetPartV1(newer, "1000", "4000", work)],
                offset.Resource.Parts);
            Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages o CROSS APPLY OPENJSON(o.PayloadJson, '$.offset.parts') p "
                + "WHERE o.EventType = N'finance.employee-advance.claim-offset.v1' AND JSON_VALUE(p.value, '$.receivableSource.kind') = N'EmployeeAdvance' "
                + "AND JSON_PATH_EXISTS(p.value, '$.receivableSource.paymentId') = 1 AND JSON_VALUE(p.value, '$.receivableSource.paymentId') IS NULL"));
            Assert.True((await finance.Advances.OffsetClaimAsync(finance.Context, new("SENTETIK-adv-s-1"), new(claim, "3"), default)).Replayed);
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.ClaimNotOffsettable,
                (await finance.Advances.OffsetClaimAsync(finance.Context, new("SENTETIK-adv-s-2"), new(claim, "3"), default)).Code);
            // The offset moves no money: the cash book only saw the two payments.
            Assert.Equal("12000", await BalanceAsync(finance, cash));
        }
        Assert.Equal("700", await run.ScalarAsync<string>($"SELECT RemainingText FROM finance.EmployeeAdvances WHERE Id = '{unpaid}'"));

        // 5.000 paid, 4.200 claim offset, 800 refunded: advance 0, cash back by 800.
        var single = await ApprovedAdvanceAsync(run, Colleague, "5000", "adv-s-five");
        await PaidAsync(run, single, "5000", cash, day, "five");
        var big = await ApprovedClaimAsync(run, "4200", "s-claim-2", OtherUser);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var offset = await finance.Advances.OffsetClaimAsync(finance.Context, new("SENTETIK-adv-s-3"), new(big, "3"), default);
            Assert.Equal(("4200", "800"), (offset.Resource!.Offset, offset.Resource.Parts[0].RemainingAfter));
            var refund = await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-s-r"), Refund(single, "5", cash, "800", day), default);
            // kural: the 800 waits for the second person; the remainder and the cash move at its approval (below).
            Assert.Equal((CommandOutcome.Succeeded, "800"), (refund.Outcome, refund.Advance!.Remaining));
            Assert.Equal("7000", await BalanceAsync(finance, cash));
        }
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = N'finance.employee-advance.claim-offset.v1'"));

        // inceleme N4 / N3 (FNS-D258): the list's totals over real rows — what claims closed, what came back as money
        // (approved only), and what waits for the second person — and the stage they give.
        async Task<FinanceEmployeeAdvanceListItemV1> ItemAsync(Guid id)
        {
            await using var reader = run.Open(FinanceUser, [RecordPayment, Manage], ["SENTETIK"]);
            return Assert.Single((await reader.Advances.ListAsync(reader.Context, null, default)).Value!, x => x.Advance.Id == id);
        }
        var listed = await ItemAsync(old);
        Assert.Equal(("3000", "0", "0", FinanceEmployeeAdvanceStageV1.Closed), (listed.OffsetTotal, listed.RefundTotal, listed.PendingRefundTotal, listed.Stage));
        listed = await ItemAsync(newer);
        Assert.Equal(("1000", "0", "0", FinanceEmployeeAdvanceStageV1.PartlySettled),
            (listed.OffsetTotal, listed.RefundTotal, listed.PendingRefundTotal, listed.Stage));
        listed = await ItemAsync(single);
        Assert.Equal(("4200", "0", "800", FinanceEmployeeAdvanceStageV1.PartlySettled), (listed.OffsetTotal, listed.RefundTotal, listed.PendingRefundTotal, listed.Stage));
        var refundId = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{single}' AND Kind = 2");
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Advances.DecideMovementAsync(checker.Context, new("SENTETIK-adv-s-r-ok"),
                new(refundId, "1", true, null), default)).Outcome);
        listed = await ItemAsync(single);
        Assert.Equal(("4200", "800", "0", FinanceEmployeeAdvanceStageV1.Closed), (listed.OffsetTotal, listed.RefundTotal, listed.PendingRefundTotal, listed.Stage));
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal("7800", await BalanceAsync(finance, cash));
    }

    [SqlServerFact]
    public async Task A_claim_is_offset_first_then_its_rest_is_paid_once_from_cash_and_a_rejected_payment_becomes_the_employees_receivable()
    {
        // FNS-D142 "artan iade, eksik ödenir": 5.000 advance + 5.500 claim → offset 5.000, payment 500, cash out 5.500 in all.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var cash = await FundedCashAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);
        var advance = await ApprovedAdvanceAsync(run, Clerk, "5000", "adv-c");
        await PaidAsync(run, advance, "5000", cash, day, "c");
        var claim = await ApprovedClaimAsync(run, "5500", "c-claim");

        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var early = await finance.Advances.RecordClaimPaymentAsync(finance.Context, new("SENTETIK-cp-early"), ClaimPay(claim, cash, "5500", day), default);
            Assert.Equal((CommandOutcome.VersionConflict, FinanceEmployeeAdvanceCodesV1.ClaimOffsetFirst), (early.Outcome, early.Code));
            var offset = await finance.Advances.OffsetClaimAsync(finance.Context, new("SENTETIK-cp-off"), new(claim, "3"), default);
            Assert.Equal(("5000", "500"), (offset.Resource!.Offset, offset.Resource.Unoffset));
            Assert.Equal("5000", offset.Resource.Lines.Single().Amount);
            // S49: the line carries its cost center's department and kind, read from Settings at record time.
            Assert.Equal((Line, (Guid?)Department, "Production"), (offset.Resource.Lines[0].CostCenterId, offset.Resource.Lines[0].DepartmentId,
                offset.Resource.Lines[0].DepartmentKind));
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.MovementAmountInvalid, (await finance.Advances.RecordClaimPaymentAsync(finance.Context,
                new("SENTETIK-cp-full"), ClaimPay(claim, cash, "5500", day), default)).Code);
            var paid = await finance.Advances.RecordClaimPaymentAsync(finance.Context, new("SENTETIK-cp-1"), ClaimPay(claim, cash, "500", day), default);
            Assert.Equal((CommandOutcome.Succeeded, "500", "500"), (paid.Outcome, paid.Resource!.Amount, paid.Resource.Lines.Single().Amount));
            Assert.Equal(((Guid?)Department, "Production"), (paid.Resource.Lines[0].DepartmentId, paid.Resource.Lines[0].DepartmentKind));
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.ClaimPaymentStateInvalid, (await finance.Advances.RecordClaimPaymentAsync(finance.Context,
                new("SENTETIK-cp-2"), ClaimPay(claim, cash, "500", day), default)).Code);
            Assert.Equal("14500", await BalanceAsync(finance, cash));
        }
        var payment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.ExpenseClaimCashPayments WHERE ClaimId = '{claim}'");
        await using (var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceMovementStatusV1.Rejected, (await checker.Advances.DecideClaimPaymentAsync(checker.Context,
                new("SENTETIK-cp-no"), new(payment, "1", false, "SENTETIK yanlış kasa"), default)).Resource!.Status);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            // FNS-D249 (1): the cash does not come back; the employee owes the 500 from the rejection day (one receivable).
            Assert.Equal("14500", await BalanceAsync(finance, cash));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvances a JOIN finance.EmployeeAdvanceMovements m"
                + $" ON m.AdvanceId = a.Id WHERE a.ReceivableSourceKind = 1 AND a.ReceivableSourceId = '{payment}' AND a.AmountText = '500'"
                + " AND a.RemainingText = '500' AND a.Status = 1 AND a.DueOn IS NULL AND m.Kind = 3 AND m.Status = 2 AND m.AmountText = '500'"));
            Assert.Equal(1, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.ExpenseClaimCashPayments WHERE Id = '{payment}' AND Status = 3"
                + " AND ReversalOn IS NULL AND ReceivableOn IS NOT NULL"));
            // The offset made before the rejection stays (a claim is offset once). FNS-D249 safe rule (proje kuralı, until kural
            // answers how such a claim closes): while the employee owes this claim's rejected payment, the claim is not paid again.
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.ClaimNotOffsettable, (await finance.Advances.OffsetClaimAsync(finance.Context,
                new("SENTETIK-cp-off2"), new(claim, "3"), default)).Code);
            Assert.Equal((CommandOutcome.VersionConflict, FinanceEmployeeAdvanceCodesV1.ClaimReceivableOpen),
                await RecordClaimPaymentOutcomeAsync(finance, "SENTETIK-cp-3-open", ClaimPay(claim, cash, "500", day)));
            // The employee brings the 500 back (a refund of the receivable, like a paid advance); then the claim is paid once.
            var receivable = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvances WHERE ReceivableSourceId = '{payment}'");
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-cp-rcv-back"),
                Refund(receivable, "1", cash, "500", day), default)).Outcome);
            // kural: it enters (cash, remainder, event) at its independent approval.
            Assert.Equal("14500", await BalanceAsync(finance, cash));
            Assert.Equal("0", (await ApproveRefundAsync(run, receivable, "cp-rcv")).Advance!.Remaining);
            // FNS-D249 (e): the receivable's refund names the rejected claim payment it closes.
            Assert.Equal(payment.ToString("D"), await run.ScalarAsync<string>("SELECT JSON_VALUE(PayloadJson, '$.receivableSource.paymentId') "
                + "FROM finance.OutboxMessages WHERE EventType = N'finance.employee-advance.refund-recorded.v1' "
                + "AND JSON_VALUE(PayloadJson, '$.receivableSource.kind') = N'ClaimPayment'"));
            Assert.Equal("15000", await BalanceAsync(finance, cash));
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordClaimPaymentAsync(finance.Context, new("SENTETIK-cp-3"),
                ClaimPay(claim, cash, "500", day), default)).Outcome);
            Assert.Equal("14500", await BalanceAsync(finance, cash));
        }

        // S49: the department is in the record events of both payments and in the rejection's receivable event (FNS-D249).
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType LIKE N'finance.expense-claim.payment-%'"
            + $" AND JSON_VALUE(PayloadJson, '$.payment.lines[0].departmentId') = '{Department:D}'"
            + " AND JSON_VALUE(PayloadJson, '$.payment.lines[0].departmentKind') = N'Production'"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages"
            + " WHERE EventType = N'finance.expense-claim-payment.rejected-to-receivable.v1'"
            + $" AND JSON_VALUE(PayloadJson, '$.lines[0].departmentId') = '{Department:D}'"
            + " AND JSON_VALUE(PayloadJson, '$.lines[0].departmentKind') = N'Production'"
            + " AND JSON_VALUE(PayloadJson, '$.paymentVersion') = '1' AND JSON_VALUE(PayloadJson, '$.amount') = '500'"
            + " AND JSON_VALUE(PayloadJson, '$.companyId') IS NOT NULL AND JSON_VALUE(PayloadJson, '$.receivableAdvanceId') IS NOT NULL"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = N'finance.employee-advance.claim-offset.v1'"
            + $" AND JSON_VALUE(PayloadJson, '$.offset.lines[0].departmentId') = '{Department:D}'"));

        // A claim with no advance is paid in full; rejected, it can be offset when an advance is paid later. While the Settings
        // cost center owner cannot answer, the payment and its event are still written and the department stays null (S49).
        var plain = await ApprovedClaimAsync(run, "300", "c-plain", OtherUser);
        run.CostCentersDown = true;
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var unknown = await finance.Advances.RecordClaimPaymentAsync(finance.Context, new("SENTETIK-cp-p1"), ClaimPay(plain, cash, "300", day), default);
            Assert.Equal((CommandOutcome.Succeeded, null, null), (unknown.Outcome, unknown.Resource!.Lines[0].DepartmentId, unknown.Resource.Lines[0].DepartmentKind));
        }
        run.CostCentersDown = false;
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = N'finance.expense-claim.payment-recorded.v1'"
            + " AND JSON_VALUE(PayloadJson, '$.payment.lines[0].departmentId') IS NULL"));
        var plainPayment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.ExpenseClaimCashPayments WHERE ClaimId = '{plain}'");
        var late = await ApprovedAdvanceAsync(run, Colleague, "1000", "adv-c-late");
        await PaidAsync(run, late, "1000", cash, day, "c-late");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.ClaimNotOffsettable, (await finance.Advances.OffsetClaimAsync(finance.Context,
                new("SENTETIK-cp-p-off"), new(plain, "3"), default)).Code);
        await using (var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Advances.DecideClaimPaymentAsync(checker.Context, new("SENTETIK-cp-p-no"),
                new(plainPayment, "1", false, "SENTETIK avansla kapat"), default)).Outcome);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var reopened = (await finance.Advances.OffsetClaimAsync(finance.Context, new("SENTETIK-cp-p-off2"), new(plain, "3"), default)).Resource!;
            Assert.Equal(("300", "0"), (reopened.Offset, reopened.Unoffset));
        }
        // The rejection of the payment recorded without a department carries the frozen lines: still no department (S49).
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType LIKE N'finance.expense-claim.payment-%'"
            + " AND JSON_VALUE(PayloadJson, '$.payment.lines[0].departmentId') IS NULL"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages"
            + " WHERE EventType = N'finance.expense-claim-payment.rejected-to-receivable.v1'"
            + " AND JSON_VALUE(PayloadJson, '$.lines[0].departmentId') IS NULL"));
        // Recorded 500, recorded 500 again, recorded 300; each rejection is its receivable event, never the earlier counter event.
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType LIKE N'finance.expense-claim.payment-%'"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages"
            + " WHERE EventType = N'finance.expense-claim-payment.rejected-to-receivable.v1'"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages"
            + " WHERE EventType = N'finance.expense-claim.payment-rejection-reversed.v1'"));
    }

    [SqlServerFact]
    public async Task A_claim_offset_in_part_and_paid_for_the_rest_carries_its_expense_once_across_both_events()
    {
        // Çift gider: 4.200 advance + 5.000 claim → offset 4.200 + cash 800. The lines the two
        // events carry add up to the claim once (5.000, never 10.000); the cash moves 4.200 + 800 out, the advance ends at 0.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var cash = await FundedCashAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);
        var advance = await ApprovedAdvanceAsync(run, Clerk, "4200", "adv-x");
        await PaidAsync(run, advance, "4200", cash, day, "x");
        var claim = await ApprovedClaimAsync(run, "5000", "x-claim");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var offset = (await finance.Advances.OffsetClaimAsync(finance.Context, new("SENTETIK-x-off"), new(claim, "3"), default)).Resource!;
            Assert.Equal(("5000", "4200", "800", "0"), (offset.ClaimTotal, offset.Offset, offset.Unoffset, offset.Parts.Single().RemainingAfter));
            var paid = (await finance.Advances.RecordClaimPaymentAsync(finance.Context, new("SENTETIK-x-pay"), ClaimPay(claim, cash, "800", day), default))
                .Resource!;
            Assert.Equal(("800", "800"), (paid.Amount, paid.Lines.Single().Amount));
            Assert.Equal("15000", await BalanceAsync(finance, cash));
        }
        const string LineSum = "SELECT CAST(SUM(CAST(JSON_VALUE(line.value, '$.amount') AS decimal(19, 4))) AS int) FROM finance.OutboxMessages message "
            + "CROSS APPLY OPENJSON(message.PayloadJson, '{0}') line WHERE message.EventType = N'{1}'";
        Assert.Equal(4200, await run.ScalarAsync<int>(string.Format(LineSum, "$.offset.lines", "finance.employee-advance.claim-offset.v1")));
        Assert.Equal(800, await run.ScalarAsync<int>(string.Format(LineSum, "$.payment.lines", "finance.expense-claim.payment-recorded.v1")));
        // inceleme: the offset's audit names the offset of this claim (type and id of the same record).
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.employee-advance.claim-offset.v1'"
            + $" AND EntityType = N'Finance.ExpenseClaimAdvanceOffset' AND EntityId = N'{claim:D}'"));
    }

    [SqlServerFact]
    public async Task Two_cash_payments_of_one_claim_at_once_pay_it_exactly_once()
    {
        // inceleme: two people record the claim's cash payment at the same moment (different keys and ids); exactly one is
        // stored and the cash goes out once. The other is refused (state, conflict or "try again"), never a second payment.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var cash = await FundedCashAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);
        var claim = await ApprovedClaimAsync(run, "700", "race-claim", OtherUser);

        await using var a = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]);
        await using var b = run.Open(ManagerUser, [RecordPayment], ["SENTETIK"]);
        var both = await Task.WhenAll(
            Task.Run(() => a.Advances.RecordClaimPaymentAsync(a.Context, new("SENTETIK-race-a"), ClaimPay(claim, cash, "700", day), default)),
            Task.Run(() => b.Advances.RecordClaimPaymentAsync(b.Context, new("SENTETIK-race-b"), ClaimPay(claim, cash, "700", day), default)));
        Assert.Equal(1, both.Count(result => result.Outcome == CommandOutcome.Succeeded));
        Assert.Contains(both, result => result.Outcome is CommandOutcome.ValidationFailed or CommandOutcome.VersionConflict
            or CommandOutcome.Unavailable);
        Assert.Equal(1, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.ExpenseClaimCashPayments WHERE ClaimId = '{claim}'"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = N'finance.expense-claim.payment-recorded.v1'"));
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal("19300", await BalanceAsync(finance, cash));
    }

    [SqlServerFact]
    public async Task An_offset_and_a_payment_of_one_claim_at_once_leave_one_consistent_result()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var cash = await FundedCashAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);
        var advance = await ApprovedAdvanceAsync(run, Clerk, "5000", "adv-x");
        await PaidAsync(run, advance, "5000", cash, day, "x");
        var claim = await ApprovedClaimAsync(run, "5500", "x-claim");

        await using var a = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]);
        await using var b = run.Open(ManagerUser, [RecordPayment], ["SENTETIK"]);
        var both = await Task.WhenAll(
            Task.Run(async () => (object)await a.Advances.OffsetClaimAsync(a.Context, new("SENTETIK-x-off"), new(claim, "3"), default)),
            Task.Run(async () => (object)await b.Advances.RecordClaimPaymentAsync(b.Context, new("SENTETIK-x-pay"), ClaimPay(claim, cash, "500", day), default)));
        var offsets = await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvanceOffsets WHERE ClaimId = '{claim}'");
        var payments = await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.ExpenseClaimCashPayments WHERE ClaimId = '{claim}'");
        // Either the offset alone (the payment saw no offset: offset first, or lost the race), or the offset then the 500 payment;
        // never a payment without the offset while the advance is open, never 5.500 out of the cash twice.
        Assert.Equal(1, offsets);
        Assert.InRange(payments, 0, 1);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(payments == 1 ? "14500" : "15000", await BalanceAsync(finance, cash));
        Assert.True(both[0] is FinanceEmployeeAdvanceOffsetResultV1 { Outcome: CommandOutcome.Succeeded });
    }

    private static RecordFinanceExpenseClaimPaymentV1 ClaimPay(Guid claim, Guid cash, string amount, DateOnly day) =>
        new(Guid.NewGuid(), claim, "3", ExpensePaymentSourceKind.Cash, cash, amount, day);

    private static async Task PaidAsync(Run run, Guid advance, string amount, Guid cash, DateOnly day, string key)
    {
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new($"SENTETIK-pay-{key}"),
                Pay(advance, "2", cash, amount, day), default)).Outcome);
        var payment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{advance}' AND Kind = 1");
        await using var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]);
        Assert.Equal(CommandOutcome.Succeeded, (await checker.Advances.DecideMovementAsync(checker.Context, new($"SENTETIK-pay-{key}-ok"),
            new(payment, "1", true, null), default)).Outcome);
    }

    private static async Task<Guid> ApprovedClaimAsync(Run run, string amount, string key, Guid? user = null)
    {
        var claimId = Guid.NewGuid();
        await using (var clerk = run.Open(user ?? ClerkUser, Own))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SaveDraftAsync(clerk.Context, new($"SENTETIK-{key}-s"),
                Draft(claimId, null, receipt: true, amounts: [amount]), default)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SubmitAsync(clerk.Context, new($"SENTETIK-{key}-u"),
                new(claimId, "1", "SENTETIK gönder"), default)).Outcome);
        }
        await using var approver = run.Open(ApproverA, [Approve], ["SENTETIK"]);
        Assert.Equal(FinanceExpenseClaimStatusV1.Approved, (await approver.Service.DecideAsync(approver.Context, new($"SENTETIK-{key}-a"),
            new(claimId, "2", true, null), default)).Resource!.Status);
        return claimId;
    }

    private static RecordFinanceEmployeeAdvanceMovementV1 Pay(Guid advance, string version, Guid cash, string amount, DateOnly day) =>
        new(Guid.NewGuid(), advance, version, FinanceEmployeeAdvanceMovementKindV1.Payment, ExpensePaymentSourceKind.Cash, cash, amount, day);

    private static RecordFinanceEmployeeAdvanceMovementV1 Refund(Guid advance, string version, Guid cash, string amount, DateOnly day) =>
        new(Guid.NewGuid(), advance, version, FinanceEmployeeAdvanceMovementKindV1.Refund, ExpensePaymentSourceKind.Cash, cash, amount, day);

    private static async Task<(CommandOutcome, string?)> RecordClaimPaymentOutcomeAsync(Scope scope, string key,
        RecordFinanceExpenseClaimPaymentV1 request)
    {
        var result = await scope.Advances.RecordClaimPaymentAsync(scope.Context, new(key), request, default);
        return (result.Outcome, result.Code);
    }

    private static async Task<string?> BalanceAsync(Scope scope, Guid cash)
    {
        var balance = await new FinanceTreasuryLedger(scope.Db, Companyof(scope)).ReadAsync(Company, ExpensePaymentSourceKind.Cash, cash,
            Currency, default);
        return balance is null ? null : FinanceTreasuryBalanceText(balance);
    }

    private static GoymenERP.BuildingBlocks.Multitenancy.CompanyContext Companyof(Scope scope)
    {
        var company = new GoymenERP.BuildingBlocks.Multitenancy.CompanyContext();
        company.Set(scope.Context.CompanyId);
        return company;
    }

    private static string FinanceTreasuryBalanceText(FinanceTreasuryBalance balance) => balance.Incoming.Subtract(balance.Outgoing).Text;

    private static async Task<Guid> FundedCashAsync(Run run, string amount, Guid? currency = null)
    {
        var cash = Guid.NewGuid();
        var currencyId = currency ?? Currency;
        await using var scope = run.Open(FinanceUser);
        scope.Db.CashAccounts.Add(new CashAccountRow
        {
            Id = cash, CompanyId = Company, CurrencyId = currencyId, DisplayName = $"SENTETIK kasa {cash:N}"[..30], Status = 2, Version = 2,
            ProposedBy = "SENTETIK-cash-maker", ProposedAtUtc = DateTimeOffset.UtcNow,
            DecidedBy = "SENTETIK-cash-checker", DecidedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow,
        });
        var opening = new OpeningBalanceRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, TargetKind = 1, TargetId = cash, CurrencyId = currencyId,
            AmountText = amount, AsOfDate = new DateOnly(2026, 1, 1), Status = 2, OpeningPeriodVersion = "1",
            ProposedBy = "SENTETIK-opening-maker", ProposedAtUtc = DateTimeOffset.UtcNow,
            DecidedBy = "SENTETIK-opening-checker", DecidedAtUtc = DateTimeOffset.UtcNow, Version = 2, UpdatedAtUtc = DateTimeOffset.UtcNow,
        };
        scope.Db.OpeningBalances.Add(opening);
        scope.Db.OpeningBalanceMovements.Add(new OpeningBalanceMovementRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, OpeningBalanceId = opening.Id, Kind = 1, TargetKind = 1, TargetId = cash,
            CurrencyId = currencyId, AmountText = amount, OccurredOn = new DateOnly(2026, 1, 1),
            RecordedBy = "SENTETIK-opening-checker", RecordedAtUtc = DateTimeOffset.UtcNow,
        });
        await scope.Db.SaveChangesAsync();
        return cash;
    }
}
