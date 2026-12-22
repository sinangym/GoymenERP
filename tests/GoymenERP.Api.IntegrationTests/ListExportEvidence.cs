using System.Net;
using System.Text;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-039: what the real-SQL tests of the exported lists read back: the file's lines, and the record with its audit event.</summary>
internal static class ListExportEvidence
{
    public static async Task<string[]> CsvAsync(HttpClient client, string path)
    {
        using var response = await client.PostAsync(path, null);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync()).TrimStart('\uFEFF').TrimEnd().Split("\r\n");
    }

    public static async Task RefusedAsync(HttpClient client, string path, HttpStatusCode status)
    {
        using var refused = await client.PostAsync(path, null);
        Assert.True(status == refused.StatusCode, $"{path}: {refused.StatusCode} {await refused.Content.ReadAsStringAsync()}");
    }

    /// <summary>List, rows, filters, columns and read right of every export record that has its audit event, oldest first.</summary>
    public static async Task<(string List, int Rows, string Filters, string Columns, string Right)[]> RecordsAsync(string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand("""
            SELECT e.[ReportId], e.[RowCount], e.[ParametersJson], e.[ColumnsJson], a.[PermissionCode]
            FROM [reporting].[ExportRecords] e
            JOIN [audit].[AuditEvents] a ON a.[CompanyId] = e.[CompanyId] AND a.[EntityId] = CONVERT(nvarchar(36), e.[Id])
                AND a.[EventType] = 'reporting.list.exported.v1' AND a.[ActorId] = CONVERT(nvarchar(36), e.[ActorUserId])
            ORDER BY e.[RecordedAtUtc]
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var records = new List<(string, int, string, string, string)>();
        while (await reader.ReadAsync())
        {
            records.Add((reader.GetString(0), reader.GetInt32(1), reader.GetString(2), reader.GetString(3), reader.GetString(4)));
        }

        return [.. records];
    }
}
