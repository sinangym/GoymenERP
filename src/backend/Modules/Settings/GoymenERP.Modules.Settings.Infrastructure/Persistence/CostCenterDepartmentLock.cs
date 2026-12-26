using System.Data;
using System.Data.Common;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// İP-15 / FNS-D145 (K3-REVIEW-A P2-1 on #1471): serializes the commands that must agree on a department's state — deactivating
/// it, adding a line under it, reactivating a line of it — so "no active line under an inactive department"
/// (ASSUMPTION-IP15-CC-1) also holds under concurrency. One fixed statement — <c>sp_getapplock</c> with
/// <c>@LockMode = 'Exclusive'</c> and <c>@LockOwner = 'Transaction'</c> on the caller's transaction — over a company-scoped
/// resource; the resource and the wait are parameters, never SQL text. A negative answer (timeout, deadlock, error) is refused
/// as <c>settings_provider_unavailable</c> (503) and nothing is written. The lock is released with the transaction.
/// </summary>
internal static class CostCenterDepartmentLock
{
    /// <summary>A technical bound of the wait (not a business policy); the command waits a little longer than the lock.</summary>
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CommandTimeoutMargin = TimeSpan.FromSeconds(5);

    private const string AcquireStatement =
        "DECLARE @result int; "
        + "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Transaction', "
        + "@LockTimeout = @timeout; "
        + "SELECT @result;";

    internal static string ResourceName(Guid companyId, Guid departmentId) =>
        $"settings.cost-center.department:{companyId:N}:{departmentId:N}";

    public static async Task AcquireAsync(DbConnection connection, DbTransaction transaction, Guid companyId, Guid departmentId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        if (connection.State != ConnectionState.Open || !ReferenceEquals(transaction.Connection, connection)
            || companyId == Guid.Empty || departmentId == Guid.Empty)
        {
            throw new InvalidOperationException("Masraf merkezi kilidi yalnız açık bağlantının kendi işleminde ve çözümlenmiş şirkette alınır.");
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandType = CommandType.Text;
        command.CommandText = AcquireStatement;
        command.CommandTimeout = (int)Math.Ceiling((LockTimeout + CommandTimeoutMargin).TotalSeconds);

        var resource = ResourceName(companyId, departmentId);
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
            throw new SettingsPrerequisiteException(SettingsCostCenterProblemCodesV1.ProviderUnavailable);
        }
    }
}
