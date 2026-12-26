using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-078 extension over real SQL (SENTETIK): a supplier invoice paid by company card writes exactly one
/// finance.company-card.payable-spend-recorded.v1 row in the card command's own save, and its cancellation one
/// finance.company-card.spend-cancelled.v1 row at the next spend version; the outbox key (company, type, aggregate,
/// version) refuses a second row for the same fact whatever the writer, and a card spend writes no money event.
/// </summary>
public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task AG078_a_card_paid_invoice_and_its_cancellation_write_one_event_each_and_the_outbox_key_refuses_a_copy()
    {
        await using var run = await Run.StartAsync();
        var today = FinanceBusinessDay.DateOf(DateTimeOffset.UtcNow);
        var invoice = await run.AdmitDatedAsync(FinanceInvoiceProducerV1.Purchasing, today.AddDays(-3), "5000.00");
        var item = invoice.Installments[0].OpenItemId;
        var card = await run.OpenCompanyCardAsync();

        var paid = await run.CardAsync(Actor, (cards, context) => cards.RecordPayableSpendAsync(context,
            new CommandMetadata("ag078-card-pay"), new RecordFinanceCompanyCardPayableSpendV1(Guid.NewGuid(), card, today.AddDays(-1),
                "5000.00", "SENTETIK-KART-FATURA", "SENTETIK-harcayan", item, "1", null), CancellationToken.None));
        Assert.Equal(CommandOutcome.Succeeded, paid.Outcome);
        var spend = paid.Spend!.Id;
        Assert.Equal("1|5000.00|SupplierPayable|2", await run.ScalarAsync<string>("""
            SELECT CONCAT(AggregateVersion, '|', JSON_VALUE(PayloadJson, '$.money.amount'), '|', JSON_VALUE(PayloadJson, '$.kind'), '|',
                JSON_VALUE(PayloadJson, '$.payable.openItemVersion'))
            FROM finance.OutboxMessages WHERE EventType = 'finance.company-card.payable-spend-recorded.v1' AND AggregateId = @s
            """, ("@s", spend)));

        // The outbox key refuses a second row for the same fact, whatever the writer.
        var copy = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => run.ScalarAsync<int>("""
            INSERT INTO finance.OutboxMessages (Id, CompanyId, AggregateId, AggregateVersion, EventType, SchemaVersion, PayloadJson,
                OccurredAtUtc, CorrelationId, CausationId)
            SELECT NEWID(), CompanyId, AggregateId, AggregateVersion, EventType, SchemaVersion, PayloadJson, OccurredAtUtc,
                CorrelationId, CausationId
            FROM finance.OutboxMessages WHERE AggregateId = @s;
            SELECT 1;
            """, ("@s", spend)));
        Assert.Contains(copy.Number, new[] { 2601, 2627 });

        var undone = await run.CardAsync(Actor, (cards, context) => cards.CancelSpendAsync(context, new CommandMetadata("ag078-card-undo"),
            spend, new("1", "SENTETIK yanlış kart"), CancellationToken.None));
        Assert.Equal(CommandOutcome.Succeeded, undone.Outcome);
        Assert.Equal($"2|1|{today:yyyy-MM-dd}|3", await run.ScalarAsync<string>("""
            SELECT CONCAT(AggregateVersion, '|', JSON_VALUE(PayloadJson, '$.cancelsSpendVersion'), '|',
                JSON_VALUE(PayloadJson, '$.economicDay'), '|', JSON_VALUE(PayloadJson, '$.payable.openItemVersion'))
            FROM finance.OutboxMessages WHERE EventType = 'finance.company-card.spend-cancelled.v1' AND AggregateId = @s
            """, ("@s", spend)));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId = @s", ("@s", spend)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
    }
}
