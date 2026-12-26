using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Domain.Parties;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D121 (K3): the cari IBAN list against real SQL Server — one save of row + command record + audit, the filtered unique
/// index (one active copy per party), the state check, FNS-D122 foreign IBAN storage with the TR rule kept in the check, company isolation of the owner source and the Down guard (THROW 52252).
/// The permission measurement is SENTETIK (registered names are granted to nobody). KIM-D64 (AG-034): every add and
/// deactivation here is a request approved by a second SENTETIK actor.
/// </summary>
public sealed partial class CounterpartyPartyIbanSqlServerRelationalAcceptanceTests
{
    private const string Iban = "TR130006200000000000000002";

    [SqlServerFact]
    public async Task Add_and_deactivate_are_audited_one_active_copy_per_party_and_the_down_guard_refuses_after_rows()
    {
        var baseConnection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
        var factory = new SqlServerRelationalApiFactory(baseConnection);
        try
        {
            using (var client = factory.CreateClient())
            using (var health = await client.GetAsync("/health/live")) health.EnsureSuccessStatusCode();
            var guard = Assert.IsType<SqlOperation>(new AddPartyIbans().DownOperations[0]).Sql;
            await ExecuteAsync(factory.DatabaseConnectionString, guard);
            var evidenceMigration = new RequireInactivePartyIbanEvidence();
            var evidenceUp = Assert.IsType<SqlOperation>(evidenceMigration.UpOperations[0]).Sql;
            var evidenceDown = Assert.IsType<SqlOperation>(evidenceMigration.DownOperations[0]).Sql;
            await ExecuteAsync(factory.DatabaseConnectionString, evidenceUp);
            await ExecuteAsync(factory.DatabaseConnectionString, evidenceDown);
            var party = Guid.NewGuid();
            await using (var seed = factory.Services.CreateAsyncScope())
            {
                seed.ServiceProvider.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyA);
                var db = seed.ServiceProvider.GetRequiredService<CounterpartyDbContext>();
                db.Parties.Add(new Party(party, PartyCode.Parse("CAR-900121"), PartyKind.LegalEntity, "SENTETIK IBAN Cari"));
                db.CompanyPartyAccounts.Add(new CompanyPartyAccount(Guid.NewGuid(), TestCompanyIds.CompanyA, party, PartyRole.Supplier));
                await db.SaveChangesAsync();
            }

            Guid first;
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var service = Service(scope.ServiceProvider, TestCompanyIds.CompanyA);
                first = Guid.NewGuid();
                var added = await ApprovedAddAsync(scope.ServiceProvider, party, new(first, Iban, "SENTETIK Banka", null), "SENTETIK-a");
                Assert.Equal(CounterpartyPartyIbanOutcomeV1.Succeeded, added.Outcome);
                Assert.Equal(first, added.Resource!.Id);
                Assert.True((await service.AddAsync(party, new(first, Iban, "SENTETIK Banka", null), "SENTETIK-a",
                    "SENTETIK-iban", null, "Web", null, null, default)).Replayed);
            }

