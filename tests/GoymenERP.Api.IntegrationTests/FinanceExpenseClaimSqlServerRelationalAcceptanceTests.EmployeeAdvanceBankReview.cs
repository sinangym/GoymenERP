using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D258 review (C P2-1, P2-2; B P3-1) on a REAL SQL Server with the PRODUCTION bank evidence issuer: a reviser of the advance
/// draft is on its preparer side for the bank number too; a foreign-currency bank advance waits for its TL facts (6A); and a
/// rejected bank advance payment keeps its confirmed number visible while the number is taken again only through the bank's
/// reuse. SENTETIK.
/// </summary>
public sealed partial class FinanceExpenseClaimSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_person_who_revised_the_advance_draft_does_not_confirm_its_bank_payment_number()
    {
        // K1 saves the draft, K2 revises it, K3 approves, K4 records the payment; K2 confirming the number is refused at the record.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("10000");
        var advance = await AdvanceDraftAsync(run, Clerk, "4000", "adv-rv");
        await using (var reviser = run.Open(OtherUser, Manage))
            Assert.Equal(CommandOutcome.Succeeded, (await reviser.Advances.SaveDraftAsync(reviser.Context, new("SENTETIK-adv-rv-e"),
                new(advance, "1", Clerk, Currency, "5000", "SENTETIK iş avansı (düzeltildi)"), default)).Outcome);
        await using (var approver = run.Open(ApproverA, ApproveAdvance))
            Assert.Equal(CommandOutcome.Succeeded, (await approver.Advances.ApproveAsync(approver.Context, new("SENTETIK-adv-rv-a"),
                new(advance, "2"), default)).Outcome);
        var bank = await FundedBankAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);
        var movement = Guid.NewGuid();
        var pay = Pay(advance, "3", bank, "5000", day) with { MovementId = movement, SourceKind = ExpensePaymentSourceKind.Bank };
        var number = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Confirmations.RecordAsync(finance.Context, new("SENTETIK-adv-rv-n"), new(number,
                FinanceBankSourceV1.EmployeeAdvanceMovement, movement, bank, "AVN-RV", null, day, Amount: "5000",
                Direction: FinanceBankDirectionV1.Outgoing), default)).Outcome);
        await using (var reviser = run.Open(OtherUser, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await reviser.Confirmations.DecideAsync(reviser.Context, new("SENTETIK-adv-rv-c"),
                new(number, "1", true, null), default)).Outcome);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var refused = await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-rv-p"), pay, default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceBankTransactionClaimV1.ConfirmerCode), (refused.Outcome, refused.Code));
            Assert.Equal("20000", await BankBalanceAsync(finance, bank));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims"));

        // Control: a person with no part in the draft confirms a fresh entry of the number; the same record then passes.
        await using (var third = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await third.Confirmations.RevokeAsync(third.Context, new("SENTETIK-adv-rv-rv"),
                new(number, "2", "SENTETIK taslağı düzelten teyit etti"), default)).Outcome);
        var again = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Confirmations.RecordAsync(finance.Context, new("SENTETIK-adv-rv-n2"), new(again,
                FinanceBankSourceV1.EmployeeAdvanceMovement, movement, bank, "AVN-RV", null, day, Amount: "5000",
                Direction: FinanceBankDirectionV1.Outgoing), default)).Outcome);
        await using (var third = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await third.Confirmations.DecideAsync(third.Context, new("SENTETIK-adv-rv-c2"),
                new(again, "1", true, null), default)).Outcome);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-rv-p2"), pay,
                default)).Outcome);
        // After the record the confirmation's own people rule names the reviser too (one list for both sides).
        Assert.Equal(1, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId = '{movement}'"));
    }

    [SqlServerFact]
    public async Task A_foreign_currency_advance_is_not_paid_from_a_bank_until_its_tl_facts_are_recorded()
    {
        // inceleme (6A, FNS-D259/267): the TL amount, rate, rate day, kind and source are not recorded yet; the bank path of a
        // foreign-currency advance is closed with its own reason, nothing is stored; cash stays open (the travel advance test).
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("3000", currency: Dollar);
        var advance = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, Manage))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.SaveDraftAsync(finance.Context, new("SENTETIK-adv-fxb-s"),
                new(advance, null, Clerk, Dollar, "1000", "SENTETIK seyahat avansı"), default)).Outcome);
        await using (var approver = run.Open(ApproverA, ApproveAdvance))
            Assert.Equal(CommandOutcome.Succeeded, (await approver.Advances.ApproveAsync(approver.Context, new("SENTETIK-adv-fxb-a"),
                new(advance, "1"), default)).Outcome);
        var bank = await FundedBankAsync(run, "5000", Dollar);
        // inceleme T2: the gate holds even with a confirmed number for exactly this leg — without the gate the payment would pass.
        var movement = Guid.NewGuid();
        var day = new DateOnly(2026, 12, 22);
        var number = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Confirmations.RecordAsync(finance.Context, new("SENTETIK-adv-fxb-n"), new(number,
                FinanceBankSourceV1.EmployeeAdvanceMovement, movement, bank, "FXB-1", null, day, Amount: "1000",
                Direction: FinanceBankDirectionV1.Outgoing), default)).Outcome);
        await using (var third = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await third.Confirmations.DecideAsync(third.Context, new("SENTETIK-adv-fxb-c"),
                new(number, "1", true, null), default)).Outcome);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var closed = await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-fxb-p"),
                Pay(advance, "2", bank, "1000", day) with { SourceKind = ExpensePaymentSourceKind.Bank, MovementId = movement }, default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.ForeignBankClosed), (closed.Outcome, closed.Code));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims"));
    }

    [SqlServerFact]
    public async Task A_rejected_bank_advance_payment_keeps_its_confirmed_number_bound_and_the_number_is_not_taken_again()
    {
        // inceleme, as kural FNS-D284 changed it: the confirmed number says the money left, so the rejection keeps
        // the money with the employee (no reversal); its confirmation and claim stay; the same number is not taken by a new
        // entry, and the bank's reuse is refused too, because the first use still stands.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("10000");
        var advance = await ApprovedAdvanceAsync(run, Clerk, "5000", "adv-rj");
        var bank = await FundedBankAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);
        var movement = Guid.NewGuid();
        var number = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Confirmations.RecordAsync(finance.Context, new("SENTETIK-adv-rj-n"), new(number,
                FinanceBankSourceV1.EmployeeAdvanceMovement, movement, bank, "AVN-RJ", null, day, Amount: "5000",
                Direction: FinanceBankDirectionV1.Outgoing), default)).Outcome);
        await using (var third = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await third.Confirmations.DecideAsync(third.Context, new("SENTETIK-adv-rj-c"),
                new(number, "1", true, null), default)).Outcome);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-rj-p"),
                Pay(advance, "2", bank, "5000", day) with { MovementId = movement, SourceKind = ExpensePaymentSourceKind.Bank }, default)).Outcome);
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceMovementStatusV1.Rejected, (await checker.Advances.DecideMovementAsync(checker.Context,
                new("SENTETIK-adv-rj-no"), new(movement, "1", false, "SENTETIK yanlış hesap"), default)).Resource!.Status);

        // History stays: the confirmed number and its single claim.
        Assert.Equal(1, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.BankConfirmations WHERE Id = '{number}' AND Status = 2"));
        Assert.Equal(1, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId = '{movement}'"));
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            Assert.Equal("15000", await BankBalanceAsync(finance, bank));
            var next = Guid.NewGuid();
            // A plain new entry of the same number is refused (it was used) ...
            var used = await finance.Confirmations.RecordAsync(finance.Context, new("SENTETIK-adv-rj-n2"), new(Guid.NewGuid(),
                FinanceBankSourceV1.EmployeeAdvanceMovement, next, bank, "avn-rj", null, day, Amount: "5000",
                Direction: FinanceBankDirectionV1.Outgoing), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.NumberUsed), (used.Outcome, used.Code));
            // ... and so is the bank's reuse: the payment whose money stayed with the employee still holds the number.
            var asked = await finance.Confirmations.RecordAsync(finance.Context, new("SENTETIK-adv-rj-n3"), new(Guid.NewGuid(),
                FinanceBankSourceV1.EmployeeAdvanceMovement, next, bank, "AVN-RJ", null, day, Amount: "5000",
                Direction: FinanceBankDirectionV1.Outgoing, RequestReuse: true), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.NumberLive), (asked.Outcome, asked.Code));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE ReferenceNo = N'AVN-RJ'"));
    }

    [SqlServerFact]
    public async Task The_employee_by_the_stored_or_a_later_link_and_the_preparer_never_confirm_the_advance_bank_number()
    {
        // inceleme: each of them confirms the number of a fresh advance's bank payment; the record refuses it with the
        // confirmer code and stores nothing.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("20000");
        var bank = await FundedBankAsync(run, "50000");
        var day = new DateOnly(2026, 12, 22);
        var linkedLater = Guid.Parse("f3850000-0000-4000-8000-0000000000a7");
        var cases = new (string Name, Guid Employee, Guid Confirmer)[]
        {
            ("stored", Clerk, ClerkUser),            // the employee's user as stored on the advance
            ("linked", Driver, linkedLater),         // a user linked to the employee after the advance was saved
            ("preparer", Colleague, FinanceUser),    // the advance's preparer (AdvanceDraftAsync saves as FinanceUser)
        };
        foreach (var (name, employee, confirmer) in cases)
        {
            run.DriverUser = null;
            var advance = await ApprovedAdvanceAsync(run, employee, "1000", $"adv-ex-{name}");
            if (name == "linked") run.DriverUser = linkedLater;
            var movement = Guid.NewGuid();
            var number = Guid.NewGuid();
            await using (var recorder = run.Open(ApproverB, [RecordPayment], ["SENTETIK"]))
                Assert.Equal(CommandOutcome.Succeeded, (await recorder.Confirmations.RecordAsync(recorder.Context, new($"SENTETIK-adv-ex-{name}-n"),
                    new(number, FinanceBankSourceV1.EmployeeAdvanceMovement, movement, bank, $"AVN-EX-{name}", null, day, Amount: "1000",
                        Direction: FinanceBankDirectionV1.Outgoing), default)).Outcome);
            await using (var side = run.Open(confirmer, [ApprovePayment], ["SENTETIK"]))
                Assert.Equal(CommandOutcome.Succeeded, (await side.Confirmations.DecideAsync(side.Context, new($"SENTETIK-adv-ex-{name}-c"),
                    new(number, "1", true, null), default)).Outcome);
            await using (var recorder = run.Open(ApproverB, [RecordPayment], ["SENTETIK"]))
            {
                var refused = await recorder.Advances.RecordMovementAsync(recorder.Context, new($"SENTETIK-adv-ex-{name}-p"),
                    Pay(advance, "2", bank, "1000", day) with { MovementId = movement, SourceKind = ExpensePaymentSourceKind.Bank }, default);
                Assert.Equal((name, CommandOutcome.ValidationFailed, FinanceBankTransactionClaimV1.ConfirmerCode),
                    (name, refused.Outcome, refused.Code));
            }
            Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements WHERE Id = '{movement}'"));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims"));
    }

    [SqlServerFact]
    public async Task A_bank_account_not_eligible_for_money_movements_never_pays_an_advance()
    {
        // inceleme (FM4): an approved bank account without the money-movement flag is refused before any number is read.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("10000");
        var advance = await ApprovedAdvanceAsync(run, Clerk, "1000", "adv-ne");
        var bank = await FundedBankAsync(run, "5000");
        await run.ExecuteAsync($"UPDATE finance.BankAccounts SET MoneyMovementEligible = 0 WHERE Id = '{bank}'");
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var refused = await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-ne-p"),
                Pay(advance, "2", bank, "1000", new DateOnly(2026, 12, 22)) with { SourceKind = ExpensePaymentSourceKind.Bank }, default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.TreasuryAccountInvalid), (refused.Outcome, refused.Code));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements"));
    }
}
