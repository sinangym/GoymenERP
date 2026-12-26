using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S02 for the given cheque's bank payment on a REAL SQL Server with the PRODUCTION bank evidence issuer:
/// the payment leaves the instrument's own bank account on the day the payment names; it moves no money until a person other
/// than the number's recorder confirms that number. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class FinanceGivenInstrumentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_given_cheque_payment_waits_for_another_person_to_confirm_the_number_of_its_own_bank_and_day()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        await run.FundBankAsync(owners, "5000.00");
        var issued = await run.IssueAsync(owners);
        var day = new DateOnly(2026, 11, 30);
        var pay = new GivenInstrumentPayRequest(issued.Id, issued.Version, day, null);

        await using (var a = run.ConfirmedGiven(owners, run.Actor))
            Assert.Equal(CommandOutcome.Unavailable, (await a.Given.PayAsync(a.Context, Key("s02-g-pay-1"), pay, CancellationToken.None)).Outcome);
        Assert.Equal(("5000.00", "0"), await run.BankLedgerAsync(owners));

        var confirmation = Guid.NewGuid();
        await using (var recorder = run.ConfirmedGiven(owners, "SENTETIK-number-recorder"))
        {
            var entered = await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-g-n"),
                new RecordFinanceBankConfirmationV1(confirmation, FinanceBankSourceV1.GivenInstrumentPayment, issued.Id, owners.Bank, "ODE-5", null, day),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, entered.Outcome);
            Assert.Equal(("1500.00", FinanceBankDirectionV1.Outgoing), (entered.Resource!.Amount, entered.Resource.Direction));
            // Another account is not the instrument's bank leg.
            var other = await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-g-n-x"),
                new RecordFinanceBankConfirmationV1(Guid.NewGuid(), FinanceBankSourceV1.GivenInstrumentPayment, issued.Id, Guid.NewGuid(), "ODE-6", null, day),
                CancellationToken.None);
            Assert.Equal(FinanceBankConfirmationCodesV1.SourceNotBank, other.Code);
            Assert.Equal(FinanceBankConfirmationCodesV1.ActorExcluded, (await recorder.Confirmations.DecideAsync(recorder.Context,
                Key("s02-g-own"), new DecideFinanceBankConfirmationV1(confirmation, "1", true, null), CancellationToken.None)).Code);
        }
        await using (var checker = run.ConfirmedGiven(owners, "SENTETIK-number-checker"))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Confirmations.DecideAsync(checker.Context, Key("s02-g-c"),
                new DecideFinanceBankConfirmationV1(confirmation, "1", true, null), CancellationToken.None)).Outcome);
        await using (var a = run.ConfirmedGiven(owners, run.Actor))
            Assert.Equal(CommandOutcome.Succeeded, (await a.Given.PayAsync(a.Context, Key("s02-g-pay-2"), pay, CancellationToken.None)).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id AND EvidenceId=@c", ("@id", issued.Id), ("@c", confirmation)));
    }

    private sealed class ConfirmedGivenScope(FinanceDbContext db, IGivenInstrumentService given,
        FinanceBankConfirmationServiceV1 confirmations, FinanceContext context) : IAsyncDisposable
    {
        public IGivenInstrumentService Given => given;
        public FinanceBankConfirmationServiceV1 Confirmations => confirmations;
        public FinanceContext Context => context;
        public ValueTask DisposeAsync() => db.DisposeAsync();
    }

    private sealed partial class Run
    {
        /// <summary>The given instrument and bank confirmation services of one scope, sharing the production evidence issuer.</summary>
        public ConfirmedGivenScope ConfirmedGiven(Owners owners, string actor)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(owners.Company);
            var collector = new AuditEventCollector();
            var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            var user = new FixedCurrentUser(actor, owners.Company);
            var service = new GivenInstrumentService(dbContext, companyContext, user,
                new SyntheticPermissions(), new SyntheticSupplier(owners), new SyntheticSettings(owners.Company),
                new SyntheticOpenPeriodRule(), collector, new GivenInstrumentBinding(Operation),
                new GivenInstrumentAuditEnvelopes(
                    new FinanceAuditEnvelope(FinancePermissionNames.GivenInstrumentIssue, ["SENTETIK-FINANCE"], "Web"),
                    new FinanceAuditEnvelope(FinancePermissionNames.GivenInstrumentPay, ["SENTETIK-FINANCE"], "Web"),
                    new FinanceAuditEnvelope(FinancePermissionNames.GivenInstrumentStatusChange, ["SENTETIK-FINANCE"], "Web")),
                TimeProvider.System, new InternalLedgerTreasuryBalanceGuard(dbContext, companyContext),
                bankEvidence: new FinanceBankTransactionEvidenceIssuerV1(dbContext));
            var correlation = new CorrelationContext();
            correlation.Set(Correlation, null, SourceChannels.Web, null, null);
            var confirmations = new FinanceBankConfirmationServiceV1(dbContext, companyContext, user, new SyntheticPermissions(), collector,
                correlation, TimeProvider.System);
            return new(dbContext, service, confirmations, new FinanceContext(owners.Company, actor, Correlation, null));
        }
    }
}
