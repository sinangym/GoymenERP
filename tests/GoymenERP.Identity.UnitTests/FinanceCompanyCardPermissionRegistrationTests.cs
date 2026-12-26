using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Identity.UnitTests;

/// <summary>FNS-D201 (E-42): the four company card names are registered company-wide, not Critical and never seeded.</summary>
public sealed class FinanceCompanyCardPermissionRegistrationTests
{
    [Theory]
    [InlineData("finance.company-cards.read")]
    [InlineData("finance.company-cards.propose")]
    [InlineData("finance.company-cards.approve")]
    [InlineData("finance.company-cards.record")]
    public void Each_company_card_name_is_registered_company_wide_without_a_critical_classification_or_seed_grant(string permission)
    {
        Assert.True(ErpPermissions.IsKnown(permission));
        Assert.Single(ErpPermissions.All, name => name == permission);
        Assert.True(ErpPermissions.RequiresCompanyWideScope(permission));
        Assert.False(ErpPermissions.IsCritical(permission));
        const string seed = "src/backend/GoymenERP.Api/Seed/identity-seed.json";
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, seed))) directory = directory.Parent;
        Assert.NotNull(directory);
        Assert.DoesNotContain(permission, File.ReadAllText(Path.Combine(directory.FullName, seed)), StringComparison.Ordinal);
    }
}
