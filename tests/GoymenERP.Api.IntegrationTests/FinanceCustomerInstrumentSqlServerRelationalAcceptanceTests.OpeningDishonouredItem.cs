using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// P2-e3 (YOL-D115, SINAN-CEVAP 7654029844) against a REAL SQL Server: the open receivables file's dishonoured cheque /
/// protested note item (<see cref="FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable"/>) takes a collection
/// allocated to it like any open receivable; the party ledger reads it once as an open item row and the Sales risk counts its
/// outstanding once. The item is seeded as the opening batch writes it (its batch is proven by the opening batch tests).
/// SENTETIK owner ports and permissions.
/// </summary>
public sealed partial class FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_opening_dishonoured_instrument_item_takes_a_collection_allocation_and_the_ledger_and_risk_count_it_once()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        Guid itemId;
        await using (var db = run.Context(CompanyA))
        {
            var now = DateTimeOffset.UtcNow;
            var receiptId = Guid.NewGuid();
            db.OpenItemSourceBatches.Add(new FinanceOpenItemSourceBatchRow
            {
                Id = receiptId, CompanyId = CompanyA, SourceKind = "opening.open-item-batch.v1", SourceVersion = "v1",
                SourceChecksum = new string('e', 64), IdempotencyKeyHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                PayloadHash = new string('e', 64), ActorId = "SENTETIK", ResultJson = "{}", CorrelationId = "SENTETIK", AdmittedAtUtc = now,
            });
            var item = new FinanceOpenItemRow
            {
                Id = Guid.NewGuid(), CompanyId = CompanyA, SourceKind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable,
                Direction = FinanceOpenItemDirectionCodes.Receivable, SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(),
                SourceVersion = "v1", SourceBatchId = receiptId, SourceBatchVersion = "v1", SourceBatchChecksum = new string('e', 64),
                PartyId = owners.Party, CompanyAccountId = owners.Account, CurrencyId = Currency, OriginalAmountText = "900.00",
                OutstandingAmountText = "900.00", EconomicDate = new DateOnly(2026, 9, 1), DueOn = new DateOnly(2026, 11, 20),
                Status = FinanceOpenItemStatuses.Open, Version = 1, CreatedBy = "SENTETIK", CreatedAtUtc = now, UpdatedBy = "SENTETIK",
                UpdatedAtUtc = now,
            };
            db.OpenItems.Add(item);
            await db.SaveChangesAsync();
            itemId = item.Id;
        }

        // The customer pays part of it with a cheque that is collected; the receipt is allocated (F-03) to the item.
        var cheque = await run.ReceiveAsync(owners, Receive(owners) with
        {
            SerialNumber = "SENTETIK-KE-TAHSIL-1", Money = new MoneyText("300.00", Currency),
        });
        Guid sourceId;
        await using (var collector = run.Instruments(CompanyA, owners))
        {
            var collected = await collector.Service.CollectAsync(collector.Context, Key("ke-collect"),
                new CustomerInstrumentCollectRequest(cheque.Id, "1", owners.Bank, new DateOnly(2026, 12, 5), null), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, collected.Outcome);
            sourceId = collected.Resource!.CollectionSourceId!.Value;
        }

        await using (var allocation = run.Allocations(CompanyA))
        {
            var allocated = await allocation.Service.CreateAsync(allocation.Context, Key("ke-allocate"),
                new CreateFinanceAllocationRequest(Guid.NewGuid(), sourceId, "1", itemId, "1", "300.00", "SENTETIK karşılıksız evrak tahsilatı"),
                CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, "300.00"), (allocated.Outcome, allocated.Resource!.Amount));
        }

        Assert.Equal("600.00|2|1", await run.ScalarAsync<string>(
            "SELECT CONCAT(OutstandingAmountText, '|', Version, '|', Status) FROM finance.OpenItems WHERE Id = @i", ("@i", itemId)));

        await using var read = run.Context(CompanyA);
        var company = new CompanyContext();
        company.Set(CompanyA);
        var risk = await new FinanceSalesPartyRiskReadPortV1(read, company).ReadPartyRiskAsync(owners.Party, owners.Account);
        Assert.Equal([600.00m], risk.OpenReceivables.Amounts.Select(amount => amount.Amount));

        // The ledger: the item's own debit row (like any opening receivable) and the collection's credit; balance 600.
        var ledger = await new PartyLedgerService(read, company, new FixedCurrentUser(run.Actor, CompanyA), new SyntheticPermissions())
            .ReadAuthorizedAsync(new FinanceContext(CompanyA, run.Actor, "p2e3-ke-ledger", null),
                new PartyLedgerRequest(owners.Party, owners.Account, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)),
                CancellationToken.None);
        Assert.Equal(PartyLedgerOutcome.Found, ledger.Outcome);
        var currency = Assert.Single(ledger.Ledger!.Currencies);
        Assert.Equal([PartyLedgerEntryKind.OpenItem, PartyLedgerEntryKind.CustomerInstrumentCollection],
            currency.Entries.Select(entry => entry.Kind).Order());
        Assert.Equal((PartyLedgerBalanceSide.Debit, "600.00"), (currency.ClosingBalance.Side, currency.ClosingBalance.Amount.Money!.Amount));
    }
}
