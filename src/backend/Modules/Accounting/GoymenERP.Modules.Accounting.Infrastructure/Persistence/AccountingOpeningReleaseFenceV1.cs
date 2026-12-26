using System.Data;
using System.Data.Common;
using GoymenERP.Modules.Accounting.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>The approval's exclusive side, on the owned approval transaction of this scope's context.</summary>
public sealed class AccountingOpeningReleaseLockV1(AccountingDbContext dbContext) : IAccountingOpeningReleaseLockV1
{
    public async Task<bool> HoldAsync(Guid companyId, CancellationToken cancellationToken = default) =>
        dbContext.Database.CurrentTransaction?.GetDbTransaction() is { Connection: { } connection } transaction
            ? await AccountingOpeningReleaseFenceV1.EnterAsync(connection, transaction, companyId, "Exclusive", cancellationToken) switch
            {
                >= 0 => true,
                AccountingOpeningReleaseFenceV1.DeadlockVictim => throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange,
                    "Another approval of the opening ran at the same time."),
                _ => false,
            }
            : throw new InvalidOperationException("The opening release lock requires the owned approval transaction.");
}

/// <summary>Finance's shared side, on the caller's connection and transaction: the fence first, then the posted opening journal.</summary>
public sealed class AccountingOpeningReleaseFenceV1 : IAccountingOpeningReleaseReadV1
{
    /// <summary>The answer of sp_getapplock when this request was chosen as the deadlock victim.</summary>
    internal const int DeadlockVictim = -3;

    private const string EnterStatement =
        "DECLARE @result int; "
        + "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = @mode, @LockOwner = N'Transaction', @LockTimeout = @timeout; "
        + "SELECT @result;";

    private const string ReleasedStatement =
        "SELECT COUNT(*) FROM [accounting].[Journals] WHERE [CompanyId] = @company AND [CurrencyId] = @currency AND [Kind] = 1 "
        + "AND [PostingPurpose] = @purpose;";

    public async Task<AccountingOpeningReleaseStateV1> ReadAsync(DbConnection connection, DbTransaction transaction, Guid companyId,
        Guid currencyId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        if (companyId == Guid.Empty || currencyId == Guid.Empty)
        {
            throw new ArgumentException("The server-resolved company and the currency are required.", nameof(companyId));
        }

        if (!ReferenceEquals(transaction.Connection, connection))
        {
            throw new ArgumentException("The transaction belongs to another connection.", nameof(transaction));
        }

        // A snapshot started before the approval's commit would still read "not posted" after the fence.
        if (transaction.IsolationLevel == IsolationLevel.Snapshot) return AccountingOpeningReleaseStateV1.Unavailable;
        try
        {
            if (await EnterAsync(connection, transaction, companyId, "Shared", cancellationToken) < 0) return AccountingOpeningReleaseStateV1.Unavailable;
            var posted = await ScalarAsync(connection, transaction, ReleasedStatement, cancellationToken, ("@company", companyId),
                ("@currency", currencyId), ("@purpose", AccountingOpeningJournalV1.PostingPurpose));
            return posted > 0 ? AccountingOpeningReleaseStateV1.Released : AccountingOpeningReleaseStateV1.NotReleased;
        }
        catch (DbException) when (!cancellationToken.IsCancellationRequested)
        {
            return AccountingOpeningReleaseStateV1.Unavailable;
        }
    }

    internal static async Task<int> EnterAsync(DbConnection connection, DbTransaction transaction, Guid companyId, string mode,
        CancellationToken cancellationToken) =>
        await ScalarAsync(connection, transaction, EnterStatement, cancellationToken,
            ("@resource", AccountingOpeningReleaseFenceContractV1.ResourceName(companyId)), ("@mode", mode),
            ("@timeout", (int)AccountingOpeningReleaseFenceContractV1.LockTimeout.TotalMilliseconds));

    private static async Task<int> ScalarAsync(DbConnection connection, DbTransaction transaction, string statement,
        CancellationToken cancellationToken, params (string Name, object Value)[] values)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = statement;
        // The lock's own timeout answers first, not the driver's.
        command.CommandTimeout = (int)AccountingOpeningReleaseFenceContractV1.LockTimeout.TotalSeconds + 5;
        foreach (var (name, value) in values)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        return await command.ExecuteScalarAsync(cancellationToken) is int answer
            ? answer : throw new InvalidOperationException("The opening release fence gave no answer.");
    }
}
