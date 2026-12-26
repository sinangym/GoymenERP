using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D259 on real SQL: the rejection of an exchange is a reversal in the books of the day it is made, with the counter record of its
/// book value; an approval moves no money and passes on the cut-off day. SENTETIK data only.
/// </summary>
public sealed partial class FinanceExpensePaymentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_virman_rejection_and_its_book_value_counter_are_refused_on_the_cutoff_and_pass_the_day_after()
    {
        await using var run = await Run.StartAsync();
        var recorded = await run.RecordBookValueExchangeAsync();
        await using (var maker = run.OpenBookValue("SENTETIK-book-maker"))
            Assert.Equal(CommandOutcome.Succeeded, (await maker.Service.ProposeAsync(maker.Context, Key("cut-book"), BookRequest(recorded), default)).Outcome);
        var clock = new CutoffClock(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
        var today = new DateOnly(2026, 12, 22);
        var request = new RejectCashTransferRequest(recorded.Id, recorded.Version, "SENTETIK yanlış kur");

        run.TransferCutoff = today;
        await using (var checker = run.OpenTransferApprovals(Approver, clock: clock))
        {
            var refused = await Assert.ThrowsAsync<FinanceOpeningCutoffViolationException>(() =>
                checker.Service.RejectAsync(checker.Context, Key("cut-reject"), request, CancellationToken.None));
            Assert.Equal((false, "reversalOccurredOn"), (refused.IsUnavailable, refused.Field));
            Assert.Contains(refused.Row, new[] { nameof(CashTransferDecisionRow), nameof(CashExchangeBookValueReversalRow) });
        }
        Assert.Equal((0, 0), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashTransferDecisions"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashExchangeBookValueReversals")));

        run.TransferCutoff = today.AddDays(-1);
        await using (var checker = run.OpenTransferApprovals(Approver, clock: clock))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Service.RejectAsync(checker.Context, Key("cut-reject"), request,
                CancellationToken.None)).Outcome);
        Assert.Equal((1, 1), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashTransferDecisions WHERE ReversalOccurredOn = '2026-12-22'"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashExchangeBookValueReversals WHERE ReversalOccurredOn = '2026-12-22'")));
    }

    [SqlServerFact]
    public async Task A_plain_virman_rejection_dated_on_the_cutoff_is_refused_with_422_and_records_nothing()
    {
        // inceleme (P3): without a book value beside it, the rejection's own row (CashTransferDecisionRow) is judged by its reversal day.
        await using var run = await Run.StartAsync();
        var first = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK kesim virman A");
        var second = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK kesim virman B");
        await run.FundBankAsync(first, "1000");
        var transfer = await run.RecordVirmanAsync(first, second, "100.00", "virman-cutoff");
        var outbox = await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages");
        var clock = new CutoffClock(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
        run.TransferCutoff = new DateOnly(2026, 12, 22);
        await using (var checker = run.OpenTransferApprovals(Approver, clock: clock))
        {
            var refused = await Assert.ThrowsAsync<FinanceOpeningCutoffViolationException>(() => checker.Service.RejectAsync(checker.Context,
                Key("cut-plain"), new(transfer.Id, transfer.Version, "SENTETIK"), CancellationToken.None));
            Assert.Equal((false, FinanceOpeningCutoffGuardCodesV1.RecordBeforeOpeningCutoff, nameof(CashTransferDecisionRow), "reversalOccurredOn"),
                (refused.IsUnavailable, refused.Code, refused.Row, refused.Field));
        }

        Assert.Equal((0, outbox), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashTransferDecisions"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages")));
    }

    private sealed class CutoffClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
