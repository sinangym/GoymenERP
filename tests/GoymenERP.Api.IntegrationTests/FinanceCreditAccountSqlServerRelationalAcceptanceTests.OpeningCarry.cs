using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Q-04 / YOL-D93 (first-week single entry), real SQL, SENTETIK: a bank credit of 1,000,000.00 already drawn before go-live,
/// 400,000.00 still owed in 8 remaining installments, is carried over once — the credit account with its remaining plan and
/// one opening-balance movement. No bank inflow and no drawdown is created again, the past installments create no debt (no
/// open item, no money event), the preparer cannot approve, and the same keys never write a second movement.
/// </summary>
public sealed partial class FinanceCreditAccountSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Q04_a_drawn_credit_is_carried_once_with_its_remaining_principal_and_plan_and_never_drawn_again()
    {
        await using var run = await Run.StartAsync();
        CreditPlanInstallmentInput[] remaining = [.. Enumerable.Range(1, 8).Select(sequence => new CreditPlanInstallmentInput(
            sequence, new DateOnly(2027, 1, 15).AddMonths(sequence - 1), "50000.00", "50000.00", "0.00", "0.00", "0.00"))];
        var request = Request() with
        {
            PrincipalAmount = "400000.00", StartDate = new DateOnly(2026, 12, 31), Installments = remaining,
            Profile = Request().Profile! with { Cash = new(CreditCashKindV1.Installment, remaining.Max(line => line.DueDate)) },
        };

        Guid accountId;
        await using (var maker = run.Open(CompanyA, Maker))
        {
            var proposed = await maker.Credits.ProposeAsync(maker.Context, Key("q04-credit-p"), request, default);
            Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome);
            accountId = proposed.Resource!.Id;
            // The preparer cannot approve the account.
            Assert.NotEqual(CommandOutcome.Succeeded,
                (await maker.Credits.ApproveAsync(maker.Context, Key("q04-credit-self"), new(accountId, "1"), default)).Outcome);
        }
        CreditAccountView account;
        await using (var checker = run.Open(CompanyA, Checker))
            account = (await checker.Credits.ApproveAsync(checker.Context, Key("q04-credit-a"), new(accountId, "1"), default)).Resource!;
        Assert.Equal(8, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditAccountInstallments WHERE CreditAccountId=@id", ("@id", accountId)));

        // The carried-over balance: one opening movement for the remaining 400,000.00, no bank effect (the 1,000,000.00 was
        // drawn before go-live and is in the bank's own opening balance).
        var opening = new CreditMovementProposeV1(account.Id, account.Version, CreditMovementKindV1.OpeningBalance,
            new("SENTETIK devir mutabakatı", new DateOnly(2026, 12, 31), "1"), new DateOnly(2026, 12, 31), new DateOnly(2026, 12, 31),
            [new("principal", "400000.00", null)], null, null, null, "SENTETIK açılış devri");
        var periods = new ActualPeriods();
        Guid movementId;
        await using (var maker = run.OpenMovement(Maker, periods))
        {
            var proposed = await maker.Service.ProposeAsync(maker.Context, Key("q04-opening-p"), opening, default);
            Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome);
            movementId = proposed.Resource!.Id;
            Assert.True((await maker.Service.ProposeAsync(maker.Context, Key("q04-opening-p"), opening, default)).IsReplay);
            // A second opening for the same account is refused; a bank effect on an opening is refused.
            Assert.NotEqual(CommandOutcome.Succeeded,
                (await maker.Service.ProposeAsync(maker.Context, Key("q04-opening-again"), opening, default)).Outcome);
            Assert.NotEqual(CommandOutcome.Succeeded, (await maker.Service.ProposeAsync(maker.Context, Key("q04-opening-bank"),
                opening with { BankEffect = new(Guid.NewGuid(), "400000.00", "SENTETIK-BANKA-REF") }, default)).Outcome);
            Assert.NotEqual(CommandOutcome.Succeeded,
                (await maker.Service.DecideAsync(maker.Context, Key("q04-opening-self"), new(movementId, "1", true, null), default)).Outcome);
        }
        await using (var checker = run.OpenMovement(Checker, periods))
        {
            var decision = new CreditMovementDecisionV1(movementId, "1", true, null);
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Service.DecideAsync(checker.Context, Key("q04-opening-a"), decision, default)).Outcome);
            Assert.True((await checker.Service.DecideAsync(checker.Context, Key("q04-opening-a"), decision, default)).IsReplay);
        }

        Assert.Equal("4|2|400000.00", await run.ScalarAsync<string>(
            "SELECT STRING_AGG(CONCAT(Kind, '|', [Status], '|', JSON_VALUE(SourceJson, '$.components[0].amount')), ';') "
            + "FROM finance.CreditMovements WHERE CreditAccountId=@id", ("@id", accountId)));
        // No drawdown, no bank inflow, no money event and no open item: the past is not drawn or owed again.
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovements WHERE CreditAccountId=@id AND Kind=1", ("@id", accountId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems"));
    }
}
