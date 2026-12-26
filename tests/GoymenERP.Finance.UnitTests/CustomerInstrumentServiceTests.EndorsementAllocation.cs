using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// P2-f1c (SINAN-CEVAP 7568133617 items 1 and 2) through the real portfolio, endorsement allocation, party ledger and
/// Sales risk port, in memory: the endorsement is distributed to the customer's invoice items like a receipt and closes
/// them, each amount is counted once by the risk port, the dishonour reverses every active allocation in its own save,
/// and the overdue endorsed instruments are listed and settled in bulk with per-item outcomes. SENTETIK / NOT_ENV; the SQL
/// evidence is <c>FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests</c>.
/// </summary>
public sealed partial class CustomerInstrumentServiceTests
{
    private static readonly DateOnly AllocatedOn = new(2026, 9, 28);

    [Fact]
    public async Task An_endorsement_is_allocated_to_the_customer_invoices_and_its_dishonour_reverses_every_allocation_once()
    {
        await using var run = new Run();
        var item = await SeedItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, Account, Currency, "1000.00");
        var instrument = await EndorsedAsync(run, Receive());

        var first = Allocate(instrument.Id, item, "1", "600.00");
        await using (var allocator = run.EndorsementAllocations("allocator"))
        {
            var created = await allocator.Service.CreateAsync(allocator.Context, Key("allocate-1"), first, CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, "600.00", FinanceAllocationStatus.Active, "1"),
                (created.Outcome, created.Resource!.Amount.Money!.Amount, created.Resource.Status, created.Resource.Version));
            var replay = await allocator.Service.CreateAsync(allocator.Context, Key("allocate-1"), first, CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, true, created.OriginalCorrelationId),
                (replay.Outcome, replay.IsReplay, replay.OriginalCorrelationId));
            // The item moved to version 2: the same request under a fresh key is a recorded stale refusal.
            var staleRequest = first with { AllocationId = Guid.NewGuid() };
            var stale = await allocator.Service.CreateAsync(allocator.Context, Key("allocate-stale"), staleRequest,
                CancellationToken.None);
            Assert.Equal((CommandOutcome.VersionConflict, "version_conflict"), (stale.Outcome, stale.Issues.Single().Code));
            var staleReplay = await allocator.Service.CreateAsync(allocator.Context, Key("allocate-stale"), staleRequest,
                CancellationToken.None);
            Assert.Equal((CommandOutcome.VersionConflict, true), (staleReplay.Outcome, staleReplay.IsReplay));
            var otherActor = await run.EndorsementAllocations("other").UseAsync(scope =>
                scope.Service.CreateAsync(scope.Context, Key("allocate-1"), first, CancellationToken.None));
            Assert.Equal(CommandOutcome.IdempotencyConflict, otherActor.Outcome);
            var beyond = await allocator.Service.CreateAsync(allocator.Context, Key("allocate-beyond"),
                Allocate(instrument.Id, item, "2", "500.00"), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, "finance_allocation_exceeds_source"),
                (beyond.Outcome, beyond.Issues.Single().Code));
            var rest = await allocator.Service.CreateAsync(allocator.Context, Key("allocate-2"),
                Allocate(instrument.Id, item, "2", "400.00"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, rest.Outcome);
        }

        await using (var db = run.Context(Company))
        {
            var closed = await db.OpenItems.SingleAsync(row => row.Id == item);
            Assert.Equal((FinanceOpenItemStatuses.Closed, "0.00", 3L), (closed.Status, closed.OutstandingAmountText, closed.Version));
            var state = await db.CustomerInstrumentAllocationStates.SingleAsync();
            Assert.Equal(("1000.00", "0.00", 2L), (state.OriginalAmountText, state.UnallocatedAmountText, state.Version));
            // No money event, no receipt source: the endorsement stays the customer's one credit.
            Assert.Empty(await db.MoneyEvents.ToListAsync());
            Assert.Empty(await db.ReceiptDrafts.ToListAsync());
            Assert.Equal(2, await db.Set<AuditEvent>().CountAsync(audit =>
                audit.EventType == "finance.customer-instrument.allocation.created.v1"));
        }

        // Each amount is counted once: the invoice is closed by the allocation and nothing of the endorsement is left as
        // unallocated credit; the ledger is unchanged by the allocation (zero, as after the endorsement).
        var risk = await RiskAsync(run);
        Assert.Empty(risk.OpenReceivables.Amounts);
        // A fully allocated source still answers its currency, at zero (as a fully allocated receipt does).
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 0m)], risk.BalanceDeductions!.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], risk.DocumentaryRisk!.Amounts);
        Assert.Empty(risk.DocumentaryRiskCovering!.Amounts);
        Assert.Equal(PartyLedgerBalanceSide.Zero, (await LedgerAsync(run, Party, Account)).ClosingBalance.Side);
        await using (var reader = run.EndorsementAllocations("reader"))
        {
            var page = (await reader.Service.ListAuthorizedAsync(reader.Context, instrument.Id, CancellationToken.None)).Resource!;
            Assert.Equal(("1000.00", "0.00", 2), (page.OriginalAmount.Money!.Amount, page.UnallocatedAmount.Money!.Amount, page.Items.Count));
        }

        // The endorsed cheque came back unpaid: the dishonour re-opens the receivable AND reverses both allocations.
        var dishonour = new CustomerInstrumentStatusChangeRequest(instrument.Id, "2", CustomerInstrumentTransition.Dishonour,
            new DateOnly(2026, 10, 20), null, "SENTETIK karşılıksız");
        await using (var clerk = run.Instruments("clerk", Company))
        {
            var bounced = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("bounce"), dishonour, CancellationToken.None);
            Assert.Equal(CustomerInstrumentStatus.Bounced, bounced.Resource!.Status);
            Assert.True((await clerk.Service.ChangeStatusAsync(clerk.Context, Key("bounce"), dishonour,
                CancellationToken.None)).IsReplay);
        }

        await using (var db = run.Context(Company))
        {
            var allocations = await db.CustomerInstrumentAllocations.ToListAsync();
            Assert.Equal(2, allocations.Count);
            Assert.All(allocations, allocation => Assert.Equal(
                (FinanceAllocationStatuses.Released, 2L, (int?)CustomerInstrumentAllocationReleaseKind.Dishonour,
                    (DateOnly?)new DateOnly(2026, 10, 20), CustomerInstrumentService.DishonourReleaseReason),
                (allocation.Status, allocation.Version, allocation.ReleaseKind, allocation.ReleaseEconomicDate,
                    allocation.ReleaseReason)));
            var reopened = await db.OpenItems.SingleAsync(row => row.Id == item);
            Assert.Equal((FinanceOpenItemStatuses.Open, "1000.00", 5L),
                (reopened.Status, reopened.OutstandingAmountText, reopened.Version));
            var state = await db.CustomerInstrumentAllocationStates.SingleAsync();
            Assert.Equal(("1000.00", 3L), (state.UnallocatedAmountText, state.Version));
            Assert.Equal(2, await db.Set<AuditEvent>().CountAsync(audit =>
                audit.EventType == "finance.customer-instrument.allocation.released.v1"));
        }

        // Once each: the re-opened invoice is open, covered by the bounced cheque, and no credit is left.
        risk = await RiskAsync(run);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], risk.OpenReceivables.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], risk.DocumentaryRiskCovering!.Amounts);
        Assert.Empty(risk.BalanceDeductions!.Amounts);
        await using (var allocator = run.EndorsementAllocations("allocator"))
        {
            var afterBounce = await allocator.Service.CreateAsync(allocator.Context, Key("allocate-bounced"),
                Allocate(instrument.Id, item, "5", "100.00") with { ExpectedInstrumentVersion = "3" }, CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, "finance_allocation_source_not_endorsed"),
                (afterBounce.Outcome, afterBounce.Issues.Single().Code));
            var page = (await allocator.Service.ListAuthorizedAsync(allocator.Context, instrument.Id, CancellationToken.None)).Resource!;
            Assert.Equal("0", page.UnallocatedAmount.Money!.Amount);
        }
    }

    [Fact]
    public async Task An_endorsement_allocation_is_refused_for_every_unmet_rule_and_a_missing_instrument_is_terminal()
    {
        await using var run = new Run();
        var item = await SeedItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, Account, Currency, "1000.00");
        var otherAccountItem = await SeedItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, CustomerOnlyAccount, Currency, "1000.00");
        var foreignCurrencyItem = await SeedItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, Account, Guid.NewGuid(), "1000.00");
        var payable = await SeedItemAsync(run, FinanceOpenItemDirectionCodes.Payable,
            FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment, Account, Currency, "1000.00");
        var inPortfolio = await run.ReceiveAsync(Receive() with { SerialNumber = "SENTETIK-CEK-0010" });
        var instrument = await EndorsedAsync(run, Receive());
        await using (var allocator = run.EndorsementAllocations("allocator"))
        {
            async Task<string> Code(string key, CreateCustomerInstrumentAllocationRequest request)
            {
                var answer = await allocator.Service.CreateAsync(allocator.Context, Key(key), request, CancellationToken.None);
                Assert.NotEqual(CommandOutcome.Succeeded, answer.Outcome);
                return answer.Issues.Single().Code;
            }

            Assert.Equal("finance_allocation_source_not_endorsed",
                await Code("portfolio", Allocate(inPortfolio.Id, item, "1", "100.00") with { ExpectedInstrumentVersion = "1" }));
            Assert.Equal("finance_allocation_reference_invalid", await Code("other-account",
                Allocate(instrument.Id, otherAccountItem, "1", "100.00")));
            // P2-f1d: a cross-currency pair is allocated like an FX-D receipt; without a composed rate source its TRY side
            // cannot be known, so it is refused (the two-foreign and rate cases: CustomerInstrumentServiceTests.EndorsementFx).
            Assert.Equal(FinanceCrossCurrencyAllocation.RateUnavailableCode, await Code("currency",
                Allocate(instrument.Id, foreignCurrencyItem, "1", "100.00")));
            Assert.Equal("finance_allocation_direction_mismatch", await Code("payable",
                Allocate(instrument.Id, payable, "1", "100.00")));
            Assert.Equal("finance_allocation_economic_date_invalid", await Code("before-endorsement",
                Allocate(instrument.Id, item, "1", "100.00") with { EconomicDate = new DateOnly(2026, 9, 25) }));
            Assert.Equal("finance_allocation_amount_invalid", await Code("scale",
                Allocate(instrument.Id, item, "1", "100.001")));
            Assert.Equal("version_conflict", await Code("stale-instrument",
                Allocate(instrument.Id, item, "1", "100.00") with { ExpectedInstrumentVersion = "1" }));
            var absent = Allocate(Guid.NewGuid(), item, "1", "100.00");
            Assert.Equal("finance_allocation_reference_not_found", await Code("missing", absent));
            var replay = await allocator.Service.CreateAsync(allocator.Context, Key("missing"), absent, CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, true), (replay.Outcome, replay.IsReplay));
        }

        var denied = await run.EndorsementAllocations("allocator", permissions: new DenyAll()).UseAsync(scope =>
            scope.Service.CreateAsync(scope.Context, Key("denied"), Allocate(instrument.Id, item, "1", "100.00"),
                CancellationToken.None));
        Assert.Equal(CommandOutcome.Denied, denied.Outcome);
        var unavailable = await run.EndorsementAllocations("allocator", permissions: new UnavailableAll()).UseAsync(scope =>
            scope.Service.CreateAsync(scope.Context, Key("unavailable"), Allocate(instrument.Id, item, "1", "100.00"),
                CancellationToken.None));
        Assert.Equal(CommandOutcome.Unavailable, unavailable.Outcome);
        var foreign = await run.EndorsementAllocations("allocator", OtherCompany).UseAsync(scope =>
            scope.Service.CreateAsync(scope.Context, Key("foreign"), Allocate(instrument.Id, item, "1", "100.00"),
                CancellationToken.None));
        Assert.Equal((CommandOutcome.ValidationFailed, "finance_allocation_reference_not_found"),
            (foreign.Outcome, foreign.Issues.Single().Code));
        var foreignRead = await run.EndorsementAllocations("reader", OtherCompany).UseAsync(scope =>
            scope.Service.ListAuthorizedAsync(scope.Context, instrument.Id, CancellationToken.None));
        Assert.Equal(ReadOutcome.NotFound, foreignRead.Outcome);

        await using var db = run.Context(Company);
        Assert.Empty(await db.CustomerInstrumentAllocations.ToListAsync());
        Assert.Empty(await db.CustomerInstrumentAllocationStates.ToListAsync());
        Assert.All(await db.OpenItems.ToListAsync(), row => Assert.Equal((1L, "1000.00"), (row.Version, row.OutstandingAmountText)));
    }

    [Fact]
    public async Task An_endorsement_allocation_is_released_explicitly_survives_the_settlement_and_blocks_an_earlier_dishonour()
    {
        await using var run = new Run();
        var item = await SeedItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, Account, Currency, "1000.00");
        var instrument = await EndorsedAsync(run, Receive());
        Guid allocationId;
        await using (var allocator = run.EndorsementAllocations("allocator"))
        {
            var created = await allocator.Service.CreateAsync(allocator.Context, Key("allocate"),
                Allocate(instrument.Id, item, "1", "300.00"), CancellationToken.None);
            allocationId = created.Resource!.Id;
            var release = new ReleaseCustomerInstrumentAllocationRequest(allocationId, "1", "2", "SENTETIK yanlış fatura",
                new DateOnly(2026, 9, 29));
            var released = await allocator.Service.ReleaseAsync(allocator.Context, Key("release"), release, CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, FinanceAllocationStatus.Released, CustomerInstrumentAllocationReleaseKind.Command),
                (released.Outcome, released.Resource!.Status, released.Resource.ReleaseKind));
            Assert.True((await allocator.Service.ReleaseAsync(allocator.Context, Key("release"), release,
                CancellationToken.None)).IsReplay);
            var twice = await allocator.Service.ReleaseAsync(allocator.Context, Key("release-twice"),
                release with { ExpectedAllocationVersion = "2", ExpectedOpenItemVersion = "3" }, CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, "finance_allocation_state_invalid"),
                (twice.Outcome, twice.Issues.Single().Code));
            var again = await allocator.Service.CreateAsync(allocator.Context, Key("allocate-again"),
                Allocate(instrument.Id, item, "3", "1000.00") with { EconomicDate = new DateOnly(2026, 10, 18) },
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, again.Outcome);
        }

        // Settled (paid to the endorsee): the allocation stays; the endorsement is still the customer's credit.
        await using (var clerk = run.Instruments("clerk", Company))
        {
            var early = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("bounce-early"),
                new CustomerInstrumentStatusChangeRequest(instrument.Id, "2", CustomerInstrumentTransition.Dishonour,
                    new DateOnly(2026, 10, 17), null, null), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, CustomerInstrumentRules.DateBeforeAllocation),
                (early.Outcome, early.Issues.Single().Code));
            var settled = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("settle"),
                new CustomerInstrumentStatusChangeRequest(instrument.Id, "2", CustomerInstrumentTransition.SettleEndorsement,
                    new DateOnly(2026, 10, 18), null, null, Evidence("SENTETIK-EKSTRE-1")), CancellationToken.None);
            Assert.Equal(CustomerInstrumentStatus.EndorsementSettled, settled.Resource!.Status);
        }

        await using (var db = run.Context(Company))
        {
            Assert.Equal(1, await db.CustomerInstrumentAllocations.CountAsync(row => row.Status == FinanceAllocationStatuses.Active));
            Assert.Equal((FinanceOpenItemStatuses.Closed, 4L), await db.OpenItems.Where(row => row.Id == item)
                .Select(row => ValueTuple.Create(row.Status, row.Version)).SingleAsync());
            // The refused dishonour wrote nothing (no state step, no audit of a release).
            Assert.Equal(3L, (await db.CustomerInstrumentAllocationStates.SingleAsync()).Version);
            Assert.Equal(0, await db.Set<AuditEvent>().CountAsync(audit => audit.EventType == "finance.customer-instrument.status-changed.v1"
                && audit.Operation == nameof(CustomerInstrumentTransition.Dishonour)));
        }

        var risk = await RiskAsync(run);
        Assert.Empty(risk.OpenReceivables.Amounts);
        // A fully allocated source still answers its currency, at zero (as a fully allocated receipt does).
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 0m)], risk.BalanceDeductions!.Amounts);
        Assert.Empty(risk.DocumentaryRisk!.Amounts);
    }

    [Fact]
    public async Task The_endorsee_side_closed_supplier_debt_is_read_by_the_named_account_and_is_not_changed_by_a_customer_allocation()
    {
        await using var run = new Run();
        var item = await SeedItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, Account, Currency, "1000.00");
        // The endorsee is a dual-role account with an open supplier invoice of 1500; a second account of the same party
        // carries one of 700 that the endorsement does not name.
        await SeedItemAsync(run, FinanceOpenItemDirectionCodes.Payable,
            FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment, SupplierAccount, Currency, "1500.00",
            SupplierParty);
        await SeedItemAsync(run, FinanceOpenItemDirectionCodes.Payable,
            FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment, CustomerOnlyAccount, Currency, "700.00",
            SupplierParty);
        var instrument = await EndorsedAsync(run, Receive());

        async Task<IReadOnlyList<SalesPartyRiskAmountV1>> DeductionsAsync(Guid account)
        {
            await using var db = run.Context(Company);
            var company = new CompanyContext();
            company.Set(Company);
            return (await new FinanceSalesPartyRiskReadPortV1(db, company).ReadPartyRiskAsync(SupplierParty, account))
                .BalanceDeductions!.Amounts;
        }

        // 1500 - 1000 closed by the endorsement = 500 still open on the named account; the other account keeps its 700.
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 500m)], await DeductionsAsync(SupplierAccount));
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 700m)], await DeductionsAsync(CustomerOnlyAccount));
        await using (var allocator = run.EndorsementAllocations("allocator"))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await allocator.Service.CreateAsync(allocator.Context, Key("allocate"),
                Allocate(instrument.Id, item, "1", "600.00"), CancellationToken.None)).Outcome);
        }

        // The customer-side allocation never touches the endorsee's supplier invoices: nothing is deducted twice there.
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 500m)], await DeductionsAsync(SupplierAccount));
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 700m)], await DeductionsAsync(CustomerOnlyAccount));
        // And on the customer side only the unallocated 400 is still credit, the invoice keeps 400 open.
        var customer = await RiskAsync(run);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 400m)], customer.OpenReceivables.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 400m)], customer.BalanceDeductions!.Amounts);
    }

    [Fact]
    public async Task Overdue_endorsed_instruments_are_listed_and_settled_in_bulk_each_as_its_own_command_with_its_own_outcome()
    {
        await using var run = new Run();
        var first = await EndorsedAsync(run, Receive() with { SerialNumber = "SENTETIK-CEK-0101" });
        var stale = await EndorsedAsync(run, Receive() with { SerialNumber = "SENTETIK-CEK-0102", DueOn = new DateOnly(2026, 10, 10) });
        var notDue = await EndorsedAsync(run, Receive() with { SerialNumber = "SENTETIK-CEK-0103", DueOn = new DateOnly(2026, 11, 30) });
        var inPortfolio = await run.ReceiveAsync(Receive() with { SerialNumber = "SENTETIK-CEK-0104", DueOn = new DateOnly(2026, 10, 1) });

        await using (var reader = run.Instruments("reader", Company))
        {
            var overdue = (await reader.Service.OverdueEndorsementsAuthorizedAsync(reader.Context,
                new CustomerInstrumentOverdueEndorsementRequest(new DateOnly(2026, 10, 20), null, null), CancellationToken.None)).Resource!;
            // Oldest due first; not the one due later, not the one never endorsed.
            Assert.Equal([stale.Id, first.Id], overdue.Items.Select(row => row.Id));
            Assert.False(overdue.WindowFull);
            var byEndorsee = (await reader.Service.OverdueEndorsementsAuthorizedAsync(reader.Context,
                new CustomerInstrumentOverdueEndorsementRequest(new DateOnly(2026, 10, 20), SupplierParty, Guid.NewGuid()),
                CancellationToken.None)).Resource!;
            Assert.Empty(byEndorsee.Items);
            var half = await reader.Service.OverdueEndorsementsAuthorizedAsync(reader.Context,
                new CustomerInstrumentOverdueEndorsementRequest(new DateOnly(2026, 10, 20), SupplierParty, null),
                CancellationToken.None);
            Assert.Equal(ReadOutcome.NotFound, half.Outcome);
        }

        var redacted = await run.Instruments("reader", Company, new DenyAmount()).UseAsync(scope =>
            scope.Service.OverdueEndorsementsAuthorizedAsync(scope.Context,
                new CustomerInstrumentOverdueEndorsementRequest(new DateOnly(2026, 10, 20), null, null), CancellationToken.None));
        Assert.All(redacted.Resource!.Items, row => Assert.Null(row.Amount.Money));

        var bulk = new CustomerInstrumentBulkSettleRequest(new DateOnly(2026, 10, 20),
            [new(first.Id, "2", Evidence("SENTETIK-B-1")), new(stale.Id, "1", Evidence("SENTETIK-B-2")),
                new(notDue.Id, "2", Evidence("SENTETIK-B-3")), new(inPortfolio.Id, "1", Evidence("SENTETIK-B-4"))], "SENTETIK ödendi");
        CustomerInstrumentBulkSettleResult settled;
        await using (var clerk = run.Instruments("clerk", Company))
        {
            settled = await clerk.Service.SettleEndorsementsAsync(clerk.Context, Key("bulk"), bulk, CancellationToken.None);
        }

        Assert.Equal(CommandOutcome.Succeeded, settled.Outcome);
        Assert.Equal([first.Id, stale.Id, notDue.Id, inPortfolio.Id], settled.Items.Select(item => item.InstrumentId));
        Assert.Equal([CommandOutcome.Succeeded, CommandOutcome.VersionConflict, CommandOutcome.ValidationFailed,
            CommandOutcome.ValidationFailed], settled.Items.Select(item => item.Outcome));
        Assert.Equal(CustomerInstrumentStatus.EndorsementSettled, settled.Items[0].Resource!.Status);
        Assert.Equal(CustomerInstrumentRules.EndorsementNotDue, settled.Items[2].Issues.Single().Code);
        Assert.Equal(CustomerInstrumentRules.TransitionNotAllowed, settled.Items[3].Issues.Single().Code);
        Assert.False(settled.IsReplay);

        // The same request replays each item it recorded (the settlement, the terminal stale refusal); the unrecorded rule
        // refusals are measured again. A different payload under the same key conflicts per item.
        await using (var clerk = run.Instruments("clerk", Company))
        {
            var replay = await clerk.Service.SettleEndorsementsAsync(clerk.Context, Key("bulk"), bulk, CancellationToken.None);
            Assert.Equal([true, true, false, false], replay.Items.Select(item => item.IsReplay));
            Assert.Equal(settled.Items[0].OriginalCorrelationId, replay.Items[0].OriginalCorrelationId);
            // #1292 review B P3-1 (ADR-011): the same key with another date or another list is a request-level conflict; no
            // item is attempted (the stale item is not settled under the old key).
            var conflict = await clerk.Service.SettleEndorsementsAsync(clerk.Context, Key("bulk"),
                bulk with { OccurredOn = new DateOnly(2026, 10, 21) }, CancellationToken.None);
            Assert.Equal((CommandOutcome.IdempotencyConflict, 0), (conflict.Outcome, conflict.Items.Count));
            var otherList = await clerk.Service.SettleEndorsementsAsync(clerk.Context, Key("bulk"),
                bulk with { Items = [new(stale.Id, "2")] }, CancellationToken.None);
            Assert.Equal((CommandOutcome.IdempotencyConflict, 0), (otherList.Outcome, otherList.Items.Count));
            var otherActor = await run.Instruments("other", Company).UseAsync(scope =>
                scope.Service.SettleEndorsementsAsync(scope.Context, Key("bulk"), bulk, CancellationToken.None));
            Assert.Equal(CommandOutcome.IdempotencyConflict, otherActor.Outcome);

            var empty = await clerk.Service.SettleEndorsementsAsync(clerk.Context, Key("bulk-empty"),
                bulk with { Items = [] }, CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, CustomerInstrumentRules.SettlementItemsInvalid, 0),
                (empty.Outcome, empty.Issues.Single().Code, empty.Items.Count));
            var duplicate = await clerk.Service.SettleEndorsementsAsync(clerk.Context, Key("bulk-duplicate"),
                bulk with { Items = [new(stale.Id, "2"), new(stale.Id, "2")] }, CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, 0), (duplicate.Outcome, duplicate.Items.Count));
            var tooMany = await clerk.Service.SettleEndorsementsAsync(clerk.Context, Key("bulk-many"),
                bulk with { Items = [.. Enumerable.Range(0, CustomerInstrumentRules.BulkSettleMaximumItems + 1)
                    .Select(_ => new CustomerInstrumentSettlementItem(Guid.NewGuid(), "1"))] }, CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, tooMany.Outcome);
            var retried = await clerk.Service.SettleEndorsementsAsync(clerk.Context, Key("bulk-2"),
                bulk with { Items = [new(stale.Id, "2", Evidence("SENTETIK-B-5"))] }, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, retried.Items.Single().Outcome);
        }

        var denied = await run.Instruments("clerk", Company, new DenyAll()).UseAsync(scope =>
            scope.Service.SettleEndorsementsAsync(scope.Context, Key("bulk-denied"), bulk, CancellationToken.None));
        Assert.Equal((CommandOutcome.Denied, 0), (denied.Outcome, denied.Items.Count));

        await using (var reader = run.Instruments("reader", Company))
        {
            var after = (await reader.Service.OverdueEndorsementsAuthorizedAsync(reader.Context,
                new CustomerInstrumentOverdueEndorsementRequest(new DateOnly(2026, 12, 31), null, null), CancellationToken.None)).Resource!;
            Assert.Equal([notDue.Id], after.Items.Select(row => row.Id));
        }

        await using var db = run.Context(Company);
        // One request record per bulk key (the refused shapes record none); the items under their own command name.
        Assert.Equal(2, await db.CustomerInstrumentBulkSettlements.CountAsync());
        Assert.Equal(0, await db.Commands.CountAsync(row => row.CommandName == CustomerInstrumentService.StatusChangeCommand
            && row.IdempotencyKeyHash.Length > 0 && row.ResultJson.Contains("EndorsementSettled")));
        Assert.Equal(2, await db.Commands.CountAsync(row => row.CommandName == CustomerInstrumentService.BulkSettleItemCommand
            && row.ResultJson.Contains("EndorsementSettled")));
        // Each settlement is its own command record and its own audit event; no party fact, no money event.
        Assert.Equal(2, await db.CustomerInstruments.CountAsync(row => row.Status == (int)CustomerInstrumentStatus.EndorsementSettled));
        Assert.Equal(2, await db.Set<AuditEvent>().CountAsync(audit => audit.EventType == "finance.customer-instrument.status-changed.v1"
            && audit.Operation == nameof(CustomerInstrumentTransition.SettleEndorsement)));
        Assert.Empty(await db.MoneyEvents.ToListAsync());
    }

    [Fact]
    public async Task Without_the_amount_grant_no_endorsement_allocation_answer_carries_an_amount()
    {
        await using var run = new Run();
        var item = await SeedItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, Account, Currency, "1000.00");
        var instrument = await EndorsedAsync(run, Receive());
        var request = Allocate(instrument.Id, item, "1", "600.00");
        var created = await run.EndorsementAllocations("allocator", permissions: new DenyAmount()).UseAsync(scope =>
            scope.Service.CreateAsync(scope.Context, Key("blind-allocate"), request, CancellationToken.None));
        Assert.Equal((CommandOutcome.Succeeded, AmountDisclosure.Redacted), (created.Outcome, created.Resource!.Amount.Disclosure));
        Assert.Null(created.Resource.Amount.Money);
        // The replay is disclosed afresh: with the grant it shows the stored amount, without it nothing.
        var replay = await run.EndorsementAllocations("allocator").UseAsync(scope =>
            scope.Service.CreateAsync(scope.Context, Key("blind-allocate"), request, CancellationToken.None));
        Assert.Equal((true, "600.00"), (replay.IsReplay, replay.Resource!.Amount.Money!.Amount));
        var page = (await run.EndorsementAllocations("reader", permissions: new DenyAmount()).UseAsync(scope =>
            scope.Service.ListAuthorizedAsync(scope.Context, instrument.Id, CancellationToken.None))).Resource!;
        Assert.All(new[] { page.OriginalAmount, page.UnallocatedAmount }.Concat(page.Items.Select(row => row.Amount)),
            view => Assert.Equal((AmountDisclosure.Redacted, (MoneyText?)null), (view.Disclosure, view.Money)));
        var release = await run.EndorsementAllocations("allocator", permissions: new DenyAmount()).UseAsync(scope =>
            scope.Service.ReleaseAsync(scope.Context, Key("blind-release"), new ReleaseCustomerInstrumentAllocationRequest(
                created.Resource.Id, "1", "2", "SENTETIK", new DateOnly(2026, 9, 29)), CancellationToken.None));
        Assert.Equal((CommandOutcome.Succeeded, (MoneyText?)null), (release.Outcome, release.Resource!.Amount.Money));
    }

    [Fact]
    public async Task An_endorsement_allocation_id_used_by_a_receipt_allocation_is_refused()
    {
        await using var run = new Run();
        var item = await SeedItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, Account, Currency, "1000.00");
        var instrument = await EndorsedAsync(run, Receive());
        var taken = Guid.NewGuid();
        await using (var db = run.Context(Company))
        {
            db.Allocations.Add(new FinanceAllocationRow
            {
                Id = taken, CompanyId = Company, SourceId = Guid.NewGuid(), OpenItemId = Guid.NewGuid(), CurrencyId = Currency,
                AmountText = "1", Reason = "SENTETIK", Status = FinanceAllocationStatuses.Active, Version = 1,
                CreatedBy = "SENTETIK", CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var refused = await run.EndorsementAllocations("allocator").UseAsync(scope => scope.Service.CreateAsync(scope.Context,
            Key("taken"), Allocate(instrument.Id, item, "1", "100.00") with { AllocationId = taken }, CancellationToken.None));
        Assert.Equal((CommandOutcome.ValidationFailed, "allocationId", CustomerInstrumentAllocationService.IdInUseCode),
            (refused.Outcome, refused.Issues.Single().Field, refused.Issues.Single().Code));
        await using var check = run.Context(Company);
        Assert.Empty(await check.CustomerInstrumentAllocations.ToListAsync());
    }

    [Fact]
    public async Task An_endorsement_without_its_date_names_the_date_field()
    {
        await using var run = new Run();
        var instrument = await run.ReceiveAsync(Receive());
        var refused = await run.Instruments("clerk", Company).UseAsync(scope => scope.Service.EndorseAsync(scope.Context,
            Key("no-date"), Endorse(instrument.Id, "1") with { EndorsedOn = default }, CancellationToken.None));
        var issue = refused.Issues.Single();
        Assert.Equal((CommandOutcome.ValidationFailed, "endorsedOn", CustomerInstrumentRules.EndorsedOnRequired),
            (refused.Outcome, issue.Field, issue.Code));
    }

    private static CreateCustomerInstrumentAllocationRequest Allocate(Guid instrumentId, Guid openItemId,
        string openItemVersion, string amount) =>
        new(Guid.NewGuid(), instrumentId, "2", openItemId, openItemVersion, amount, "SENTETIK ciro dağıtımı", AllocatedOn);

    private static async Task<CustomerInstrumentView> EndorsedAsync(Run run, CustomerInstrumentReceiveRequest receive)
    {
        var instrument = await run.ReceiveAsync(receive);
        await using var clerk = run.Instruments("clerk", Company);
        var endorsed = await clerk.Service.EndorseAsync(clerk.Context, Key($"endorse-{instrument.Id:N}"),
            Endorse(instrument.Id, "1"), CancellationToken.None);
        Assert.Equal(CommandOutcome.Succeeded, endorsed.Outcome);
        return endorsed.Resource!;
    }

    private static async Task<Guid> SeedItemAsync(Run run, int direction, string sourceKind, Guid account, Guid currency,
        string amount, Guid? party = null, string? exchangeRate = null)
    {
        await using var context = run.Context(Company);
        var row = new FinanceOpenItemRow
        {
            Direction = direction, Id = Guid.NewGuid(), CompanyId = Company, SourceKind = sourceKind,
            SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(), SourceVersion = "1",
            SourceBatchId = Guid.NewGuid(), SourceBatchVersion = "synthetic-v1", SourceBatchChecksum = new string('f', 64),
            PartyId = party ?? Party, CompanyAccountId = account, CurrencyId = currency,
            OriginalAmountText = amount, OutstandingAmountText = amount, Status = FinanceOpenItemStatuses.Open, Version = 1,
            CreatedBy = "synthetic", CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedBy = "synthetic", UpdatedAtUtc = DateTimeOffset.UtcNow,
            // P2-f1d: a foreign item's own invoice rate (the base of its realized exchange difference), SENTETIK.
            ExchangeRateText = exchangeRate,
            FunctionalAmountText = exchangeRate is null ? null
                : (decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)
                    * decimal.Parse(exchangeRate, System.Globalization.CultureInfo.InvariantCulture))
                    .ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
        };
        context.OpenItems.Add(row);
        await context.SaveChangesAsync();
        return row.Id;
    }
}
