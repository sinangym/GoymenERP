using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>Only synthetic parties, amounts and documents. Exercise the production acceptance service.</summary>
public sealed class FinanceCustomerReturnBalanceRaceSqlServerRelationalAcceptanceTests
{
    private const string Actor = "SENTETIK-return-race";
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private static readonly Guid Lira = Guid.NewGuid();
    private static readonly Guid Party = Guid.NewGuid();
    private static readonly Guid Account = Guid.NewGuid();

    [SqlServerFact]
    public async Task Equal_credits_are_valid_but_the_last_share_is_consumed_and_replayed_only_once()
    {
        var connection = Environment.GetEnvironmentVariable(
            SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
        var database = new SqlServerTestDatabase(connection, $"goymen_return_{Guid.NewGuid():N}",
            Environment.GetEnvironmentVariable("GOYMEN_ERP_TEST_SQLSERVER_DATA_DIRECTORY"));
        try
        {
            await database.CreateAsync(rcsiEnabled: true);
            await using var factory = new SqlServerRelationalApiFactory(connection, testDatabase: database);
            using var client = factory.CreateClient();
            using var health = await client.GetAsync("/health/live");
            health.EnsureSuccessStatusCode();
            var run = new Run(factory);
            await run.MigrateAsync();
            await VerifyRaceAsync(run);
        }
        finally
        {
            await database.DropAsync();
        }
    }

    private static async Task VerifyRaceAsync(Run run)
    {
        var invoice = Invoice(Installment(1, "130.00"));
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync("invoice", invoice)).Outcome);
        var first = Return(invoice, "30.00");
        var valid = Return(invoice, "50.00");
        Assert.Equal(CommandOutcome.Succeeded, (await run.AcceptAsync("first", first)).Outcome);
        Assert.Equal(CommandOutcome.Succeeded, (await run.AcceptAsync("valid", valid)).Outcome);

        // Both contexts must see the same remaining balance before either saves.
        var gate = new SaveGate();
        var left = Return(invoice, "50.00");
        var right = Return(invoice, "50.00");
        const string otherActor = "SENTETIK-other-acceptor";
        var results = await Task.WhenAll(
            run.AcceptAsync("left", left, gate: gate),
            run.AcceptAsync("right", right, otherActor, gate));
        var success = Assert.Single(results, r => r.Outcome == CommandOutcome.Succeeded);
        Assert.False(success.IsReplay);
        Assert.Single(results, r => r.Outcome == CommandOutcome.VersionConflict);

        var leftWon = results[0].Outcome == CommandOutcome.Succeeded;
        var winner = leftWon ? left : right;
        var loser = leftWon ? right : left;
        Assert.Equal(winner.AcceptanceId, success.CreditId);
        var replay = await run.AcceptAsync(leftWon ? "left" : "right", winner, leftWon ? Actor : otherActor);
        Assert.Equal(CommandOutcome.Succeeded, replay.Outcome);
        Assert.True(replay.IsReplay);
        Assert.Equal(winner.AcceptanceId, replay.CreditId);
        Assert.Equal(success.Reductions, replay.Reductions);

