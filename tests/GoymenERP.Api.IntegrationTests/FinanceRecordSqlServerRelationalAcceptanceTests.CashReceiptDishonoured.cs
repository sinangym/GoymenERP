using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// 2A v3.1 (FNS-D241, FNS-D207) over real SQL, the real cash receipt,
/// allocation, release, approval and rejection commands: a cash receipt still waiting for its second person, allocated to the
/// open receivables file's KarsiliksizEvrak item linked to an opening bounced cheque, collects nothing on that cheque — its
/// documentary risk stays 900 and the cheque stays bounced. The approval (not the allocation) settles it, exactly once; a
/// partly approved collection lowers the risk by the approved part only; a rejection (after the allocation is released, the
/// existing gate) leaves 900; and a dated read before the approval day shows no collection. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class FinanceRecordSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Pending_cash_on_a_linked_dishonoured_item_keeps_the_cheque_bounced_and_only_the_approval_settles_it_once()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var cash = await SeedFundedCashAccountAsync(run, CompanyA, "100.00");
        var cheque = await SeedLinkedBouncedChequeAsync(run, owners, "900.00");
        var item = cheque.ItemId;
        Assert.Equal((900m, 900m), await DishonouredRiskAsync(run, owners));

        var first = await RecordCashReceiptAsync(run, owners, cash, "300.00", OccurredOn, "ke-cash-300");
        var second = await RecordCashReceiptAsync(run, owners, cash, "600.00", OccurredOn, "ke-cash-600");
        await AllocateToDishonouredAsync(run, first, item, "300.00", "ke-cash-300-allocation");
        await AllocateToDishonouredAsync(run, second, item, "600.00", "ke-cash-600-allocation");

        // Bekliyor: the stored item is closed by the two pending allocations, the cheque is still bounced and its risk 900.
        Assert.Equal("0.00|2", await run.ScalarAsync<string>(
            "SELECT CONCAT(OutstandingAmountText, '|', Status) FROM finance.OpenItems WHERE Id = @i", ("@i", item)));
        Assert.Equal("4|1", await ChequeStateAsync(run, cheque.InstrumentId));
        Assert.Equal((900m, 900m), await DishonouredRiskAsync(run, owners));

        // Kısmi: the 300 approved lowers the risk to 600; the 600 still pending keeps the cheque bounced.
        await DecideCashAsync(run, owners, first, approve: true, "ke-cash-300-approve");
        Assert.Equal("4|1", await ChequeStateAsync(run, cheque.InstrumentId));
        Assert.Equal((600m, 600m), await DishonouredRiskAsync(run, owners));

        // Onay: the last approval settles the cheque — one recorded 4 -> 10 step on its next version, dated the approval day.
        await DecideCashAsync(run, owners, second, approve: true, "ke-cash-600-approve");
        Assert.Equal("10|2", await ChequeStateAsync(run, cheque.InstrumentId));
        Assert.Equal($"4>10|2|{RejectionDay:yyyy-MM-dd}|{CashDecider}", await run.ScalarAsync<string>(
            "SELECT STRING_AGG(CONCAT(FromStatus, '>', ToStatus, '|', Version, '|', CONVERT(char(10), OccurredOn, 23), '|', RecordedBy), ';') "
            + "FROM finance.CustomerInstrumentMovements WHERE InstrumentId = @i AND FromStatus IS NOT NULL", ("@i", cheque.InstrumentId)));
        Assert.Equal((0m, 0m), await DishonouredRiskAsync(run, owners));

        // Geriye dönük: dated before the approval day the allocations (dated the receipt day) collected nothing yet.
        await using var read = run.Context(CompanyA);
        Assert.Equal("0.00", (await FinanceDishonouredInstrumentLink.CollectedAsOfAsync(read, [cheque.InstrumentId],
            RejectionDay.AddDays(-1), CancellationToken.None))![cheque.InstrumentId]);
        Assert.Equal("900.00", (await FinanceDishonouredInstrumentLink.CollectedAsOfAsync(read, [cheque.InstrumentId],
            RejectionDay, CancellationToken.None))![cheque.InstrumentId]);
    }

    [SqlServerFact]
    public async Task A_rejected_cash_receipt_on_a_linked_dishonoured_item_leaves_the_cheque_bounced_with_its_900_risk()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var cash = await SeedFundedCashAccountAsync(run, CompanyA, "100.00");
        var cheque = await SeedLinkedBouncedChequeAsync(run, owners, "900.00");
        var receipt = await RecordCashReceiptAsync(run, owners, cash, "900.00", OccurredOn, "ke-cash-reject");
        var allocation = await AllocateToDishonouredAsync(run, receipt, cheque.ItemId, "900.00", "ke-cash-reject-allocation");
        Assert.Equal("4|1", await ChequeStateAsync(run, cheque.InstrumentId));
        Assert.Equal((900m, 900m), await DishonouredRiskAsync(run, owners));

        // FNS-D212: a distributed receipt is rejected only after its allocation is released (the real release command).
        await using (var scope = run.AllocationService(CompanyA, run.Actor, new SyntheticPermissions()))
        {
            var released = await scope.Service.ReleaseAsync(scope.Context, Key("ke-cash-reject-release"),
                new ReleaseFinanceAllocationRequest(allocation, "1", "2", "SENTETIK onaysız kasa eşleme geri alındı", OccurredOn),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, released.Outcome);
        }

        await DecideCashAsync(run, owners, receipt, approve: false, "ke-cash-reject-decide");

        Assert.Equal("4|1", await ChequeStateAsync(run, cheque.InstrumentId));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstrumentMovements WHERE InstrumentId = @i AND FromStatus IS NOT NULL",
            ("@i", cheque.InstrumentId)));
        Assert.Equal((900m, 900m), await DishonouredRiskAsync(run, owners));
    }

    /// <summary>The Sales risk's documentary risk and its covering part (one currency; 0 when none).</summary>
    private static async Task<(decimal Documentary, decimal Covering)> DishonouredRiskAsync(Run run, Owners owners)
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        await using var db = run.Context(CompanyA);
        var risk = await new FinanceSalesPartyRiskReadPortV1(db, company).ReadPartyRiskAsync(owners.Party, owners.Account);
        return (risk.DocumentaryRisk!.Amounts.Sum(amount => amount.Amount), risk.DocumentaryRiskCovering!.Amounts.Sum(amount => amount.Amount));
    }

    private static Task<string> ChequeStateAsync(Run run, Guid instrument) => run.ScalarAsync<string>(
        "SELECT CONCAT([Status], '|', Version) FROM finance.CustomerInstruments WHERE Id = @i", ("@i", instrument));

    /// <summary>The real F-03 allocation of the (pending) cash receipt to the dishonoured item, dated the receipt day.</summary>
    private static async Task<Guid> AllocateToDishonouredAsync(Run run, SourceDetail receipt, Guid itemId, string amount, string key)
    {
        var sourceVersion = (await run.ScalarAsync<long>("SELECT Version FROM finance.ReceiptDrafts WHERE Id = @id",
            ("@id", receipt.Source.Id))).ToString(CultureInfo.InvariantCulture);
        var itemVersion = (await run.ScalarAsync<long>("SELECT Version FROM finance.OpenItems WHERE Id = @id", ("@id", itemId)))
            .ToString(CultureInfo.InvariantCulture);
        await using var allocation = run.AllocationService(CompanyA, run.Actor, new SyntheticPermissions());
        var answer = await allocation.Service.CreateAsync(allocation.Context, Key(key),
            new(Guid.NewGuid(), receipt.Source.Id, sourceVersion, itemId, itemVersion, amount, "SENTETIK onaysız kasa karşılıksız evrak",
                EconomicDate: OccurredOn),
            CancellationToken.None);
        Assert.True(answer.Outcome == CommandOutcome.Succeeded,
            $"{answer.Outcome}: {string.Join(", ", answer.Issues.Select(issue => issue.Code))}");
        return answer.Resource!.Id;
    }

    /// <summary>
    /// A SENTETIK opening bounced cheque and the approved open receivables file's KarsiliksizEvrak line linked to it with its
    /// open item, as the instrument opening and the opening batch write them (both are proven by their own tests).
    /// </summary>
    private static async Task<(Guid InstrumentId, Guid ItemId)> SeedLinkedBouncedChequeAsync(Run run, Owners owners, string amount)
    {
        await using var db = run.Context(CompanyA);
        var now = DateTimeOffset.UtcNow;
        var opening = new DateOnly(2026, 9, 1);
        var instrument = new CustomerInstrumentRow
        {
            Id = Guid.NewGuid(), CompanyId = CompanyA, Version = 1, Kind = (int)CustomerInstrumentKind.Cheque,
            Status = (int)CustomerInstrumentStatus.Bounced, PartyId = owners.Party, CompanyAccountId = owners.Account,
            SerialNumber = "SENTETIK-KE-KASA-1", Drawer = "SENTETIK KESIDECI", BankName = "SENTETIK BANKA", DueOn = new DateOnly(2026, 8, 20),
            ReceivedOn = new DateOnly(2026, 7, 1), CurrencyId = Currency, AmountText = amount, ProfileId = ProfileId.ToString("D"),
            ProfileVersion = "1", StatusChangedOn = opening, OpeningOn = opening,
            OpeningStatus = (int)CustomerInstrumentStatus.Bounced, ReceivedBy = "SENTETIK", ReceivedAtUtc = now,
            UpdatedBy = "SENTETIK", UpdatedAtUtc = now,
        };
        db.CustomerInstruments.Add(instrument);
        db.CustomerInstrumentMovements.Add(new CustomerInstrumentMovementRow
        {
            Id = Guid.NewGuid(), CompanyId = CompanyA, InstrumentId = instrument.Id, Version = 1, FromStatus = null,
            ToStatus = (int)CustomerInstrumentStatus.Bounced, OccurredOn = opening, RecordedBy = "SENTETIK", RecordedAtUtc = now,
            CorrelationId = "SENTETIK",
        });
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
            OutstandingAmountText = amount, EconomicDate = new DateOnly(2026, 7, 1), DueOn = new DateOnly(2026, 8, 20),
            Status = FinanceOpenItemStatuses.Open, Version = 1, CreatedBy = "SENTETIK", CreatedAtUtc = now, UpdatedBy = "SENTETIK",
            UpdatedAtUtc = now,
        };
        db.OpenItems.Add(item);
        db.OpenItemOpeningBatchLines.Add(new FinanceOpenItemOpeningBatchLineRow
        {
            CompanyId = CompanyA, BatchId = batchId, LineNumber = 2, SourceSystem = "MIKRO", SourceId = $"KE-{Guid.NewGuid():N}",
            PartyCodeAsWritten = "CAR-SNT-KE", PartyCode = "CAR-SNT-KE", LegalName = "SENTETIK KE CARI", PartyId = owners.Party,
            CompanyAccountId = owners.Account, ItemKind = FinanceOpenItemOpeningBatchFormatV1.ItemDishonouredInstrument,
            OpenItemSourceKind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable, DocumentNumber = "SENTETIK-KE-KASA-1",
            DocumentDate = new DateOnly(2026, 7, 1), DueOn = new DateOnly(2026, 8, 20), CurrencyId = Currency, CurrencyCode = "TRY",
            OriginalAmountText = amount, OutstandingAmountText = amount, Warnings = string.Empty, OpenItemId = item.Id,
            LinkedInstrumentId = instrument.Id,
        });
        await db.SaveChangesAsync();
        return (instrument.Id, item.Id);
    }
}
