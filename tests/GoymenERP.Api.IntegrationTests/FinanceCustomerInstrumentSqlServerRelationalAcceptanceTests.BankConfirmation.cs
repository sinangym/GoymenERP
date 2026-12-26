using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S02 for the customer cheque's bank collection on a REAL SQL Server with the PRODUCTION bank evidence
/// issuer: the collection command names the bank account and the day itself, so the number is entered for that account and day
/// and the instrument's face value; a collection on another day is not proven by it. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests
{
    private const string NumberRecorder = "SENTETIK-number-recorder";
    private const string NumberChecker = "SENTETIK-number-checker";

    [SqlServerFact]
    public async Task A_cheque_collection_waits_for_another_person_to_confirm_the_number_of_its_account_day_and_face_value()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        Guid id;
        await using (var a = run.Instruments(CompanyA, owners))
        {
            var received = await a.Service.ReceiveAsync(a.Context, Key("s02-c-receive"), Receive(owners), CancellationToken.None);
            id = received.Resource!.Id;
            Assert.Equal(CommandOutcome.Succeeded, (await a.Service.ChangeStatusAsync(a.Context, Key("s02-c-deposit"),
                new CustomerInstrumentStatusChangeRequest(id, "1", CustomerInstrumentTransition.DepositForCollection,
                    new DateOnly(2026, 9, 25), owners.Bank, null), CancellationToken.None)).Outcome);
        }
        var day = new DateOnly(2026, 10, 16);
        var collect = new CustomerInstrumentCollectRequest(id, "2", owners.Bank, day, null);

        await using (var a = run.ConfirmedInstruments(owners, run.Actor))
        {
            var early = await a.Instruments.CollectAsync(a.Context, Key("s02-c-collect-1"), collect, CancellationToken.None);
            Assert.Equal(CommandOutcome.Unavailable, early.Outcome);
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));

        // The number is entered for the collection's account and day; the face value comes from the instrument.
        var confirmation = Guid.NewGuid();
        await using (var recorder = run.ConfirmedInstruments(owners, NumberRecorder))
        {
            var entered = await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-c-n"),
                new RecordFinanceBankConfirmationV1(confirmation, FinanceBankSourceV1.InstrumentCollection, id, owners.Bank, "TAH-9", null, day),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, entered.Outcome);
            Assert.Equal(("1000.00", FinanceBankDirectionV1.Incoming), (entered.Resource!.Amount, entered.Resource.Direction));
            var own = await recorder.Confirmations.DecideAsync(recorder.Context, Key("s02-c-own"),
                new DecideFinanceBankConfirmationV1(confirmation, "1", true, null), CancellationToken.None);
            Assert.Equal(FinanceBankConfirmationCodesV1.ActorExcluded, own.Code);
            // An account that is not a bank account of the instrument's currency has no bank leg.
            var notBank = await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-c-n-x"),
                new RecordFinanceBankConfirmationV1(Guid.NewGuid(), FinanceBankSourceV1.InstrumentCollection, id, Guid.NewGuid(), "TAH-10", null, day),
                CancellationToken.None);
            Assert.Equal(FinanceBankConfirmationCodesV1.SourceNotBank, notBank.Code);
        }
        await using (var checker = run.ConfirmedInstruments(owners, NumberChecker))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Confirmations.DecideAsync(checker.Context, Key("s02-c-c"),
                new DecideFinanceBankConfirmationV1(confirmation, "1", true, null), CancellationToken.None)).Outcome);

        // A collection on another day is not proven by this number.
        await using (var a = run.ConfirmedInstruments(owners, run.Actor))
        {
            var otherDay = await a.Instruments.CollectAsync(a.Context, Key("s02-c-collect-2"), collect with { CollectedOn = day.AddDays(1) },
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Unavailable, otherDay.Outcome);
            var collected = await a.Instruments.CollectAsync(a.Context, Key("s02-c-collect-3"), collect, CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, CustomerInstrumentStatus.Collected), (collected.Outcome, collected.Resource!.Status));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id AND EvidenceId=@c", ("@id", id), ("@c", confirmation)));
    }

    [SqlServerFact]
    public async Task The_cheque_receiver_does_not_confirm_its_number_and_the_confirmer_does_not_collect_it()
    {
        // inceleme-B (ASSUMPTION-S02-P23-1): the person who took the cheque
        // into the portfolio (and its last editor) never confirms its bank number; P2-A: the confirmer never runs the collection.
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        Guid id;
        await using (var a = run.Instruments(CompanyA, owners))
        {
            id = (await a.Service.ReceiveAsync(a.Context, Key("s02-p2b-receive"), Receive(owners), CancellationToken.None)).Resource!.Id;
            Assert.Equal(CommandOutcome.Succeeded, (await a.Service.ChangeStatusAsync(a.Context, Key("s02-p2b-deposit"),
                new CustomerInstrumentStatusChangeRequest(id, "1", CustomerInstrumentTransition.DepositForCollection,
                    new DateOnly(2026, 9, 25), owners.Bank, null), CancellationToken.None)).Outcome);
        }
        var day = new DateOnly(2026, 10, 16);
        var confirmation = Guid.NewGuid();
        await using (var recorder = run.ConfirmedInstruments(owners, NumberRecorder))
            Assert.Equal(CommandOutcome.Succeeded, (await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-p2b-n"),
                new RecordFinanceBankConfirmationV1(confirmation, FinanceBankSourceV1.InstrumentCollection, id, owners.Bank, "TAH-77", null, day),
                CancellationToken.None)).Outcome);
        // The receiver of the cheque (run.Actor) neither confirms nor rejects its number.
        await using (var receiver = run.ConfirmedInstruments(owners, run.Actor))
        {
            var confirm = await receiver.Confirmations.DecideAsync(receiver.Context, Key("s02-p2b-recv-ok"),
                new DecideFinanceBankConfirmationV1(confirmation, "1", true, null), CancellationToken.None);
            var reject = await receiver.Confirmations.DecideAsync(receiver.Context, Key("s02-p2b-recv-no"),
                new DecideFinanceBankConfirmationV1(confirmation, "1", false, "SENTETIK"), CancellationToken.None);
            Assert.Equal((CommandOutcome.Denied, FinanceBankConfirmationCodesV1.ActorExcluded), (confirm.Outcome, confirm.Code));
            Assert.Equal((CommandOutcome.Denied, FinanceBankConfirmationCodesV1.ActorExcluded), (reject.Outcome, reject.Code));
        }
        await using (var checker = run.ConfirmedInstruments(owners, NumberChecker))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Confirmations.DecideAsync(checker.Context, Key("s02-p2b-c"),
                new DecideFinanceBankConfirmationV1(confirmation, "1", true, null), CancellationToken.None)).Outcome);
            // The confirmer runs the collection: refused openly, nothing moves.
            var own = await checker.Instruments.CollectAsync(checker.Context, Key("s02-p2b-collect-own"),
                new CustomerInstrumentCollectRequest(id, "2", owners.Bank, day, null), CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, own.Outcome);
            Assert.Equal(FinanceBankTransactionClaimV1.ConfirmerCode, Assert.Single(own.Issues).Code);
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims"));
        await using (var a = run.ConfirmedInstruments(owners, run.Actor))
            Assert.Equal(CommandOutcome.Succeeded, (await a.Instruments.CollectAsync(a.Context, Key("s02-p2b-collect"),
                new CustomerInstrumentCollectRequest(id, "2", owners.Bank, day, null), CancellationToken.None)).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE EvidenceId=@c", ("@c", confirmation)));
    }

    [SqlServerFact]
    public async Task Neither_the_cheque_receiver_nor_its_depositor_confirms_its_number()
    {
        // inceleme N3 (S02 1A): A takes the cheque in, B deposits it for collection (B is its last editor); neither of them confirms or
        // rejects its bank number, whichever of them asks; a third person does.
        const string Depositor = "SENTETIK-cheque-depositor";
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        Guid id;
        await using (var a = run.Instruments(CompanyA, owners))
            id = (await a.Service.ReceiveAsync(a.Context, Key("s02-n3-receive"), Receive(owners), CancellationToken.None)).Resource!.Id;
        await using (var b = run.ConfirmedInstruments(owners, Depositor))
            Assert.Equal(CommandOutcome.Succeeded, (await b.Instruments.ChangeStatusAsync(b.Context, Key("s02-n3-deposit"),
                new CustomerInstrumentStatusChangeRequest(id, "1", CustomerInstrumentTransition.DepositForCollection,
                    new DateOnly(2026, 9, 25), owners.Bank, null), CancellationToken.None)).Outcome);
        Assert.Equal(Depositor, await run.ScalarAsync<string>("SELECT UpdatedBy FROM finance.CustomerInstruments WHERE Id=@i", ("@i", id)));
        var day = new DateOnly(2026, 10, 16);
        var confirmation = Guid.NewGuid();
        await using (var recorder = run.ConfirmedInstruments(owners, NumberRecorder))
            Assert.Equal(CommandOutcome.Succeeded, (await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-n3-n"),
                new RecordFinanceBankConfirmationV1(confirmation, FinanceBankSourceV1.InstrumentCollection, id, owners.Bank, "TAH-78", null, day),
                CancellationToken.None)).Outcome);
        foreach (var (person, key) in new[] { (run.Actor, "a"), (Depositor, "b") })
        {
            await using var excluded = run.ConfirmedInstruments(owners, person);
            var confirm = await excluded.Confirmations.DecideAsync(excluded.Context, Key("s02-n3-ok-" + key),
                new DecideFinanceBankConfirmationV1(confirmation, "1", true, null), CancellationToken.None);
            var reject = await excluded.Confirmations.DecideAsync(excluded.Context, Key("s02-n3-no-" + key),
                new DecideFinanceBankConfirmationV1(confirmation, "1", false, "SENTETIK"), CancellationToken.None);
            Assert.Equal((CommandOutcome.Denied, FinanceBankConfirmationCodesV1.ActorExcluded), (confirm.Outcome, confirm.Code));
            Assert.Equal((CommandOutcome.Denied, FinanceBankConfirmationCodesV1.ActorExcluded), (reject.Outcome, reject.Code));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE Id=@c AND Status=1", ("@c", confirmation)));
        await using (var checker = run.ConfirmedInstruments(owners, NumberChecker))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Confirmations.DecideAsync(checker.Context, Key("s02-n3-c"),
                new DecideFinanceBankConfirmationV1(confirmation, "1", true, null), CancellationToken.None)).Outcome);
    }

    private sealed class ConfirmedInstrumentScope(FinanceDbContext db, ICustomerInstrumentService instruments,
        FinanceBankConfirmationServiceV1 confirmations, FinanceContext context) : IAsyncDisposable
    {
        public ICustomerInstrumentService Instruments => instruments;
        public FinanceBankConfirmationServiceV1 Confirmations => confirmations;
        public FinanceContext Context => context;
        public ValueTask DisposeAsync() => db.DisposeAsync();
    }

    private sealed partial class Run
    {
        /// <summary>The instrument and bank confirmation services of one scope, sharing the production evidence issuer.</summary>
        public ConfirmedInstrumentScope ConfirmedInstruments(Owners owners, string actor)
        {
            var (dbContext, companyContext, collector) = Tracked(owners.Company);
            var user = new FixedCurrentUser(actor, owners.Company);
            var service = new CustomerInstrumentService(dbContext, companyContext, user,
                new SyntheticPermissions(), new SyntheticBank(owners), new SyntheticParty(owners),
                new SyntheticSettings(owners.Company), new SyntheticOpenPeriodRule(), collector,
                new FinanceReceiptDraftBinding(Operation),
                new CustomerInstrumentAuditEnvelopes(
                    new FinanceAuditEnvelope(FinancePermissionNames.CustomerInstrumentReceive, ["SENTETIK-FINANCE"], "Web"),
                    new FinanceAuditEnvelope(FinancePermissionNames.CustomerInstrumentStatusChange, ["SENTETIK-FINANCE"], "Web"),
                    new FinanceAuditEnvelope(FinancePermissionNames.CustomerInstrumentCollect, ["SENTETIK-FINANCE"], "Web"),
                    new FinanceAuditEnvelope(FinancePermissionNames.CustomerInstrumentEndorse, ["SENTETIK-FINANCE"], "Web")),
                TimeProvider.System, documentNumbers: new SyntheticFinanceRecordNumbers(),
                bankEvidence: new FinanceBankTransactionEvidenceIssuerV1(dbContext), supplierParties: new SyntheticSupplier(owners));
            var correlation = new CorrelationContext();
            correlation.Set(Correlation, null, SourceChannels.Web, null, null);
            var confirmations = new FinanceBankConfirmationServiceV1(dbContext, companyContext, user, new SyntheticPermissions(), collector,
                correlation, TimeProvider.System);
            return new(dbContext, service, confirmations, new FinanceContext(owners.Company, actor, Correlation, null));
        }
    }
}
