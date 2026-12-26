using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D150/D166: an instrument endorsed to a supplier as an advance and coming back unpaid takes that advance back; the
/// return step carries the endorsement's purpose and advance part (SENTETIK data only).
/// </summary>
public sealed partial class FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_endorsement_as_supplier_advance_coming_back_unpaid_carries_the_same_purpose_and_advance_on_its_return_step()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var supplier = (Party: Guid.NewGuid(), Account: Guid.NewGuid());
        await run.SeedApprovedBankAccountAsync(owners);
        var instrument = await run.ReceiveAsync(owners, Receive(owners));
        await using (var scope = run.Instruments(CompanyA, owners))
        {
            var endorsed = await scope.Service.EndorseAsync(scope.Context, Key("advance-endorse"),
                new CustomerInstrumentEndorseRequest(instrument.Id, "1", supplier.Party, supplier.Account, new DateOnly(2026, 9, 26),
                    "SENTETIK avans cirosu", Purpose: FinanceOutgoingPurposeV1.SupplierAdvance), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, endorsed.Outcome);
        }

        await using (var scope = run.Instruments(CompanyA, owners))
        {
            var bounced = await scope.Service.ChangeStatusAsync(scope.Context, Key("advance-bounce"),
                new CustomerInstrumentStatusChangeRequest(instrument.Id, "2", CustomerInstrumentTransition.Dishonour,
                    new DateOnly(2026, 10, 20), null, null), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, bounced.Outcome);
        }

        // Both party steps hold the same frozen purpose and advance part; the return step names no new amount.
        Assert.Equal(2, await run.ScalarAsync<int>("""
            SELECT COUNT(*) FROM finance.CustomerInstrumentMovements
            WHERE InstrumentId=@id AND Purpose=2 AND AdvanceAmountText='1000.00'
              AND ((FromStatus=1 AND ToStatus=7) OR (FromStatus=7 AND ToStatus=4))
            """, ("@id", instrument.Id)));
        // The published return step carries them too, so a reader takes back exactly the advance the endorsement put in.
        Assert.Equal(1, await run.ScalarAsync<int>("""
            SELECT COUNT(*) FROM finance.OutboxMessages
            WHERE EventType=@type AND AggregateId=@id
              AND JSON_VALUE(PayloadJson, '$.instrument.fromStatus')='Endorsed'
              AND JSON_VALUE(PayloadJson, '$.purpose')=@purpose AND JSON_VALUE(PayloadJson, '$.advanceAmount')='1000.00'
            """, ("@type", FinancePartyMovementEventsV1.CustomerInstrumentMoved), ("@id", instrument.Id),
            ("@purpose", FinancePartyMovementPurposesV1.SupplierAdvance)));
    }
}
