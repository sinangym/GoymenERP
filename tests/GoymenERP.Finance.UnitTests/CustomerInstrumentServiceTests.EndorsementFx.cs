using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// P2-f1d (SINAN-CEVAP 7578572430 items 1 and 2) through the real portfolio, endorsement allocation, completion, balance
/// transfer and Sales risk port, in memory:
/// <list type="bullet">
/// <item>a cross-currency endorsement is allocated like a cross-currency receipt (FX-D) at the ENDORSEMENT day's TCMB forex
/// selling rate; the rounding remainder is an exchange difference (FNS-D172); a missing settlement rate leaves a pending fact
/// the completion command completes (FNS-D170); a missing conversion rate refuses (the TRY side cannot be known);</item>
/// <item>the dishonour and an explicit release reverse the allocation's exchange-difference facts in their own save;</item>
/// <item>a balance transfer moves the UNALLOCATED endorsement credit to the new account (once, never on both), the
/// instrument and its documentary risk stay; the beneficiary allocates it and a dishonour takes it back from everyone.</item>
/// </list>
/// SENTETIK / NOT_ENV; the SQL evidence is <c>FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests</c>.
/// </summary>
public sealed partial class CustomerInstrumentServiceTests
{
    /// <summary>The endorsement day of <see cref="EndorsedAsync"/> (P2-f1a's <c>Endorse</c>): the FX-D rate day.</summary>
    private static readonly DateOnly EndorsementDay = new(2026, 9, 26);

    [Fact]
    public async Task A_foreign_endorsement_closes_a_TRY_invoice_at_the_endorsement_day_rate_and_its_remainder_is_an_exchange_difference()
    {
        await using var run = new Run();
        var tryCurrency = Guid.NewGuid();
        var rates = new EndorsementRates(tryCurrency, 30m);
        // 1000 foreign at 30 = 30000.00 TRY; the item's 0.10 remainder is below one hundredth of the currency (0.30).
        var item = await SeedItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, Account, tryCurrency, "30000.10");
        var instrument = await EndorsedAsync(run, Receive());

        var request = Allocate(instrument.Id, item, "1", "1000.00") with { AmountCurrencyId = Currency };
        await using (var allocator = run.EndorsementAllocations("allocator", rates: rates))
        {
            var created = await allocator.Service.CreateAsync(allocator.Context, Key("fx-1"), request, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, created.Outcome);
            var view = created.Resource!;
            Assert.Equal(("1000.00", Currency, tryCurrency, "30000.10", "30", (DateOnly?)EndorsementDay),
                (view.Amount.Money!.Amount, view.CurrencyId, view.ItemCurrencyId, view.ItemAmount!.Money!.Amount,
                    view.ExchangeRate, view.RateDay));
            Assert.True((await allocator.Service.CreateAsync(allocator.Context, Key("fx-1"), request, CancellationToken.None))
                .IsReplay);
        }

        // The rate of the endorsement day was asked, never the allocation's own day.
        Assert.All(rates.Asked, asked => Assert.Equal((EndorsementDay, Currency), asked));
        await using (var db = run.Context(Company))
        {
            var closed = await db.OpenItems.SingleAsync(row => row.Id == item);
            Assert.Equal((FinanceOpenItemStatuses.Closed, "0.00"), (closed.Status, closed.OutstandingAmountText));
            Assert.Equal("0.00", (await db.CustomerInstrumentAllocationStates.SingleAsync()).UnallocatedAmountText);
            var fact = await db.RealizedExchangeDifferences.SingleAsync();
            Assert.Equal((FinanceRealizedExchangeDifferenceSources.EndorsementAllocation, FinanceRealizedExchangeDifferenceStates.Rounding,
                    "30000.10", "30000.00", (int?)FinanceRealizedExchangeDifferenceEffects.Loss, "0.10", EndorsementDay),
                (fact.SourceKind, fact.State, fact.BaseTryText, fact.SettledTryText, fact.Effect, fact.DifferenceText,
                    fact.SettlementDay));
        }

