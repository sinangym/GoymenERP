using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// P2-f1a (SINAN-CEVAP 7555933914 items 1 and 2) through the real portfolio, party ledger and Sales risk port, in memory:
/// endorsing a customer cheque to a supplier closes the customer's receivable and the supplier's debt with ONE movement (no
/// bank movement, no money event), a replay or a stale retry never closes them twice, the dishonour after the endorsement
/// re-opens both exactly once, and the endorsed cheque stays in the documentary risk (not in its covering part) until it is
/// settled. SENTETIK / NOT_ENV; the SQL evidence is <c>FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests</c>.
/// </summary>
public sealed partial class CustomerInstrumentServiceTests
{
    private static readonly Guid SupplierParty = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly Guid SupplierAccount = Guid.Parse("88888888-8888-4888-8888-888888888888");
    private static readonly Guid CustomerOnlyAccount = Guid.Parse("89898989-8989-4898-8898-898989898989");

    [Fact]
    public async Task An_endorsement_closes_the_receivable_and_the_supplier_debt_once_and_its_dishonour_reopens_both_once()
    {
        await using var run = new Run();
        // SINAN-CEVAP 7697199223 item 3: the bounced cheque (no item of its own) counts at most the readable open receivable.
        await run.SeedOpenItemAsync("1000.00", FinanceOpenItemSourceKinds.OpeningReceivableInvoice);
        var instrument = await run.ReceiveAsync(Receive());

        var endorse = Endorse(instrument.Id, "1");
        CustomerInstrumentCommandResult endorsed;
        await using (var clerk = run.Instruments("clerk", Company))
        {
            endorsed = await clerk.Service.EndorseAsync(clerk.Context, Key("endorse"), endorse, CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.Succeeded, CustomerInstrumentStatus.Endorsed, "2", (Guid?)SupplierParty, (Guid?)SupplierAccount),
            (endorsed.Outcome, endorsed.Resource!.Status, endorsed.Resource.Version, endorsed.Resource.EndorseePartyId,
                endorsed.Resource.EndorseeCompanyAccountId));
        Assert.Null(endorsed.Resource.TreasuryAccountId);

        // The same key and request replays with its first correlation; a fresh key at the old version is a recorded
        // conflict that replays as such; another actor under the key is a conflict. None writes a second fact.
        await using (var clerk = run.Instruments("clerk", Company))
        {
            var replay = await clerk.Service.EndorseAsync(clerk.Context, Key("endorse"), endorse, CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, true, endorsed.OriginalCorrelationId),
                (replay.Outcome, replay.IsReplay, replay.OriginalCorrelationId));
            var stale = await clerk.Service.EndorseAsync(clerk.Context, Key("endorse-stale"), endorse, CancellationToken.None);
            Assert.Equal(CommandOutcome.VersionConflict, stale.Outcome);
            var staleReplay = await clerk.Service.EndorseAsync(clerk.Context, Key("endorse-stale"), endorse, CancellationToken.None);
            Assert.Equal((CommandOutcome.VersionConflict, true), (staleReplay.Outcome, staleReplay.IsReplay));
            var again = await clerk.Service.EndorseAsync(clerk.Context, Key("endorse-again"), Endorse(instrument.Id, "2"),
                CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, CustomerInstrumentRules.TransitionNotAllowed),
                (again.Outcome, again.Issues.Single().Code));
        }

        var otherActor = await run.Instruments("other", Company).UseAsync(scope =>
            scope.Service.EndorseAsync(scope.Context, Key("endorse"), endorse, CancellationToken.None));
        Assert.Equal(CommandOutcome.IdempotencyConflict, otherActor.Outcome);

        await using (var db = run.Context(Company))
        {
            // No bank movement, no money event, no receipt source; exactly one movement names the endorsee.
            Assert.Empty(await db.MoneyEvents.ToListAsync());
            Assert.Empty(await db.ReceiptDrafts.ToListAsync());
            var party = Assert.Single(await db.CustomerInstrumentMovements.Where(row => row.EndorseePartyId != null).ToListAsync());
            Assert.Equal(((int?)CustomerInstrumentStatus.InPortfolio, (int)CustomerInstrumentStatus.Endorsed, 2L, (Guid?)SupplierAccount),
                (party.FromStatus, party.ToStatus, party.Version, party.EndorseeCompanyAccountId));
            Assert.Single(await db.Commands.Where(row => row.CommandName == CustomerInstrumentService.EndorseCommand
                && row.ResultJson.Contains("VersionConflict")).ToListAsync());
        }

        // The customer's receivable closed as if collected (credit, balance zero against the 1000 invoice); the supplier's
        // debt closed (debit). One row each.
        var customer = await LedgerAsync(run, Party, Account);
        Assert.Equal([(PartyLedgerEntryKind.OpenItem, PartyLedgerSide.Debit), (PartyLedgerEntryKind.CustomerInstrumentEndorsement, PartyLedgerSide.Credit)],
            customer.Entries.OrderBy(entry => entry.Kind).Select(entry => (entry.Kind, entry.Side)));
        Assert.Equal(PartyLedgerBalanceSide.Zero, customer.ClosingBalance.Side);
        Assert.Equal(instrument.Id, customer.Entries.Single(entry => entry.Kind == PartyLedgerEntryKind.CustomerInstrumentEndorsement)
            .InstrumentId);
        var supplier = await LedgerAsync(run, SupplierParty, SupplierAccount);
        var given = Assert.Single(supplier.Entries);
        Assert.Equal((PartyLedgerEntryKind.EndorsedInstrumentToSupplier, PartyLedgerSide.Debit, "1000.00"),
            (given.Kind, given.Side, given.Amount.Money!.Amount));
        Assert.Equal(new DateOnly(2026, 9, 26), given.OccurredOn);

        // The Sales risk: the endorsed cheque is documentary risk but covers nothing; its credit is in the deductions.
        var risk = await RiskAsync(run);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], risk.DocumentaryRisk!.Amounts);
        Assert.Empty(risk.DocumentaryRiskCovering!.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], risk.BalanceDeductions!.Amounts);

        // The endorsed cheque came back unpaid: the status change's dishonour re-opens both, exactly once.
        var dishonour = new CustomerInstrumentStatusChangeRequest(instrument.Id, "2", CustomerInstrumentTransition.Dishonour,
            new DateOnly(2026, 10, 20), null, "SENTETIK karşılıksız");
        CustomerInstrumentCommandResult bounced;
        await using (var clerk = run.Instruments("clerk", Company))
        {
            bounced = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("bounce"), dishonour, CancellationToken.None);
            var replay = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("bounce"), dishonour, CancellationToken.None);
            Assert.True(replay.IsReplay);
            var stale = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("bounce-stale"), dishonour, CancellationToken.None);
            Assert.Equal(CommandOutcome.VersionConflict, stale.Outcome);
        }

        Assert.Equal((CommandOutcome.Succeeded, CustomerInstrumentStatus.Bounced, "3", (Guid?)SupplierAccount),
            (bounced.Outcome, bounced.Resource!.Status, bounced.Resource.Version, bounced.Resource.EndorseeCompanyAccountId));
        customer = await LedgerAsync(run, Party, Account);
        Assert.Equal([PartyLedgerEntryKind.OpenItem, PartyLedgerEntryKind.CustomerInstrumentEndorsement,
                PartyLedgerEntryKind.CustomerInstrumentEndorsementReversal],
            customer.Entries.Select(entry => entry.Kind).Order());
        Assert.Equal((PartyLedgerBalanceSide.Debit, "1000.00"), (customer.ClosingBalance.Side, customer.ClosingBalance.Amount.Money!.Amount));
        supplier = await LedgerAsync(run, SupplierParty, SupplierAccount);
        Assert.Equal([(PartyLedgerEntryKind.EndorsedInstrumentToSupplier, PartyLedgerSide.Debit),
                (PartyLedgerEntryKind.EndorsedInstrumentToSupplierReversal, PartyLedgerSide.Credit)],
            supplier.Entries.Select(entry => (entry.Kind, entry.Side)));
        Assert.Equal(PartyLedgerBalanceSide.Zero, supplier.ClosingBalance.Side);

        // The re-opened receivable is covered by the bounced cheque again; the credit is gone.
        risk = await RiskAsync(run);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], risk.DocumentaryRisk!.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], risk.DocumentaryRiskCovering!.Amounts);
        Assert.Empty(risk.BalanceDeductions!.Amounts);

        // The ordinary flow continues: a bounced cheque goes back to the customer, with no further party row.
        await using (var clerk = run.Instruments("clerk", Company))
        {
            var returned = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("return"),
                new CustomerInstrumentStatusChangeRequest(instrument.Id, "3", CustomerInstrumentTransition.ReturnToCustomer,
                    new DateOnly(2026, 10, 21), null, null), CancellationToken.None);
            Assert.Equal(CustomerInstrumentStatus.ReturnedToCustomer, returned.Resource!.Status);
        }

        Assert.Equal(3, (await LedgerAsync(run, Party, Account)).Entries.Count);
        await using (var db = run.Context(Company))
        {
            Assert.Equal(2, await db.CustomerInstrumentMovements.CountAsync(row => row.EndorseePartyId != null));
        }
    }

    [Fact]
    public async Task An_endorsed_cheque_stays_in_the_documentary_risk_until_it_is_settled_on_or_after_its_due_date()
    {
        await using var run = new Run();
        var instrument = await run.ReceiveAsync(Receive());
        await using (var clerk = run.Instruments("clerk", Company))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.EndorseAsync(clerk.Context, Key("endorse"),
                Endorse(instrument.Id, "1"), CancellationToken.None)).Outcome);
            var detail = (await clerk.Service.DetailAuthorizedAsync(clerk.Context, instrument.Id, CancellationToken.None)).Resource!;
            Assert.Equal([CustomerInstrumentAction.Dishonour, CustomerInstrumentAction.SettleEndorsement], detail.AvailableActions);

            // Before the due date (2026-10-15) it is never settled.
            var early = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("settle-early"),
                new CustomerInstrumentStatusChangeRequest(instrument.Id, "2", CustomerInstrumentTransition.SettleEndorsement,
                    new DateOnly(2026, 10, 14), null, null), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, CustomerInstrumentRules.EndorsementNotDue),
                (early.Outcome, early.Issues.Single().Code));
            var settled = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("settle"),
                new CustomerInstrumentStatusChangeRequest(instrument.Id, "2", CustomerInstrumentTransition.SettleEndorsement,
                    new DateOnly(2026, 10, 15), null, null, Evidence("SENTETIK-EKSTRE-1")), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, CustomerInstrumentStatus.EndorsementSettled),
                (settled.Outcome, settled.Resource!.Status));
            // FNS-D276: a settled endorsement only offers the revoked settlement.
            Assert.Equal([CustomerInstrumentAction.RevokeEndorsementSettlement], (await clerk.Service.DetailAuthorizedAsync(
                clerk.Context, instrument.Id, CancellationToken.None)).Resource!.AvailableActions);
        }

        // Settled: out of the documentary risk; the receivable stays closed (the credit stays); no party row is added.
        var risk = await RiskAsync(run);
        Assert.Empty(risk.DocumentaryRisk!.Amounts);
        Assert.Empty(risk.DocumentaryRiskCovering!.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], risk.BalanceDeductions!.Amounts);
        Assert.Single((await LedgerAsync(run, Party, Account)).Entries);
        Assert.Single((await LedgerAsync(run, SupplierParty, SupplierAccount)).Entries);

        // The portfolio's risk view: settled, not open exposure.
        await using (var reader = run.Instruments("reader", Company))
        {
            var view = (await reader.Service.RiskAuthorizedAsync(reader.Context,
                new CustomerInstrumentRiskRequest(new DateOnly(2026, 10, 20), Party, Account), CancellationToken.None)).Resource!;
            var figures = view.Customers.Single().Figures;
            Assert.Equal((1, 0, 0), (figures.EndorsementSettled.Count, figures.Endorsed.Count, figures.OpenExposure.Count));
            var before = (await reader.Service.RiskAuthorizedAsync(reader.Context,
                new CustomerInstrumentRiskRequest(new DateOnly(2026, 10, 1), Party, Account), CancellationToken.None)).Resource!;
            Assert.Equal((1, "1000.00"), (before.Customers.Single().Figures.Endorsed.Count,
                before.Customers.Single().Figures.OpenExposure.Amount.Money!.Amount));
        }
    }

    [Fact]
    public async Task An_endorsement_is_refused_before_any_write_for_every_unmet_rule_and_a_missing_instrument_is_terminal()
    {
        await using var run = new Run();
        var instrument = await run.ReceiveAsync(Receive());
        await using (var clerk = run.Instruments("clerk", Company))
        {
            async Task<CustomerInstrumentCommandResult> Try(string key, CustomerInstrumentEndorseRequest request) =>
                await clerk.Service.EndorseAsync(clerk.Context, Key(key), request, CancellationToken.None);

            var notSupplier = await Try("customer-only", Endorse(instrument.Id, "1") with
            {
                EndorseePartyId = SupplierParty, EndorseeCompanyAccountId = CustomerOnlyAccount,
            });
            Assert.Equal((CommandOutcome.ValidationFailed, CustomerInstrumentRules.EndorseeNotSupplier),
                (notSupplier.Outcome, notSupplier.Issues.Single().Code));
            var own = await Try("own", Endorse(instrument.Id, "1") with { EndorseePartyId = Party, EndorseeCompanyAccountId = Account });
            Assert.Equal((CommandOutcome.ValidationFailed, CustomerInstrumentRules.EndorseeSameAccount),
                (own.Outcome, own.Issues.Single().Code));
            var unknown = await Try("unknown", Endorse(instrument.Id, "1") with { EndorseeCompanyAccountId = Guid.NewGuid() });
            Assert.Equal((CommandOutcome.ValidationFailed, "party_account_ineligible"), (unknown.Outcome, unknown.Issues.Single().Code));
            var early = await Try("early", Endorse(instrument.Id, "1") with { EndorsedOn = new DateOnly(2026, 9, 19) });
            Assert.Equal((CommandOutcome.ValidationFailed, CustomerInstrumentRules.DateBeforePrevious),
                (early.Outcome, early.Issues.Single().Code));
            var empty = await Try("empty", Endorse(instrument.Id, "1") with { EndorseePartyId = Guid.Empty });
            Assert.Equal(CommandOutcome.ValidationFailed, empty.Outcome);
            var absent = Endorse(Guid.NewGuid(), "1");
            var missing = await Try("missing", absent);
            Assert.Equal((CommandOutcome.ValidationFailed, CustomerInstrumentRules.NotFound), (missing.Outcome, missing.Issues.Single().Code));
            // A missing instrument is terminal: the same key replays the recorded refusal.
            var missingReplay = await Try("missing", absent);
            Assert.Equal((CommandOutcome.ValidationFailed, true), (missingReplay.Outcome, missingReplay.IsReplay));

            // At the bank it is not endorsed.
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("deposit"),
                Change(instrument.Id, "1", CustomerInstrumentTransition.DepositForCollection, Bank), CancellationToken.None)).Outcome);
            var atBank = await Try("at-bank", Endorse(instrument.Id, "2"));
            Assert.Equal((CommandOutcome.ValidationFailed, CustomerInstrumentRules.TransitionNotAllowed),
                (atBank.Outcome, atBank.Issues.Single().Code));
        }

        var second = await run.ReceiveAsync(Receive() with { SerialNumber = "SENTETIK-CEK-0002" });
        var closed = await run.Instruments("clerk", Company, period: new ClosedPeriod()).UseAsync(scope =>
            scope.Service.EndorseAsync(scope.Context, Key("closed"), Endorse(second.Id, "1"), CancellationToken.None));
        Assert.Equal((CommandOutcome.ValidationFailed, RecordPeriodAnswer.PeriodNotOpenCode), (closed.Outcome, closed.Issues.Single().Code));
        var denied = await run.Instruments("clerk", Company, new DenyAll()).UseAsync(scope =>
            scope.Service.EndorseAsync(scope.Context, Key("denied"), Endorse(second.Id, "1"), CancellationToken.None));
        Assert.Equal(CommandOutcome.Denied, denied.Outcome);
        var unregistered = await run.Instruments("clerk", Company, new UnavailableAll()).UseAsync(scope =>
            scope.Service.EndorseAsync(scope.Context, Key("unregistered"), Endorse(second.Id, "1"), CancellationToken.None));
        Assert.Equal(CommandOutcome.Unavailable, unregistered.Outcome);
        var unwired = await run.Instruments("clerk", Company, endorsable: false).UseAsync(scope =>
            scope.Service.EndorseAsync(scope.Context, Key("unwired"), Endorse(second.Id, "1"), CancellationToken.None));
        Assert.Equal(CommandOutcome.Unavailable, unwired.Outcome);
        var foreign = await run.Instruments("clerk", OtherCompany).UseAsync(scope =>
            scope.Service.EndorseAsync(scope.Context, Key("foreign"), Endorse(second.Id, "1"), CancellationToken.None));
        Assert.Equal((CommandOutcome.ValidationFailed, CustomerInstrumentRules.NotFound), (foreign.Outcome, foreign.Issues.Single().Code));

        // Only the endorse grant offers the action; the status-change grant alone does not.
        var offered = await run.Instruments("reader", Company, new NoEndorse()).UseAsync(scope =>
            scope.Service.DetailAuthorizedAsync(scope.Context, second.Id, CancellationToken.None));
        Assert.DoesNotContain(CustomerInstrumentAction.Endorse, offered.Resource!.AvailableActions);

        await using var db = run.Context(Company);
        Assert.Equal(0, await db.CustomerInstrumentMovements.CountAsync(row => row.EndorseePartyId != null));
        Assert.All(await db.CustomerInstruments.ToListAsync(), row => Assert.Null(row.EndorseePartyId));
    }

    [Fact]
    public async Task The_dishonour_of_an_endorsed_cheque_needs_an_open_period_because_it_reopens_both_sides()
    {
        await using var run = new Run();
        var instrument = await run.ReceiveAsync(Receive());
        await using (var clerk = run.Instruments("clerk", Company))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.EndorseAsync(clerk.Context, Key("endorse"),
                Endorse(instrument.Id, "1"), CancellationToken.None)).Outcome);
        }

        var closed = await run.Instruments("clerk", Company, period: new ClosedPeriod()).UseAsync(scope =>
            scope.Service.ChangeStatusAsync(scope.Context, Key("bounce"), new CustomerInstrumentStatusChangeRequest(instrument.Id, "2",
                CustomerInstrumentTransition.Dishonour, new DateOnly(2026, 10, 20), null, null), CancellationToken.None));
        Assert.Equal((CommandOutcome.ValidationFailed, RecordPeriodAnswer.PeriodNotOpenCode), (closed.Outcome, closed.Issues.Single().Code));
        // A non-party step (an ordinary dishonour from the portfolio) is not measured against the period.
        var other = await run.ReceiveAsync(Receive() with { SerialNumber = "SENTETIK-CEK-0003" });
        var plain = await run.Instruments("clerk", Company, period: new ClosedPeriod()).UseAsync(scope =>
            scope.Service.ChangeStatusAsync(scope.Context, Key("plain-bounce"), Change(other.Id, "1",
                CustomerInstrumentTransition.Dishonour, null), CancellationToken.None));
        Assert.Equal(CommandOutcome.Succeeded, plain.Outcome);
        Assert.Single((await LedgerAsync(run, SupplierParty, SupplierAccount)).Entries);
    }

    private static CustomerInstrumentEndorseRequest Endorse(Guid id, string version) =>
        new(id, version, SupplierParty, SupplierAccount, new DateOnly(2026, 9, 26), "SENTETIK ciro", Purpose: FinanceOutgoingPurposeV1.SupplierPayment);

    private static async Task<PartyLedgerCurrency> LedgerAsync(Run run, Guid party, Guid account)
    {
        await using var db = run.Context(Company);
        var company = new CompanyContext();
        company.Set(Company);
        var ledger = new PartyLedgerService(db, company, new User("reader", Company), new AllowAll());
        var result = await ledger.ReadAuthorizedAsync(new FinanceContext(Company, "reader", "ledger", null),
            new PartyLedgerRequest(party, account, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)), CancellationToken.None);
        Assert.Equal(PartyLedgerOutcome.Found, result.Outcome);
        var summary = await ledger.SummarizeAuthorizedAsync(new FinanceContext(Company, "reader", "summary", null),
            new PartyBalanceRequest(party, account), CancellationToken.None);
        Assert.Equal(PartyBalanceOutcome.Found, summary.Outcome);
        var currency = Assert.Single(result.Ledger!.Currencies);
        // The all-time summary reads the same facts as the statement.
        Assert.Equal(currency.ClosingBalance, Assert.Single(summary.Balance!.Currencies).Balance);
        return currency;
    }

    private static async Task<SalesPartyRiskReadAnswerV1> RiskAsync(Run run)
    {
        await using var db = run.Context(Company);
        var company = new CompanyContext();
        company.Set(Company);
        return await new FinanceSalesPartyRiskReadPortV1(db, company).ReadPartyRiskAsync(Party, Account);
    }

    private sealed class NoEndorse : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(action == FinanceAction.EndorseCustomerInstrument
            ? PermissionDecision.Denied
            : PermissionDecision.Allowed);
    }

    private sealed class SupplierPort : IFinancePartyAccountPortV2
    {
        public Task<ReadResult<PartyAccountEligibilityV2>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken)
        {
            var roles = (partyId, companyAccountId) switch
            {
                _ when partyId == SupplierParty && companyAccountId == SupplierAccount => FinancePartyAccountRoles.Supplier,
                _ when partyId == SupplierParty && companyAccountId == CustomerOnlyAccount => FinancePartyAccountRoles.Customer,
                _ when partyId == Party && companyAccountId == Account => FinancePartyAccountRoles.Customer,
                _ => (FinancePartyAccountRoles?)null,
            };
            return Task.FromResult(roles is not { } found
                ? new ReadResult<PartyAccountEligibilityV2>(ReadOutcome.NotFound, null)
                : new ReadResult<PartyAccountEligibilityV2>(ReadOutcome.Found, new PartyAccountEligibilityV2(
                    partyId, companyAccountId, context.CompanyId, IsActive: true, IsPartyActive: true, found,
                    new DraftPartyLabel(partyId, companyAccountId, "SNT-320", "SENTETIK Tedarikçi A.Ş.", null, "1", "1"),
                    FinanceSupplierIbanRules.Classify(found, FinanceSupplierIbanSourceAnswer.Unavailable))));
        }
    }
}
