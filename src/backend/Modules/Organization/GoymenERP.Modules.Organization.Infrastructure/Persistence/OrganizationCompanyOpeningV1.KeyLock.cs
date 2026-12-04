using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence;

public sealed partial class OrganizationCompanyOpeningV1
{
    /// <summary>The applock waits at most this long; the command timeout adds a margin so the lock answers first.</summary>
    private static readonly TimeSpan OpeningKeyLockTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan OpeningKeyLockCommandMargin = TimeSpan.FromSeconds(5);

    private const string OpeningKeyLockStatement =
        "DECLARE @result int; "
        + "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Transaction', "
        + "@LockTimeout = @timeout; "
        + "SELECT @result;";

    /// <summary>
    /// Openings with the same idempotency key are serialized on a transaction-owned applock taken first in the opening
    /// transaction, before the original-key read. Without it two same-key attempts both read no key, deadlocked on the
    /// company insert, and the loser ran its committed-winner read outside any transaction: under RCSI that read answers
    /// from the last committed version, missed a winner that had not committed yet and answered 503 instead of the
    /// winner's replay. With the lock the second attempt reads the key only after the first one's transaction ended.
    /// The lock is released with the transaction; nothing else is written. A refused lock (timeout, cancel, deadlock
    /// victim) is a technical failure, never a replay or a refusal.
    /// </summary>
    private async Task SerializeOpeningKeyAsync(IDbContextTransaction transaction, string keyHash, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var resource = "goymen:organization:company-opening-key:" + keyHash;
        var connection = database.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandType = CommandType.Text;
        command.CommandText = OpeningKeyLockStatement;
        command.CommandTimeout = (int)Math.Ceiling((OpeningKeyLockTimeout + OpeningKeyLockCommandMargin).TotalSeconds);
        var resourceParameter = command.CreateParameter();
        resourceParameter.ParameterName = "@resource"; resourceParameter.DbType = DbType.String;
        resourceParameter.Size = resource.Length; resourceParameter.Value = resource;
        command.Parameters.Add(resourceParameter);
        var timeoutParameter = command.CreateParameter();
        timeoutParameter.ParameterName = "@timeout"; timeoutParameter.DbType = DbType.Int32;
        timeoutParameter.Value = (int)OpeningKeyLockTimeout.TotalMilliseconds;
        command.Parameters.Add(timeoutParameter);
        var answer = await command.ExecuteScalarAsync(cancellationToken);
        if (answer is not int result) throw new InvalidOperationException("Company-opening key lock answer is unreadable.");
        if (result < 0)
            throw new InvalidOperationException("Company-opening key lock was refused: "
                + result.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
