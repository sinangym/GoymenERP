using System.Data.Common;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Owned Sales decisions read the original idempotency key from their attempt table alone. A replay then
/// attaches the original decision receipt with a separate read-only attempt + audit join; that join is
/// receipt evidence, not another key lookup or a retried mutation, so key-read probes do not count it.
/// </summary>
internal static class SalesKeyReadProbe
{
    internal static bool IsKeyRead(DbCommand command, string attemptTable) =>
        command.CommandText.Contains(attemptTable, StringComparison.Ordinal)
        && !command.CommandText.Contains("[audit].[AuditEvents]", StringComparison.Ordinal);
}
