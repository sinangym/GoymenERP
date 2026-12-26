using System.Data.Common;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// A13 against a REAL SQL Server: the owner release inside the S15 savepoint of an owned remainder
/// approval becomes a GENUINE deadlock victim (1205; a second session with a higher deadlock priority takes two rows in the opposite
/// order). SQL Server rolls the whole transaction back, so there is no savepoint left; the store does not hide the 1205 behind a
/// rollback error. The decision takes the boundary's existing race path: a 503 with no attempt and no effect, and the same key
/// then decides once. A scratch table of the test database carries the two rows. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesRemainderChangeSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A13_a_genuine_deadlock_inside_the_release_savepoint_is_not_hidden_and_the_same_key_decides_once_afterwards()
    {
        await using var run = await Run.StartAsync();
        var id = await SeedOwnedRemainder(run);
        _ = await SeedFutureAllocationAsync(run, id, "6");
        Assert.Equal(1, await run.ScalarAsync<int>(
            "CREATE TABLE dbo.A13DeadlockRows (Id int NOT NULL PRIMARY KEY, Value int NOT NULL); "
            + "INSERT dbo.A13DeadlockRows (Id, Value) VALUES (1, 0), (2, 0); SELECT 1"));
        var key = "a13-deadlock-" + id.ToString("N");
        var before = await run.EffectsAsync(id);
        var victim = new DeadlockVictim(SyntheticOwnerReleases(), run.Factory.DatabaseConnectionString);

        await using (var safe = RemainderScopeWith(run, victim))
        {
            var lost = await Assert.ThrowsAsync<SalesDraftServiceException>(() => DecideOwnedRemainder(safe, id, key, approve: true));
            Assert.Equal(503, lost.Status);
            // The 1205 itself is the cause the boundary's race path saw — not a "transaction has completed" rollback error.
            var chain = new List<string>();
            for (Exception? cause = lost; cause is not null; cause = cause.InnerException)
            {
                chain.Add(cause is SqlException sql ? $"SqlException {sql.Number}" : cause.GetType().Name);
            }

            Assert.Contains("SqlException 1205", chain);
        }

        Assert.Equal(1205, victim.Observed);
        Assert.Equal(before, await run.EffectsAsync(id));
        Assert.Equal(0, await run.AttemptsAsync(key));
        Assert.Equal("10", (await run.HeaderAsync(id)).QuantityText);

        await using (var retry = RemainderScopeWith(run, SyntheticOwnerReleases()))
        {
            Assert.False((await DecideOwnedRemainder(retry, id, key, approve: true)).IsReplay);
            Assert.True((await DecideOwnedRemainder(retry, id, key, approve: true)).IsReplay);
        }

        Assert.Equal(1, await run.AttemptsAsync(key));
        Assert.Equal("8", (await run.HeaderAsync(id)).QuantityText);
    }

    /// <summary>A real owner session whose release is chosen as the deadlock victim on the decision's own connection.</summary>
    private sealed class DeadlockVictim(IInventoryFutureAllocationReleasePortV1 inner, string connectionString) : IInventoryFutureAllocationReleasePortV1
    {
        public int? Observed { get; private set; }

        public async Task<IInventoryFutureAllocationReleaseSessionV1> EnlistAsync(DbConnection connection, DbTransaction transaction,
            CancellationToken cancellationToken = default) =>
            new Session(this, await inner.EnlistAsync(connection, transaction, cancellationToken), connection, transaction, connectionString);

        private sealed class Session(DeadlockVictim owner, IInventoryFutureAllocationReleaseSessionV1 inner, DbConnection connection,
            DbTransaction transaction, string connectionString) : IInventoryFutureAllocationReleaseSessionV1
        {
            public async Task<InventoryFutureDemandReductionResultV1> ReduceDemandAsync(InventoryFutureDemandReductionRequestV1 request,
                InventoryCommandMetadata metadata, CancellationToken cancellationToken = default)
            {
                await ExecuteAsync("SET DEADLOCK_PRIORITY LOW; UPDATE dbo.A13DeadlockRows SET Value = Value + 1 WHERE Id = 1;");
                var tookRowTwo = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var other = Task.Run(async () =>
                {
                    await using var second = new SqlConnection(connectionString);
                    await second.OpenAsync();
                    await using var secondTransaction = (SqlTransaction)await second.BeginTransactionAsync();
                    await Command(second, secondTransaction, "SET DEADLOCK_PRIORITY HIGH; UPDATE dbo.A13DeadlockRows SET Value = Value + 1 WHERE Id = 2;");
                    tookRowTwo.SetResult();
                    await Command(second, secondTransaction, "UPDATE dbo.A13DeadlockRows SET Value = Value + 1 WHERE Id = 1;");
                    await secondTransaction.CommitAsync();
                });
                await tookRowTwo.Task;
                try
                {
                    await ExecuteAsync("UPDATE dbo.A13DeadlockRows SET Value = Value + 1 WHERE Id = 2;");
                }
                catch (SqlException deadlock)
                {
                    owner.Observed = deadlock.Number;
                    await other;
                    throw;
                }

                await other;
                return await inner.ReduceDemandAsync(request, metadata, cancellationToken);
            }

            private async Task ExecuteAsync(string sql)
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = sql;
                await command.ExecuteNonQueryAsync();
            }

            private static async Task Command(SqlConnection connection, SqlTransaction transaction, string sql)
            {
                await using var command = new SqlCommand(sql, connection, transaction);
                await command.ExecuteNonQueryAsync();
            }

            public Task<IReadOnlyList<InventoryFutureAllocationViewV1>> ListActiveByPurchaseLineAsync(Guid purchaseOrderLineId,
                CancellationToken cancellationToken = default) => inner.ListActiveByPurchaseLineAsync(purchaseOrderLineId, cancellationToken);

            public Task<IReadOnlyList<InventoryFutureAllocationViewV1>> ListActiveByDemandLineAsync(Guid salesOrderLineId,
                CancellationToken cancellationToken = default) => inner.ListActiveByDemandLineAsync(salesOrderLineId, cancellationToken);

            public Task<InventoryFutureAllocationViewV1> ReleaseAsync(InventoryFutureAllocationReleaseRequestV1 request,
                InventoryCommandMetadata metadata, CancellationToken cancellationToken = default) =>
                inner.ReleaseAsync(request, metadata, cancellationToken);

            public ValueTask DisposeAsync() => inner.DisposeAsync();
        }
    }
}
