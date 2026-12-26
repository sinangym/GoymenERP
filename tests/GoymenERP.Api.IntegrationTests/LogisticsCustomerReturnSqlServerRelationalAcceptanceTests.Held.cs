using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Returns;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class LogisticsCustomerReturnSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_rejected_return_keeps_its_place_and_person_stays_listed_and_blocks_the_down_migration()
    {
        await using var run = await Run.StartAsync();
        var source = await run.CreateDeliveredSourceAsync(100m);
        var requested = Request(source, 40m, "alice");
        await run.SerializableAsync(store => store.StoreRequestAsync(run.Envelope("held-request", "alice", "held-request"),
            Hash("held-request"), requested));
        await run.SerializableAsync(async store =>
        {
            Assert.Equal(CustomerReturnStatus.Pending, Assert.Single(await store.ListHeldAsync(10)).Return.Status);
            var pending = await store.FindAsync(requested.Id);
            pending!.Reject(1, "bob", T0.AddMinutes(2), "SENTETIK neden", "SENTETIK raf", "SENTETIK sorumlu");
            await store.StoreDecisionAsync(run.Envelope("held-reject", "bob", "held-reject"), Hash("held-reject"),
                LogisticsCustomerReturnCommandsV1.Reject, pending);
        });

        await run.SerializableAsync(async store =>
        {
            var held = Assert.Single(await store.ListHeldAsync(10)).Return;
            Assert.Equal((CustomerReturnStatus.Rejected, "SENTETIK raf", "SENTETIK sorumlu"),
                (held.Status, held.HeldLocation, held.HeldResponsible));
            var replay = await store.FindReplayAsync(run.Envelope("held-reject", "bob", "later"), Hash("held-reject"),
                LogisticsCustomerReturnCommandsV1.Reject);
            Assert.Equal("SENTETIK raf", replay!.Return!.HeldLocation);
            Assert.Empty(await store.ListEnteredAsync(10));
        });

        var guard = Assert.IsType<SqlOperation>(new AddCustomerReturnHeldFields().DownOperations[0]).Sql;
        var refusal = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(async () =>
        {
            await using var connection = new Microsoft.Data.SqlClient.SqlConnection(run.ConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = guard;
            await command.ExecuteNonQueryAsync();
        });
        Assert.Equal(52723, refusal.Number);
    }
}