            // The filtered unique index refuses a second active copy whatever the writer.
            var copy = await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(factory.DatabaseConnectionString,
                "INSERT INTO counterparty.PartyIbans (CompanyId, Id, PartyId, Version, Iban, BankName, IsActive, AddedBy, AddedAtUtc) "
                + "SELECT CompanyId, NEWID(), PartyId, 1, Iban, BankName, 1, AddedBy, AddedAtUtc FROM counterparty.PartyIbans"));
            Assert.Contains(copy.Number, new[] { 2601, 2627 });

            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var service = Service(scope.ServiceProvider, TestCompanyIds.CompanyA);
                var asked = await service.DeactivateAsync(party, first,
                    new("1", "SENTETIK hesap kapandi"), "SENTETIK-d", "SENTETIK-iban", null, "Web", null, null, default);
                Assert.Equal(CounterpartyPartyIbanOutcomeV1.Succeeded, asked.Outcome);
                Assert.Equal(CounterpartyPartyIbanOutcomeV1.Succeeded, (await Service(scope.ServiceProvider, TestCompanyIds.CompanyA,
                    Approver).DecideAsync(party, asked.Request!.Id, new("1", true, null), "SENTETIK-d-ok", "SENTETIK-iban", null,
                    "Web", null, null, default)).Outcome);
            }

            await using (var foreign = factory.Services.CreateAsyncScope())
            {
                foreign.ServiceProvider.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyB);
                var source = foreign.ServiceProvider.GetRequiredService<ICounterpartyPartyIbanSourceV1>();
                Assert.Empty((await source.FindPartiesAsync([Iban], default))!);
            }

            // FNS-D122: a foreign IBAN (34-character column) is stored; the check keeps the TR rule (TR + 24 digits) for any writer.
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var foreignIban = await ApprovedAddAsync(scope.ServiceProvider, party,
                    new(Guid.NewGuid(), "GB82 WEST 1234 5698 7654 32", "SENTETIK Bank", null), "SENTETIK-g");
                Assert.Equal((CounterpartyPartyIbanOutcomeV1.Succeeded, "GB82WEST12345698765432"),
                    (foreignIban.Outcome, foreignIban.Resource!.Iban));
            }

            Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(factory.DatabaseConnectionString,
                "INSERT INTO counterparty.PartyIbans (CompanyId, Id, PartyId, Version, Iban, BankName, IsActive, AddedBy, AddedAtUtc) "
                + "SELECT TOP (1) CompanyId, NEWID(), PartyId, 1, 'TR1300062000000000000000A2', BankName, 1, AddedBy, AddedAtUtc "
                + "FROM counterparty.PartyIbans"))).Number);
            Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(factory.DatabaseConnectionString,
                "UPDATE counterparty.PartyIbans SET DeactivationReason = NULL"))).Number);
            Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(factory.DatabaseConnectionString,
                "UPDATE counterparty.PartyIbans SET DeactivatedBy = NULL WHERE IsActive = 0"))).Number);
            await ExecuteAsync(factory.DatabaseConnectionString, evidenceUp);
            Assert.Equal(52496, (await Assert.ThrowsAsync<SqlException>(() =>
                ExecuteAsync(factory.DatabaseConnectionString, evidenceDown))).Number);
            await AssertLegacyEvidencePreflightAsync(factory.DatabaseConnectionString, evidenceUp);
            // Three requests and three decisions: each request writes one event, each approval its decision and the list change.
            Assert.Equal(9, await ScalarAsync(factory.DatabaseConnectionString,
                "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType LIKE N'counterparty.party-iban.%'"));
            Assert.Equal(6, await ScalarAsync(factory.DatabaseConnectionString, "SELECT COUNT(*) FROM counterparty.PartyIbanCommands"));
            Assert.Equal(52252, (await Assert.ThrowsAsync<SqlException>(() =>
                ExecuteAsync(factory.DatabaseConnectionString, guard))).Number);
        }
        finally
        {
            var name = factory.DatabaseName;
            await factory.DisposeAsync();
            SqlConnection.ClearAllPools();
            await ExecuteAsync(baseConnection,
                $"IF DB_ID(N'{name}') IS NOT NULL BEGIN ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]; END;");
        }
    }

    private const string Requester = "SENTETIK-iban-actor";
    private const string Approver = "SENTETIK-iban-approver";

    /// <summary>KIM-D64: the requester asks, a second SENTETIK actor approves; the approval's answer is returned.</summary>
    private static async Task<CounterpartyPartyIbanCommandResultV1> ApprovedAddAsync(IServiceProvider provider, Guid party,
        AddCounterpartyPartyIbanV1 request, string key)
    {
        var asked = await Service(provider, TestCompanyIds.CompanyA).AddAsync(party, request, key, "SENTETIK-iban", null, "Web",
            null, null, default);
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.Succeeded, asked.Outcome);
        return await Service(provider, TestCompanyIds.CompanyA, Approver).DecideAsync(party, asked.Request!.Id,
            new("1", true, null), key + "-ok", "SENTETIK-iban", null, "Web", null, null, default);
    }

    private static ICounterpartyPartyIbanService Service(IServiceProvider provider, Guid company, string actor = Requester)
    {
        provider.GetRequiredService<ICompanyContext>().Set(company);
        return new CounterpartyPartyIbanService(provider.GetRequiredService<CounterpartyDbContext>(), new User(company, actor),
            provider.GetRequiredService<ICompanyContext>(), new Authority(), provider.GetRequiredService<IAuditEventCollector>(),
            TimeProvider.System);
    }

    private static async Task AssertLegacyEvidencePreflightAsync(string connectionString, string guard)
    {
        foreach (var column in new[] { "DeactivatedBy", "DeactivationReason" })
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync();
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
            try
            {
                await using var arrange = new SqlCommand(
                    "ALTER TABLE counterparty.PartyIbans DROP CONSTRAINT CK_PartyIbans_State; "
                    + $"UPDATE counterparty.PartyIbans SET [{column}] = NULL WHERE IsActive = 0;", connection, transaction);
                await arrange.ExecuteNonQueryAsync();
                await using var preflight = new SqlCommand(guard, connection, transaction);
                Assert.Equal(52495, (await Assert.ThrowsAsync<SqlException>(async () =>
                    await preflight.ExecuteNonQueryAsync())).Number);
            }
            finally
            {
                await transaction.RollbackAsync();
            }
            Assert.Equal(1, await ScalarAsync(connectionString,
                $"SELECT COUNT(*) FROM counterparty.PartyIbans WHERE IsActive = 0 AND [{column}] IS NOT NULL"));
        }
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<int> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        return (int)(await command.ExecuteScalarAsync())!;
    }

    private sealed class Authority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new PermissionScope(true, true, new HashSet<string> { "SENTETIK" }, new HashSet<Guid>(),
                new HashSet<Guid>(), new HashSet<Guid>()));
    }

    private sealed class User(Guid company, string actor) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => actor;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid companyId) => companyId == company;
    }
}
