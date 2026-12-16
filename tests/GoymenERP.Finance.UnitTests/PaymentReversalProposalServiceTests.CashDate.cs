using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D216 / FNS-D217 (Sinan, 15 December 2026 — "kasaya yazan her işlem"): the reversal of a cash payment puts money back
/// into the cash book, so it is dated no later than the business day when proposed and when approved (booked). A bank
/// payment's reversal keeps its own date rule. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class PaymentReversalProposalServiceTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_cash_payment_reversal_dated_after_the_business_day_is_refused_at_proposal_and_a_bank_one_is_not(bool cash)
    {
        await using var run = await Run.StartAsync(cash ? 2 : null);
        PaymentReversalProposalCommandResult answer;
        await using (var maker = run.Scope("maker"))
        {
            answer = await maker.Service.ProposeAsync(maker.Context, Key("propose-future"),
                Propose(run) with { OccurredOn = new DateOnly(2999, 1, 1) }, CancellationToken.None);
        }

        await using var verify = run.Context();
        if (cash)
        {
            Assert.Equal((CommandOutcome.ValidationFailed, "occurredOn", FinanceCashMovementDate.FutureDatedCode),
                (answer.Outcome, Assert.Single(answer.Issues).Field, answer.Issues[0].Code));
            Assert.Equal(0, await verify.PaymentReversalProposals.CountAsync());
            Assert.Equal(0, await verify.Commands.CountAsync());
        }
        else
        {
            Assert.Equal(CommandOutcome.Succeeded, answer.Outcome);
        }
    }

    [Fact]
    public async Task A_cash_payment_reversal_whose_date_is_after_the_business_day_at_approval_is_refused_and_writes_nothing()
    {
        await using var run = await Run.StartAsync(cashStatus: 2);
        var proposalId = await run.ProposeAsync("maker");
        // The approval clock reads the day before the proposal's date (as when the clock moved back since the proposal).
        await using (var checker = run.Scope("checker", clock: FinanceCashDateTestClock.DayBefore(ReversalOn)))
        {
            var refused = await checker.Service.ApproveAsync(checker.Context, Key("approve-future"),
                new ApprovePaymentReversalRequest(proposalId, "1"), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceCashMovementDate.FutureDatedCode),
                (refused.Outcome, Assert.Single(refused.Issues).Code));
        }

        await using var after = run.Context();
        Assert.Empty(await after.OutgoingMoneyEventReversals.ToListAsync());
        Assert.Equal(1L, (await after.PaymentReversalProposals.SingleAsync()).Version);
    }
}
