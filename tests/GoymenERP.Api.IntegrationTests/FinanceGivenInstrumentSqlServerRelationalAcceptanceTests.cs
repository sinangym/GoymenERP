using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// P2-f1b (FNS-D134; SINAN-CEVAP 7555933914 items 3 and 8) against a REAL SQL Server: an own cheque given to a supplier
/// closes the supplier's payable balance with ONE party fact and no money event; its payment at maturity is ONE bank
/// outflow in a SERIALIZABLE save with the real ledger balance guard and no party effect; a return reopens the debt
/// once and frees the serial; a race of two payments leaves one; the database's own step, version and live-serial
/// rules; company isolation; and the 52571 rollback refusal. Owner ports, the open period and the permissions are
/// SENTETIK test inputs; no journal is made.
/// </summary>
public sealed partial class FinanceGivenInstrumentSqlServerRelationalAcceptanceTests
{
    private const string Operation = "SENTETIK-payment-operation";
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private static readonly Guid CompanyB = TestCompanyIds.CompanyB;
    private static readonly Guid Currency = Guid.Parse("8e1d2c3b-4a59-4687-9a0b-1c2d3e4f5a91");
    private static readonly Guid ProfileId = Guid.Parse("8e1d2c3b-4a59-4687-9a0b-1c2d3e4f5a92");

    [SqlServerFact]
    public async Task An_issued_cheque_closes_the_supplier_payable_once_with_no_money_event_and_its_payment_is_one_bank_outflow()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        await run.FundBankAsync(owners, "5000.00");
        await run.SeedPayableAsync(owners, "1500.00");
        Assert.Equal((PartyLedgerBalanceSide.Credit, "1500.00"), await run.SupplierBalanceAsync(owners));

