using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Domain.Parties;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// KIM-D64 / CARI-DEC-004 (AG-034, K3) against real SQL Server: the database refuses a decision by the requester, one pending
/// request per IBAN survives two concurrent proposals, a pending add is answered to no other module, another company neither
/// sees nor decides the request, and the Down guard (THROW 52651) refuses while requests exist. All data is SENTETIK.
/// </summary>
public sealed partial class CounterpartyPartyIbanSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task AG034_iban_requests_are_decided_only_by_another_person_one_waits_per_iban_and_the_down_guard_refuses_after_rows()
    {
        var baseConnection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
        var factory = new SqlServerRelationalApiFactory(baseConnection);
        try
        {
            using (var client = factory.CreateClient())
            using (var health = await client.GetAsync("/health/live")) health.EnsureSuccessStatusCode();
            var guard = Assert.IsType<SqlOperation>(new AddPartyIbanChangeRequests().DownOperations[0]).Sql;
            await ExecuteAsync(factory.DatabaseConnectionString, guard);
            var party = Guid.NewGuid();
            await using (var seed = factory.Services.CreateAsyncScope())
            {
                seed.ServiceProvider.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyA);
                var db = seed.ServiceProvider.GetRequiredService<CounterpartyDbContext>();
                db.Parties.Add(new Party(party, PartyCode.Parse("CAR-900641"), PartyKind.LegalEntity, "SENTETIK IBAN Talep Cari"));
                db.CompanyPartyAccounts.Add(new CompanyPartyAccount(Guid.NewGuid(), TestCompanyIds.CompanyA, party, PartyRole.Supplier));
                await db.SaveChangesAsync();
            }

            // Two concurrent proposals of the same IBAN: the pending unique index keeps exactly one request.
            var racing = await Task.WhenAll(Enumerable.Range(0, 2).Select(async index =>
            {
                await using var scope = factory.Services.CreateAsyncScope();
                return await Service(scope.ServiceProvider, TestCompanyIds.CompanyA).AddAsync(party,
                    new(Guid.NewGuid(), Iban, $"SENTETIK Banka {index}", null), $"SENTETIK-race-{index}", "SENTETIK-iban", null, "Web",
                    null, null, default);
            }));
            Assert.Single(racing, x => x.Outcome == CounterpartyPartyIbanOutcomeV1.Succeeded);
            Assert.Single(racing, x => x.Outcome == CounterpartyPartyIbanOutcomeV1.VersionConflict);
            Assert.Equal(1, await ScalarAsync(factory.DatabaseConnectionString,
                "SELECT COUNT(*) FROM counterparty.PartyIbanChangeRequests WHERE Status = 1"));
            var pending = racing.Single(x => x.Request is not null).Request!;

            // Whatever the writer, a second pending request for the same IBAN is refused by the filtered unique index.
            var copy = await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(factory.DatabaseConnectionString,
                "INSERT INTO counterparty.PartyIbanChangeRequests (CompanyId, Id, PartyId, Action, IbanId, Iban, BankName, Status, "
                + "Version, RequestedBy, RequestedAtUtc) SELECT CompanyId, NEWID(), PartyId, 1, NEWID(), Iban, BankName, 1, 1, "
                + "N'SENTETIK-other', RequestedAtUtc FROM counterparty.PartyIbanChangeRequests"));
            Assert.Contains(copy.Number, new[] { 2601, 2627 });
            // The database refuses a decision by the requester (binary actor comparison), whatever the writer.
            Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(factory.DatabaseConnectionString,
                "UPDATE counterparty.PartyIbanChangeRequests SET Status = 2, Version = 2, DecidedBy = RequestedBy, "
                + "DecidedAtUtc = SYSUTCDATETIME()"))).Number);
            // A rejection without its note is refused too.
            Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(factory.DatabaseConnectionString,
                "UPDATE counterparty.PartyIbanChangeRequests SET Status = 3, Version = 2, DecidedBy = N'SENTETIK-other', "
                + "DecidedAtUtc = SYSUTCDATETIME()"))).Number);

            await using (var scope = factory.Services.CreateAsyncScope())
            {
                // The pending add is answered to no other module (statement matching, payments).
                scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyA);
                Assert.Empty((await scope.ServiceProvider.GetRequiredService<ICounterpartyPartyIbanSourceV1>()
                    .FindPartiesAsync([Iban], default))!);
                var own = await Service(scope.ServiceProvider, TestCompanyIds.CompanyA).DecideAsync(party, pending.Id,
                    new("1", true, null), "SENTETIK-own", "SENTETIK-iban", null, "Web", null, null, default);
                Assert.Equal(CounterpartyPartyIbanCodesV1.OwnRequest, own.Code);
            }

            await using (var foreign = factory.Services.CreateAsyncScope())
            {
                // Another company neither finds nor decides it (the same answer as an unknown request).
                var service = Service(foreign.ServiceProvider, TestCompanyIds.CompanyB, Approver);
                Assert.Equal(CounterpartyPartyIbanOutcomeV1.NotFound, (await service.DecideAsync(party, pending.Id, new("1", true, null),
                    "SENTETIK-foreign", "SENTETIK-iban", null, "Web", null, null, default)).Outcome);
            }

            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var approved = await Service(scope.ServiceProvider, TestCompanyIds.CompanyA, Approver).DecideAsync(party, pending.Id,
                    new("1", true, null), "SENTETIK-ok", "SENTETIK-iban", null, "Web", null, null, default);
                Assert.Equal((CounterpartyPartyIbanOutcomeV1.Succeeded, true, Requester, Approver),
                    (approved.Outcome, approved.Resource!.IsActive, approved.Resource.AddedBy, approved.Request!.DecidedBy));
                scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyA);
                Assert.Equal([party], (await scope.ServiceProvider.GetRequiredService<ICounterpartyPartyIbanSourceV1>()
                    .FindPartiesAsync([Iban], default))![Iban]);
            }

            await using (var foreign = factory.Services.CreateAsyncScope())
            {
                foreign.ServiceProvider.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyB);
                Assert.Empty((await foreign.ServiceProvider.GetRequiredService<ICounterpartyPartyIbanSourceV1>()
                    .FindPartiesAsync([Iban], default))!);
            }

            Assert.Equal(1, await ScalarAsync(factory.DatabaseConnectionString,
                "SELECT COUNT(*) FROM counterparty.PartyIbanChangeRequests WHERE Status = 2 AND DecidedBy <> RequestedBy"));
            Assert.Equal(52651, (await Assert.ThrowsAsync<SqlException>(() =>
                ExecuteAsync(factory.DatabaseConnectionString, guard))).Number);
            Assert.Equal(1, await ScalarAsync(factory.DatabaseConnectionString,
                "SELECT COUNT(*) FROM counterparty.PartyIbanChangeRequests"));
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
}
