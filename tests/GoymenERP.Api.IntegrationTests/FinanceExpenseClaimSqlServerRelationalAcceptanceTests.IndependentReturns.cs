using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// kural FNS-D282 and FNS-D285, 24 December 2026, on real SQL: an advance whose bank payment has a standing
/// number is not cancelled; a paid advance's return is decided by someone other than its preparer and approver and counts once;
/// a claim's open rest is offset once against the receivable of its own rejected payment by an independent person, with no
/// money moved, and is never paid twice. SENTETIK.
/// </summary>
public sealed partial class FinanceExpenseClaimSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_advance_whose_bank_payment_number_stands_is_not_cancelled_until_the_number_is_rejected()
    {
        // FNS-D282 (1): a payment instruction taken up (a standing bank number for the advance's coming payment) means the
        // payment may have started; the advance is not cancelled until the real state is settled (the number rejected).
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("10000");
        var advance = await ApprovedAdvanceAsync(run, Clerk, "5000", "d282-n");
        var bank = await FundedBankAsync(run, "20000");
        var number = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Confirmations.RecordAsync(finance.Context, new("SENTETIK-d282-n-n"), new(number,
                FinanceBankSourceV1.EmployeeAdvanceMovement, Guid.NewGuid(), bank, "D282-1", null, new DateOnly(2026, 12, 22), Amount: "5000",
                Direction: FinanceBankDirectionV1.Outgoing), default)).Outcome);

        // The advance's approver may cancel (FNS-D282), but not while the number stands, confirmed or not.
        await using (var approver = run.Open(ApproverA, ApproveAdvance))
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.CancelPaymentLive), Shape(await approver.Advances.CancelAsync(
                approver.Context, new("SENTETIK-d282-n-c1"), new(advance, "2", "SENTETIK yanlış avans"), default)));
        Assert.Equal(1, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvances WHERE Id = '{advance}' AND Status = 1"));

        // Another person rejects the number (no money left the bank): the approver then cancels the advance.
        await using (var other = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await other.Confirmations.DecideAsync(other.Context, new("SENTETIK-d282-n-x"),
                new(number, "1", false, "SENTETIK ödeme yapılmadı"), default)).Outcome);
        await using (var approver = run.Open(ApproverA, ApproveAdvance))
            Assert.Equal(CommandOutcome.Succeeded, (await approver.Advances.CancelAsync(approver.Context, new("SENTETIK-d282-n-c2"),
                new(advance, "2", "SENTETIK yanlış avans"), default)).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvances WHERE Id = '{advance}' AND Status = 3"));
    }

    [SqlServerFact]
    public async Task A_ten_thousand_advance_refunded_four_thousand_keeps_six_thousand_open_once_decided_by_an_independent_person()
    {
        // FNS-D282 (2) and (4): 10.000 paid, 4.000 comes back as cash; the cash rises only when another person — never the
        // advance's preparer or approver — approves; 6.000 stays open; the same refund (replayed key) is counted once.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var cash = await FundedCashAsync(run, "30000");
        var day = new DateOnly(2026, 12, 22);
        var advance = await ApprovedAdvanceAsync(run, Clerk, "10000", "d282-r");
        await PaidAsync(run, advance, "10000", cash, day, "d282-r");
        var refund = Refund(advance, "4", cash, "4000", day);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var back = await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-d282-r-1"), refund, default);
            // kural: recorded and reserved; the remainder and the cash move only at the independent approval below.
            Assert.Equal((CommandOutcome.Succeeded, "10000"), (back.Outcome, back.Advance!.Remaining));
            Assert.Equal("20000", await BalanceAsync(finance, cash));
            Assert.True((await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-d282-r-1"), refund, default)).Replayed);
        }
        Assert.Equal(1, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{advance}' AND Kind = 2"));

        // The advance's approver (ApproverA) and its preparer (FinanceUser, the refund's recorder too) never decide the return.
        await using (var approver = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.EarlierHandlerExcluded), MovementShape(
                await approver.Advances.DecideMovementAsync(approver.Context, new("SENTETIK-d282-r-a"), new(refund.MovementId, "1", true, null), default)));
        await using (var preparer = run.Open(FinanceUser, [ApprovePayment], ["SENTETIK"]))
            Assert.NotEqual(CommandOutcome.Succeeded, (await preparer.Advances.DecideMovementAsync(preparer.Context, new("SENTETIK-d282-r-p"),
                new(refund.MovementId, "1", true, null), default)).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements WHERE Id = '{refund.MovementId}' AND Status = 1"));

        await using (var third = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
        {
            Assert.Equal(FinanceEmployeeAdvanceMovementStatusV1.Approved, (await third.Advances.DecideMovementAsync(third.Context,
                new("SENTETIK-d282-r-ok"), new(refund.MovementId, "1", true, null), default)).Resource!.Status);
            // 30.000 − 10.000 paid + 4.000 back, once.
            Assert.Equal("24000", await BalanceAsync(third, cash));
        }
        await using (var reader = run.Open(FinanceUser, [RecordPayment, Manage], ["SENTETIK"]))
        {
            var item = Assert.Single((await reader.Advances.ListAsync(reader.Context, null, default)).Value!, x => x.Advance.Id == advance);
            Assert.Equal(("6000", "4000", "0", FinanceEmployeeAdvanceStageV1.PartlySettled),
                (item.Advance.Remaining, item.RefundTotal, item.PendingRefundTotal, item.Stage));
        }
    }

    [SqlServerFact]
    public async Task A_claim_never_takes_its_own_receivable_through_the_general_offset_and_a_waiting_refund_of_it_is_decided_first()
    {
        // inceleme: a 6.000 claim with no advance and no earlier offset; its 6.000 payment rejected became the employee's
        // receivable. The payment's recorder tries the general offset: refused (the own receivable is excluded, nothing else is
        // open). inceleme: while a 2.000 refund of the receivable waits, the independent offset waits too; once the refund is
        // approved, 4.000 is offset (event version 2 by definition, P3-2) and 2.000 of the claim stays open.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var cash = await FundedCashAsync(run, "30000");
        var day = new DateOnly(2026, 12, 22);
        var claim = await ApprovedClaimAsync(run, "6000", "d285-own");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordClaimPaymentAsync(finance.Context, new("SENTETIK-d285-own-p"),
                ClaimPay(claim, cash, "6000", day), default)).Outcome);
        var payment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.ExpenseClaimCashPayments WHERE ClaimId = '{claim}'");
        await using (var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceMovementStatusV1.Rejected, (await checker.Advances.DecideClaimPaymentAsync(checker.Context,
                new("SENTETIK-d285-own-x"), new(payment, "1", false, "SENTETIK belge eksik"), default)).Resource!.Status);
        var receivable = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvances WHERE ReceivableSourceId = '{payment}'");
        var claimVersion = (await run.ScalarAsync<long>($"SELECT Version FROM finance.ExpenseClaims WHERE Id = '{claim}'")).ToString();
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.NothingToOffset),
                OffsetShape(await finance.Advances.OffsetClaimAsync(finance.Context, new("SENTETIK-d285-own-o"), new(claim, claimVersion), default)));
            // A 2.000 refund of the receivable, recorded and still waiting.
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-d285-own-r"),
                Refund(receivable, "1", cash, "2000", day), default)).Outcome);
        }
        Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvanceOffsets WHERE ClaimId = '{claim}'"));
        var refund = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{receivable}' AND Kind = 2");
        await using (var independent = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
        {
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.ReceivableRefundPending),
                OffsetShape(await independent.Advances.OffsetClaimWithReceivableAsync(independent.Context, new("SENTETIK-d285-own-w"),
                    new(claim, claimVersion, receivable, "2"), default)));
            Assert.Equal(FinanceEmployeeAdvanceMovementStatusV1.Approved, (await independent.Advances.DecideMovementAsync(independent.Context,
                new("SENTETIK-d285-own-r-ok"), new(refund, "1", true, null), default)).Resource!.Status);
            var offset = await independent.Advances.OffsetClaimWithReceivableAsync(independent.Context, new("SENTETIK-d285-own-ok"),
                new(claim, claimVersion, receivable, "3"), default);
            Assert.Equal((CommandOutcome.Succeeded, "4000", "2000"), (offset.Outcome, offset.Resource!.Offset, offset.Resource.Unoffset));
        }
        Assert.Equal(2L, await run.ScalarAsync<long>("SELECT AggregateVersion FROM finance.OutboxMessages WHERE EventType = "
            + $"N'finance.employee-advance.claim-offset.v1' AND AggregateId = '{claim}'"));
        Assert.Equal("0", await run.ScalarAsync<string>($"SELECT RemainingText FROM finance.EmployeeAdvances WHERE Id = '{receivable}'"));
    }

    [SqlServerFact]
    public async Task A_claim_whose_own_payment_was_rejected_is_offset_once_against_that_receivable_by_an_independent_person()
    {
        // FNS-D285: a 10.000 claim, 4.000 offset against an advance (kept); the 6.000 payment rejected while the money was out
        // became the employee's receivable; the claim is never paid twice. An independent person offsets the claim's open 6.000
        // against that receivable once; no money moves.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var cash = await FundedCashAsync(run, "30000");
        var day = new DateOnly(2026, 12, 22);
        var advance = await ApprovedAdvanceAsync(run, Clerk, "4000", "d285-a");
        await PaidAsync(run, advance, "4000", cash, day, "d285-a");
        var claim = await ApprovedClaimAsync(run, "10000", "d285-claim");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            Assert.Equal("4000", (await finance.Advances.OffsetClaimAsync(finance.Context, new("SENTETIK-d285-o"), new(claim, "3"), default)).Resource!.Offset);
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordClaimPaymentAsync(finance.Context, new("SENTETIK-d285-p"),
                ClaimPay(claim, cash, "6000", day), default)).Outcome);
        }
        var payment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.ExpenseClaimCashPayments WHERE ClaimId = '{claim}'");
        await using (var checker = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceMovementStatusV1.Rejected, (await checker.Advances.DecideClaimPaymentAsync(checker.Context,
                new("SENTETIK-d285-x"), new(payment, "1", false, "SENTETIK belge eksik"), default)).Resource!.Status);
        var receivable = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvances WHERE ReceivableSourceId = '{payment}'");
        var claimVersion = (await run.ScalarAsync<long>($"SELECT Version FROM finance.ExpenseClaims WHERE Id = '{claim}'")).ToString();
        var request = new OffsetFinanceExpenseClaimWithReceivableV1(claim, claimVersion, receivable, "1");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            Assert.Equal((CommandOutcome.VersionConflict, FinanceEmployeeAdvanceCodesV1.ClaimReceivableOpen),
                await RecordClaimPaymentOutcomeAsync(finance, "SENTETIK-d285-p2", ClaimPay(claim, cash, "6000", day)));
            // The general offset never takes this claim's own receivable (only the independent path does).
            Assert.NotEqual(CommandOutcome.Succeeded, (await finance.Advances.OffsetClaimAsync(finance.Context, new("SENTETIK-d285-o2"),
                new(claim, claimVersion), default)).Outcome);
        }

        // Not independent: the payment's recorder (also holding the approve name), the payment's rejecter and claim approver,
        // and the employee. Nothing is written.
        foreach (var (person, key) in new[] { (FinanceUser, "rec"), (ApproverA, "dec"), (ClerkUser, "emp") })
        {
            await using var scope = run.Open(person, [ApprovePayment], ["SENTETIK"]);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.EarlierHandlerExcluded),
                OffsetShape(await scope.Advances.OffsetClaimWithReceivableAsync(scope.Context, new($"SENTETIK-d285-{key}"), request, default)));
        }
        Assert.Equal("6000", await run.ScalarAsync<string>($"SELECT RemainingText FROM finance.EmployeeAdvances WHERE Id = '{receivable}'"));

        // Another claim's receivable is not this claim's evidence.
        var otherClaim = await ApprovedClaimAsync(run, "300", "d285-other");
        await using (var independent = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.ReceivableNotThisClaim),
                OffsetShape(await independent.Advances.OffsetClaimWithReceivableAsync(independent.Context, new("SENTETIK-d285-wrong"),
                    new(otherClaim, (await run.ScalarAsync<long>($"SELECT Version FROM finance.ExpenseClaims WHERE Id = '{otherClaim}'")).ToString(),
                        receivable, "1"), default)));

        long cashMovements;
        await using (var independent = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
        {
            cashMovements = await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents");
            var offset = await independent.Advances.OffsetClaimWithReceivableAsync(independent.Context, new("SENTETIK-d285-ok"), request, default);
            Assert.Equal((CommandOutcome.Succeeded, "6000", "0"), (offset.Outcome, offset.Resource!.Offset, offset.Resource.Unoffset));
            var part = Assert.Single(offset.Resource.Parts);
            Assert.Equal((receivable, "0", FinanceEmployeeAdvanceClosingSourceKindV1.ClaimPayment, (Guid?)payment),
                (part.AdvanceId, part.RemainingAfter, part.ReceivableSource!.Kind, part.ReceivableSource.PaymentId));
            Assert.True((await independent.Advances.OffsetClaimWithReceivableAsync(independent.Context, new("SENTETIK-d285-ok"), request, default)).Replayed);
            // Once: a second offset of the same receivable is refused (it is closed now).
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.ReceivableNotThisClaim),
                OffsetShape(await independent.Advances.OffsetClaimWithReceivableAsync(independent.Context, new("SENTETIK-d285-again"),
                    request with { ExpectedReceivableVersion = "2" }, default)));
        }
        // No money moved; the cash holds 30.000 − 4.000 (advance) − 6.000 (rejected payment, owed and now offset).
        Assert.Equal(cashMovements, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            Assert.Equal("20000", await BalanceAsync(finance, cash));
            // The claim is fully covered (4.000 + 6.000): it is never paid a second time.
            Assert.NotEqual(CommandOutcome.Succeeded,
                (await RecordClaimPaymentOutcomeAsync(finance, "SENTETIK-d285-p3", ClaimPay(claim, cash, "6000", day))).Item1);
        }
        Assert.Equal(2, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvanceOffsets WHERE ClaimId = '{claim}'"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            $"SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = N'finance.employee-advance.claim-offset.v1' AND AggregateId = '{claim}' AND AggregateVersion = 2"));
    }

    private static (CommandOutcome, string?) OffsetShape(FinanceEmployeeAdvanceOffsetResultV1 result) => (result.Outcome, result.Code);
}
