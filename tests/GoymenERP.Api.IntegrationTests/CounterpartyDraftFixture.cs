using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// KIM-D63: every manual cari is born a draft, and the newest Counterparty forward fix (AddPartyDraftLifecycle, THROW
/// 52799) refuses its Down while a draft exists. A real-SQL fact that measures an OLDER barrier therefore takes its
/// synthetic cari out of draft first; this is an isolated-database precondition only (52799 keeps its own fact).
/// </summary>
internal static class CounterpartyDraftFixture
{
    public static async Task LeaveDraftAsync(string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE [counterparty].[Parties] SET [IsDraft] = 0 WHERE [IsDraft] = 1;";
        await command.ExecuteNonQueryAsync();
    }
}
