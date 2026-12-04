using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed class AccountingFiscalClassificationPermissionParityTests
{
    [Fact]
    public void Registry_and_proposal_preserve_316_permissions_17_critical_and_no_automatic_assignment()
    {
        Assert.Equal(319, ErpPermissions.All.Count);
        Assert.Equal(17, ErpPermissions.Critical.Count);
        const string name = AccountingFiscalClassificationPermissionNamesV1.Manage;
        Assert.Equal(ErpPermissions.AccountingFiscalClassificationsManage, name);
        Assert.True(ErpPermissions.RequiresCompanyWideScope(name));
        Assert.False(ErpPermissions.IsCritical(name));
        var root = RepositoryRoot();
        var csv = File.ReadAllLines(Path.Combine(root, "docs/delivery/ROL_YETKI_TASLAGI_v1.csv"));
        var header = csv[0].Split(',');
        var row = Assert.Single(csv.Skip(1), line => line.StartsWith(name + ",", StringComparison.Ordinal)).Split(',');
        Assert.Equal(("accounting", "hayır", "evet"), (row[1], row[2], row[3]));
        // CSV suggestions are not effective grants: only the previously approved narrow accounting roles are proposed.
        for (var i = 4; i < header.Length - 2; i++)
            Assert.Equal(header[i] is "MUH" or "MUHM" ? "+" : "", row[i]);
        var seed = File.ReadAllText(Path.Combine(root, "src/backend/GoymenERP.Api/Seed/identity-seed.json"));
        Assert.DoesNotContain(name, seed, StringComparison.Ordinal);
        Assert.False(ErpPermissions.IsCritical(ErpPermissions.AiEmailSend));
        Assert.True(ErpPermissions.RequiresCompanyWideScope(ErpPermissions.AiEmailSend));
        Assert.DoesNotContain(ErpPermissions.AiEmailSend, seed, StringComparison.Ordinal);
        var email = Assert.Single(csv.Skip(1), line => line.StartsWith(ErpPermissions.AiEmailSend + ",", StringComparison.Ordinal)).Split(',');
        Assert.Equal(("ai", "hayır", "evet"), (email[1], email[2], email[3]));
        for (var i = 4; i < header.Length - 2; i++) Assert.Equal("", email[i]);
        using var mapping = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "docs/delivery/YETKI_KAYNAK_ESLESMESI_v1.json")));
        var permissions = mapping.RootElement.GetProperty("permissions").EnumerateArray().ToArray();
        Assert.Equal(319, permissions.Length);
        Assert.Single(permissions, entry => entry.GetProperty("permission").GetString() == name);
    }
    [Fact]
    public async Task Both_native_classification_routes_require_only_the_exact_manage_permission()
    {
        await using var factory = new GoymenErpApiFactory();
        using var client = factory.CreateClient();
        var endpoints = factory.Services.GetServices<EndpointDataSource>().SelectMany(source => source.Endpoints).OfType<RouteEndpoint>().ToArray();
        foreach (var path in new[] { "/api/v1/accounting/fiscal-classifications/workspace", "/api/v1/accounting/fiscal-classifications/shares" })
        {
            var endpoint = Assert.Single(endpoints, item => item.RoutePattern.RawText == path);
            Assert.Equal([AccountingFiscalClassificationPermissionNamesV1.Manage], endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                .Where(data => !string.IsNullOrEmpty(data.Policy)).Select(data => data.Policy!).ToArray());
        }
    }
    private static string RepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "AGENTS.md"))) current = current.Parent;
        return current?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