        GivenInstrumentCommandResult issued;
        await using (var a = run.Instruments(owners))
        {
            issued = await a.Service.IssueAsync(a.Context, Key("issue"), Issue(owners), CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.Succeeded, GivenInstrumentStatus.Issued), (issued.Outcome, issued.Resource!.Status));
        var id = issued.Resource.Id;
        // The supplier's debt closed with the one issue fact: no money event, no outgoing payment, no bank claim.
        Assert.Equal((PartyLedgerBalanceSide.Zero, "0.00"), await run.SupplierBalanceAsync(owners));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.GivenInstrumentMovements WHERE InstrumentId = @i",
            ("@i", id)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.GivenInstrumentCommands WHERE InstrumentId = @i",
            ("@i", id)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.given-instrument.issued.v1' AND EntityId = @i",
            ("@i", id.ToString("D"))));
        Assert.Equal(("5000.00", "0"), await run.BankLedgerAsync(owners));

        // Close and reopen: a new scope reads the stored instrument; company B reads nothing.
        await using (var reader = run.Instruments(owners, correlation: "SENTETIK-given-reopen"))
        {
            var detail = await reader.Service.DetailAuthorizedAsync(reader.Context, id, CancellationToken.None);
            Assert.Equal((ReadOutcome.Found, "1500.00", "SENTETIK-VCEK-SQL-1"), (detail.Outcome,
                detail.Resource!.Instrument.Amount.Money!.Amount, detail.Resource.Instrument.SerialNumber));
        }

        await using (var b = run.Instruments(owners with { Company = CompanyB }))
        {
            Assert.Equal(ReadOutcome.NotFound, (await b.Service.DetailAuthorizedAsync(b.Context, id, CancellationToken.None)).Outcome);
            Assert.Empty((await b.Service.ListAuthorizedAsync(b.Context, null, CancellationToken.None)).Resource!.Items);
        }

        var pay = new GivenInstrumentPayRequest(id, "1", new DateOnly(2026, 11, 30), null);
        GivenInstrumentCommandResult paid;
        await using (var a = run.Instruments(owners))
        {
            paid = await a.Service.PayAsync(a.Context, Key("pay"), pay, CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.Succeeded, GivenInstrumentStatus.Paid, "2"),
            (paid.Outcome, paid.Resource!.Status, paid.Resource.Version));
        await using (var a = run.Instruments(owners, correlation: "SENTETIK-given-retry"))
        {
            var replay = await a.Service.PayAsync(a.Context, Key("pay"), pay, CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, true, run.Correlation), (replay.Outcome, replay.IsReplay, replay.OriginalCorrelationId));
            Assert.Equal(CommandOutcome.VersionConflict,
                (await a.Service.PayAsync(a.Context, Key("pay-stale"), pay, CancellationToken.None)).Outcome);
        }

        // ONE bank outflow (the payment movement and its one claim); the supplier's balance did not move again.
        Assert.Equal(("5000.00", "1500.00"), await run.BankLedgerAsync(owners));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.GivenInstrumentMovements WHERE InstrumentId = @i AND ToStatus = 2", ("@i", id)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceKind = 7 AND SourceId = @i AND Direction = 2",
            ("@i", id)));
        Assert.Equal((PartyLedgerBalanceSide.Zero, "0.00"), await run.SupplierBalanceAsync(owners));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));

        // The database keeps the rules whatever writes it: one step per version, only the decided steps, one live serial.
        var secondFinal = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "INSERT INTO finance.GivenInstrumentMovements (Id, CompanyId, InstrumentId, Version, FromStatus, ToStatus, PartyId, "
            + "CompanyAccountId, BankAccountId, CurrencyId, AmountText, OccurredOn, RecordedBy, RecordedAtUtc, CorrelationId) "
            + "SELECT NEWID(), CompanyId, InstrumentId, 2, 1, 3, PartyId, CompanyAccountId, BankAccountId, CurrencyId, AmountText, "
            + "OccurredOn, RecordedBy, RecordedAtUtc, CorrelationId FROM finance.GivenInstrumentMovements "
            + "WHERE InstrumentId = @i AND Version = 1", ("@i", id)));
        Assert.Contains("IX_GivenInstrumentMovements_CompanyId_InstrumentId_Version", secondFinal.Message, StringComparison.Ordinal);
        var thirdStep = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "INSERT INTO finance.GivenInstrumentMovements (Id, CompanyId, InstrumentId, Version, FromStatus, ToStatus, PartyId, "
            + "CompanyAccountId, BankAccountId, CurrencyId, AmountText, OccurredOn, RecordedBy, RecordedAtUtc, CorrelationId) "
            + "SELECT NEWID(), CompanyId, InstrumentId, 3, 2, 3, PartyId, CompanyAccountId, BankAccountId, CurrencyId, AmountText, "
            + "OccurredOn, RecordedBy, RecordedAtUtc, CorrelationId FROM finance.GivenInstrumentMovements "
            + "WHERE InstrumentId = @i AND Version = 1", ("@i", id)));
        Assert.Contains("CK_GivenInstrumentMovements_Step", thirdStep.Message, StringComparison.Ordinal);
        var liveSerial = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "INSERT INTO finance.GivenInstruments (Id, CompanyId, Version, Kind, Status, PartyId, CompanyAccountId, BankAccountId, "
            + "SerialNumber, DueOn, IssuedOn, CurrencyId, AmountText, ProfileId, ProfileVersion, StatusChangedOn, IssuedBy, "
            + "IssuedAtUtc, UpdatedBy, UpdatedAtUtc) SELECT NEWID(), CompanyId, 1, Kind, 1, PartyId, CompanyAccountId, "
            + "BankAccountId, SerialNumber, DueOn, IssuedOn, CurrencyId, AmountText, ProfileId, ProfileVersion, IssuedOn, "
            + "IssuedBy, IssuedAtUtc, UpdatedBy, UpdatedAtUtc FROM finance.GivenInstruments WHERE Id = @i", ("@i", id)));
        Assert.Contains("UX_GivenInstruments_LiveSerial", liveSerial.Message, StringComparison.Ordinal);
    }

    [SqlServerFact]
    public async Task A_returned_cheque_reopens_the_supplier_debt_once_and_frees_its_serial()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        await run.SeedPayableAsync(owners, "1500.00");
        var issued = await run.IssueAsync(owners);
        Assert.Equal((PartyLedgerBalanceSide.Zero, "0.00"), await run.SupplierBalanceAsync(owners));

        var change = new GivenInstrumentStatusChangeRequest(issued.Id, "1", GivenInstrumentTransition.Return,
            new DateOnly(2026, 10, 10), "SENTETIK tedarikçi iade etti");
        await using (var a = run.Instruments(owners))
        {
            var returned = await a.Service.ChangeStatusAsync(a.Context, Key("return"), change, CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, GivenInstrumentStatus.Returned), (returned.Outcome, returned.Resource!.Status));
            var replay = await a.Service.ChangeStatusAsync(a.Context, Key("return"), change, CancellationToken.None);
            Assert.True(replay.IsReplay);
            var pay = await a.Service.PayAsync(a.Context, Key("pay-returned"),
                new GivenInstrumentPayRequest(issued.Id, "2", new DateOnly(2026, 11, 30), null), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, GivenInstrumentRules.TransitionNotAllowed),
                (pay.Outcome, pay.Issues.Single().Code));
        }

        // The debt is open again (the reversal is its own credit row) and no bank movement was ever written.
        Assert.Equal((PartyLedgerBalanceSide.Credit, "1500.00"), await run.SupplierBalanceAsync(owners));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.GivenInstrumentMovements"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.given-instrument.returned.v1' AND EntityId = @i",
            ("@i", issued.Id.ToString("D"))));

        // A returned instrument no longer holds its serial.
        var reissued = await run.IssueAsync(owners);
        Assert.NotEqual(issued.Id, reissued.Id);
        Assert.Equal((PartyLedgerBalanceSide.Zero, "0.00"), await run.SupplierBalanceAsync(owners));
    }

    [SqlServerFact]
    public async Task Two_payments_of_one_cheque_race_and_only_one_bank_outflow_is_stored()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        await run.FundBankAsync(owners, "5000.00");
        var issued = await run.IssueAsync(owners);

        async Task<GivenInstrumentCommandResult> PayAsync(string key)
        {
            await using var scope = run.Instruments(owners, correlation: $"race-{key}");
            return await scope.Service.PayAsync(scope.Context, Key(key),
                new GivenInstrumentPayRequest(issued.Id, "1", new DateOnly(2026, 11, 30), null), CancellationToken.None);
        }

        var results = await Task.WhenAll(PayAsync("race-a"), PayAsync("race-b"));
        Assert.Single(results, result => result.Outcome == CommandOutcome.Succeeded);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.GivenInstrumentMovements WHERE ToStatus = 2"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceKind = 7"));
        Assert.Equal(("5000.00", "1500.00"), await run.BankLedgerAsync(owners));
    }

    [SqlServerFact]
    public async Task The_given_instrument_migrations_Down_passes_with_an_empty_register_and_refuses_while_an_instrument_exists()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddGivenInstruments().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var issued = await run.IssueAsync(owners);
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52571, refused.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.GivenInstruments WHERE Id = @i",
            ("@i", issued.Id)));
    }

    private static CommandMetadata Key(string key) => new(key);

    private static GivenInstrumentIssueRequest Issue(Owners owners) => new(GivenInstrumentKind.Cheque, owners.Party,
        owners.Account, owners.Bank, "SENTETIK-VCEK-SQL-1", new DateOnly(2026, 11, 30), new DateOnly(2026, 10, 1),
        new MoneyText("1500.00", Currency), "SENTETIK tedarikçiye verilen çek", Purpose: FinanceOutgoingPurposeV1.SupplierPayment);

    private sealed record Owners(Guid Company, Guid Bank, Guid Party, Guid Account, bool Passive = false)
    {
        public static Owners For(Guid company) => new(company, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
    }

    private sealed partial class Run : IAsyncDisposable
    {
        private readonly string baseConnectionString;

        private Run(string baseConnectionString, SqlServerRelationalApiFactory factory)
        {
            this.baseConnectionString = baseConnectionString;
            Factory = factory;
        }

        public SqlServerRelationalApiFactory Factory { get; }
        public string Actor { get; } = Guid.NewGuid().ToString("D");
        public string Correlation { get; } = $"p2-f1b-{Guid.NewGuid():N}";

        public static async Task<Run> StartAsync()
        {
            var baseConnectionString = Environment.GetEnvironmentVariable(
                SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
            var factory = new SqlServerRelationalApiFactory(baseConnectionString);
            var run = new Run(baseConnectionString, factory);
            using var client = factory.CreateClient();
            using var health = await client.GetAsync("/health/live");
            health.EnsureSuccessStatusCode();
            await using var context = run.Context(CompanyA);
            await context.Database.MigrateAsync();
            return run;
        }

        public FinanceDbContext Context(Guid company)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            return new FinanceDbContext(Options(companyContext, null), companyContext);
        }

        public Scope Instruments(Owners owners, string? correlation = null)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(owners.Company);
            var collector = new AuditEventCollector();
            var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            var service = new GivenInstrumentService(dbContext, companyContext, new FixedCurrentUser(Actor, owners.Company),
                new SyntheticPermissions(), new SyntheticSupplier(owners), new SyntheticSettings(owners.Company),
                new SyntheticOpenPeriodRule(), collector, new GivenInstrumentBinding(Operation),
                new GivenInstrumentAuditEnvelopes(
                    new FinanceAuditEnvelope(FinancePermissionNames.GivenInstrumentIssue, ["SENTETIK-FINANCE"], "Web"),
                    new FinanceAuditEnvelope(FinancePermissionNames.GivenInstrumentPay, ["SENTETIK-FINANCE"], "Web"),
                    new FinanceAuditEnvelope(FinancePermissionNames.GivenInstrumentStatusChange, ["SENTETIK-FINANCE"], "Web")),
                TimeProvider.System, new InternalLedgerTreasuryBalanceGuard(dbContext, companyContext),
                bankEvidence: new SyntheticFinanceBankEvidence());
            return new Scope(dbContext, service, new FinanceContext(owners.Company, Actor, correlation ?? Correlation, null));
        }

        public async Task<GivenInstrumentView> IssueAsync(Owners owners,
            FinanceOutgoingPurposeV1 purpose = FinanceOutgoingPurposeV1.SupplierPayment, string serial = "SENTETIK-VCEK-SQL-1")
        {
            await using var scope = Instruments(owners, correlation: $"issue-{Guid.NewGuid():N}");
            var result = await scope.Service.IssueAsync(scope.Context, Key($"issue-{Guid.NewGuid():N}"),
                Issue(owners) with { Purpose = purpose, SerialNumber = serial },
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
            return result.Resource!;
        }

        public async Task SeedApprovedBankAccountAsync(Owners owners)
        {
            await using var db = Context(owners.Company);
            db.BankAccounts.Add(new BankAccountRow
            {
                Id = owners.Bank, CompanyId = owners.Company, CurrencyId = Currency,
                DisplayName = "SENTETIK ödeme bankası", BankName = "SENTETIK", AccountType = "Vadesiz",
                Iban = "TR330006100519786457841326", MoneyMovementEligible = true, Status = 2, Version = 2,
                ProposedBy = "SENTETIK-bank-maker", ProposedAtUtc = DateTimeOffset.UtcNow,
                ApprovedBy = "SENTETIK-bank-checker", ApprovedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        /// <summary>SENTETIK: an approved bank opening (FIN-S9 shape) so the real ledger guard sees a covering balance.</summary>
        public async Task FundBankAsync(Owners owners, string amount)
        {
            await using var db = Context(owners.Company);
            var opening = new OpeningBalanceRow
            {
                Id = Guid.NewGuid(), CompanyId = owners.Company, TargetKind = 2, TargetId = owners.Bank, CurrencyId = Currency,
                AmountText = amount, AsOfDate = new DateOnly(2026, 1, 1), Status = 2, OpeningPeriodVersion = "1",
                ProposedBy = "SENTETIK-opening-maker", ProposedAtUtc = DateTimeOffset.UtcNow,
                DecidedBy = "SENTETIK-opening-checker", DecidedAtUtc = DateTimeOffset.UtcNow, Version = 2,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            };
            db.OpeningBalances.Add(opening);
            db.OpeningBalanceMovements.Add(new OpeningBalanceMovementRow
            {
                Id = Guid.NewGuid(), CompanyId = owners.Company, OpeningBalanceId = opening.Id, Kind = 1, TargetKind = 2,
                TargetId = owners.Bank, CurrencyId = Currency, AmountText = amount, OccurredOn = new DateOnly(2026, 1, 1),
                RecordedBy = "SENTETIK-opening-checker", RecordedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        /// <summary>SENTETIK: one admitted PAYABLE open item of the supplier account (the company's debt to it).</summary>
        public async Task SeedPayableAsync(Owners owners, string amount)
        {
            await using var db = Context(owners.Company);
            var batchId = Guid.NewGuid();
            db.OpenItemSourceBatches.Add(new FinanceOpenItemSourceBatchRow
            {
                Id = batchId, CompanyId = owners.Company, SourceKind = "synthetic.payable.v1", SourceVersion = "synthetic-v1",
                SourceChecksum = new string('f', 64),
                IdempotencyKeyHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                PayloadHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                ActorId = "synthetic-finance-open-item-fixture", ResultJson = "{}",
                CorrelationId = "synthetic-finance-open-item-fixture", AdmittedAtUtc = DateTimeOffset.UtcNow,
            });
            db.OpenItems.Add(new FinanceOpenItemRow
            {
                Direction = FinanceOpenItemDirectionCodes.Payable,
                Id = Guid.NewGuid(), CompanyId = owners.Company, SourceKind = "synthetic.payable.v1",
                SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(), SourceVersion = "1",
                SourceBatchId = batchId, SourceBatchVersion = "synthetic-v1", SourceBatchChecksum = new string('f', 64),
                PartyId = owners.Party, CompanyAccountId = owners.Account, CurrencyId = Currency,
                OriginalAmountText = amount, OutstandingAmountText = amount,
                Status = FinanceOpenItemStatuses.Open, Version = 1,
                CreatedBy = "synthetic-finance-open-item-fixture", CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedBy = "synthetic-finance-open-item-fixture", UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        /// <summary>The supplier account's balance by the party ledger's own summary (API-04), in the test currency.</summary>
        public async Task<(PartyLedgerBalanceSide Side, string Amount)> SupplierBalanceAsync(Owners owners)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(owners.Company);
            await using var db = new FinanceDbContext(Options(companyContext, null), companyContext);
            var ledger = new PartyLedgerService(db, companyContext, new FixedCurrentUser(Actor, owners.Company),
                new SyntheticPermissions());
            var result = await ledger.SummarizeAuthorizedAsync(new FinanceContext(owners.Company, Actor, Correlation, null),
                new PartyBalanceRequest(owners.Party, owners.Account), CancellationToken.None);
            Assert.Equal(PartyBalanceOutcome.Found, result.Outcome);
            var balance = Assert.Single(result.Balance!.Currencies).Balance;
            return (balance.Side!.Value, balance.Amount.Money!.Amount);
        }

        /// <summary>The bank account's internal treasury ledger (incoming, outgoing) as exact text.</summary>
        public async Task<(string Incoming, string Outgoing)> BankLedgerAsync(Owners owners)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(owners.Company);
            await using var db = new FinanceDbContext(Options(companyContext, null), companyContext);
            var balance = await new FinanceTreasuryLedger(db, companyContext).ReadAsync(owners.Company,
                ExpensePaymentSourceKind.Bank, owners.Bank, Currency, CancellationToken.None);
            Assert.NotNull(balance);
            return (balance.Incoming.Text, balance.Outgoing.Text);
        }

        public async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            await command.ExecuteNonQueryAsync();
        }

        public async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            return (T)(await command.ExecuteScalarAsync())!;
        }

        public async ValueTask DisposeAsync()
        {
            await Factory.DisposeAsync();
            SqlConnection.ClearAllPools();
            await using var connection = new SqlConnection(baseConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                IF DB_ID(N'{Factory.DatabaseName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{Factory.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{Factory.DatabaseName}];
                END;
                """;
            await command.ExecuteNonQueryAsync();
        }

        private DbContextOptions<FinanceDbContext> Options(CompanyContext companyContext, AuditEventCollector? collector)
        {
            var builder = new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema));
            if (collector is not null)
            {
                builder.AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext));
            }

            return builder.Options;
        }
    }

    private sealed class Scope(FinanceDbContext dbContext, IGivenInstrumentService service, FinanceContext context) : IAsyncDisposable
    {
        public IGivenInstrumentService Service => service;
        public FinanceContext Context => context;
        public ValueTask DisposeAsync() => dbContext.DisposeAsync();
    }

    /// <summary>TEST INPUT: answers "open" for any date; not a period policy.</summary>
    private sealed class SyntheticOpenPeriodRule : IFinanceRecordPeriodRule
    {
        public Task<RecordPeriodAnswer> CheckAsync(FinanceContext context, DateOnly occurredOn, DateOnly? valueOn,
            DateTimeOffset recordedAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult(new RecordPeriodAnswer(RecordPeriodOutcome.Open, null));
    }

    /// <summary>SENTETIK: allows every Finance action. Not a grant.</summary>
    private sealed class SyntheticPermissions : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    /// <summary>SENTETIK: one supplier account of the owners' company (V2 roles), active unless the owners say passive.</summary>
    private sealed class SyntheticSupplier(Owners owners) : IFinancePartyAccountPortV2
    {
        public Task<ReadResult<PartyAccountEligibilityV2>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(partyId == owners.Party && companyAccountId == owners.Account && context.CompanyId == owners.Company
                ? new ReadResult<PartyAccountEligibilityV2>(ReadOutcome.Found, new PartyAccountEligibilityV2(owners.Party,
                    owners.Account, owners.Company, IsActive: !owners.Passive, IsPartyActive: true, FinancePartyAccountRoles.Supplier,
                    new DraftPartyLabel(owners.Party, owners.Account, "SNT-320", "SENTETIK Tedarikçi", null, "1", "1"),
                    FinanceSupplierIbanRules.Classify(FinancePartyAccountRoles.Supplier,
                        FinanceSupplierIbanSourceAnswer.Unavailable)))
                : new ReadResult<PartyAccountEligibilityV2>(ReadOutcome.NotFound, null));
    }

    /// <summary>SENTETIK: a money profile of scale 2 for the test currency — a test input, not a production scale.</summary>
    private sealed class SyntheticSettings(Guid company) : ISettingsPrerequisiteProvider
    {
        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new MoneyProfileV1(company, currencyId, "SENTETIK", operation,
                new ProfileVersionV1(ProfileId, 1), 2, true, new DateOnly(2026, 1, 1), null));

        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn, DateOnly? valueOn,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FixedCurrentUser(string userId, Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => userId;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}
