using System.Data;
using System.Data.Common;
using GoymenERP.Modules.Organization.Application.Contracts;

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence;

/// <summary>
/// İP-15 / FNS-D142 (K3-REVIEW-B P2-1 on #1490): serializes the commands that link an ERP user to an active employee, so "a
/// user is linked to at most one active employee" also holds under concurrency (employee versions are insert-only, so no
/// filtered unique index can carry the rule). One fixed statement — <c>sp_getapplock</c> with <c>@LockMode = 'Exclusive'</c>
/// and <c>@LockOwner = 'Transaction'</c> on the caller's transaction — over a company-scoped (company, user) resource; the
/// resource and the wait are parameters, never SQL text. A negative answer (timeout, deadlock, error) is
/// <see cref="OrganizationEmployeeUnavailableException"/> (503) and nothing is written. The lock is released with the
/// transaction.
/// </summary>
internal static class EmployeeUserLinkLock
{
    /// <summary>A technical bound of the wait (not a business policy); the command waits a little longer than the lock.</summary>
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CommandTimeoutMargin = TimeSpan.FromSeconds(5);

    private const string AcquireStatement =
        "DECLARE @result int; "
        + "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Transaction', "
        + "@LockTimeout = @timeout; "
        + "SELECT @result;";

    internal static string ResourceName(Guid companyId, Guid userId) =>
        $"organization.employee.user:{companyId:N}:{userId:N}";

    public static async Task AcquireAsync(DbConnection connection, DbTransaction transaction, Guid companyId, Guid userId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        if (connection.State != ConnectionState.Open || !ReferenceEquals(transaction.Connection, connection)
            || companyId == Guid.Empty || userId == Guid.Empty)
        {
            throw new InvalidOperationException("Çalışan kullanıcı bağı kilidi yalnız açık bağlantının kendi işleminde ve çözümlenmiş şirkette alınır.");
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandType = CommandType.Text;
        command.CommandText = AcquireStatement;
        command.CommandTimeout = (int)Math.Ceiling((LockTimeout + CommandTimeoutMargin).TotalSeconds);

        var resource = ResourceName(companyId, userId);
        var resourceParameter = command.CreateParameter();
        resourceParameter.ParameterName = "@resource";
        resourceParameter.DbType = DbType.String;
        resourceParameter.Size = resource.Length;
        resourceParameter.Value = resource;
        command.Parameters.Add(resourceParameter);

        var timeoutParameter = command.CreateParameter();
        timeoutParameter.ParameterName = "@timeout";
        timeoutParameter.DbType = DbType.Int32;
        timeoutParameter.Value = (int)LockTimeout.TotalMilliseconds;
        command.Parameters.Add(timeoutParameter);

        if (await command.ExecuteScalarAsync(cancellationToken) is not int result || result < 0)
        {
            throw new OrganizationEmployeeUnavailableException();
        }
    }
}
