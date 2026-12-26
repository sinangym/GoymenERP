using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D258 on a REAL SQL Server with the PRODUCTION bank evidence issuer: an employee advance is paid from a bank account and
/// refunded into it under S02 — the movement id is chosen first, its bank number is entered with amount and direction and
/// confirmed by another person, who is nobody on the advance's side; only then the record moves the bank balance, claiming the
/// number once. SENTETIK.
/// </summary>
public sealed partial class FinanceExpenseClaimSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_advance_paid_from_a_bank_waits_for_a_number_confirmed_by_nobody_on_the_advance_side_then_moves_once()
    {
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("10000");
        var advance = await ApprovedAdvanceAsync(run, Clerk, "5000", "adv-b");
        var bank = await FundedBankAsync(run, "20000");
        var day = new DateOnly(2026, 12, 22);
        var movement = Guid.NewGuid();
        var pay = Pay(advance, "2", bank, "5000", day) with { MovementId = movement, SourceKind = ExpensePaymentSourceKind.Bank };

        // No confirmed number: inceleme / N1 — a rule refusal with its code (422 on HTTP), nothing stored, the bank untouched.
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var early = await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-b-1"), pay, default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceBankTransactionClaimV1.UnavailableCode), (early.Outcome, early.Code));
            Assert.Equal("20000", await BankBalanceAsync(finance, bank));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements"));

        // The recorder enters the number before the movement exists; the confirmation says the source is not recorded yet.
        var number = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var entered = await finance.Confirmations.RecordAsync(finance.Context, new("SENTETIK-adv-b-n"), new(number,
                FinanceBankSourceV1.EmployeeAdvanceMovement, movement, bank, "AVN-1", null, day, Amount: "5000",
                Direction: FinanceBankDirectionV1.Outgoing), default);
            Assert.Equal((CommandOutcome.Succeeded, true), (entered.Outcome, entered.Resource!.SourcePending));
        }
        // The advance's approver confirms it: the confirmation stands, but the record refuses a confirmer on the advance's side.
        await using (var approver = run.Open(ApproverA, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await approver.Confirmations.DecideAsync(approver.Context, new("SENTETIK-adv-b-a"),
                new(number, "1", true, null), default)).Outcome);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var side = await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-b-2"), pay, default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceBankTransactionClaimV1.ConfirmerCode), (side.Outcome, side.Code));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims"));

        // Another person revokes that confirmation (no effect was taken); the number is entered again and confirmed by a third.
        await using (var third = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await third.Confirmations.RevokeAsync(third.Context, new("SENTETIK-adv-b-rv"),
                new(number, "2", "SENTETIK avans onaylayanı teyit etti"), default)).Outcome);
        var again = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Confirmations.RecordAsync(finance.Context, new("SENTETIK-adv-b-n2"), new(again,
                FinanceBankSourceV1.EmployeeAdvanceMovement, movement, bank, "AVN-1", null, day, Amount: "5000",
                Direction: FinanceBankDirectionV1.Outgoing), default)).Outcome);
        await using (var third = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await third.Confirmations.DecideAsync(third.Context, new("SENTETIK-adv-b-c"),
                new(again, "1", true, null), default)).Outcome);

        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var paid = await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-b-3"), pay, default);
            Assert.True(paid.Outcome == CommandOutcome.Succeeded, $"{paid.Outcome} {paid.Code}");
            Assert.Equal(ExpensePaymentSourceKind.Bank, paid.Resource!.SourceKind);
            Assert.Equal("15000", await BankBalanceAsync(finance, bank));
            Assert.True((await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-b-3"), pay, default)).Replayed);
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            $"SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId = '{movement}' AND EvidenceId = '{again}' AND SourceKind = 8"));
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(FinanceEmployeeAdvanceMovementStatusV1.Approved, (await checker.Advances.DecideMovementAsync(checker.Context,
                new("SENTETIK-adv-b-ok"), new(movement, "1", true, null), default)).Resource!.Status);

        // A refund into the bank: its own number (incoming), the same number never taken again.
        var refund = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var used = await finance.Confirmations.RecordAsync(finance.Context, new("SENTETIK-adv-b-rn0"), new(Guid.NewGuid(),
                FinanceBankSourceV1.EmployeeAdvanceMovement, refund, bank, "AVN-1", null, day, Amount: "800",
                Direction: FinanceBankDirectionV1.Incoming), default);
            Assert.Equal(FinanceBankConfirmationCodesV1.NumberUsed, used.Code);
        }
        var refundNumber = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Confirmations.RecordAsync(finance.Context, new("SENTETIK-adv-b-rn"), new(refundNumber,
                FinanceBankSourceV1.EmployeeAdvanceMovement, refund, bank, "AVN-2", null, day, Amount: "800",
                Direction: FinanceBankDirectionV1.Incoming), default)).Outcome);
        await using (var third = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await third.Confirmations.DecideAsync(third.Context, new("SENTETIK-adv-b-rc"),
                new(refundNumber, "1", true, null), default)).Outcome);
        await using (var finance = run.Open(FinanceUser, [RecordPayment], ["SENTETIK"]))
        {
            var back = await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-b-r"),
                Refund(advance, "4", bank, "800", day) with { MovementId = refund, SourceKind = ExpensePaymentSourceKind.Bank }, default);
            // kural: the bank refund waits for its independent approval — reserved, nothing moved yet.
            Assert.Equal((CommandOutcome.Succeeded, "5000"), (back.Outcome, back.Advance!.Remaining));
            Assert.Equal("15000", await BankBalanceAsync(finance, bank));
        }

        // inceleme B5: each bank movement's row shows the confirmed number its claim took; inceleme N3: the waiting refund is apart.
        await using (var finance = run.Open(FinanceUser, [RecordPayment, Manage], ["SENTETIK"]))
        {
            var rows = (await finance.Advances.ListMovementsAsync(finance.Context, advance, default)).Value!;
            Assert.Equal(("AVN-1", (int?)null), (rows.Single(x => x.Id == movement).BankReferenceNo, rows.Single(x => x.Id == movement).BankLineNo));
            Assert.Equal("AVN-2", rows.Single(x => x.Id == refund).BankReferenceNo);
            var item = Assert.Single((await finance.Advances.ListAsync(finance.Context, null, default)).Value!, x => x.Advance.Id == advance);
            Assert.Equal(("0", "0", "800"), (item.OffsetTotal, item.RefundTotal, item.PendingRefundTotal));
        }

        // FNS-D258 migration: forward fix while a bank advance movement exists.
        var guard = Assert.IsType<SqlOperation>(new AddEmployeeAdvanceBankMovements().DownOperations[0]).Sql;
        Assert.Equal(52690, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements WHERE SourceKind = 0"));
    }

    [SqlServerFact]
    public async Task A_travel_advance_in_a_foreign_currency_is_paid_and_partly_refunded_in_its_own_currency_and_its_stage_follows()
    {
        // FNS-D258: a foreign-currency advance (the policy's currency) moves its own currency's cash only, at its own scale; a
        // travel advance is a label; the list shows where it stands.
        await using var run = await Run.StartAsync();
        run.Now = AdvanceNow;
        run.AdvancePolicy = AdvancePolicy("3000", currency: Dollar);
        var advance = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, Manage))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.SaveDraftAsync(finance.Context, new("SENTETIK-adv-fx-s"),
                new(advance, null, Clerk, Dollar, "1000.5", "SENTETIK seyahat avansı", FinanceEmployeeAdvancePurposeV1.Travel), default)).Outcome);
        await using (var approver = run.Open(ApproverA, ApproveAdvance))
            Assert.Equal(CommandOutcome.Succeeded, (await approver.Advances.ApproveAsync(approver.Context, new("SENTETIK-adv-fx-a"),
                new(advance, "1"), default)).Outcome);
        var lira = await FundedCashAsync(run, "9000");
        var dollars = await FundedCashAsync(run, "5000", Dollar);
        var day = new DateOnly(2026, 12, 22);

        await using (var finance = run.Open(FinanceUser, [RecordPayment, Manage], ["SENTETIK"]))
        {
            // A lira cash account never pays a dollar advance.
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.TreasuryAccountInvalid, (await finance.Advances.RecordMovementAsync(finance.Context,
                new("SENTETIK-adv-fx-try"), Pay(advance, "2", lira, "1000.5", day), default)).Code);
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-fx-p"),
                Pay(advance, "2", dollars, "1000.5", day), default)).Outcome);
            var item = Assert.Single((await finance.Advances.ListAsync(finance.Context, null, default)).Value!, x => x.Advance.Id == advance);
            Assert.Equal((FinanceEmployeeAdvanceStageV1.Given, FinanceEmployeeAdvancePurposeV1.Travel), (item.Stage, item.Advance.Purpose));
        }
        var payment = await run.ScalarAsync<Guid>($"SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{advance}'");
        await using (var checker = run.Open(ApproverB, [ApprovePayment], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Advances.DecideMovementAsync(checker.Context, new("SENTETIK-adv-fx-ok"),
                new(payment, "1", true, null), default)).Outcome);
        await using (var finance = run.Open(FinanceUser, [RecordPayment, Manage], ["SENTETIK"]))
        {
            Assert.Equal(FinanceEmployeeAdvanceCodesV1.AmountScaleInvalid, (await finance.Advances.RecordMovementAsync(finance.Context,
                new("SENTETIK-adv-fx-scale"), Refund(advance, "4", dollars, "200.255", day), default)).Code);
            var back = await finance.Advances.RecordMovementAsync(finance.Context, new("SENTETIK-adv-fx-r"), Refund(advance, "4", dollars, "200.25", day), default);
            // kural: recorded, reserved, nothing moved; the independent approval brings it in.
            Assert.Equal((CommandOutcome.Succeeded, "1000.5"), (back.Outcome, back.Advance!.Remaining));
            Assert.Equal("3999.5", await CashBalanceAsync(finance, dollars, Dollar));
            Assert.Equal("800.25", (await ApproveRefundAsync(run, advance, "adv-fx")).Advance!.Remaining);
            Assert.Equal("4199.75", await CashBalanceAsync(finance, dollars, Dollar));
            Assert.Equal("9000", await CashBalanceAsync(finance, lira, Currency));
            var item = Assert.Single((await finance.Advances.ListAsync(finance.Context, null, default)).Value!, x => x.Advance.Id == advance);
            Assert.Equal(FinanceEmployeeAdvanceStageV1.PartlySettled, item.Stage);
        }
        Assert.Equal(2, await run.ScalarAsync<int>(
            $"SELECT COUNT(*) FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{advance}' AND CurrencyId = '{Dollar}'"));
        // inceleme (live lock 52737): a foreign-currency cash movement carries no TL amount, rate, rate day, kind or source yet,
        // so its voucher waits — every movement says "accounting pending" and its event carries no TL facts.
        await using (var finance = run.Open(FinanceUser, [RecordPayment, Manage], ["SENTETIK"]))
            Assert.All((await finance.Advances.ListMovementsAsync(finance.Context, advance, default)).Value!, x => Assert.True(x.AccountingPending));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId IN "
            + $"(SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{advance}') AND (PayloadJson LIKE N'%\"tlAmount\"%' "
            + "OR PayloadJson LIKE N'%\"exchangeRate\"%')"));
        Assert.True(await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId IN "
            + $"(SELECT Id FROM finance.EmployeeAdvanceMovements WHERE AdvanceId = '{advance}')") >= 1);
        Assert.Equal(2, await run.ScalarAsync<int>($"SELECT Purpose FROM finance.EmployeeAdvances WHERE Id = '{advance}'"));
    }

    private static async Task<string?> CashBalanceAsync(Scope scope, Guid cash, Guid currency)
    {
        var balance = await new FinanceTreasuryLedger(scope.Db, Companyof(scope)).ReadAsync(Company, ExpensePaymentSourceKind.Cash, cash,
            currency, default);
        return balance is null ? null : FinanceTreasuryBalanceText(balance);
    }

    private static async Task<string?> BankBalanceAsync(Scope scope, Guid bank)
    {
        var balance = await new FinanceTreasuryLedger(scope.Db, Companyof(scope)).ReadAsync(Company, ExpensePaymentSourceKind.Bank, bank,
            Currency, default);
        return balance is null ? null : FinanceTreasuryBalanceText(balance);
    }

    private static async Task<Guid> FundedBankAsync(Run run, string amount, Guid? currency = null)
    {
        var bank = Guid.NewGuid();
        var currencyId = currency ?? Currency;
        await using var scope = run.Open(FinanceUser);
        scope.Db.BankAccounts.Add(new BankAccountRow
        {
            Id = bank, CompanyId = Company, CurrencyId = currencyId, DisplayName = "SENTETIK avans bankası", Version = 2, Status = 2,
            ProposedBy = "SENTETIK-bank-maker", ProposedAtUtc = DateTimeOffset.UtcNow, ApprovedBy = "SENTETIK-bank-checker",
            ApprovedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow, MoneyMovementEligible = true,
            Iban = "TR330006100519786457841326",
        });
        var opening = new OpeningBalanceRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, TargetKind = 2, TargetId = bank,
            CurrencyId = currencyId, AmountText = amount, AsOfDate = new DateOnly(2026, 1, 1), Status = 2, OpeningPeriodVersion = "1",
            ProposedBy = "SENTETIK-opening-maker", ProposedAtUtc = DateTimeOffset.UtcNow,
            DecidedBy = "SENTETIK-opening-checker", DecidedAtUtc = DateTimeOffset.UtcNow, Version = 2, UpdatedAtUtc = DateTimeOffset.UtcNow,
        };
        scope.Db.OpeningBalances.Add(opening);
        scope.Db.OpeningBalanceMovements.Add(new OpeningBalanceMovementRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, OpeningBalanceId = opening.Id, Kind = 1,
            TargetKind = 2, TargetId = bank, CurrencyId = currencyId, AmountText = amount,
            OccurredOn = new DateOnly(2026, 1, 1), RecordedBy = "SENTETIK-opening-checker", RecordedAtUtc = DateTimeOffset.UtcNow,
        });
        await scope.Db.SaveChangesAsync();
        return bank;
    }
}
