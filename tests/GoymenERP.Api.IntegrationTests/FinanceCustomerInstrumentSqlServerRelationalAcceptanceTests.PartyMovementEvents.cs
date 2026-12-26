using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-078 (b) over real SQL (SENTETIK data only): a cheque step publishes one <c>finance.customer-instrument.moved.v1</c> event
/// on the instrument version it created; the opening itself publishes none, but a step after the opening does (a carried-over
/// cheque collected in January reaches Accounting); a collection's receipt source is never published as a receipt and the
/// receipt reversal path refuses it, so the collection is one economic event.
/// </summary>
public sealed partial class FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_opening_cheque_collected_after_the_opening_publishes_one_instrument_event_and_no_receipt_event()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var opening = await SeedOpeningChequeAsync(run, owners, "SENTETIK-DEVIR-AG078", "10000.00");
        Assert.Equal(0, await EventCountAsync(run, opening));

        var collect = new CustomerInstrumentCollectRequest(opening, "1", owners.Bank, new DateOnly(2026, 12, 5), null);
        foreach (var attempt in new[] { "first", "replay" })
        {
            await using var collector = run.Instruments(CompanyA, owners);
            var collected = await collector.Service.CollectAsync(collector.Context, Key("ag078-opening-collect"), collect,
                CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, CustomerInstrumentStatus.Collected), (collected.Outcome, collected.Resource!.Status));
        }

        Assert.Equal(1, await EventCountAsync(run, opening));
        Assert.Equal("2|10000.00|Bank|InPortfolio|Collected", await run.ScalarAsync<string>("""
            SELECT CONCAT(AggregateVersion, '|', JSON_VALUE(PayloadJson, '$.money.amount'), '|',
                JSON_VALUE(PayloadJson, '$.treasury.kind'), '|', JSON_VALUE(PayloadJson, '$.instrument.fromStatus'), '|',
                JSON_VALUE(PayloadJson, '$.instrument.toStatus'))
            FROM finance.OutboxMessages WHERE EventType = 'finance.customer-instrument.moved.v1' AND AggregateId = @i
            """, ("@i", opening)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType LIKE 'finance.party-receipt.%'"));
    }

    [SqlServerFact]
    public async Task A_collected_cheque_is_one_instrument_event_per_step_and_its_receipt_source_has_no_receipt_event_or_reversal()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var cheque = await run.ReceiveAsync(owners, Receive(owners) with
        {
            SerialNumber = "SENTETIK-AG078-1", Money = new MoneyText("2500.00", Currency),
        });
        // Three steps: in the portfolio (v1), sent to the bank for collection (v2), collected (v3).
        await using (var depositor = run.Instruments(CompanyA, owners))
        {
            var deposited = await depositor.Service.ChangeStatusAsync(depositor.Context, Key("ag078-deposit"),
                new CustomerInstrumentStatusChangeRequest(cheque.Id, "1", CustomerInstrumentTransition.DepositForCollection,
                    new DateOnly(2026, 12, 2), owners.Bank, null), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, CustomerInstrumentStatus.AtBankForCollection),
                (deposited.Outcome, deposited.Resource!.Status));
        }
        Guid sourceId;
        await using (var collector = run.Instruments(CompanyA, owners))
        {
            var collected = await collector.Service.CollectAsync(collector.Context, Key("ag078-collect"),
                new CustomerInstrumentCollectRequest(cheque.Id, "2", owners.Bank, new DateOnly(2026, 12, 5), null),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, collected.Outcome);
            sourceId = collected.Resource!.CollectionSourceId!.Value;
        }

        // One event per step on the version it created, each on its own day; only the collection moves money (in the bank).
        Assert.Equal("1:-:InPortfolio:-;2:InPortfolio:AtBankForCollection:2026-12-02;3:AtBankForCollection:Collected:2026-12-05",
            await run.ScalarAsync<string>("""
            SELECT STRING_AGG(CONCAT(AggregateVersion, ':', ISNULL(JSON_VALUE(PayloadJson, '$.instrument.fromStatus'), '-'), ':',
                JSON_VALUE(PayloadJson, '$.instrument.toStatus'), ':',
                IIF(AggregateVersion = 1, '-', JSON_VALUE(PayloadJson, '$.economicDay'))), ';') WITHIN GROUP (ORDER BY AggregateVersion)
            FROM finance.OutboxMessages WHERE EventType = 'finance.customer-instrument.moved.v1' AND AggregateId = @i
            """, ("@i", cheque.Id)));
        Assert.Equal("2:-;3:Bank", await run.ScalarAsync<string>("""
            SELECT STRING_AGG(CONCAT(AggregateVersion, ':', ISNULL(JSON_VALUE(PayloadJson, '$.treasury.kind'), '-')), ';')
                WITHIN GROUP (ORDER BY AggregateVersion)
            FROM finance.OutboxMessages WHERE EventType = 'finance.customer-instrument.moved.v1' AND AggregateId = @i
                AND AggregateVersion > 1
            """, ("@i", cheque.Id)));
        Assert.Equal(sourceId, await run.ScalarAsync<Guid>("""
            SELECT CAST(JSON_VALUE(PayloadJson, '$.instrument.collectionSourceId') AS uniqueidentifier)
            FROM finance.OutboxMessages WHERE EventType = 'finance.customer-instrument.moved.v1' AND AggregateId = @i
                AND AggregateVersion = 3
            """, ("@i", cheque.Id)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId = @s", ("@s", sourceId)));

        // The receipt reversal path is closed for the collection's receipt source: a bounce is the instrument's own step.
        await using (var maker = run.Reversals(CompanyA))
        {
            var proposal = await maker.Service.ProposeAsync(maker.Context, Key("ag078-reverse"),
                new ProposeReversalRequest(sourceId, "1", new DateOnly(2026, 12, 6), "SENTETIK ters kayıt"), CancellationToken.None);
            Assert.Equal("finance_reversal_source_not_original_receipt", proposal.Issues.Single().Code);
        }
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType LIKE 'finance.party-receipt.%'"));
    }

    private static Task<int> EventCountAsync(Run run, Guid instrument) => run.ScalarAsync<int>(
        "SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = 'finance.customer-instrument.moved.v1' AND AggregateId = @i",
        ("@i", instrument));
}
