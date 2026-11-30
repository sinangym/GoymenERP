using System.Data.Common;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Owned Sales decisions read the original idempotency key from their attempt table alone. A replay then
/// attaches the original decision receipt with separate read-only evidence reads (an attempt + audit join,
/// or a tagged attempt read); those are receipt evidence, not another key lookup or a retried mutation.
/// </summary>
internal static class SalesKeyReadProbe
{
    internal static bool IsKeyRead(DbCommand command, string attemptTable) =>
        command.CommandText.Contains(attemptTable, StringComparison.Ordinal)
        && !command.CommandText.Contains("[audit].[AuditEvents]", StringComparison.Ordinal)
        && !command.CommandText.Contains("-- sales.original-decision-receipt", StringComparison.Ordinal);
}
