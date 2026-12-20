using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Identity.UnitTests;

/// <summary>İP-15 / FNS-D142: the expense claim names are registered, company-wide, not Critical and granted to nobody.</summary>
public sealed class FinanceExpenseClaimPermissionRegistrationTests
{
    [Theory]
    [InlineData("finance.expense-claims.submit-own")]
    [InlineData("finance.expense-claims.manage")]
    [InlineData("finance.expense-claims.approve")]
    public void Expense_claim_names_are_registered_company_wide_not_critical_and_not_seeded(string permission)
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

    [Fact]
    public void Central_constants_carry_the_registered_names()
    {
        Assert.Equal("finance.expense-claims.submit-own", ErpPermissions.FinanceExpenseClaimsSubmitOwn);
        Assert.Equal("finance.expense-claims.manage", ErpPermissions.FinanceExpenseClaimsManage);
        Assert.Equal("finance.expense-claims.approve", ErpPermissions.FinanceExpenseClaimsApprove);
    }
}
