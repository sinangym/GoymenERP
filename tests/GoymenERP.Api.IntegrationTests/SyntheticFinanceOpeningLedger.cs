using System.Data.Common;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SENTETIK release gate: a state per read, set by the test. Not an Accounting source.</summary>
internal sealed class SyntheticFinanceOpeningRelease : IFinanceOpeningReleaseReadPortV1
{
    internal Func<Guid, FinanceOpeningReleaseStateV1> State { get; set; } = _ => FinanceOpeningReleaseStateV1.NotReleased;

    /// <summary>Runs on the line's own connection and transaction before each answer (a hook for races).</summary>
    internal Func<DbConnection, DbTransaction, Task>? Before { get; set; }

    public async Task<FinanceOpeningReleaseStateV1> ReadAsync(DbConnection connection, DbTransaction transaction, Guid companyId,
        Guid currencyId, CancellationToken cancellationToken = default)
    {
        // The real period reader answers only inside a SERIALIZABLE transaction; the line must therefore be written in one.
        Assert.Equal(System.Data.IsolationLevel.Serializable, transaction.IsolationLevel);
        if (Before is { } before) await before(connection, transaction);
        return State(currencyId);
    }
}

/// <summary>SENTETIK accounting months: every month is open but the ones the test closes. Not an Accounting source.</summary>
internal sealed class SyntheticFinanceRecordPeriods : IFinanceOpeningLedgerPeriodPortV1
{
    internal HashSet<(int Year, int Month)> Closed { get; } = [];
    internal bool Unreadable { get; set; }

    public Task<RecordPeriodAnswer> ReadAsync(FinanceContext context, DateOnly occurredOn,
        CancellationToken cancellationToken) => Task.FromResult(
        Unreadable ? RecordPeriodAnswer.Unavailable
        : Closed.Contains((occurredOn.Year, occurredOn.Month))
            ? new RecordPeriodAnswer(RecordPeriodOutcome.NotOpen, RecordPeriodAnswer.PeriodNotOpenCode)
            : new RecordPeriodAnswer(RecordPeriodOutcome.Open, null));
}

/// <summary>SENTETIK last day for late opening documents. Not a Settings source.</summary>
internal sealed class SyntheticFinanceLateDeadline(DateOnly? lastDay) : IFinanceOpeningLateTransferDeadlineReadPortV1
{
    internal DateOnly? LastDay { get; set; } = lastDay;
    internal long? Version { get; set; } = 7;

    public Task<FinanceOpeningLateTransferDeadlineAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FinanceOpeningLateTransferDeadlineAnswerV1(LastDay is null
            ? FinanceOpeningLateTransferDeadlineStatusV1.NotConfigured : FinanceOpeningLateTransferDeadlineStatusV1.Found, LastDay, null,
            LastDay is null ? null : Version));
}

/// <summary>SENTETIK clock the test moves.</summary>
internal sealed class SyntheticFinanceClock(DateTimeOffset now) : TimeProvider
{
    internal DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Runs a step after an open month was read, while the reader's transaction still holds it (a hook for races).</summary>
internal sealed class AfterPeriodRead(IFinanceOpeningLedgerPeriodPortV1 actual, Func<Task> after) : IFinanceOpeningLedgerPeriodPortV1
{
    public async Task<RecordPeriodAnswer> ReadAsync(FinanceContext context, DateOnly ledgerDay, CancellationToken cancellationToken)
    {
        var answer = await actual.ReadAsync(context, ledgerDay, cancellationToken);
        Assert.Equal(RecordPeriodOutcome.Open, answer.Outcome);
        await after();
        return answer;
    }
}

/// <summary>Forces the order of two SQL sessions: waits until this many of the database's sessions wait for a lock.</summary>
internal static class SqlRace
{
    /// <summary>The watched work must not end before it waits.</summary>
    internal static async Task BlockedSessionsAsync(string connectionString, int count, params Task[] watched)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT COUNT(DISTINCT session_id) FROM sys.dm_exec_requests "
            + "WHERE database_id = DB_ID() AND blocking_session_id <> 0", connection);
        var until = DateTime.UtcNow.AddSeconds(60);
        while ((int)(await command.ExecuteScalarAsync())! < count)
        {
            Assert.DoesNotContain(watched, task => task.IsCompleted);
            Assert.True(DateTime.UtcNow < until, "The expected session did not wait for a lock.");
            await Task.Delay(50);
        }
    }
}
