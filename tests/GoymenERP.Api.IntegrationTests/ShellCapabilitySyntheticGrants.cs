using System.Net.Http.Json;
using GoymenERP.Api.Security;
using GoymenERP.Api.Shell;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// IP-27 shared helpers for the module shell grant matrices on a real SQL Server: a synthetic, isolated role with
/// exactly one permission in one company, assigned to a configured development user under one scope, written into the
/// test's own disposable database. Never a Sinan, role-package (ROL-D30) or production grant, never seeded.
/// </summary>
internal static class ShellCapabilitySyntheticGrants
{
    public static readonly Guid SyntheticSiteOfB = Guid.Parse("f1e11000-0000-4000-8000-0000000000b2");

    public static async Task GrantAsync(SqlServerRelationalApiFactory factory, string developmentUser, Guid company,
        string permission, AccessScopeType scopeType, Guid scopeId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var link = await dbContext.ExternalIdentities.SingleOrDefaultAsync(
            x => x.Issuer == BootstrapIdentityOptions.Issuer && x.Subject == developmentUser);
        Guid actor;
        if (link is null)
        {
            actor = Guid.NewGuid();
            dbContext.Users.Add(new UserAccount(actor, "Synthetic IP-27 shell user", null));
            dbContext.ExternalIdentities.Add(new ExternalIdentityLink(Guid.NewGuid(), actor, BootstrapIdentityOptions.Issuer, developmentUser));
        }
        else
        {
            actor = link.UserId;
        }

        var roleId = Guid.NewGuid();
        var role = new RoleDefinition(roleId, $"IP27-SHELL-{roleId:N}", "Synthetic IP-27 shell test role", true);
        role.AddPermission(permission);
        var assignment = new RoleAssignment(Guid.NewGuid(), actor, roleId, company, DateTimeOffset.UtcNow.AddMinutes(-1), null,
            approvedByUserId: null);
        assignment.AddScope(scopeType, scopeId);
        dbContext.Roles.Add(role);
        dbContext.RoleAssignments.Add(assignment);
        await dbContext.SaveChangesAsync();
    }

    public static async Task GrantAllAsync(SqlServerRelationalApiFactory factory, string developmentUser, Guid company,
        params string[] permissions)
    {
        foreach (var permission in permissions)
        {
            await GrantAsync(factory, developmentUser, company, permission, AccessScopeType.Company, company);
        }
    }

    public static async Task<string[]> CapabilitiesAsync(SqlServerRelationalApiFactory factory, string developmentUser,
        Guid company, IReadOnlyCollection<string> subset)
    {
        using var client = factory.CreateClientFor(developmentUser, company);
        var snapshot = (await client.GetFromJsonAsync<ShellCapabilitySnapshot>("/api/v1/shell/capabilities"))!;
        return [.. snapshot.Capabilities.Where(subset.Contains).Order(StringComparer.Ordinal)];
    }

    public static async Task<bool> ResolvesAsync(SqlServerRelationalApiFactory factory, string developmentUser, Guid company,
        string capability)
    {
        using var client = factory.CreateClientFor(developmentUser, company);
        var snapshot = (await client.GetFromJsonAsync<ShellCapabilitySnapshot>("/api/v1/shell/capabilities"))!;
        return snapshot.Capabilities.Contains(capability);
    }

    public static async Task DropAsync(SqlServerRelationalApiFactory factory, string baseConnection)
    {
        await factory.DisposeAsync();
        SqlConnection.ClearAllPools();
        await using var connection = new SqlConnection(baseConnection);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            IF DB_ID(N'{factory.DatabaseName}') IS NOT NULL
            BEGIN
                ALTER DATABASE [{factory.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [{factory.DatabaseName}];
            END
            """;
        await command.ExecuteNonQueryAsync();
    }
}
