using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// P2-e3 (YOL-D115; SINAN-CEVAP 7654029844 and 7655514554 item 1) against a REAL SQL Server: the open receivables file's
/// dishonoured cheque / protested note item (<see cref="FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable"/>)
/// takes collections like any open receivable; the party ledger reads it once and the Sales risk counts its outstanding once.
/// When its line is linked to the opening bounced cheque, every collection allocated to the item lowers the cheque's
/// documentary risk (and covering) by the same amount; the full collection settles the cheque (a recorded step to
/// DishonouredSettled, out of the risk); releasing an allocation steps it back and restores the risk. The batch, its line and
/// the item are seeded as the opening batch writes them (the batch itself is proven by the opening batch tests). SENTETIK.
/// </summary>
public sealed partial class FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_opening_dishonoured_instrument_item_takes_a_collection_allocation_and_the_ledger_and_risk_count_it_once()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var itemId = await SeedDishonouredItemAsync(run, owners, "900.00", linkedInstrument: null);

        var sourceId = await CollectAsync(run, owners, "SENTETIK-KE-TAHSIL-1", "300.00", "ke-1");
        Assert.Equal(CommandOutcome.Succeeded, (await AllocateAsync(run, sourceId, itemId, "1", "300.00", "ke-1")).Outcome);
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

    [SqlServerFact]
    public async Task Collections_on_a_linked_dishonoured_item_lower_and_then_settle_the_opening_cheques_risk_and_a_release_restores_it()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var cheque = await SeedOpeningBouncedChequeAsync(run, owners, "SENTETIK-KE-CEK-1", "900.00");
        var itemId = await SeedDishonouredItemAsync(run, owners, "900.00", cheque);
        await AssertRiskAsync(run, owners, receivable: 900m, documentary: 900m);

        // A partial collection lowers the cheque's risk by the same amount; the cheque stays bounced.
        var first = await CollectAsync(run, owners, "SENTETIK-KE-TAHSIL-2", "300.00", "ke-2");
        Assert.Equal(CommandOutcome.Succeeded,
            (await AllocateAsync(run, first, itemId, "1", "300.00", "ke-2", new DateOnly(2026, 12, 6))).Outcome);
        Assert.Equal("4|1", await InstrumentAsync(run, cheque));
        await AssertRiskAsync(run, owners, receivable: 600m, documentary: 600m);
        // Review A v2 P2: the DEC-FIN-016 risk view shows the same remaining amount.
        var partial = await RiskViewAsync(run, owners);
        Assert.Equal((1, "600.00"), (partial.Dishonoured.Count, partial.Dishonoured.Amount.Money!.Amount));
        Assert.Equal((1, "600.00"), (partial.OpenExposure.Count, partial.OpenExposure.Amount.Money!.Amount));
        // Review B v2 P2-1: a dated view deducts a collection only from its economic date on.
        var before = await RiskViewAsync(run, owners, new DateOnly(2026, 12, 5));
        Assert.Equal((1, "900.00"), (before.Dishonoured.Count, before.Dishonoured.Amount.Money!.Amount));
        var onTheDay = await RiskViewAsync(run, owners, new DateOnly(2026, 12, 6));
        Assert.Equal((1, "600.00"), (onTheDay.Dishonoured.Count, onTheDay.Dishonoured.Amount.Money!.Amount));

        // The full collection settles the cheque: one recorded step 4 -> 10 on its next version, out of the risk.
        var second = await CollectAsync(run, owners, "SENTETIK-KE-TAHSIL-3", "600.00", "ke-3");
        var full = await AllocateAsync(run, second, itemId, "2", "600.00", "ke-3", new DateOnly(2026, 12, 8));
        Assert.Equal(CommandOutcome.Succeeded, full.Outcome);
        Assert.Equal("10|2", await InstrumentAsync(run, cheque));
        Assert.Equal("4>10|2", await run.ScalarAsync<string>(
            "SELECT STRING_AGG(CONCAT(FromStatus, '>', ToStatus, '|', Version), ';') FROM finance.CustomerInstrumentMovements "
            + "WHERE InstrumentId = @i AND FromStatus IS NOT NULL", ("@i", cheque)));
        await AssertRiskAsync(run, owners, receivable: null, documentary: null);
        // Review A v2 P1-1: the risk view reads a settled instrument (with the collected ones, no exposure), never a 500.
        var settledView = await RiskViewAsync(run, owners);
        Assert.Equal((0, "0.00"), (settledView.Dishonoured.Count, settledView.Dishonoured.Amount.Money!.Amount));
        // #1325 review B P3: the settled cheque is left out (its 900 is the two paying cheques' 300 + 600), never counted twice.
        Assert.Equal((2, "900.00"), (settledView.Collected.Count, settledView.Collected.Amount.Money!.Amount));
        Assert.Equal((0, "0.00"), (settledView.OpenExposure.Count, settledView.OpenExposure.Amount.Money!.Amount));
        // Fully collected as of its economic date (before the step's recording day): already out of the risk view.
        var collectedThen = await RiskViewAsync(run, owners, new DateOnly(2026, 12, 8));
        Assert.Equal((0, "0.00"), (collectedThen.Dishonoured.Count, collectedThen.Dishonoured.Amount.Money!.Amount));
        Assert.Equal((2, 1, "600.00"), (collectedThen.Collected.Count,
            (await RiskViewAsync(run, owners, new DateOnly(2026, 12, 7))).Dishonoured.Count,
            (await RiskViewAsync(run, owners, new DateOnly(2026, 12, 7))).Dishonoured.Amount.Money!.Amount));
        // Review A v2 P2: the automatic step is audited in the same save under the triggering allocation's correlation id.
        Assert.Equal("System|finance.dishonoured-instrument-link|Settle|1|2|1", await run.ScalarAsync<string>("""
            SELECT CONCAT(e.ActorType, '|', e.ActorId, '|', e.Operation, '|', e.EntityVersionBefore, '|', e.EntityVersionAfter, '|',
                IIF(e.CorrelationId COLLATE DATABASE_DEFAULT = a.CorrelationId COLLATE DATABASE_DEFAULT, 1, 0))
            FROM audit.AuditEvents e JOIN audit.AuditEvents a ON a.EntityId = @allocation
            WHERE e.EventType = 'finance.customer-instrument.dishonoured-settled.v1' AND e.EntityId = @instrument
            """, ("@allocation", full.Resource!.Id.ToString("D")), ("@instrument", cheque.ToString("D"))));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstrumentMovements m JOIN audit.AuditEvents a ON a.EntityId = @allocation "
            + "AND a.CorrelationId COLLATE DATABASE_DEFAULT = m.CorrelationId COLLATE DATABASE_DEFAULT "
            + "WHERE m.InstrumentId = @instrument AND m.ToStatus = 10",
            ("@allocation", full.Resource!.Id.ToString("D")), ("@instrument", cheque)));

        // Releasing the second allocation re-opens 600 on the item and steps the cheque back with its risk.
        await using (var allocation = run.Allocations(CompanyA))
        {
            var released = await allocation.Service.ReleaseAsync(allocation.Context, Key("ke-release"),
                new ReleaseFinanceAllocationRequest(full.Resource!.Id, "1", "3", "SENTETIK yanlış dağıtım", new DateOnly(2026, 12, 10)),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, released.Outcome);
        }

        Assert.Equal("4|3", await InstrumentAsync(run, cheque));
        Assert.Equal("4>10|2;10>4|3", await run.ScalarAsync<string>(
            "SELECT STRING_AGG(CONCAT(FromStatus, '>', ToStatus, '|', Version), ';') WITHIN GROUP (ORDER BY Version) "
            + "FROM finance.CustomerInstrumentMovements WHERE InstrumentId = @i AND FromStatus IS NOT NULL", ("@i", cheque)));
        await AssertRiskAsync(run, owners, receivable: 600m, documentary: 600m);
        var reopened = await RiskViewAsync(run, owners);
        Assert.Equal((1, "600.00"), (reopened.Dishonoured.Count, reopened.Dishonoured.Amount.Money!.Amount));
        // Before the release's economic date the full collection still stood.
        Assert.Equal(0, (await RiskViewAsync(run, owners, new DateOnly(2026, 12, 9))).Dishonoured.Count);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = 'finance.customer-instrument.dishonoured-reopened.v1' AND EntityId = @i",
            ("@i", cheque.ToString("D"))));
        // Review A v2 P3: the write guard accepts the step only from the save step that read the item (a direct change refuses).
        await using (var direct = run.Context(CompanyA))
        {
            var row = direct.CustomerInstruments.Single(instrument => instrument.Id == cheque);
            row.Status = (int)CustomerInstrumentStatus.DishonouredSettled;
            row.Version++;
            await Assert.ThrowsAsync<InvalidOperationException>(() => direct.SaveChangesAsync());
        }

        // The database holds the rule too: a settled cheque never steps anywhere but back, and only an opening bounced /
        // protested instrument can be settled.
        await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.CustomerInstruments SET [Status] = 10 WHERE OpeningStatus IS NULL; SELECT 1"));
        await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>("""
            INSERT INTO finance.CustomerInstrumentMovements (Id, CompanyId, InstrumentId, Version, FromStatus, ToStatus, OccurredOn,
                RecordedBy, RecordedAtUtc, CorrelationId)
            VALUES (NEWID(), @c, @i, 99, 10, 6, '2026-12-12', N'SENTETIK', SYSDATETIMEOFFSET(), N'SENTETIK'); SELECT 1
            """, ("@c", CompanyA), ("@i", cheque)));
    }

    [SqlServerFact]
    public async Task A_dishonoured_cheque_partly_paid_before_go_live_links_holds_only_its_open_amount_and_settles_on_its_collection()
    {
        // SINAN-CEVAP 7657376509 card 1 item 1: the line's document amount (900) meets the cheque; 300 was paid in Mikro.
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var cheque = await SeedOpeningBouncedChequeAsync(run, owners, "SENTETIK-KE-CEK-1", "900.00");
        var itemId = await SeedDishonouredItemAsync(run, owners, "600.00", cheque, documentAmount: "900.00");
        await AssertRiskAsync(run, owners, receivable: 600m, documentary: 600m);
        // The part paid before go-live has no date of its own: it counts from the cheque's opening day (2026-11-30) on — the
        // day the cheque itself first appears in the dated view.
        Assert.Equal("600.00", (await RiskViewAsync(run, owners, new DateOnly(2026, 11, 30))).Dishonoured.Amount.Money!.Amount);

        var collection = await CollectAsync(run, owners, "SENTETIK-KE-TAHSIL-4", "600.00", "ke-4");
        Assert.Equal(CommandOutcome.Succeeded,
            (await AllocateAsync(run, collection, itemId, "1", "600.00", "ke-4", new DateOnly(2026, 12, 6))).Outcome);
        Assert.Equal("10|2", await InstrumentAsync(run, cheque));
        await AssertRiskAsync(run, owners, receivable: null, documentary: null);
        var settled = await RiskViewAsync(run, owners);
        Assert.Equal((0, 1), (settled.Dishonoured.Count, settled.Collected.Count));
    }

    private static async Task<CustomerInstrumentRiskFigures> RiskViewAsync(Run run, Owners owners, DateOnly? asOf = null)
    {
        await using var reader = run.Instruments(CompanyA, owners);
        var view = await reader.Service.RiskAuthorizedAsync(reader.Context,
            new CustomerInstrumentRiskRequest(asOf ?? new DateOnly(2027, 12, 31), owners.Party, owners.Account), CancellationToken.None);
        Assert.Equal(ReadOutcome.Found, view.Outcome);
        return Assert.Single(view.Resource!.Customers).Figures;
    }

    private static async Task AssertRiskAsync(Run run, Owners owners, decimal? receivable, decimal? documentary)
    {
        await using var read = run.Context(CompanyA);
        var company = new CompanyContext();
        company.Set(CompanyA);
        var risk = await new FinanceSalesPartyRiskReadPortV1(read, company).ReadPartyRiskAsync(owners.Party, owners.Account);
        Assert.Equal(receivable is { } open ? [open] : [0m], risk.OpenReceivables.Amounts.Select(amount => amount.Amount).DefaultIfEmpty(0m));
        Assert.Equal(documentary is { } due ? [due] : [], risk.DocumentaryRisk!.Amounts.Select(amount => amount.Amount));
        Assert.Equal(documentary is { } covered ? [covered] : [], risk.DocumentaryRiskCovering!.Amounts.Select(amount => amount.Amount));
    }

    private static Task<string> InstrumentAsync(Run run, Guid instrument) => run.ScalarAsync<string>(
        "SELECT CONCAT([Status], '|', Version) FROM finance.CustomerInstruments WHERE Id = @i", ("@i", instrument));

    private static async Task<Guid> CollectAsync(Run run, Owners owners, string serial, string amount, string key)
    {
        var cheque = await run.ReceiveAsync(owners, Receive(owners) with { SerialNumber = serial, Money = new MoneyText(amount, Currency) });
        await using var collector = run.Instruments(CompanyA, owners);
        var collected = await collector.Service.CollectAsync(collector.Context, Key($"{key}-collect"),
            new CustomerInstrumentCollectRequest(cheque.Id, "1", owners.Bank, new DateOnly(2026, 12, 5), null), CancellationToken.None);
        Assert.Equal(CommandOutcome.Succeeded, collected.Outcome);
        return collected.Resource!.CollectionSourceId!.Value;
    }

    private static async Task<FinanceAllocationCommandResult> AllocateAsync(Run run, Guid sourceId, Guid itemId, string itemVersion,
        string amount, string key, DateOnly? economicDate = null)
    {
        await using var allocation = run.Allocations(CompanyA);
        return await allocation.Service.CreateAsync(allocation.Context, Key($"{key}-allocate"),
            new CreateFinanceAllocationRequest(Guid.NewGuid(), sourceId, "1", itemId, itemVersion, amount, "SENTETIK karşılıksız evrak tahsilatı",
                EconomicDate: economicDate),
            CancellationToken.None);
    }

    /// <summary>A SENTETIK opening bounced cheque (P2-f2's opening status 4), loaded as the instrument opening writes it.</summary>
    private static async Task<Guid> SeedOpeningBouncedChequeAsync(Run run, Owners owners, string serial, string amount)
    {
        await using var db = run.Context(CompanyA);
        var now = DateTimeOffset.UtcNow;
        var row = new CustomerInstrumentRow
        {
            Id = Guid.NewGuid(), CompanyId = CompanyA, Version = 1, Kind = (int)CustomerInstrumentKind.Cheque,
            Status = (int)CustomerInstrumentStatus.Bounced, PartyId = owners.Party, CompanyAccountId = owners.Account,
            SerialNumber = serial, Drawer = "SENTETIK KESIDECI", BankName = "SENTETIK BANKA", DueOn = new DateOnly(2026, 10, 20),
            ReceivedOn = new DateOnly(2026, 9, 1), CurrencyId = Currency, AmountText = amount, ProfileId = "SENTETIK-profil",
            ProfileVersion = "1", StatusChangedOn = new DateOnly(2026, 11, 30), OpeningOn = new DateOnly(2026, 11, 30),
            OpeningStatus = (int)CustomerInstrumentStatus.Bounced, ReceivedBy = "SENTETIK", ReceivedAtUtc = now,
            UpdatedBy = "SENTETIK", UpdatedAtUtc = now,
        };
        db.CustomerInstruments.Add(row);
        db.CustomerInstrumentMovements.Add(new CustomerInstrumentMovementRow
        {
            Id = Guid.NewGuid(), CompanyId = CompanyA, InstrumentId = row.Id, Version = 1, FromStatus = null,
            ToStatus = (int)CustomerInstrumentStatus.Bounced, OccurredOn = new DateOnly(2026, 11, 30), RecordedBy = "SENTETIK",
            RecordedAtUtc = now, CorrelationId = "SENTETIK",
        });
        await db.SaveChangesAsync();
        return row.Id;
    }

    /// <summary>An approved SENTETIK open receivables batch with one KarsiliksizEvrak line, its receipt and its open item.</summary>
    private static async Task<Guid> SeedDishonouredItemAsync(Run run, Owners owners, string amount, Guid? linkedInstrument,
        string? documentAmount = null)
    {
        await using var db = run.Context(CompanyA);
        var now = DateTimeOffset.UtcNow;
        var receiptId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        db.OpenItemSourceBatches.Add(new FinanceOpenItemSourceBatchRow
        {
            Id = receiptId, CompanyId = CompanyA, SourceKind = "opening.open-item-batch.v1", SourceVersion = "v1",
            SourceChecksum = new string('e', 64), IdempotencyKeyHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            PayloadHash = new string('e', 64), ActorId = "SENTETIK", ResultJson = "{}", CorrelationId = "SENTETIK", AdmittedAtUtc = now,
        });
        db.OpenItemOpeningBatches.Add(new FinanceOpenItemOpeningBatchRow
        {
            CompanyId = CompanyA, Id = batchId, TemplateKind = 1, Status = 2, FileName = "SENTETIK-acik-alacak.csv",
            ContentSha256 = new string('e', 64), LineCount = 1, WarningCount = 0, SubmittedBy = "SENTETIK-hazirlayan",
            SubmittedAtUtc = now, DecidedBy = "SENTETIK-onaylayan", DecidedAtUtc = now, ReceiptId = receiptId, Version = 2,
            CorrelationId = "SENTETIK",
        });
        var item = new FinanceOpenItemRow
        {
            Id = Guid.NewGuid(), CompanyId = CompanyA, SourceKind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable,
            Direction = FinanceOpenItemDirectionCodes.Receivable, SourceId = batchId, SourceLineId = Guid.NewGuid(),
            SourceVersion = "v1", SourceBatchId = receiptId, SourceBatchVersion = "v1", SourceBatchChecksum = new string('e', 64),
            PartyId = owners.Party, CompanyAccountId = owners.Account, CurrencyId = Currency, OriginalAmountText = amount,
            OutstandingAmountText = amount, EconomicDate = new DateOnly(2026, 9, 1), LedgerOn = new DateOnly(2026, 12, 31),
            OpeningCutoffOn = new DateOnly(2026, 12, 31), DueOn = new DateOnly(2026, 10, 20),
            Status = FinanceOpenItemStatuses.Open, Version = 1, CreatedBy = "SENTETIK", CreatedAtUtc = now, UpdatedBy = "SENTETIK",
            UpdatedAtUtc = now,
        };
        db.OpenItems.Add(item);
        db.OpenItemOpeningBatchLines.Add(new FinanceOpenItemOpeningBatchLineRow
        {
            CompanyId = CompanyA, BatchId = batchId, LineNumber = 2, SourceSystem = "MIKRO", SourceId = $"KE-{Guid.NewGuid():N}",
            PartyCodeAsWritten = "CAR-SNT-KE", PartyCode = "CAR-SNT-KE", LegalName = "SENTETIK KE CARI", PartyId = owners.Party,
            CompanyAccountId = owners.Account, ItemKind = FinanceOpenItemOpeningBatchFormatV1.ItemDishonouredInstrument,
            OpenItemSourceKind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable, DocumentNumber = "SENTETIK-KE-CEK-1",
            DocumentDate = new DateOnly(2026, 9, 1), DueOn = new DateOnly(2026, 10, 20), CurrencyId = Currency, CurrencyCode = "TRY",
            OriginalAmountText = documentAmount ?? amount, OutstandingAmountText = amount, Warnings = string.Empty, OpenItemId = item.Id,
            LinkedInstrumentId = linkedInstrument,
        });
        await db.SaveChangesAsync();
        return item.Id;
    }
}
