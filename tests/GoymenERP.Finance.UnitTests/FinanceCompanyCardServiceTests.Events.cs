using GoymenERP.Modules.Finance.Infrastructure;
using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// AG-078 extension SENTETIK / NOT_ENV: a card spend, a supplier invoice paid by card and a
/// cancellation each publish exactly one outbox event in the command's own save, at the spend version, with the card's bank
/// and (for the invoice) the payable item version; a cancellation names the version it cancelled and its own day. The
/// outbox key itself (company, type, aggregate, version) is proven unique on real SQL.
/// </summary>
public sealed partial class FinanceCompanyCardServiceTests
{
    private static readonly JsonSerializerOptions EventJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task AG078_a_card_spend_a_card_paid_invoice_and_a_cancellation_publish_one_event_each_at_their_version()
    {
        await using var run = new Run();
        var card = await run.OpenCardAsync("100000.00");
        var item = await run.SeedPayableAsync("5000.00");

        var slip = await run.Recorder.RecordSpendAsync(run.RecorderContext, new("ag078-slip"), run.Spend(card, "300.00"), default);
        var paid = await run.Recorder.RecordPayableSpendAsync(run.RecorderContext, new("ag078-invoice"),
            run.PayableSpend(card, item, "5000.00"), default);
        Assert.Equal((CommandOutcome.Succeeded, CommandOutcome.Succeeded), (slip.Outcome, paid.Outcome));
        // A replay adds no second event.
        Assert.True((await run.Recorder.RecordSpendAsync(run.RecorderContext, new("ag078-slip"),
            run.Spend(card, "300.00") with { SpendId = slip.Spend!.Id }, default)).Replayed);
        var cancelled = await run.Recorder.CancelSpendAsync(run.RecorderContext, new("ag078-undo"), paid.Spend!.Id,
            new("1", "SENTETIK yanlış kart"), default);
        Assert.Equal(CommandOutcome.Succeeded, cancelled.Outcome);

        run.Db.ChangeTracker.Clear();
        var rows = await run.Db.OutboxMessages.AsNoTracking().Where(x => x.EventType.StartsWith("finance.company-card."))
            .OrderBy(x => x.OccurredAtUtc).ThenBy(x => x.AggregateVersion).ToArrayAsync();
        Assert.Equal(
            [
                (FinanceCompanyCardEventsV1.SpendRecorded, slip.Spend.Id, 1L),
                (FinanceCompanyCardEventsV1.PayableSpendRecorded, paid.Spend.Id, 1L),
                (FinanceCompanyCardEventsV1.SpendCancelled, paid.Spend.Id, 2L),
            ],
            rows.Select(x => (x.EventType, x.AggregateId, x.AggregateVersion)).ToArray());

        var expense = JsonSerializer.Deserialize<FinanceCompanyCardSpendEventV1>(rows[0].PayloadJson, EventJson)!;
        Assert.Equal((FinanceCompanyCardSpendKindV1.Expense, "1", card, "300.00", run.Lira, FinancePartyMovementTlStateV1.NotApplicable,
                "300.00", (FinanceCompanyCardPayableV1?)null, (string?)null),
            (expense.Kind, expense.SpendVersion, expense.CardId, expense.Money.Amount, expense.Money.CurrencyId, expense.TlEquivalent.State,
                expense.TlEquivalent.Amount, expense.Payable, expense.CancelsSpendVersion));
        Assert.NotNull(expense.ExpenseItemId);
        Assert.NotEqual(Guid.Empty, expense.CardBankPartyId);

        var invoice = JsonSerializer.Deserialize<FinanceCompanyCardSpendEventV1>(rows[1].PayloadJson, EventJson)!;
        Assert.Equal((FinanceCompanyCardSpendKindV1.SupplierPayable, item, "2", (Guid?)null),
            (invoice.Kind, invoice.Payable!.OpenItemId, invoice.Payable.OpenItemVersion, invoice.ExpenseItemId));

        var counter = JsonSerializer.Deserialize<FinanceCompanyCardSpendEventV1>(rows[2].PayloadJson, EventJson)!;
        Assert.Equal(("2", "1", FinanceBusinessDay.DateOf(DateTimeOffset.UtcNow), "3", "5000.00"),
            (counter.SpendVersion, counter.CancelsSpendVersion, counter.EconomicDay, counter.Payable!.OpenItemVersion, counter.Money.Amount));
        // No money event: a card spend moves no money; the statement's bank payment is its own expense payment.
        Assert.Empty(await run.Db.MoneyEvents.ToArrayAsync());
        Assert.Empty(await run.Db.OutgoingMoneyEvents.ToArrayAsync());
    }

    [Fact]
    public async Task AG078_a_refused_card_spend_publishes_nothing()
    {
        await using var run = new Run();
        var card = await run.OpenCardAsync("1000.00");
        var item = await run.SeedPayableAsync("100.00");
        var refused = await run.Recorder.RecordPayableSpendAsync(run.RecorderContext, new("ag078-over"),
            run.PayableSpend(card, item, "100.01"), default);
        Assert.NotEqual(CommandOutcome.Succeeded, refused.Outcome);
        run.Db.ChangeTracker.Clear();
        Assert.Empty(await run.Db.OutboxMessages.Where(x => x.EventType.StartsWith("finance.company-card.")).ToArrayAsync());
    }
}
