using System.Data;
using System.Security.Cryptography;
using System.Text;
using GoymenERP.Modules.Accounting.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingStore
{
    /// <summary>The applock waits at most this long; the command timeout adds a margin so the lock answers first.</summary>
    private static readonly TimeSpan OwnedCommandKeyLockTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan OwnedCommandKeyLockCommandMargin = TimeSpan.FromSeconds(5);

    private const string OwnedCommandKeyLockStatement =
        "DECLARE @result int; "
        + "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Transaction', "
        + "@LockTimeout = @timeout; "
        + "SELECT @result;";

    /// <summary>
    /// Same company + command + idempotency key attempts of an owned approval are serialized on a transaction-owned
    /// applock taken before the original-key read. Without it a same-key loser that aborted on 1205 could run its
    /// replay-only read before the winner inserted its command row and answer a synthetic concurrent change instead
    /// of the winner's replay. The lock is released with the owned transaction; nothing else is written.
    /// </summary>
    private async Task SerializeOwnedCommandKeyAsync(string commandName, string idempotencyKeyHash, CancellationToken cancellationToken)
    {
        if (ownedNormalApproval is not { } owned || !string.Equals(owned.CommandName, commandName, StringComparison.Ordinal)) return;
        if (dbContext.Database.CurrentTransaction is not { } transaction)
            throw new InvalidOperationException("Owned approval key serialization requires the owned transaction.");
        cancellationToken.ThrowIfCancellationRequested();
        var company = RequireResolvedCompany();
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(commandName + "|" + idempotencyKeyHash))).ToLowerInvariant();
        var resource = "goymen:accounting:owned-command-key:" + company.ToString("N") + ":" + digest;
        var connection = dbContext.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandType = CommandType.Text;
        command.CommandText = OwnedCommandKeyLockStatement;
        command.CommandTimeout = (int)Math.Ceiling((OwnedCommandKeyLockTimeout + OwnedCommandKeyLockCommandMargin).TotalSeconds);
        var resourceParameter = command.CreateParameter();
        resourceParameter.ParameterName = "@resource"; resourceParameter.DbType = DbType.String;
        resourceParameter.Size = resource.Length; resourceParameter.Value = resource;
        command.Parameters.Add(resourceParameter);
        var timeoutParameter = command.CreateParameter();
        timeoutParameter.ParameterName = "@timeout"; timeoutParameter.DbType = DbType.Int32;
        timeoutParameter.Value = (int)OwnedCommandKeyLockTimeout.TotalMilliseconds;
        command.Parameters.Add(timeoutParameter);
        var answer = await command.ExecuteScalarAsync(cancellationToken);
        if (answer is not int result) throw new InvalidOperationException("Owned approval key lock answer is unreadable.");
        // A refused lock (timeout, cancel, deadlock victim) is a lost race: the owned runner aborts and reads only this key.
        if (result < 0)
            throw new NormalJournalApprovalRaceException(AccountingStoreCodes.ConcurrentChange,
                new InvalidOperationException("Owned approval key lock was refused: " + result.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }
}
