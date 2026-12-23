using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>Forces a lock order on the disposable test database instead of leaving a race to chance. SENTETIK.</summary>
internal static class SqlLockRace
{
    /// <summary>Returns when some session of this database waits for a lock; fails when the command ends without waiting.</summary>
    internal static async Task UntilBlockedAsync(string connectionString, Task command)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        for (var attempt = 0; attempt < 600; attempt++)
        {
            await using var query = new SqlCommand(
                "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id <> 0 AND database_id = DB_ID()", connection);
            if ((int)(await query.ExecuteScalarAsync())! > 0) return;
            if (command.IsCompleted)
            {
                await command;
                Assert.Fail("The command finished without waiting for the held lock.");
            }

            await Task.Delay(100);
        }

        Assert.Fail("The command did not reach the held lock.");
    }

    /// <summary>
    /// A higher-priority session holds the label; the command takes the company's stock guard and waits for the label; the session
    /// then asks for the guard. SQL Server must break that real cycle by rolling the command back (1205).
    /// </summary>
    internal static Task<T> AsVictimAsync<T>(string connectionString, Guid companyId, Guid labelId, Func<Task<T>> command) =>
        AsVictimAsync(connectionString, "UPDATE inventory.Labels SET UpdatedAtUtc = UpdatedAtUtc WHERE Id = @id", labelId,
            "UPDATE inventory.NegativeStockValidationGuards SET Version = Version WHERE CompanyId = @id", companyId, command);

    /// <summary>The same cycle with other locks: <paramref name="held"/> is what the command waits for, <paramref name="wanted"/>
    /// what it already holds.</summary>
    internal static async Task<T> AsVictimAsync<T>(string connectionString, string held, Guid heldId, string wanted, Guid wantedId,
        Func<Task<T>> command)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var priority = new SqlCommand("SET DEADLOCK_PRIORITY HIGH", connection);
        await priority.ExecuteNonQueryAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await using var first = new SqlCommand(held, connection, transaction);
        first.Parameters.AddWithValue("@id", heldId);
        Assert.Equal(1, await first.ExecuteNonQueryAsync());
        var victim = command();
        await UntilBlockedAsync(connectionString, victim);
        await using var second = new SqlCommand(wanted, connection, transaction);
        second.Parameters.AddWithValue("@id", wantedId);
        second.CommandTimeout = 120;
        await second.ExecuteNonQueryAsync();
        await transaction.RollbackAsync();
        return await victim;
    }

    internal static bool CarriesVictim(Exception? error) =>
        error is not null && (error is SqlException { Number: 1205 } || CarriesVictim(error.InnerException));
}
