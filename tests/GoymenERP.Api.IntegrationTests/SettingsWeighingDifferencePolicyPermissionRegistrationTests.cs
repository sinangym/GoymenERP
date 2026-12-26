using GoymenERP.Api.LogisticsRuntime;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed class SettingsWeighingDifferencePolicyPermissionRegistrationTests
{
    [Fact]
    public void Weighing_difference_policy_authority_is_registered_once_and_company_wide_without_a_seeded_grant()
    {
        const string permission = SettingsWeighingDifferencePolicyPermissionsV1.Manage;
        Assert.Equal("settings.weighing-difference-policies.manage", permission);
        Assert.True(ErpPermissions.IsKnown(permission));
        Assert.Single(ErpPermissions.All, value => value == permission);
        Assert.True(ErpPermissions.RequiresCompanyWideScope(permission));
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) directory = directory.Parent;
        Assert.NotNull(directory);
        Assert.DoesNotContain(permission, File.ReadAllText(Path.Combine(directory.FullName,
            "src/backend/GoymenERP.Api/Seed/identity-seed.json")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_host_reads_the_rate_from_Settings_instead_of_the_unavailable_default()
    {
        await using var factory = new GoymenErpApiFactory();
        using var scope = factory.Services.CreateScope();
        Assert.IsType<SettingsWeighingDifferencePolicyAdapter>(
            Assert.Single(scope.ServiceProvider.GetServices<ILogisticsWeighingDifferencePolicyReadPortV1>()));
    }
}
