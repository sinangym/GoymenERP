using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// AG-078 on the cash receipt (E-35, FNS-D211, FNS-D214; SENTETIK): the record publishes one party receipt event in cash on the
/// receipt's day; the rejection publishes one counter event, in the same cash account, on the rejection's business day, naming
/// the receipt at the version it reversed. A replayed rejection publishes nothing more.
/// </summary>
public sealed partial class CashReceiptServiceTests
{
    private static readonly JsonSerializerOptions EventJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task A_cash_receipt_and_its_rejection_publish_one_event_each_in_cash_on_their_own_days()
    {
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        var recorded = (await run.RecordCashAsync(cash, "500.00", "events")).Resource!;

        await using (var db = run.Context())
        {
            var row = Assert.Single(await db.OutboxMessages.ToListAsync());
            Assert.Equal((FinancePartyMovementEventsV1.PartyReceiptRecorded, recorded.Source.Id),
                (row.EventType, row.AggregateId));
            var payload = JsonSerializer.Deserialize<FinancePartyMovementEventV1>(row.PayloadJson, EventJson)!;
            Assert.Equal((FinanceTreasuryAccountKindV1.Cash, cash), (payload.Treasury!.Kind, payload.Treasury.AccountId));
            Assert.Equal((OccurredOn, "500.00", (Guid?)null), (payload.EconomicDay, payload.Money.Amount, payload.ReversesSourceId));
        }

        var request = new RejectCashReceiptRequest(recorded.Source.Id, recorded.Source.Version, Today, "SENTETIK sayım farkı");
        await using (var checker = run.Approvals(Checker))
        {
            Assert.Equal(CommandOutcome.Succeeded,
                (await checker.Service.RejectAsync(checker.Context, Key("events-reject"), request, CancellationToken.None)).Outcome);
        }
        await using (var checker = run.Approvals(Checker))
        {
            Assert.True((await checker.Service.RejectAsync(checker.Context, Key("events-reject"), request, CancellationToken.None))
                .IsReplay);
        }

        await using var after = run.Context();
        var rejection = await after.ReceiptRejections.SingleAsync();
        var events = await after.OutboxMessages.OrderBy(row => row.EventType).ToListAsync();
        Assert.Equal([FinancePartyMovementEventsV1.PartyReceiptRecorded, FinancePartyMovementEventsV1.PartyReceiptReversed],
            events.Select(row => row.EventType));
        var counter = events[1];
        Assert.Equal(rejection.ReversalSourceId, counter.AggregateId);
        var reversed = JsonSerializer.Deserialize<FinancePartyMovementEventV1>(counter.PayloadJson, EventJson)!;
        Assert.Equal((FinanceTreasuryAccountKindV1.Cash, cash), (reversed.Treasury!.Kind, reversed.Treasury.AccountId));
        Assert.Equal((Today, "500.00"), (reversed.EconomicDay, reversed.Money.Amount));
        Assert.Equal((recorded.Source.Id, recorded.Source.Version), (reversed.ReversesSourceId, reversed.ReversesSourceVersion));
    }
}
