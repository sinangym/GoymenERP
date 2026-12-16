using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D216 / FNS-D217 (Sinan, 15 December 2026 — "kasaya yazan her işlem"): a cash expense payment is dated no later than
/// the company business day at draft save and again at record; a bank expense payment keeps its own date rule.
/// SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class ExpensePaymentServiceTests
{
    private static readonly DateOnly FarFuture = new(2999, 1, 1);

    [Fact]
    public async Task A_cash_expense_payment_dated_after_the_business_day_is_refused_at_draft_save_and_a_bank_one_is_not()
    {
        await using var run = await Run.StartAsync();
        ExpensePaymentCommandResult cash;
        ExpensePaymentCommandResult bank;
        await using (var maker = run.Scope("maker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            cash = await maker.Service.DraftSaveAsync(maker.Context, Key("cash-future"),
                CashDraft() with { Preparation = CashDraft().Preparation with { OccurredOn = FarFuture } }, CancellationToken.None);
            bank = await maker.Service.DraftSaveAsync(maker.Context, Key("bank-future"),
                Draft() with { Preparation = Draft().Preparation with { OccurredOn = FarFuture } }, CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.ValidationFailed, "occurredOn", FinanceCashMovementDate.FutureDatedCode),
            (cash.Outcome, Assert.Single(cash.Issues).Field, cash.Issues[0].Code));
        Assert.DoesNotContain(bank.Issues, issue => issue.Code == FinanceCashMovementDate.FutureDatedCode);
        await using var verify = run.Context();
        Assert.DoesNotContain(await verify.ExpensePayments.ToListAsync(),
            row => row.SourceKind == ExpensePaymentSourceKinds.Cash);
        // Not terminal: the refused key is not consumed.
        Assert.DoesNotContain(await verify.ExpensePaymentCommands.ToListAsync(),
            row => row.IdempotencyKeyHash == FinanceCommandKeys.Hash("cash-future"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_stored_cash_expense_date_after_the_business_day_is_refused_at_record_and_a_bank_one_is_not(bool cash)
    {
        await using var run = await Run.StartAsync();
        var approved = await DraftAndApproveAsync(run, cash ? CashDraft() : Draft());

        // The record clock reads the day before the stored date (as when the clock moved back since the draft was saved).
        ExpensePaymentCommandResult answer;
        await using (var recorder = run.Scope("checker", new AllowAll(), new FixedBalance(TreasuryBalanceOutcome.Sufficient),
            clock: FinanceCashDateTestClock.DayBefore(OccurredOn)))
        {
            answer = await recorder.Service.RecordAsync(recorder.Context, Key("record-future"),
                new RecordExpensePaymentRequest(approved.Id, approved.Version, PaymentConfirmed: true), CancellationToken.None);
        }

        await using var verify = run.Context();
        if (cash)
        {
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceCashMovementDate.FutureDatedCode),
                (answer.Outcome, Assert.Single(answer.Issues).Code));
            Assert.Equal(ExpensePaymentStatuses.Approved, (await verify.ExpensePayments.SingleAsync()).Status);
            Assert.DoesNotContain(await verify.ExpensePaymentCommands.ToListAsync(),
                row => row.IdempotencyKeyHash == FinanceCommandKeys.Hash("record-future"));
        }
        else
        {
            Assert.DoesNotContain(answer.Issues, issue => issue.Code == FinanceCashMovementDate.FutureDatedCode);
        }
    }
}
