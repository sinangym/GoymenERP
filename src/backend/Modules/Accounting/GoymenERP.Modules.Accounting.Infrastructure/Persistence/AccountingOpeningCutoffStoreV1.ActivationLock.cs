using System.Data;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingOpeningCutoffStoreV1
{
    /// <summary>
    /// The applock waits at most this long: 15000 ms, equal to Finance's passive party lock
    /// (<c>FinancePassivePartyGate.LockTimeoutMilliseconds</c>), which Finance's Shared side of this resource also uses. The
    /// command timeout adds a margin so the lock answers first.
    /// </summary>
    private static readonly TimeSpan ActivationLockTimeout = TimeSpan.FromMilliseconds(15000);
    private static readonly TimeSpan ActivationLockCommandMargin = TimeSpan.FromSeconds(5);

    private const string ActivationLockStatement =
        "DECLARE @result int; "
        + "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Transaction', "
        + "@LockTimeout = @timeout; "
        + "SELECT @result;";

    /// <summary>
    /// Q-19 küçük paket (a) parça 3 (YOL-D259): the race between a Finance dated write and the
    /// approval that puts a cutoff date in force closes on ONE application lock, <see cref="FinanceOpeningCutoffLockV1"/>.
    /// Finance writes hold it Shared in their own transaction; the approval takes it Exclusive first in its transaction and
    /// holds it until commit or rollback. A refused lock (timeout, cancel, deadlock victim) writes nothing and answers the
    /// module's code-less 503 (<see cref="AccountingStoreCodes.ProviderUnavailable"/>). Only the activating transition
    /// (the approval) takes it; a proposal does not.
    /// </summary>
    private async Task HoldActivationLockAsync(Guid company, CancellationToken cancellationToken)
    {
        if (dbContext.Database.CurrentTransaction is not { } transaction)
        {
            throw new InvalidOperationException("The opening cutoff activation lock requires the approval transaction.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var resource = FinanceOpeningCutoffLockV1.Resource(company);
        var connection = dbContext.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandType = CommandType.Text;
        command.CommandText = ActivationLockStatement;
        command.CommandTimeout = (int)Math.Ceiling((ActivationLockTimeout + ActivationLockCommandMargin).TotalSeconds);
        var resourceParameter = command.CreateParameter();
        resourceParameter.ParameterName = "@resource";
        resourceParameter.DbType = DbType.String;
        resourceParameter.Size = resource.Length;
        resourceParameter.Value = resource;
        command.Parameters.Add(resourceParameter);
        var timeoutParameter = command.CreateParameter();
        timeoutParameter.ParameterName = "@timeout";
        timeoutParameter.DbType = DbType.Int32;
        timeoutParameter.Value = (int)ActivationLockTimeout.TotalMilliseconds;
        command.Parameters.Add(timeoutParameter);
        var answer = await command.ExecuteScalarAsync(cancellationToken);
        if (answer is not int result)
        {
            throw new AccountingStoreException(AccountingStoreCodes.ProviderUnavailable,
                "The opening cutoff activation lock answer is unreadable; nothing was stored.");
        }

        if (result < 0)
        {
            throw new AccountingStoreException(AccountingStoreCodes.ProviderUnavailable,
                "The opening cutoff activation lock was refused ("
                + result.ToString(System.Globalization.CultureInfo.InvariantCulture) + "); nothing was stored.");
        }
    }
}