        // A later retry of the losing document must still be refused.
        var retry = await run.AcceptAsync("retry", loser, leftWon ? otherActor : Actor);
        Assert.Equal(CommandOutcome.ValidationFailed, retry.Outcome);
        Assert.Contains(retry.Issues, issue => issue.Code == FinanceInvoiceAcceptanceService.ExceedsInvoiceCode);
        Assert.Equal(3, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerReturnCredits WHERE OriginalInvoiceId = @invoice",
            ("@invoice", invoice.InvoiceId)));
        foreach (var credit in new[] { valid, winner })
        {
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM finance.CustomerReturnCredits WHERE OriginalInvoiceId = @invoice "
                + "AND Id = @id AND DocumentId = @document AND AmountText = N'50.00' "
                + "AND AppliedAmountText = N'50.00' AND AdvanceAmountText IN (N'0', N'0.00')",
                ("@invoice", invoice.InvoiceId), ("@id", credit.AcceptanceId), ("@document", credit.DocumentId)));
        }
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerReturnCredits WHERE Id = @id OR DocumentId = @document",
            ("@id", loser.AcceptanceId), ("@document", loser.DocumentId)));
        Assert.Equal("130.00", await run.ScalarAsync<string>(
            "SELECT ReturnedAmountText FROM finance.CustomerReturnInvoiceStates WHERE OriginalInvoiceId = @id AND Version = 3",
            ("@id", invoice.InvoiceId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems WHERE Id = @id AND Status = 2 AND Version = 4 "
            + "AND OutstandingAmountText IN (N'0', N'0.00')", ("@id", invoice.Installments[0].OpenItemId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
        const string auditCount = "SELECT COUNT(*) FROM audit.AuditEvents "
            + "WHERE EventType = 'finance.customer-return-credits.accepted.v2' AND EntityId = @id";
        Assert.Equal(1, await run.ScalarAsync<int>(auditCount, ("@id", winner.AcceptanceId.ToString("D"))));
        Assert.Equal(0, await run.ScalarAsync<int>(auditCount, ("@id", loser.AcceptanceId.ToString("D"))));
    }

    private sealed class SaveGate
    {
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int arrivals;

        public async Task MeetAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref arrivals) == 2)
                ready.TrySetResult();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        }
    }

    private sealed class SyntheticAcceptanceAuthority(SaveGate? gate) : IFinanceInvoiceAcceptanceAuthorityV2
    {
        private int calls;

        public async Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceInvoiceProducerV1 producer,
            FinanceInvoiceAcceptanceKindV2 kind, Guid documentId, CancellationToken cancellationToken)
        {
            if (gate is not null && ++calls == 2)
                await gate.MeetAsync(cancellationToken);
            return PermissionDecision.Allowed;
        }
    }

    private static FinanceInvoiceOpenItemAdmissionV1 Invoice(params FinanceInvoiceInstallmentV1[] installments) =>
        new(Guid.NewGuid(), FinanceInvoiceProducerV1.Sales, Guid.NewGuid(), "invoice-v1", Party, Account, Lira, null,
            installments);

    private static FinanceInvoiceInstallmentV1 Installment(int sequence, string amount) =>
        new(Guid.NewGuid(), Guid.NewGuid(), sequence, new DateOnly(2026, 12, 1).AddMonths(sequence - 1), amount, null);

    private static FinanceInvoiceAcceptanceV2 Return(FinanceInvoiceOpenItemAdmissionV1 invoice, string amount) =>
        new(Guid.NewGuid(), FinanceInvoiceProducerV1.Sales, FinanceInvoiceAcceptanceKindV2.CustomerReturn, Guid.NewGuid(),
            "return-v1", invoice.InvoiceId, invoice.InvoiceVersion, Party, Account, Lira, amount, null,
            new DateOnly(2026, 11, 14));

    private sealed class Run(SqlServerRelationalApiFactory factory)
    {
        public async Task MigrateAsync()
        {
            var (company, _) = Scope(CompanyA);
            await using var context = new FinanceDbContext(Options(company, null), company);
            await context.Database.MigrateAsync();
        }

        public async Task<FinanceOpenItemAdmissionResult> AdmitAsync(string key, FinanceInvoiceOpenItemAdmissionV1 invoice)
        {
            var (companyContext, collector) = Scope(CompanyA);
            await using var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            var service = new FinanceInvoiceOpenItemAdmissionService(dbContext, companyContext,
                new FixedCurrentUser(Actor, CompanyA), new SyntheticParty(), new SyntheticAdmissionAuthority(), collector,
                new FinanceAuditEnvelope("synthetic.finance.invoice-open-items.admit", ["SENTETIK-FINANCE"], "Web"),
                TimeProvider.System);
            return await service.AdmitAsync(new FinanceContext(CompanyA, Actor, $"race-{Guid.NewGuid():N}", null),
                new CommandMetadata($"race-admit-{key}"), invoice, CancellationToken.None);
        }

        public async Task<FinanceInvoiceAcceptanceResultV2> AcceptAsync(string key, FinanceInvoiceAcceptanceV2 acceptance,
            string actor = Actor, SaveGate? gate = null)
        {
            var (companyContext, collector) = Scope(CompanyA);
            await using var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            var service = new FinanceInvoiceAcceptanceService(dbContext, companyContext,
                new FixedCurrentUser(actor, CompanyA), new SyntheticAcceptanceAuthority(gate), collector,
                new FinanceAuditEnvelope("synthetic.finance.invoice-acceptances.accept", ["SENTETIK-FINANCE"], "Web"),
                TimeProvider.System);
            return await service.AcceptAsync(
                new FinanceContext(CompanyA, actor, $"race-{Guid.NewGuid():N}", null),
                new CommandMetadata($"race-{key}"), acceptance, CancellationToken.None);
        }

        public async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
        {
            await using var connection = new SqlConnection(factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            return (T)(await command.ExecuteScalarAsync())!;
        }

        private static (CompanyContext, AuditEventCollector) Scope(Guid company)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            return (companyContext, new AuditEventCollector());
        }

        private DbContextOptions<FinanceDbContext> Options(CompanyContext companyContext, AuditEventCollector? collector)
        {
            var builder = new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema));
            if (collector is not null)
            {
                builder.AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext));
            }

            return builder.Options;
        }
    }

    /// <summary>SENTETIK: one active party account (Party, Account) in company A.</summary>
    private sealed class SyntheticParty : IFinancePartyAccountPort
    {
        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
                new PartyAccountEligibility(Party, Account, CompanyA, true, IsPartyActive: true)));
    }

    /// <summary>SENTETIK: the host-owned admission authority answer. Not a grant.</summary>
    private sealed class SyntheticAdmissionAuthority : IFinanceInvoiceOpenItemAdmissionAuthorityV1
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceInvoiceProducerV1 producer,
            Guid invoiceId, CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    private sealed class FixedCurrentUser(string userId, Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => userId;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}
