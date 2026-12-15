using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// P2-f2 (SINAN-CEVAP 7545199574 item 1, 7555933914 items 4-6) through the real portfolio, party ledger, treasury ledger and
/// Sales risk port, in memory: an opening instrument as the opening batch records it (its opening status and date; the
/// batch itself is proven on real SQL) counts each amount once — the customer is never credited twice for a cheque whose
/// receivable the opening closed, its collection is a bank inflow only, a dishonour or return re-opens the receivable once,
/// an endorsement after the opening writes only the supplier's row and is not an allocation source, and an instrument
/// endorsed before the opening moves no balance until it comes back unpaid. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class CustomerInstrumentServiceTests
{
    private static readonly DateOnly OpeningDay = new(2026, 9, 1);

    [Fact]
    public async Task An_opening_cheque_closes_its_opening_receivable_and_its_collection_is_a_bank_inflow_only()
    {
        await using var run = new Run();
        var id = await SeedOpeningAsync(run, CustomerInstrumentStatus.InPortfolio);
        await SeedBankAsync(run);

        // The opening pair: the receivable written and closed by the cheque on the opening date, the balance zero.
        var opening = await LedgerAsync(run, Party, Account);
        Assert.Equal([(PartyLedgerEntryKind.OpeningInstrumentReceivable, PartyLedgerSide.Debit, OpeningDay),
                (PartyLedgerEntryKind.OpeningInstrumentClosure, PartyLedgerSide.Credit, OpeningDay)],
            opening.Entries.Select(entry => (entry.Kind, entry.Side, entry.OccurredOn)));
        Assert.Equal(PartyLedgerBalanceSide.Zero, opening.ClosingBalance.Side);
        // Documentary risk only: the receivable is not open, so nothing is taken out of the balance.
        var before = await RiskAsync(run);
        Assert.Empty(before.OpenReceivables.Amounts);
        Assert.Equal([1000.00m], before.DocumentaryRisk!.Amounts.Select(amount => amount.Amount));
        Assert.Empty(before.DocumentaryRiskCovering!.Amounts);

        CustomerInstrumentCommandResult collected;
        await using (var collector = run.Instruments("collector", Company))
        {
            collected = await collector.Service.CollectAsync(collector.Context, Key("opening-collect"), Collect(id, "1"),
                CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.Succeeded, CustomerInstrumentStatus.Collected, (Guid?)null),
            (collected.Outcome, collected.Resource!.Status, collected.Resource.CollectionSourceId));
        await using (var db = run.Context(Company))
        {
            // No receipt source and no money event: the customer is not credited again (no unmatched receipt either).
            Assert.Empty(await db.ReceiptDrafts.ToListAsync());
            Assert.Empty(await db.MoneyEvents.ToListAsync());
            var movement = await db.CustomerInstrumentMovements.SingleAsync(row => row.Version == 2);
            Assert.Equal(((int?)CustomerInstrumentStatus.InPortfolio, (int)CustomerInstrumentStatus.Collected, (Guid?)Bank, (Guid?)null),
                (movement.FromStatus, movement.ToStatus, movement.TreasuryAccountId, movement.CollectionSourceId));
            var company = new CompanyContext();
            company.Set(Company);
            // The bank's one inflow is the collection movement.
            var treasury = await new FinanceTreasuryLedger(db, company)
                .ReadAsync(Company, ExpensePaymentSourceKind.Bank, Bank, Currency, CancellationToken.None);
            Assert.NotNull(treasury);
            Assert.Equal("1000.00", treasury.Incoming.Text);
        }

        var after = await LedgerAsync(run, Party, Account);
        Assert.Equal(2, after.Entries.Count);
        Assert.Equal(PartyLedgerBalanceSide.Zero, after.ClosingBalance.Side);
        var risk = await RiskAsync(run);
        Assert.Empty(risk.DocumentaryRisk!.Amounts);
        Assert.Empty(risk.BalanceDeductions!.Amounts);
    }

    [Theory]
    [InlineData(CustomerInstrumentTransition.Dishonour)]
    [InlineData(CustomerInstrumentTransition.ReturnToCustomer)]
    public async Task An_opening_cheque_dishonoured_or_returned_reopens_its_receivable_once(CustomerInstrumentTransition transition)
    {
        await using var run = new Run();
        var id = await SeedOpeningAsync(run, CustomerInstrumentStatus.InPortfolio);

        await using (var clerk = run.Instruments("clerk", Company))
        {
            var changed = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("reopen"), Change(id, "1", transition, null),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, changed.Outcome);
            if (transition == CustomerInstrumentTransition.Dishonour)
            {
                // A later return of the bounced cheque writes nothing more.
                var returned = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("return-bounced"),
                    Change(id, "2", CustomerInstrumentTransition.ReturnToCustomer, null), CancellationToken.None);
                Assert.Equal(CommandOutcome.Succeeded, returned.Outcome);
            }
        }

        var ledger = await LedgerAsync(run, Party, Account);
        Assert.Equal([PartyLedgerEntryKind.OpeningInstrumentReceivable, PartyLedgerEntryKind.OpeningInstrumentClosure,
                PartyLedgerEntryKind.OpeningInstrumentReopened],
            ledger.Entries.Select(entry => entry.Kind).Order());
        Assert.Equal((PartyLedgerBalanceSide.Debit, "1000.00"), (ledger.ClosingBalance.Side, ledger.ClosingBalance.Amount.Money!.Amount));
        // SINAN-CEVAP 7591553851 item 2: the re-opened receivable is ONE open item (due and economic date both the step's,
        // SINAN-CEVAP 7652346901 — not the cheque's own due date), which the party ledger does not read again; the risk
        // counts it once, as an open receivable; a returned instrument leaves the documentary risk.
        var item = await ReopenedItemAsync(run, id);
        Assert.Equal((DateOnly?)new DateOnly(2026, 9, 25), item.DueOn);
        Assert.Equal((DateOnly?)new DateOnly(2026, 9, 25), item.EconomicDate);
        var risk = await RiskAsync(run);
        Assert.Equal([1000.00m], risk.OpenReceivables.Amounts.Select(amount => amount.Amount));
        Assert.Empty(risk.DocumentaryRisk!.Amounts);
    }

    [Fact]
    public async Task An_opening_cheque_at_the_bank_bounced_reopens_one_open_item_that_a_collection_settles_and_the_risk_reads_once()
    {
        await using var run = new Run();
        var id = await SeedOpeningAsync(run, CustomerInstrumentStatus.AtBankForCollection);
        await SeedBankAsync(run);
        var bounced = new DateOnly(2026, 10, 20);
        await using (var clerk = run.Instruments("clerk", Company))
        {
            var changed = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("bank-bounce"),
                Change(id, "1", CustomerInstrumentTransition.Dishonour, null) with { OccurredOn = bounced }, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, changed.Outcome);
            // A replay of the same command writes no second open item.
            var replay = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("bank-bounce"),
                Change(id, "1", CustomerInstrumentTransition.Dishonour, null) with { OccurredOn = bounced }, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, replay.Outcome);
        }

        var item = await ReopenedItemAsync(run, id);
        Assert.Equal(((DateOnly?)bounced, (DateOnly?)bounced), (item.EconomicDate, item.DueOn));
        var ledger = await LedgerAsync(run, Party, Account);
        Assert.Equal(3, ledger.Entries.Count);
        Assert.Equal((PartyLedgerBalanceSide.Debit, "1000.00"), (ledger.ClosingBalance.Side, ledger.ClosingBalance.Amount.Money!.Amount));
        // Bounced, it stays in the documentary risk beside its open receivable (SINAN-CEVAP 7551598203: not netted).
        var risk = await RiskAsync(run);
        Assert.Equal([1000.00m], risk.OpenReceivables.Amounts.Select(amount => amount.Amount));
        Assert.Equal([1000.00m], risk.DocumentaryRisk!.Amounts.Select(amount => amount.Amount));

        // A collection allocated to the open item (its outstanding falls) is what the risk reads; the face value is never
        // added on top of it.
        await using (var db = run.Context(Company))
        {
            var row = await db.OpenItems.SingleAsync(candidate => candidate.Id == item.Id);
            row.OutstandingAmountText = "400.00";
            row.Version = 2;
            await db.SaveChangesAsync();
        }

        Assert.Equal([400.00m], (await RiskAsync(run)).OpenReceivables.Amounts.Select(amount => amount.Amount));
        // Moved since the opening: the opening reversal stays refused (the write guard admits only version 1).
        await using (var db = run.Context(Company))
        {
            var row = await db.CustomerInstruments.SingleAsync(candidate => candidate.Id == id);
            row.Status = (int)CustomerInstrumentStatus.OpeningReversed;
            row.Version = 3;
            Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        }
    }

    [Fact]
    public async Task A_closed_period_refuses_the_reopening_step_and_writes_no_open_item()
    {
        await using var run = new Run();
        var id = await SeedOpeningAsync(run, CustomerInstrumentStatus.InPortfolio);
        await using (var clerk = run.Instruments("clerk", Company, period: new ClosedPeriod()))
        {
            var changed = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("closed-reopen"),
                Change(id, "1", CustomerInstrumentTransition.ReturnToCustomer, null), CancellationToken.None);
            Assert.NotEqual(CommandOutcome.Succeeded, changed.Outcome);
        }

        await using var db = run.Context(Company);
        Assert.Empty(await db.OpenItems.ToListAsync());
        Assert.Equal((int)CustomerInstrumentStatus.InPortfolio, (await db.CustomerInstruments.SingleAsync(row => row.Id == id)).Status);
    }

    [Fact]
    public async Task A_past_days_risk_view_notes_a_linked_dishonoured_cheque_without_changing_its_figure_and_today_needs_no_note()
    {
        // SINAN-CEVAP 7711195449 (extends 7699654748 item 1): the note covers linked dishonoured instruments too — only the text
        // changes. An opening cheque bounced live (re-opened item 1000), nothing else: a past day shows 1000 with the note,
        // today's (and later) view shows the same 1000 from the shared rule and needs no note.
        await using var run = new Run();
        var id = await SeedOpeningAsync(run, CustomerInstrumentStatus.InPortfolio);
        await using (var clerk = run.Instruments("clerk", Company))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("note-linked-bounce"),
                Change(id, "1", CustomerInstrumentTransition.Dishonour, null), CancellationToken.None)).Outcome);
        }

        async Task<CustomerInstrumentRiskView> ViewAsync(DateOnly asOf)
        {
            await using var reader = run.Instruments("reader", Company);
            return (await reader.Service.RiskAuthorizedAsync(reader.Context, new CustomerInstrumentRiskRequest(asOf, Party, Account),
                CancellationToken.None)).Resource!;
        }

        var past = await ViewAsync(new DateOnly(2026, 12, 10));
        Assert.True(past.UncappedDishonoured);
        Assert.Equal((1, "1000.00"), (Assert.Single(past.Customers).Figures.Dishonoured.Count,
            past.Customers[0].Figures.Dishonoured.Amount.Money!.Amount));
        var today = await ViewAsync(new DateOnly(2099, 12, 31));
        Assert.False(today.UncappedDishonoured);
        Assert.Equal((1, "1000.00"), (Assert.Single(today.Customers).Figures.Dishonoured.Count,
            today.Customers[0].Figures.Dishonoured.Amount.Money!.Amount));
        // Before the dishonour it was in the portfolio: no note.
        Assert.False((await ViewAsync(new DateOnly(2026, 9, 20))).UncappedDishonoured);
    }

    /// <summary>
    /// #1416 review P3-1 (SINAN-CEVAP 7711195449): (a) an opening 4/5 cheque linked to its KarsiliksizEvrak line raises the
    /// note on a past day; (b) one fully collected by that day drops out of the view and raises none (before the collection's
    /// day it still shows and raises it).
    /// </summary>
    [Fact]
    public async Task A_past_days_note_covers_a_KarsiliksizEvrak_linked_cheque_and_not_one_collected_by_that_day()
    {
        await using var run = new Run();
        var open = await SeedOpeningAsync(run, CustomerInstrumentStatus.Bounced);
        await SeedKarsiliksizEvrakAsync(run, open, outstanding: "1000.00", collectedOn: null);

        async Task<CustomerInstrumentRiskView> ViewAsync(DateOnly asOf)
        {
            await using var reader = run.Instruments("reader", Company);
            return (await reader.Service.RiskAuthorizedAsync(reader.Context, new CustomerInstrumentRiskRequest(asOf, Party, Account),
                CancellationToken.None)).Resource!;
        }

        var past = await ViewAsync(new DateOnly(2026, 12, 10));
        Assert.True(past.UncappedDishonoured);
        Assert.Equal((1, "1000.00"), (Assert.Single(past.Customers).Figures.Dishonoured.Count,
            past.Customers[0].Figures.Dishonoured.Amount.Money!.Amount));

        await using var collectedRun = new Run();
        var settled = await SeedOpeningAsync(collectedRun, CustomerInstrumentStatus.Bounced);
        await SeedKarsiliksizEvrakAsync(collectedRun, settled, outstanding: "0", collectedOn: new DateOnly(2026, 11, 15));
        async Task<CustomerInstrumentRiskView> CollectedViewAsync(DateOnly asOf)
        {
            await using var reader = collectedRun.Instruments("reader", Company);
            return (await reader.Service.RiskAuthorizedAsync(reader.Context, new CustomerInstrumentRiskRequest(asOf, Party, Account),
                CancellationToken.None)).Resource!;
        }

        var afterCollection = await CollectedViewAsync(new DateOnly(2026, 12, 10));
        Assert.False(afterCollection.UncappedDishonoured);
        // Its only instrument left the view: no line at all.
        Assert.Empty(afterCollection.Customers);
        Assert.True((await CollectedViewAsync(new DateOnly(2026, 11, 10))).UncappedDishonoured);
    }

    /// <summary>A SENTETIK KarsiliksizEvrak item (1000) linked to the opening cheque, optionally collected by one allocation.</summary>
    private static async Task SeedKarsiliksizEvrakAsync(Run run, Guid instrumentId, string outstanding, DateOnly? collectedOn)
    {
        await using var db = run.Context(Company);
        var now = DateTimeOffset.UtcNow;
        var item = new FinanceOpenItemRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, SourceKind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable,
            Direction = FinanceOpenItemDirectionCodes.Receivable, SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(),
            SourceVersion = "v1", SourceBatchId = Guid.NewGuid(), SourceBatchVersion = "v1", SourceBatchChecksum = new string('e', 64),
            PartyId = Party, CompanyAccountId = Account, CurrencyId = Currency, OriginalAmountText = "1000.00",
            OutstandingAmountText = outstanding, Status = outstanding == "0" ? FinanceOpenItemStatuses.Closed : FinanceOpenItemStatuses.Open,
            Version = 1, CreatedBy = "SENTETIK", CreatedAtUtc = now, UpdatedBy = "SENTETIK", UpdatedAtUtc = now,
        };
        db.OpenItems.Add(item);
        db.OpenItemOpeningBatchLines.Add(new FinanceOpenItemOpeningBatchLineRow
        {
            CompanyId = Company, BatchId = Guid.NewGuid(), LineNumber = 2, SourceSystem = "MIKRO", SourceId = $"KE-{Guid.NewGuid():N}",
            PartyCodeAsWritten = "CAR-SNT", PartyCode = "CAR-SNT", LegalName = "SENTETIK", PartyId = Party, CompanyAccountId = Account,
            ItemKind = FinanceOpenItemOpeningBatchFormatV1.ItemDishonouredInstrument,
            OpenItemSourceKind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable, DocumentNumber = "SENTETIK-KE-NOT",
            DocumentDate = OpeningDay, DueOn = new DateOnly(2026, 10, 15), CurrencyId = Currency, CurrencyCode = "TRY",
            OriginalAmountText = "1000.00", OutstandingAmountText = "1000.00", OpenItemId = item.Id, LinkedInstrumentId = instrumentId,
        });
        if (collectedOn is { } day)
        {
            db.Allocations.Add(new FinanceAllocationRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, SourceId = Guid.NewGuid(), OpenItemId = item.Id, CurrencyId = Currency,
                AmountText = "1000.00", Reason = "SENTETIK tahsilat", Status = FinanceAllocationStatuses.Active, Version = 1,
                CreatedBy = "SENTETIK", CreatedAtUtc = now, EconomicDate = day,
            });
        }

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task A_plain_instrument_dishonour_writes_no_open_item()
    {
        await using var run = new Run();
        var plain = await run.ReceiveAsync(Receive());
        await using (var clerk = run.Instruments("clerk", Company))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("plain-bounce"),
                Change(plain.Id, "1", CustomerInstrumentTransition.Dishonour, null), CancellationToken.None)).Outcome);
        }

        await using var db = run.Context(Company);
        Assert.Empty(await db.OpenItems.ToListAsync());
    }

    /// <summary>The one open item a re-opening step wrote for the instrument, with its fixed source facts.</summary>
    private static async Task<FinanceOpenItemRow> ReopenedItemAsync(Run run, Guid instrumentId)
    {
        await using var db = run.Context(Company);
        var item = await db.OpenItems.AsNoTracking().SingleAsync();
        Assert.Equal((FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable, FinanceOpenItemDirectionCodes.Receivable,
                instrumentId, Party, Account, Currency, "1000.00", "1000.00", FinanceOpenItemStatuses.Open, 1L),
            (item.SourceKind, item.Direction, item.SourceId, item.PartyId, item.CompanyAccountId, item.CurrencyId,
                item.OriginalAmountText, item.OutstandingAmountText, item.Status, item.Version));
        var movement = await db.CustomerInstrumentMovements.AsNoTracking().SingleAsync(row => row.Id == item.SourceLineId);
        Assert.Equal(instrumentId, movement.InstrumentId);
        var receipt = await db.OpenItemSourceBatches.AsNoTracking().SingleAsync();
        Assert.Equal((receipt.Id, CustomerInstrumentService.ReopenedReceivableReceiptKind), (item.SourceBatchId, receipt.SourceKind));
        return item;
    }

    [Fact]
    public async Task An_opening_bounced_cheque_moves_no_balance_and_stays_in_the_documentary_risk_with_its_open_receivable()
    {
        await using var run = new Run();
        // An opening bounced cheque the receivables file did not link keeps its whole face value: the open-receivable cap of
        // SINAN-CEVAP 7697199223 item 3 is for live dishonoured instruments only. The receivable is seeded as a kind the Sales
        // risk reads (an opening receivable invoice) so that the risk's receivable figure is readable as well.
        await run.SeedOpenItemAsync("1000.00", FinanceOpenItemSourceKinds.OpeningReceivableInvoice);
        await SeedOpeningAsync(run, CustomerInstrumentStatus.Bounced);

        // SINAN-CEVAP 7555933914 item 6: the receivable stays open as the receivables opening file carries it; the
        // instrument writes no opening row.
        var ledger = await LedgerAsync(run, Party, Account);
        Assert.Equal([PartyLedgerEntryKind.OpenItem], ledger.Entries.Select(entry => entry.Kind));
        // Its receivable is open (the opening file's item, not re-counted from the instrument), so it is covered: taken out
        // of the balance and added back after the zero floor (SINAN-CEVAP 7551598203).
        var risk = await RiskAsync(run);
        Assert.Equal([1000.00m], risk.DocumentaryRisk!.Amounts.Select(amount => amount.Amount));
        Assert.Equal([1000.00m], risk.DocumentaryRiskCovering!.Amounts.Select(amount => amount.Amount));
    }

    [Fact]
    public async Task An_opening_bounced_cheque_is_not_counted_again_beside_the_opening_receivable_that_carries_it()
    {
        await using var run = new Run();
        await using (var db = run.Context(Company))
        {
            db.OpenItems.Add(new FinanceOpenItemRow
            {
                Direction = FinanceOpenItemDirectionCodes.Receivable, Id = Guid.NewGuid(), CompanyId = Company,
                SourceKind = FinanceOpenItemSourceKinds.OpeningReceivableInvoice, SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(),
                SourceVersion = "1", SourceBatchId = Guid.NewGuid(), SourceBatchVersion = "1", SourceBatchChecksum = new string('f', 64),
                PartyId = Party, CompanyAccountId = Account, CurrencyId = Currency, OriginalAmountText = "1000.00",
                OutstandingAmountText = "1000.00", Status = FinanceOpenItemStatuses.Open, Version = 1, CreatedBy = "SENTETIK",
                CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedBy = "SENTETIK", UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        await SeedOpeningAsync(run, CustomerInstrumentStatus.Bounced);
        var risk = await RiskAsync(run);
        Assert.Equal([1000.00m], risk.OpenReceivables.Amounts.Select(amount => amount.Amount));
        Assert.Equal([1000.00m], risk.DocumentaryRiskCovering!.Amounts.Select(amount => amount.Amount));
    }

    [Fact]
    public async Task An_opening_cheque_endorsed_after_the_opening_writes_only_the_supplier_row_and_is_not_an_allocation_source()
    {
        await using var run = new Run();
        var openItem = await run.SeedOpenItemAsync("1000.00");
        var id = await SeedOpeningAsync(run, CustomerInstrumentStatus.InPortfolio);
        await using (var clerk = run.Instruments("clerk", Company))
        {
            Assert.Equal(CommandOutcome.Succeeded,
                (await clerk.Service.EndorseAsync(clerk.Context, Key("opening-endorse"), Endorse(id, "1"), CancellationToken.None)).Outcome);
        }

        var customer = await LedgerAsync(run, Party, Account);
        Assert.Equal([PartyLedgerEntryKind.OpenItem, PartyLedgerEntryKind.OpeningInstrumentReceivable,
                PartyLedgerEntryKind.OpeningInstrumentClosure],
            customer.Entries.Select(entry => entry.Kind).Order());
        var supplier = await LedgerAsync(run, SupplierParty, SupplierAccount);
        Assert.Equal([(PartyLedgerEntryKind.EndorsedInstrumentToSupplier, PartyLedgerSide.Debit)],
            supplier.Entries.Select(entry => (entry.Kind, entry.Side)));
        // The customer's credit happened at the opening: no endorsement credit is deducted from the receivables.
        var risk = await RiskAsync(run);
        Assert.Empty(risk.BalanceDeductions!.Amounts);

        await using (var allocator = run.EndorsementAllocations("allocator"))
        {
            var refused = await allocator.Service.CreateAsync(allocator.Context, Key("opening-allocate"),
                new CreateCustomerInstrumentAllocationRequest(Guid.NewGuid(), id, "2", openItem, "1", "1000.00",
                    "SENTETIK açılış çeki dağıtımı", new DateOnly(2026, 9, 27)), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceAllocationPolicy.OpeningInstrumentNotAllocatable),
                (refused.Outcome, refused.Issues.Single().Code));
        }

        // Its dishonour re-opens both: the customer's receivable and the supplier's debt.
        await using (var clerk = run.Instruments("clerk", Company))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("opening-dishonour"),
                Change(id, "2", CustomerInstrumentTransition.Dishonour, null) with { OccurredOn = new DateOnly(2026, 9, 28) },
                CancellationToken.None)).Outcome);
        }

        Assert.Equal((PartyLedgerBalanceSide.Debit, "2000.00"),
            ((await LedgerAsync(run, Party, Account)).ClosingBalance.Side, (await LedgerAsync(run, Party, Account)).ClosingBalance.Amount.Money!.Amount));
        Assert.Equal(PartyLedgerBalanceSide.Zero, (await LedgerAsync(run, SupplierParty, SupplierAccount)).ClosingBalance.Side);
    }

    [Fact]
    public async Task An_instrument_endorsed_before_the_opening_moves_no_balance_until_it_comes_back_unpaid()
    {
        await using var run = new Run();
        var id = await SeedOpeningAsync(run, CustomerInstrumentStatus.Endorsed);

        // SINAN-CEVAP 7555933914 item 5: tracking and documentary risk only.
        Assert.Empty(await EntriesAsync(run, Party, Account));
        Assert.Empty(await EntriesAsync(run, SupplierParty, SupplierAccount));
        var risk = await RiskAsync(run);
        Assert.Equal([1000.00m], risk.DocumentaryRisk!.Amounts.Select(amount => amount.Amount));
        Assert.Empty(risk.DocumentaryRiskCovering!.Amounts);
        Assert.Empty(risk.BalanceDeductions!.Amounts);
        await using (var db = run.Context(Company))
        {
            // The supplier's debt was closed in Mikro: not deducted from the supplier side's open invoices again.
            var company = new CompanyContext();
            company.Set(Company);
            var supplierRisk = await new FinanceSalesPartyRiskReadPortV1(db, company).ReadPartyRiskAsync(SupplierParty, SupplierAccount);
            Assert.Empty(supplierRisk.BalanceDeductions!.Amounts);
        }

        // Item 1: it came back unpaid — the receivable returns to the customer and the debt to the supplier.
        await using (var clerk = run.Instruments("clerk", Company))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("endorsed-dishonour"),
                Change(id, "1", CustomerInstrumentTransition.Dishonour, null), CancellationToken.None)).Outcome);
        }

        Assert.Equal([(PartyLedgerEntryKind.CustomerInstrumentEndorsementReversal, PartyLedgerSide.Debit)],
            (await EntriesAsync(run, Party, Account)).Select(entry => (entry.Kind, entry.Side)));
        Assert.Equal([(PartyLedgerEntryKind.EndorsedInstrumentToSupplierReversal, PartyLedgerSide.Credit)],
            (await EntriesAsync(run, SupplierParty, SupplierAccount)).Select(entry => (entry.Kind, entry.Side)));
        // SINAN-CEVAP 7591553851 item 2: the customer's receivable is an open item too (read once by the risk).
        await ReopenedItemAsync(run, id);
        var reopened = await RiskAsync(run);
        Assert.Equal([1000.00m], reopened.OpenReceivables.Amounts.Select(amount => amount.Amount));
        Assert.Equal([1000.00m], reopened.DocumentaryRiskCovering!.Amounts.Select(amount => amount.Amount));
    }

    [Fact]
    public async Task An_opening_instrument_entered_by_mistake_is_reversed_once_without_any_party_or_risk_effect()
    {
        await using var run = new Run();
        var id = await SeedOpeningAsync(run, CustomerInstrumentStatus.InPortfolio);
        await using (var db = run.Context(Company))
        {
            var row = await db.CustomerInstruments.SingleAsync(item => item.Id == id);
            row.Status = (int)CustomerInstrumentStatus.OpeningReversed;
            row.Version = 2;
            db.CustomerInstrumentMovements.Add(new CustomerInstrumentMovementRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, InstrumentId = id, Version = 2,
                FromStatus = (int)CustomerInstrumentStatus.InPortfolio, ToStatus = (int)CustomerInstrumentStatus.OpeningReversed,
                OccurredOn = OpeningDay, RecordedBy = "SENTETIK", RecordedAtUtc = DateTimeOffset.UtcNow, CorrelationId = "SENTETIK",
            });
            await db.SaveChangesAsync();

            // Final: no later step (the write guard admits none).
            row.Status = (int)CustomerInstrumentStatus.InPortfolio;
            row.Version = 3;
            Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        }

        // The opening pair stays as recorded and cancels out; the risk never sees the instrument again.
        var ledger = await LedgerAsync(run, Party, Account);
        Assert.Equal(PartyLedgerBalanceSide.Zero, ledger.ClosingBalance.Side);
        var risk = await RiskAsync(run);
        Assert.Empty(risk.DocumentaryRisk!.Amounts);
        await using (var reader = run.Instruments("reader", Company))
        {
            var view = (await reader.Service.RiskAuthorizedAsync(reader.Context,
                new CustomerInstrumentRiskRequest(new DateOnly(2026, 12, 31), null, null), CancellationToken.None)).Resource!;
            Assert.Empty(view.Customers);
            Assert.Empty((await reader.Service.DetailAuthorizedAsync(reader.Context, id, CancellationToken.None)).Resource!.AvailableActions);
        }
    }

    [Fact]
    public async Task A_non_opening_instrument_cannot_take_the_opening_reversal_and_an_opening_one_only_from_version_one()
    {
        await using var run = new Run();
        var plain = await run.ReceiveAsync(Receive());
        var opening = await SeedOpeningAsync(run, CustomerInstrumentStatus.AtBankForCollection);
        await using var db = run.Context(Company);
        var row = await db.CustomerInstruments.SingleAsync(item => item.Id == plain.Id);
        row.Status = (int)CustomerInstrumentStatus.OpeningReversed;
        row.Version = 2;
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        db.ChangeTracker.Clear();
        var moved = await db.CustomerInstruments.SingleAsync(item => item.Id == opening);
        // An opening fact never changes.
        moved.OpeningStatus = (int)CustomerInstrumentStatus.InPortfolio;
        moved.Status = (int)CustomerInstrumentStatus.OpeningReversed;
        moved.Version = 2;
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }

    private static async Task<IReadOnlyList<PartyLedgerEntry>> EntriesAsync(Run run, Guid party, Guid account)
    {
        await using var db = run.Context(Company);
        var company = new CompanyContext();
        company.Set(Company);
        var result = await new PartyLedgerService(db, company, new User("reader", Company), new AllowAll()).ReadAuthorizedAsync(
            new FinanceContext(Company, "reader", "ledger", null),
            new PartyLedgerRequest(party, account, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)), CancellationToken.None);
        Assert.Equal(PartyLedgerOutcome.Found, result.Outcome);
        return [.. result.Ledger!.Currencies.SelectMany(currency => currency.Entries)];
    }

    /// <summary>An opening instrument as the opening batch records it: its opening status, date and first movement.</summary>
    private static async Task<Guid> SeedOpeningAsync(Run run, CustomerInstrumentStatus status)
    {
        await using var db = run.Context(Company);
        var atBank = status == CustomerInstrumentStatus.AtBankForCollection;
        var endorsed = status == CustomerInstrumentStatus.Endorsed;
        var now = DateTimeOffset.UtcNow;
        var row = new CustomerInstrumentRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, Version = 1, Kind = (int)CustomerInstrumentKind.Cheque, Status = (int)status,
            PartyId = Party, CompanyAccountId = Account, SerialNumber = $"SENTETIK-ACILIS-{Guid.NewGuid():N}", Drawer = "SENTETIK Keşideci",
            BankName = "SENTETIK Banka", DueOn = new DateOnly(2026, 10, 15), ReceivedOn = new DateOnly(2026, 8, 15),
            CurrencyId = Currency, AmountText = "1000.00", ProfileId = Profile.ToString(), ProfileVersion = "1",
            TreasuryAccountId = atBank ? Bank : null, StatusChangedOn = OpeningDay,
            EndorseePartyId = endorsed ? SupplierParty : null, EndorseeCompanyAccountId = endorsed ? SupplierAccount : null,
            OpeningOn = OpeningDay, OpeningStatus = (int)status,
            ReceivedBy = "SENTETIK-onaylayan", ReceivedAtUtc = now, UpdatedBy = "SENTETIK-onaylayan", UpdatedAtUtc = now,
        };
        db.CustomerInstruments.Add(row);
        db.CustomerInstrumentMovements.Add(new CustomerInstrumentMovementRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, InstrumentId = row.Id, Version = 1, FromStatus = null, ToStatus = (int)status,
            OccurredOn = OpeningDay, TreasuryAccountId = row.TreasuryAccountId, Note = "SENTETIK açılış",
            RecordedBy = "SENTETIK-onaylayan", RecordedAtUtc = now, CorrelationId = "SENTETIK-acilis",
        });
        await db.SaveChangesAsync();
        return row.Id;
    }

    private static async Task SeedBankAsync(Run run)
    {
        await using var db = run.Context(Company);
        db.BankAccounts.Add(new BankAccountRow { Id = Bank, CompanyId = Company, CurrencyId = Currency,
            DisplayName = "SENTETIK çek bankası", Status = 2, Version = 2 });
        await db.SaveChangesAsync();
    }
}
