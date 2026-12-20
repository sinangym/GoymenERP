using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M3: the real-host helpers the transition-stop SQL facts share — a SENTETIK role grant for a development user in
/// one company, a command POST with its own Idempotency-Key, and a group switch through the Settings route.
/// </summary>
internal static class TransitionStopSqlSupport
{
    public static async Task GrantAsync(SqlServerRelationalApiFactory factory, string developmentUser, Guid company,
        params string[] permissions)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var link = await database.ExternalIdentities.SingleOrDefaultAsync(row =>
            row.Issuer == GoymenERP.Api.Security.BootstrapIdentityOptions.Issuer && row.Subject == developmentUser);
        var actor = link?.UserId ?? Guid.NewGuid();
        if (link is null)
        {
            database.Users.Add(new UserAccount(actor, "SENTETIK M3 kullanıcısı", null));
            database.ExternalIdentities.Add(new ExternalIdentityLink(Guid.NewGuid(), actor,
                GoymenERP.Api.Security.BootstrapIdentityOptions.Issuer, developmentUser));
        }

        var roleId = Guid.NewGuid();
        var role = new RoleDefinition(roleId, $"M3-{roleId:N}", "SENTETIK M3 rolü", true);
        foreach (var permission in permissions) role.AddPermission(permission);
        var assignment = new RoleAssignment(Guid.NewGuid(), actor, roleId, company, DateTimeOffset.UtcNow.AddMinutes(-1), null,
            approvedByUserId: null);
        assignment.AddScope(AccessScopeType.Company, company);
        database.Roles.Add(role);
        database.RoleAssignments.Add(assignment);
        await database.SaveChangesAsync();
    }

    public static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key ?? "SENTETIK-m3-" + Guid.NewGuid().ToString("N"));
        request.Headers.Add("X-Correlation-Id", "m3-" + Guid.NewGuid().ToString("N"));
        return await client.SendAsync(request);
    }

    /// <summary>
    /// K3 review P2: the 423 body as written on the wire matches the committed OpenAPI schema
    /// <c>TransitionGroupStoppedProblemContract</c> exactly — every required member present, no member outside its
    /// properties, each of the documented JSON type, <c>code</c> matching its pattern and every group in its enum.
    /// </summary>
    public static void AssertMatchesStoppedSchema(JsonElement body)
    {
        var schema = StoppedSchema.Value.RootElement;
        var properties = schema.GetProperty("properties");
        Assert.Equal(JsonValueKind.Object, body.ValueKind);
        foreach (var required in schema.GetProperty("required").EnumerateArray())
            Assert.True(body.TryGetProperty(required.GetString()!, out _), $"423 body lacks required '{required.GetString()}'.");
        foreach (var member in body.EnumerateObject())
        {
            Assert.True(properties.TryGetProperty(member.Name, out var property), $"423 body member '{member.Name}' is not in the schema.");
            var type = property.GetProperty("type").GetString();
            Assert.Equal(type switch
            {
                "string" => JsonValueKind.String,
                "integer" => JsonValueKind.Number,
                "array" => JsonValueKind.Array,
                _ => throw new InvalidOperationException($"Unexpected schema type '{type}' for '{member.Name}'."),
            }, member.Value.ValueKind);
            if (property.TryGetProperty("pattern", out var pattern))
                Assert.Matches(new Regex(pattern.GetString()!, RegexOptions.CultureInvariant), member.Value.GetString()!);
            if (type == "array")
            {
                var allowed = property.GetProperty("items").GetProperty("enum").EnumerateArray().Select(item => item.GetString()).ToArray();
                Assert.True(member.Value.GetArrayLength() >= property.GetProperty("minItems").GetInt32());
                Assert.All(member.Value.EnumerateArray(), item => Assert.Contains(item.GetString(), allowed));
            }
        }
    }

    private static readonly Lazy<JsonDocument> StoppedSchema = new(() =>
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "GoymenERP.slnx"))) directory = directory.Parent;
        var path = Path.Combine(directory?.FullName ?? throw new DirectoryNotFoundException("GoymenERP repository root was not found."),
            "contracts", "openapi", "goymen-erp-v1.json");
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        return JsonDocument.Parse(document.RootElement.GetProperty("components").GetProperty("schemas")
            .GetProperty("TransitionGroupStoppedProblemContract").GetRawText());
    });

    public static async Task SwitchAsync(HttpClient client, string path, object body)
    {
        using var response = await PostAsync(client, "/api/v1/settings/company-policies/transition-control/" + path, body);
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, $"{response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }
}
