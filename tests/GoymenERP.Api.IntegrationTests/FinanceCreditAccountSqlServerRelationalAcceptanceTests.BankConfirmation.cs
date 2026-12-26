using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S02 for the credit bank leg on a REAL SQL Server with the PRODUCTION bank evidence issuer (no synthetic
/// evidence): the movement's approval moves no money until a person other than the number's recorder confirms the bank number
/// of its bank effect (amount, date and direction as the approval claims them). SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class FinanceCreditAccountSqlServerRelationalAcceptanceTests
{
    private const string ThirdPerson = "SENTETIK-credit-third";

    [SqlServerFact]
    public async Task A_credit_bank_leg_is_approved_only_after_another_person_confirms_its_bank_number()
    {
        await using var run = await Run.StartAsync();
        var account = await ApprovedMovementAccount(run);
        var bank = Guid.NewGuid();
        await using (var seed = run.OpenMovement(Maker))
        {
            seed.Database.BankAccounts.Add(new BankAccountRow { Id = bank, CompanyId = CompanyA, CurrencyId = Currency,
                DisplayName = "SENTETIK S02 credit bank", Version = 2, Status = 2, ProposedBy = Maker, ProposedAtUtc = DateTimeOffset.UtcNow,
                ApprovedBy = Checker, ApprovedAtUtc = DateTimeOffset.UtcNow, MoneyMovementEligible = true,
                Iban = "TR330006100519786457841326" });
            await seed.Database.SaveChangesAsync();
        }
        var input = ActualInput(account) with { BankEffect = new(bank, "95.00", "SENTETIK S02 bank leg") };
        Guid drawdown;
        await using (var maker = run.OpenCreditConfirmed(Maker))
            drawdown = (await maker.Movements.ProposeAsync(maker.Context, Key("s02-k-p"), input, default)).Resource!.Id;

        // No confirmed number: the approval is unavailable and the movement stays pending.
        await using (var checker = run.OpenCreditConfirmed(Checker))
        {
            var early = await checker.Movements.DecideAsync(checker.Context, Key("s02-k-a1"), new(drawdown, "1", true, null), default);
            Assert.Equal(CommandOutcome.Unavailable, early.Outcome);
            Assert.Contains(early.Issues, x => x.Code == FinanceBankTransactionClaimV1.UnavailableCode);
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT Status FROM finance.CreditMovements WHERE Id=@id", ("@id", drawdown)));

        // The proposer enters the number (incoming drawdown, 95.00, 16 November); they cannot confirm it; a third person does.
        var confirmation = Guid.NewGuid();
        await using (var maker = run.OpenCreditConfirmed(Maker))
        {
            var entered = await maker.Confirmations.RecordAsync(maker.Context, Key("s02-k-n"),
                new RecordFinanceBankConfirmationV1(confirmation, FinanceBankSourceV1.CreditMovement, drawdown, bank, "KRD-1", null,
                    new DateOnly(2026, 11, 16)), default);
            Assert.Equal(CommandOutcome.Succeeded, entered.Outcome);
            Assert.Equal((FinanceBankDirectionV1.Incoming, "95.00"), (entered.Resource!.Direction, entered.Resource.Amount));
            var own = await maker.Confirmations.DecideAsync(maker.Context, Key("s02-k-own"),
                new DecideFinanceBankConfirmationV1(confirmation, "1", true, null), default);
            Assert.Equal((CommandOutcome.Denied, FinanceBankConfirmationCodesV1.ActorExcluded), (own.Outcome, own.Code));
        }
        // A wrong date is refused before any row: the number belongs to the source's own transaction date.
        await using (var maker = run.OpenCreditConfirmed(Maker))
        {
            var wrong = await maker.Confirmations.RecordAsync(maker.Context, Key("s02-k-n-date"),
                new RecordFinanceBankConfirmationV1(Guid.NewGuid(), FinanceBankSourceV1.CreditMovement, drawdown, bank, "KRD-2", null,
                    new DateOnly(2026, 11, 17)), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.DateMismatch), (wrong.Outcome, wrong.Code));
        }
        await using (var third = run.OpenCreditConfirmed(ThirdPerson))
            Assert.Equal(CommandOutcome.Succeeded, (await third.Confirmations.DecideAsync(third.Context, Key("s02-k-c"),
                new DecideFinanceBankConfirmationV1(confirmation, "1", true, null), default)).Outcome);
        await using (var checker = run.OpenCreditConfirmed(Checker))
            Assert.Equal(CommandOutcome.Succeeded,
                (await checker.Movements.DecideAsync(checker.Context, Key("s02-k-a2"), new(drawdown, "1", true, null), default)).Outcome);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT Status FROM finance.CreditMovements WHERE Id=@id", ("@id", drawdown)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id AND EvidenceId=@c AND BankAccountId=@b",
            ("@id", drawdown), ("@c", confirmation), ("@b", bank)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE SourceId=@id", ("@id", drawdown)));

        // inceleme-C: a repayment's outgoing bank leg waits the same way, takes effect once, and its number is never taken again.
        Guid repayment;
        await using (var maker = run.OpenCreditConfirmed(Maker))
            repayment = (await maker.Movements.ProposeAsync(maker.Context, Key("s02-k-rp"), input with { Kind = CreditMovementKindV1.Repayment,
                SourceDocument = input.SourceDocument with { Reference = "SENTETIK S02 repayment" },
                BankEffect = new(bank, "50.00", "SENTETIK S02 repayment leg") }, default)).Resource!.Id;
        await using (var checker = run.OpenCreditConfirmed(Checker))
            Assert.Equal(CommandOutcome.Unavailable,
                (await checker.Movements.DecideAsync(checker.Context, Key("s02-k-ra1"), new(repayment, "1", true, null), default)).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT Status FROM finance.CreditMovements WHERE Id=@id", ("@id", repayment)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id", ("@id", repayment)));
        var paid = Guid.NewGuid();
        await using (var maker = run.OpenCreditConfirmed(Maker))
        {
            var entered = await maker.Confirmations.RecordAsync(maker.Context, Key("s02-k-rn"),
                new RecordFinanceBankConfirmationV1(paid, FinanceBankSourceV1.CreditMovement, repayment, bank, "KRD-3", null,
                    new DateOnly(2026, 11, 16)), default);
            Assert.Equal((CommandOutcome.Succeeded, FinanceBankDirectionV1.Outgoing, "50.00"),
                (entered.Outcome, entered.Resource!.Direction, entered.Resource.Amount));
        }
        await using (var third = run.OpenCreditConfirmed(ThirdPerson))
            Assert.Equal(CommandOutcome.Succeeded, (await third.Confirmations.DecideAsync(third.Context, Key("s02-k-rc"),
                new DecideFinanceBankConfirmationV1(paid, "1", true, null), default)).Outcome);
        await using (var checker = run.OpenCreditConfirmed(Checker))
            Assert.Equal(CommandOutcome.Succeeded,
                (await checker.Movements.DecideAsync(checker.Context, Key("s02-k-ra2"), new(repayment, "1", true, null), default)).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id AND EvidenceId=@c",
            ("@id", repayment), ("@c", paid)));
        await using (var maker = run.OpenCreditConfirmed(Maker))
        {
            var next = (await maker.Movements.ProposeAsync(maker.Context, Key("s02-k-rp2"), input with { Kind = CreditMovementKindV1.Repayment,
                SourceDocument = input.SourceDocument with { Reference = "SENTETIK S02 repayment 2" },
                BankEffect = new(bank, "10.00", "SENTETIK S02 repayment leg 2") }, default)).Resource!.Id;
            var again = await maker.Confirmations.RecordAsync(maker.Context, Key("s02-k-rn2"),
                new RecordFinanceBankConfirmationV1(Guid.NewGuid(), FinanceBankSourceV1.CreditMovement, next, bank, "KRD-3", null,
                    new DateOnly(2026, 11, 16)), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.NumberUsed), (again.Outcome, again.Code));
        }
    }

    private sealed class CreditConfirmedScope(FinanceDbContext db, FinanceCreditMovementServiceV1 movements,
        FinanceBankConfirmationServiceV1 confirmations, FinanceContext context) : IAsyncDisposable
    {
        public FinanceCreditMovementServiceV1 Movements => movements;
        public FinanceBankConfirmationServiceV1 Confirmations => confirmations;
        public FinanceContext Context => context;
        public ValueTask DisposeAsync() => db.DisposeAsync();
    }

    private sealed partial class Run
    {
        /// <summary>The movement and bank confirmation services of one scope, sharing the production evidence issuer.</summary>
        public CreditConfirmedScope OpenCreditConfirmed(string actor)
        {
            var company = new CompanyContext(); company.Set(CompanyA);
            var audit = new AuditEventCollector();
            var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlServer(Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema)).AddInterceptors(new AuditSaveChangesInterceptor(audit, company)).Options, company);
            var periods = new ActualPeriods();
            var user = new FixedCurrentUser(actor, company.CompanyId);
            var movements = new FinanceCreditMovementServiceV1(db, company, user, new SyntheticPermissions(),
                new SyntheticCreditSources(company.CompanyId), periods, periods, new InternalLedgerTreasuryBalanceGuard(db, company), audit,
                new(new(ErpPermissions.FinanceCreditsPropose, ["SENTETIK"], "Web"), new(ErpPermissions.FinanceCreditsApprove, ["SENTETIK"], "Web")), TimeProvider.System,
                groupGate: new FinanceCreditGroupGateV1(Enum.GetValues<CreditAccountGroup>()), bankEvidence: new FinanceBankTransactionEvidenceIssuerV1(db));
            var correlation = new CorrelationContext();
            correlation.Set(Correlation, null, SourceChannels.Web, null, null);
            var confirmations = new FinanceBankConfirmationServiceV1(db, company, user, new SyntheticPermissions(), audit, correlation,
                TimeProvider.System);
            return new(db, movements, confirmations, new(company.CompanyId, actor, Correlation, null));
        }
    }
}
