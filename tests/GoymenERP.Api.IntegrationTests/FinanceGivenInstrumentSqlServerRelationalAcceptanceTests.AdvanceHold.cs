using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D166 / P2-3: a cheque given as a supplier advance has no order path yet, so the party events
/// of its issue and its return carry the journal hold; a cheque given as a supplier payment carries none. Read from the
/// stored outbox payload (SENTETIK data only).
/// </summary>
public sealed partial class FinanceGivenInstrumentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task FNS_D166_a_given_supplier_advance_cheque_stores_the_journal_hold_on_its_issue_and_return_events_only()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var advance = await run.IssueAsync(owners, FinanceOutgoingPurposeV1.SupplierAdvance, "SENTETIK-VCEK-AVANS-1");
        var payment = await run.IssueAsync(owners, FinanceOutgoingPurposeV1.SupplierPayment, "SENTETIK-VCEK-ODEME-1");

        await using (var a = run.Instruments(owners))
        {
            var returned = await a.Service.ChangeStatusAsync(a.Context, Key("advance-return"),
                new GivenInstrumentStatusChangeRequest(advance.Id, "1", GivenInstrumentTransition.Return,
                    new DateOnly(2026, 10, 10), "SENTETIK tedarikçi iade etti"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, returned.Outcome);
        }

        var advanceEvents = await EventsAsync(run, advance.Id);
        Assert.Equal(["Issued", "Returned"], advanceEvents.Select(e => e.Instrument!.ToStatus));
        Assert.All(advanceEvents, e =>
        {
            Assert.Equal(FinanceAdvanceHoldsV1.InstrumentAdvanceNoOrderPath, e.AdvanceHold);
            Assert.Equal(FinancePartyMovementPurposesV1.SupplierAdvance, e.Purpose);
            Assert.Equal("1500.00", e.AdvanceAmount);
        });
        var paymentEvent = Assert.Single(await EventsAsync(run, payment.Id));
        Assert.Null(paymentEvent.AdvanceHold);
        Assert.Null(paymentEvent.AdvanceAmount);
    }

    private static async Task<IReadOnlyList<FinancePartyMovementEventV1>> EventsAsync(Run run, Guid instrumentId)
    {
        var json = await run.ScalarAsync<string>(
            "SELECT N'[' + STRING_AGG(CAST(PayloadJson AS nvarchar(max)), N',') WITHIN GROUP (ORDER BY AggregateVersion) + N']' "
            + "FROM finance.OutboxMessages WHERE AggregateId = @id AND EventType = @type",
            ("@id", instrumentId), ("@type", FinancePartyMovementEventsV1.GivenInstrumentMoved));
        return JsonSerializer.Deserialize<FinancePartyMovementEventV1[]>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }
}
