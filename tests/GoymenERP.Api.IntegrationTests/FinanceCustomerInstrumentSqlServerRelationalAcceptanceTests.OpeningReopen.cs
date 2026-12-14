using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// P2-f2 (SINAN-CEVAP 7591553851 item 2) against a REAL SQL Server: an opening cheque whose receivable the opening closed,
/// dishonoured after the opening, re-opens that receivable as ONE open item (due and economic date the dishonour's,
/// SINAN-CEVAP 7652346901; admitted by CK_OpenItems_Direction as a receivable, once per step by its unique source); a collection
/// allocated to it settles it; the party ledger keeps the dishonour's own row (never a second debit from the open item) and
/// the Sales risk counts the item's outstanding once. SENTETIK owner ports and permissions.
/// </summary>
public sealed partial class FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_opening_cheque_dishonoured_after_the_opening_reopens_one_open_item_that_a_collection_settles_and_risk_counts_once()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var opening = await SeedOpeningChequeAsync(run, owners, "SENTETIK-ACILIS-SQL-1", "1000.00");
        var bounced = new DateOnly(2026, 10, 20);
        await using (var clerk = run.Instruments(CompanyA, owners))
        {
            var request = new CustomerInstrumentStatusChangeRequest(opening, "1", CustomerInstrumentTransition.Dishonour, bounced, null, null);
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("opening-bounce"), request,
                CancellationToken.None)).Outcome);
            // The replay answers the first result and writes nothing more.
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("opening-bounce"), request,
                CancellationToken.None)).Outcome);
        }

        Assert.Equal($"{FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable}|1|1000.00|1000.00|2026-10-20|2026-10-20|1|1",
            await run.ScalarAsync<string>("""
                SELECT STRING_AGG(CONCAT(o.SourceKind, '|', o.Direction, '|', o.OriginalAmountText, '|', o.OutstandingAmountText, '|',
                    CONVERT(char(10), o.DueOn, 23), '|', CONVERT(char(10), o.EconomicDate, 23), '|', o.Status, '|', o.Version), ';')
                FROM finance.OpenItems o
                JOIN finance.CustomerInstrumentMovements m ON m.Id = o.SourceLineId AND m.InstrumentId = o.SourceId
                JOIN finance.OpenItemSourceBatches b ON b.Id = o.SourceBatchId
                WHERE o.SourceId = @i AND m.ToStatus = 4 AND b.SourceKind = @receipt
                """, ("@i", opening), ("@receipt", CustomerInstrumentService.ReopenedReceivableReceiptKind)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems"));
        // The database fixes the kind's direction: the same kind as a payable is refused.
        var payable = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.OpenItems SET Direction = 2 WHERE SourceId = @i; SELECT 1", ("@i", opening)));
        Assert.Contains("CK_OpenItems_Direction", payable.Message, StringComparison.Ordinal);
        var itemId = await run.ScalarAsync<Guid>("SELECT Id FROM finance.OpenItems WHERE SourceId = @i", ("@i", opening));

        // A normal cheque of the same customer is collected and its receipt allocated (F-03) to the re-opened receivable.
        var cheque = await run.ReceiveAsync(owners, Receive(owners) with
        {
            SerialNumber = "SENTETIK-TAHSIL-SQL-1", Money = new MoneyText("400.00", Currency),
        });
        Guid sourceId;
        await using (var collector = run.Instruments(CompanyA, owners))
        {
            var collected = await collector.Service.CollectAsync(collector.Context, Key("opening-collect"),
                new CustomerInstrumentCollectRequest(cheque.Id, "1", owners.Bank, new DateOnly(2026, 10, 25), null), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, collected.Outcome);
            sourceId = collected.Resource!.CollectionSourceId!.Value;
        }

        await using (var allocation = run.Allocations(CompanyA))
        {
            var allocated = await allocation.Service.CreateAsync(allocation.Context, Key("opening-allocate"),
                new CreateFinanceAllocationRequest(Guid.NewGuid(), sourceId, "1", itemId, "1", "400.00", "SENTETIK karşılıksız çek tahsilatı"),
                CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, "400.00"), (allocated.Outcome, allocated.Resource!.Amount));
        }

        Assert.Equal("600.00|2|1", await run.ScalarAsync<string>(
            "SELECT CONCAT(OutstandingAmountText, '|', Version, '|', Status) FROM finance.OpenItems WHERE Id = @i", ("@i", itemId)));

        await using var db = run.Context(CompanyA);
        var company = new CompanyContext();
        company.Set(CompanyA);
        // The Sales risk reads the open item's outstanding once (the face value is never added beside it); the bounced cheque
        // stays documentary risk (SINAN-CEVAP 7551598203: not netted) at what is still open on its re-opened item (SINAN-CEVAP
        // 7696971544 item 1: the 400 allocated to the item comes off the cheque's 1000).
        var risk = await new FinanceSalesPartyRiskReadPortV1(db, company).ReadPartyRiskAsync(owners.Party, owners.Account);
        Assert.Equal([600.00m], risk.OpenReceivables.Amounts.Select(amount => amount.Amount));
        Assert.Equal([600.00m], risk.DocumentaryRisk!.Amounts.Select(amount => amount.Amount));
        Assert.Equal([600.00m], risk.DocumentaryRiskCovering!.Amounts.Select(amount => amount.Amount));

        // The party ledger: the opening pair, the dishonour's re-opening row and the collection's credit — no row for the open
        // item itself; the balance is the item's outstanding.
        var ledger = await new PartyLedgerService(db, company, new FixedCurrentUser(run.Actor, CompanyA), new SyntheticPermissions())
            .ReadAuthorizedAsync(new FinanceContext(CompanyA, run.Actor, "p2f2-reopen-ledger", null),
                new PartyLedgerRequest(owners.Party, owners.Account, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)),
                CancellationToken.None);
        Assert.Equal(PartyLedgerOutcome.Found, ledger.Outcome);
        var currency = Assert.Single(ledger.Ledger!.Currencies);
        Assert.Equal([PartyLedgerEntryKind.OpeningInstrumentReceivable, PartyLedgerEntryKind.OpeningInstrumentClosure,
                PartyLedgerEntryKind.OpeningInstrumentReopened, PartyLedgerEntryKind.CustomerInstrumentCollection],
            currency.Entries.Select(entry => entry.Kind));
        Assert.Equal((PartyLedgerBalanceSide.Debit, "600.00"), (currency.ClosingBalance.Side, currency.ClosingBalance.Amount.Money!.Amount));
    }

    /// <summary>
    /// #1307 review B P2, dishonour BEFORE a balance transfer: the re-opened receivable is an ordinary open item, so the transfer
    /// moves it (an open item assignment) with the ledger balance; the successor's risk counts it once, the old account's none.
    /// </summary>
    [SqlServerFact]
    public async Task A_reopened_opening_receivable_moves_with_a_later_balance_transfer_and_the_successor_counts_it_once()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var opening = await SeedOpeningChequeAsync(run, owners, "SENTETIK-ACILIS-DEVIR-1", "1000.00");
        await DishonourAsync(run, owners, opening, new DateOnly(2026, 9, 25), "devir-once-bounce");
        var (successorParty, successorAccount) = await TransferAsync(run, owners, "devir-once");

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.PartyBalanceAssignments WHERE Kind = 1 AND CurrentAccountId = @a AND SourceId IN "
            + "(SELECT Id FROM finance.OpenItems WHERE SourceId = @i)", ("@a", successorAccount), ("@i", opening)));
        await using var db = run.Context(CompanyA);
        var company = new CompanyContext();
        company.Set(CompanyA);
        var port = new FinanceSalesPartyRiskReadPortV1(db, company);
        Assert.Equal([1000.00m], (await port.ReadPartyRiskAsync(successorParty, successorAccount)).OpenReceivables.Amounts
            .Select(amount => amount.Amount));
        Assert.All((await port.ReadPartyRiskAsync(owners.Party, owners.Account)).OpenReceivables.Amounts,
            amount => Assert.Equal(0m, amount.Amount));
    }

    /// <summary>
    /// #1307 review B P2, dishonour AFTER a balance transfer: the opening cheque's receivable was closed on the old account
    /// before the transfer, so (SINAN-CEVAP 7587202918 item 3, the receipt rule) it re-opens there — open item and ledger row
    /// on the old account; what the transfer had moved stays with the successor, nothing is counted twice.
    /// </summary>
    [SqlServerFact]
    public async Task An_opening_cheque_dishonoured_after_a_balance_transfer_reopens_on_the_account_that_closed_it()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var moved = await SeedOpeningChequeAsync(run, owners, "SENTETIK-ACILIS-DEVIR-2", "500.00");
        var later = await SeedOpeningChequeAsync(run, owners, "SENTETIK-ACILIS-DEVIR-3", "1000.00");
        await DishonourAsync(run, owners, moved, new DateOnly(2026, 9, 25), "devir-sonra-first");
        var (successorParty, successorAccount) = await TransferAsync(run, owners, "devir-sonra");
        await DishonourAsync(run, owners, later, new DateOnly(2026, 10, 20), "devir-sonra-bounce");

        Assert.Equal($"{owners.Account:D}|0", await run.ScalarAsync<string>(
            "SELECT CONCAT(LOWER(CONVERT(char(36), o.CompanyAccountId)), '|', "
            + "(SELECT COUNT(*) FROM finance.PartyBalanceAssignments a WHERE a.SourceId = o.Id)) "
            + "FROM finance.OpenItems o WHERE o.SourceId = @i", ("@i", later)));
        await using var db = run.Context(CompanyA);
        var company = new CompanyContext();
        company.Set(CompanyA);
        var port = new FinanceSalesPartyRiskReadPortV1(db, company);
        Assert.Equal([500.00m], (await port.ReadPartyRiskAsync(successorParty, successorAccount)).OpenReceivables.Amounts
            .Select(amount => amount.Amount));
        Assert.Equal([1000.00m], (await port.ReadPartyRiskAsync(owners.Party, owners.Account)).OpenReceivables.Amounts
            .Select(amount => amount.Amount));
        var summary = await new PartyLedgerService(db, company, new FixedCurrentUser(run.Actor, CompanyA), new SyntheticPermissions())
            .SummarizeAuthorizedAsync(new FinanceContext(CompanyA, run.Actor, "p2f2-reopen-after", null),
                new PartyBalanceRequest(owners.Party, owners.Account), CancellationToken.None);
        Assert.Equal(PartyBalanceOutcome.Found, summary.Outcome);
    }

    private static async Task DishonourAsync(Run run, Owners owners, Guid instrument, DateOnly on, string key)
    {
        await using var clerk = run.Instruments(CompanyA, owners);
        Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key(key),
            new CustomerInstrumentStatusChangeRequest(instrument, "1", CustomerInstrumentTransition.Dishonour, on, null, null),
            CancellationToken.None)).Outcome);
    }

    private static async Task<(Guid Party, Guid Account)> TransferAsync(Run run, Owners owners, string key)
    {
        var successorParty = Guid.NewGuid();
        var successorAccount = Guid.NewGuid();
        var owner = new FinancePartyBalanceTransferOwnerProofV1(CompanyA, owners.Party, owners.Account, "2", "2", "SENTETIK-P",
            "SENTETIK eski", successorParty, successorAccount, "1", "1", "SENTETIK-S", "SENTETIK yeni",
            FinancePartyBalanceTransferLinkKindV1.Succession, new DateOnly(2026, 9, 30), "SENTETIK hukuki dayanak",
            DateTimeOffset.UnixEpoch);
        var selection = new FinancePartyBalanceTransferSelectionV1(owners.Party, owners.Account, successorParty, successorAccount);
        await using var scope = run.Transfers(CompanyA, owner);
        var preview = await scope.Service.PreviewAuthorizedAsync(scope.Context, selection, CancellationToken.None);
        Assert.Equal(ReadOutcome.Found, preview.Outcome);
        Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.RecordAsync(scope.Context, Key($"{key}-transfer"),
            new RecordFinancePartyBalanceTransferV1(Guid.NewGuid(), selection, preview.Preview!.SnapshotVersion,
                new DateOnly(2026, 10, 1), "SENTETIK hukuki devir",
                new FinancePartyBalanceTransferEvidenceV1(Guid.NewGuid(), 1, new string('b', 64))), CancellationToken.None)).Outcome);
        return (successorParty, successorAccount);
    }

    /// <summary>An opening cheque as the opening batch records it (in the portfolio at the opening, its first movement).</summary>
    private static async Task<Guid> SeedOpeningChequeAsync(Run run, Owners owners, string serial, string amount)
    {
        await using var db = run.Context(owners.Company);
        var now = DateTimeOffset.UtcNow;
        var openingDay = new DateOnly(2026, 9, 1);
        var row = new CustomerInstrumentRow
        {
            Id = Guid.NewGuid(), CompanyId = owners.Company, Version = 1, Kind = (int)CustomerInstrumentKind.Cheque,
            Status = (int)CustomerInstrumentStatus.InPortfolio, PartyId = owners.Party, CompanyAccountId = owners.Account,
            SerialNumber = serial, Drawer = "SENTETIK Keşideci", BankName = "SENTETIK Banka", BranchName = "SENTETIK Şube",
            DueOn = new DateOnly(2026, 10, 15), ReceivedOn = new DateOnly(2026, 8, 15), CurrencyId = Currency, AmountText = amount,
            ProfileId = ProfileId.ToString(), ProfileVersion = "1", StatusChangedOn = openingDay, OpeningOn = openingDay,
            OpeningStatus = (int)CustomerInstrumentStatus.InPortfolio, ReceivedBy = "SENTETIK-onaylayan", ReceivedAtUtc = now,
            UpdatedBy = "SENTETIK-onaylayan", UpdatedAtUtc = now,
        };
        db.CustomerInstruments.Add(row);
        db.CustomerInstrumentMovements.Add(new CustomerInstrumentMovementRow
        {
            Id = Guid.NewGuid(), CompanyId = owners.Company, InstrumentId = row.Id, Version = 1, FromStatus = null,
            ToStatus = row.Status, OccurredOn = openingDay, Note = "SENTETIK açılış", RecordedBy = "SENTETIK-onaylayan",
            RecordedAtUtc = now, CorrelationId = "SENTETIK-acilis",
        });
        await db.SaveChangesAsync();
        return row.Id;
    }
}
