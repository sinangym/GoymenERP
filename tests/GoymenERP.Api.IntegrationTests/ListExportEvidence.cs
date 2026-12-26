using System.Net;
using System.Text;
using GoymenERP.Api.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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

    /// <summary>A synthetic company-wide role of exactly these permissions for a development user; answers that person's user id.</summary>
    public static async Task<string> GrantAsync(SqlServerRelationalApiFactory factory, string developmentUser, Guid company, params string[] permissions)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var actor = (await context.ExternalIdentities.SingleOrDefaultAsync(x => x.Issuer == BootstrapIdentityOptions.Issuer && x.Subject == developmentUser))?.UserId;
        if (actor is null)
        {
            actor = Guid.NewGuid();
            context.Users.Add(new UserAccount(actor.Value, "SENTETIK list reader", null));
            context.ExternalIdentities.Add(new ExternalIdentityLink(Guid.NewGuid(), actor.Value, BootstrapIdentityOptions.Issuer, developmentUser));
        }

        var role = new RoleDefinition(Guid.NewGuid(), $"LIST-X-{Guid.NewGuid():N}", "SENTETIK list reader", true);
        foreach (var permission in permissions) role.AddPermission(permission);
        var assignment = new RoleAssignment(Guid.NewGuid(), actor.Value, role.Id, company, DateTimeOffset.UtcNow.AddMinutes(-1), null, approvedByUserId: null);
        assignment.AddScope(AccessScopeType.Company, company);
        context.Roles.Add(role);
        context.RoleAssignments.Add(assignment);
        await context.SaveChangesAsync();
        return actor.Value.ToString("D");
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