        // The dishonour reverses the allocation AND its exchange-difference fact in its own save.
        await using (var clerk = run.Instruments("clerk", Company))
        {
            var bounced = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("fx-bounce"),
                new CustomerInstrumentStatusChangeRequest(instrument.Id, "2", CustomerInstrumentTransition.Dishonour,
                    new DateOnly(2026, 10, 20), null, "SENTETIK karşılıksız"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, bounced.Outcome);
        }

        await using (var db = run.Context(Company))
        {
            var reopened = await db.OpenItems.SingleAsync(row => row.Id == item);
            Assert.Equal((FinanceOpenItemStatuses.Open, "30000.10"), (reopened.Status, reopened.OutstandingAmountText));
            var facts = await db.RealizedExchangeDifferences.OrderBy(row => row.EventKind).ToListAsync();
            Assert.Equal([FinanceRealizedExchangeDifferenceEvents.Recorded, FinanceRealizedExchangeDifferenceEvents.Reversed],
                facts.Select(row => row.EventKind));
            Assert.Equal((facts[0].Id, "0.10", (DateOnly?)new DateOnly(2026, 10, 20)),
                (facts[1].ReversesId!.Value, facts[1].DifferenceText, facts[1].EconomicDate));
        }
    }

    [Fact]
    public async Task A_TRY_endorsement_closes_a_foreign_invoice_with_its_realized_exchange_difference_and_a_release_reverses_it()
    {
        await using var run = new Run();
        var usd = Guid.NewGuid();
        // The instrument's currency is TRY here: 30 foreign at 30 = 900.00 TRY of the 1000.00 face value.
        var rates = new EndorsementRates(Currency, 30m);
        var item = await SeedItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, Account, usd, "100.00", exchangeRate: "28");
        var instrument = await EndorsedAsync(run, Receive());

        CustomerInstrumentAllocationView view;
        await using (var allocator = run.EndorsementAllocations("allocator", rates: rates))
        {
            // The amount is named in the FOREIGN side's currency; the instrument's own (TRY) is refused, as for a receipt.
            var wrongSide = await allocator.Service.CreateAsync(allocator.Context, Key("fx-wrong-side"),
                Allocate(instrument.Id, item, "1", "900.00") with { AmountCurrencyId = Currency }, CancellationToken.None);
            Assert.Equal(("amountCurrencyId", FinanceCrossCurrencyAllocation.AmountCurrencyCode),
                (wrongSide.Issues.Single().Field, wrongSide.Issues.Single().Code));
            var created = await allocator.Service.CreateAsync(allocator.Context, Key("fx-try"),
                Allocate(instrument.Id, item, "1", "30.00") with { AmountCurrencyId = usd }, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, created.Outcome);
            view = created.Resource!;
            Assert.Equal(("900", usd, "30.00"), (view.Amount.Money!.Amount, view.ItemCurrencyId, view.ItemAmount!.Money!.Amount));
        }

        await using (var db = run.Context(Company))
        {
            Assert.Equal("70.00", (await db.OpenItems.SingleAsync(row => row.Id == item)).OutstandingAmountText);
            Assert.Equal("100.00", (await db.CustomerInstrumentAllocationStates.SingleAsync()).UnallocatedAmountText);
            var fact = await db.RealizedExchangeDifferences.SingleAsync();
            // Receivable: 30 at the invoice rate 28 = 840.00, at the endorsement day's 30 = 900.00 → a 60.00 gain.
            Assert.Equal((FinanceRealizedExchangeDifferenceStates.Calculated, "840.00", "900.00",
                    (int?)FinanceRealizedExchangeDifferenceEffects.Gain, "60.00", EndorsementDay, "30.00"),
                (fact.State, fact.BaseTryText, fact.SettledTryText, fact.Effect, fact.DifferenceText, fact.SettlementDay,
                    fact.AmountText));
        }

        // The Sales risk counts each amount once: the item's foreign remainder and the endorsement's unallocated TRY.
        var risk = await RiskAsync(run);
        Assert.Equal([new SalesPartyRiskAmountV1(usd, 70m)], risk.OpenReceivables.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 100m)], risk.BalanceDeductions!.Amounts);

        await using (var allocator = run.EndorsementAllocations("allocator", rates: rates))
        {
            var released = await allocator.Service.ReleaseAsync(allocator.Context, Key("fx-release"),
                new ReleaseCustomerInstrumentAllocationRequest(view.Id, "1", "2", "SENTETIK yanlış fatura",
                    new DateOnly(2026, 9, 30)), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, released.Outcome);
        }

        await using (var db = run.Context(Company))
        {
            Assert.Equal("100.00", (await db.OpenItems.SingleAsync(row => row.Id == item)).OutstandingAmountText);
            Assert.Equal("1000.00", (await db.CustomerInstrumentAllocationStates.SingleAsync()).UnallocatedAmountText);
            var reversal = await db.RealizedExchangeDifferences.SingleAsync(row =>
                row.EventKind == FinanceRealizedExchangeDifferenceEvents.Reversed);
            Assert.Equal(("60.00", (DateOnly?)new DateOnly(2026, 9, 30)), (reversal.DifferenceText, reversal.EconomicDate));
        }
    }

    [Fact]
    public async Task A_missing_endorsement_day_rate_leaves_a_pending_difference_the_completion_finishes_and_a_cross_pair_is_refused()
    {
        await using var run = new Run();
        var tryCurrency = Guid.NewGuid();
        var rates = new EndorsementRates(tryCurrency, null);
        // A same-currency foreign allocation: the allocation needs no rate, its TL measurement does (FNS-D170).
        var foreignItem = await SeedItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, Account, Currency, "500.00", exchangeRate: "28");
        var tryItem = await SeedItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, Account, tryCurrency, "9000.00");
        var instrument = await EndorsedAsync(run, Receive());

        await using (var allocator = run.EndorsementAllocations("allocator", rates: rates))
        {
            // ASSUMPTION (conservative, as the FX-D receipt): a cross pair without the endorsement day's rate is refused —
            // its TRY side cannot be known — and nothing is written.
            var cross = await allocator.Service.CreateAsync(allocator.Context, Key("fx-no-rate"),
                Allocate(instrument.Id, tryItem, "1", "100.00") with { AmountCurrencyId = Currency }, CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceCrossCurrencyAllocation.RateUnavailableCode),
                (cross.Outcome, cross.Issues.Single().Code));
            var same = await allocator.Service.CreateAsync(allocator.Context, Key("fx-pending"),
                Allocate(instrument.Id, foreignItem, "1", "200.00"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, same.Outcome);
            Assert.Null(same.Resource!.ItemCurrencyId);
        }

        // Two foreign currencies are outside FX-D (FNS-D159) and refused.
        var otherForeign = await SeedItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, Account, Guid.NewGuid(), "100.00");
        await using (var allocator = run.EndorsementAllocations("allocator", rates: new EndorsementRates(tryCurrency, 30m)))
        {
            var twoForeign = await allocator.Service.CreateAsync(allocator.Context, Key("fx-two-foreign"),
                Allocate(instrument.Id, otherForeign, "1", "10.00") with { AmountCurrencyId = Currency }, CancellationToken.None);
            Assert.Equal(FinanceCrossCurrencyAllocation.UnsupportedCode, twoForeign.Issues.Single().Code);
        }

        await using (var db = run.Context(Company))
        {
            var pending = await db.RealizedExchangeDifferences.SingleAsync();
            Assert.Equal((FinanceRealizedExchangeDifferenceSources.EndorsementAllocation,
                    FinanceRealizedExchangeDifferenceStates.RateUnavailable, EndorsementDay),
                (pending.SourceKind, pending.State, pending.SettlementDay));
            Assert.Equal("9000.00", (await db.OpenItems.SingleAsync(row => row.Id == tryItem)).OutstandingAmountText);
        }

        // The rate arrives: the completion command completes the endorsement's pending fact once.
        rates.Rate = 31m;
        await using (var completion = run.Completions("completer", rates))
        {
            var request = new CompleteRealizedExchangeDifferencesRequestV1(EndorsementDay);
            var completed = await completion.Service.CompleteAsync(completion.Context, Key("complete"), request,
                CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, 1, 0), (completed.Outcome, completed.Completed, completed.StillPending));
            var again = await completion.Service.CompleteAsync(completion.Context, Key("complete-again"), request,
                CancellationToken.None);
            Assert.Equal((0, 0), (again.Completed, again.StillPending));
        }

        await using (var db = run.Context(Company))
        {
            var done = await db.RealizedExchangeDifferences.SingleAsync(row =>
                row.EventKind == FinanceRealizedExchangeDifferenceEvents.Completed);
            // 200 at 28 = 5600.00, at 31 = 6200.00 → a 600.00 gain.
            Assert.Equal(("5600.00", "6200.00", "600.00"), (done.BaseTryText, done.SettledTryText, done.DifferenceText));
        }

        // The dishonour reverses the COMPLETING fact (the measurement that stands), not the pending one.
        await using (var clerk = run.Instruments("clerk", Company))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("fx-bounce-2"),
                new CustomerInstrumentStatusChangeRequest(instrument.Id, "2", CustomerInstrumentTransition.Dishonour,
                    new DateOnly(2026, 10, 20), null, "SENTETIK karşılıksız"), CancellationToken.None)).Outcome);
        }

        await using (var db = run.Context(Company))
        {
            var facts = await db.RealizedExchangeDifferences.ToListAsync();
            var completedFact = facts.Single(row => row.EventKind == FinanceRealizedExchangeDifferenceEvents.Completed);
            var reversal = facts.Single(row => row.EventKind == FinanceRealizedExchangeDifferenceEvents.Reversed);
            Assert.Equal((completedFact.Id, "600.00"), (reversal.ReversesId!.Value, reversal.DifferenceText));
        }
    }

    [Fact]
    public async Task A_balance_transfer_moves_the_unallocated_endorsement_credit_once_and_the_new_account_allocates_it()
    {
        await using var run = new Run();
        var successorParty = Guid.NewGuid();
        var successorAccount = Guid.NewGuid();
        var item = await SeedItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, Account, Currency, "1000.00");
        var instrument = await EndorsedAsync(run, Receive());
        await using (var allocator = run.EndorsementAllocations("allocator"))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await allocator.Service.CreateAsync(allocator.Context, Key("own-400"),
                Allocate(instrument.Id, item, "1", "400.00"), CancellationToken.None)).Outcome);
        }

        var owner = new FinancePartyBalanceTransferOwnerProofV1(Company, Party, Account, "2", "2", "SENTETIK-P",
            "SENTETIK eski", successorParty, successorAccount, "1", "1", "SENTETIK-S", "SENTETIK yeni",
            FinancePartyBalanceTransferLinkKindV1.Succession, new DateOnly(2026, 9, 30), "SENTETIK hukuki dayanak",
            DateTimeOffset.UnixEpoch);
        var selection = new FinancePartyBalanceTransferSelectionV1(Party, Account, successorParty, successorAccount);
        await using (var transfers = run.Transfers("transferor", owner))
        {
            var preview = (await transfers.Service.PreviewAuthorizedAsync(transfers.Context, selection,
                CancellationToken.None)).Preview!;
            Assert.Equal((1, 1, 0, 0), (preview.EndorsementCount, preview.OpenItemCount, preview.ReceiptCount, preview.PaymentCount));
            var recorded = await transfers.Service.RecordAsync(transfers.Context, Key("transfer"),
                new RecordFinancePartyBalanceTransferV1(Guid.NewGuid(), selection, preview.SnapshotVersion,
                    new DateOnly(2026, 10, 1), "SENTETIK hukuki devir",
                    new FinancePartyBalanceTransferEvidenceV1(Guid.NewGuid(), 1, new string('b', 64))), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, recorded.Outcome);
        }

        await using (var db = run.Context(Company))
        {
            var moved = await db.PartyBalanceAssignments.SingleAsync(row => row.Kind == FinanceBalanceAssignmentKinds.Endorsement);
            Assert.Equal((instrument.Id, successorAccount, "600.00"), (moved.SourceId, moved.CurrentAccountId, moved.AvailableAmountText));
            // The instrument itself does not move: its account, status and version are unchanged; its state is the fence.
            var unchanged = await db.CustomerInstruments.SingleAsync(row => row.Id == instrument.Id);
            Assert.Equal((Party, Account, (int)CustomerInstrumentStatus.Endorsed, 2L),
                (unchanged.PartyId, unchanged.CompanyAccountId, unchanged.Status, unchanged.Version));
            // One allocation (version 1), then the transfer's own step (version 2).
            var fence = await db.CustomerInstrumentAllocationStates.SingleAsync();
            Assert.Equal(("600.00", 2L), (fence.UnallocatedAmountText, fence.Version));
        }

        // Each amount once and on the right account: the credit counts on the new account only; the documentary risk stays.
        var old = await RiskAsync(run);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 0m)], old.BalanceDeductions!.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], old.DocumentaryRisk!.Amounts);
        // The transferred item answers its currency at zero on the old account (its whole outstanding moved).
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 0m)], old.OpenReceivables.Amounts);
        var successor = await RiskOfAsync(run, successorParty, successorAccount);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 600m)], successor.BalanceDeductions!.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 600m)], successor.OpenReceivables.Amounts);
        Assert.Empty(successor.DocumentaryRisk!.Amounts);

        Guid beneficiaryAllocation;
        await using (var allocator = run.EndorsementAllocations("allocator"))
        {
            // The old account holds nothing of the credit any more.
            var own = await allocator.Service.CreateAsync(allocator.Context, Key("own-after-transfer"),
                Allocate(instrument.Id, item, "3", "100.00") with { ExpectedInstrumentVersion = "2" }, CancellationToken.None);
            Assert.Equal("finance_allocation_exceeds_transferred_amount", own.Issues.Single().Code);
            var request = Allocate(instrument.Id, item, "3", "600.00") with
            {
                AllocationPartyId = successorParty, AllocationAccountId = successorAccount,
            };
            var created = await allocator.Service.CreateAsync(allocator.Context, Key("beneficiary"), request, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, created.Outcome);
            Assert.Equal((successorParty, successorAccount),
                (created.Resource!.AllocationPartyId!.Value, created.Resource.AllocationAccountId!.Value));
            beneficiaryAllocation = created.Resource.Id;
        }

        successor = await RiskOfAsync(run, successorParty, successorAccount);
        Assert.Empty(successor.OpenReceivables.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 0m)], successor.BalanceDeductions!.Amounts);

        // The dishonour reverses both allocations (each back to the account that spent it) and takes the credit back.
        await using (var clerk = run.Instruments("clerk", Company))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("transfer-bounce"),
                new CustomerInstrumentStatusChangeRequest(instrument.Id, "2", CustomerInstrumentTransition.Dishonour,
                    new DateOnly(2026, 10, 20), null, "SENTETIK karşılıksız"), CancellationToken.None)).Outcome);
        }

        await using (var db = run.Context(Company))
        {
            Assert.All(await db.CustomerInstrumentAllocations.ToListAsync(), row =>
                Assert.Equal(FinanceAllocationStatuses.Released, row.Status));
            Assert.Equal(successorAccount, (await db.CustomerInstrumentAllocations.SingleAsync(row => row.Id == beneficiaryAllocation))
                .AllocationAccountId);
            Assert.Equal("0.00", (await db.PartyBalanceAssignments.SingleAsync(row =>
                row.Kind == FinanceBalanceAssignmentKinds.Endorsement)).AvailableAmountText);
            // Each release returns to the account that closed it (the receipt rule): the beneficiary's 600 to the item's
            // successor position, the pre-transfer 400 to the item's original account (derived: total less positions).
            Assert.Equal("600.00", (await db.PartyBalanceAssignments.SingleAsync(row =>
                row.Kind == FinanceBalanceAssignmentKinds.OpenItem)).AvailableAmountText);
            Assert.Equal("1000.00", (await db.OpenItems.SingleAsync(row => row.Id == item)).OutstandingAmountText);
        }

        successor = await RiskOfAsync(run, successorParty, successorAccount);
        Assert.Empty(successor.BalanceDeductions!.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 600m)], successor.OpenReceivables.Amounts);
        old = await RiskAsync(run);
        Assert.Empty(old.BalanceDeductions!.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 400m)], old.OpenReceivables.Amounts);

        // A later transfer of the new account no longer finds the dishonoured endorsement's credit.
        var back = owner with
        {
            PredecessorPartyId = successorParty, PredecessorAccountId = successorAccount,
            SuccessorPartyId = Guid.NewGuid(), SuccessorAccountId = Guid.NewGuid(),
        };
        await using (var transfers = run.Transfers("transferor", back))
        {
            var preview = (await transfers.Service.PreviewAuthorizedAsync(transfers.Context,
                new FinancePartyBalanceTransferSelectionV1(back.PredecessorPartyId, back.PredecessorAccountId,
                    back.SuccessorPartyId, back.SuccessorAccountId), CancellationToken.None)).Preview!;
            Assert.Equal((0, 1), (preview.EndorsementCount, preview.OpenItemCount));
        }
    }

    private static async Task<SalesPartyRiskReadAnswerV1> RiskOfAsync(Run run, Guid party, Guid account)
    {
        await using var db = run.Context(Company);
        var company = new CompanyContext();
        company.Set(Company);
        return await new FinanceSalesPartyRiskReadPortV1(db, company).ReadPartyRiskAsync(party, account);
    }

    /// <summary>A TEST INPUT: one rate (or none) for every day and currency; records what was asked.</summary>
    private sealed class EndorsementRates(Guid tryCurrencyId, decimal? rate) : IFinanceTryRateSourceV1
    {
        public List<(DateOnly Day, Guid Currency)> Asked { get; } = [];
        public Guid TryCurrencyId => tryCurrencyId;
        public decimal? Rate { get; set; } = rate;

        public Task<FinanceTryRateAnswerV1> ReadAsync(DateOnly rateDay, Guid currencyId, CancellationToken cancellationToken)
        {
            Asked.Add((rateDay, currencyId));
            return Task.FromResult(Rate is { } value
                ? new FinanceTryRateAnswerV1(FinanceTryRateOutcomeV1.Resolved, value)
                : FinanceTryRateAnswerV1.None);
        }
    }

    private sealed class TransferOwnerPort(FinancePartyBalanceTransferOwnerProofV1 proof) : IFinancePartyBalanceTransferOwnerPortV1
    {
        public Task<FinancePartyBalanceTransferOwnerAnswerV1> ReadAsync(FinanceContext context, Guid predecessorParty,
            Guid predecessorAccount, Guid successorParty, Guid successorAccount, CancellationToken cancellationToken) =>
            Task.FromResult(new FinancePartyBalanceTransferOwnerAnswerV1(FinancePartyBalanceTransferOwnerOutcomeV1.Available, proof));
    }

    private sealed class TransferEvidencePort : IFinancePartyBalanceTransferEvidencePortV1
    {
        public Task<ReadOutcome> CheckAsync(FinanceContext context, FinancePartyBalanceTransferOwnerProofV1 owner,
            FinancePartyBalanceTransferEvidenceV1 evidence, CancellationToken cancellationToken) =>
            Task.FromResult(ReadOutcome.Found);
    }
}
