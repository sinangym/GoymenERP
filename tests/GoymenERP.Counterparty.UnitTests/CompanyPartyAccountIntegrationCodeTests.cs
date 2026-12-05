using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;

namespace GoymenERP.Counterparty.UnitTests;

/// <summary>
/// KIM-D72: the account's integration (Mikro) code is set, replaced and cleared through one method that reports whether
/// anything changed; only a real change moves the account version. The owner's permission name is the catalogue's.
/// </summary>
public sealed class CompanyPartyAccountIntegrationCodeTests
{
    [Fact]
    public void The_owner_permission_name_is_the_registered_company_wide_non_critical_catalogue_name()
    {
        Assert.Equal(ErpPermissions.CounterpartyAccountsIntegrationCodeUpdate, CounterpartyIntegrationCodePermissionsV1.Update);
        Assert.True(ErpPermissions.IsKnown(CounterpartyIntegrationCodePermissionsV1.Update));
        Assert.True(ErpPermissions.RequiresCompanyWideScope(CounterpartyIntegrationCodePermissionsV1.Update));
        Assert.False(ErpPermissions.IsCritical(CounterpartyIntegrationCodePermissionsV1.Update));
    }

    [Fact]
    public void Only_a_real_change_moves_the_version_and_blank_clears_the_code()
    {
        var account = new CompanyPartyAccount(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), PartyRole.Customer);
        Assert.Null(account.ExternalIntegrationCode);
        Assert.Equal(1, account.Version);

        Assert.True(account.SetExternalIntegrationCode("  120.01.001  "));
        Assert.Equal("120.01.001", account.ExternalIntegrationCode);
        Assert.Equal(2, account.Version);

        Assert.False(account.SetExternalIntegrationCode("120.01.001 "));
        Assert.Equal(2, account.Version);

        Assert.True(account.SetExternalIntegrationCode("120.01.002"));
        Assert.Equal(3, account.Version);

        Assert.True(account.SetExternalIntegrationCode("   "));
        Assert.Null(account.ExternalIntegrationCode);
        Assert.Equal(4, account.Version);

        Assert.False(account.SetExternalIntegrationCode(null));
        Assert.Equal(4, account.Version);
    }

    [Fact]
    public void A_code_longer_than_the_column_is_refused_and_leaves_the_account_as_it_was()
    {
        var account = new CompanyPartyAccount(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), PartyRole.Supplier, "320.01");
        Assert.Throws<ArgumentOutOfRangeException>(() => account.SetExternalIntegrationCode(
            new string('K', CompanyPartyAccount.ExternalIntegrationCodeMaximumLength + 1)));
        Assert.Equal("320.01", account.ExternalIntegrationCode);
        Assert.Equal(1, account.Version);
        Assert.True(account.SetExternalIntegrationCode(new string('K', CompanyPartyAccount.ExternalIntegrationCodeMaximumLength)));
    }

    [Fact]
    public void The_purchase_code_is_its_own_field_and_only_its_real_change_moves_the_version()
    {
        // KIM-D92: the sales code keeps its field; the purchase code is set, replaced and cleared beside it, and the same
        // value may stand in both (KIM-D101).
        var account = new CompanyPartyAccount(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            PartyRole.Customer | PartyRole.Supplier, "120.01.001", " 120.01.001 ");
        Assert.Equal("120.01.001", account.ExternalIntegrationCode);
        Assert.Equal("120.01.001", account.ExternalPurchaseIntegrationCode);
        Assert.Equal(1, account.Version);

        Assert.True(account.SetExternalPurchaseIntegrationCode("320.01.001"));
        Assert.Equal(("120.01.001", "320.01.001", 2L),
            (account.ExternalIntegrationCode, account.ExternalPurchaseIntegrationCode, account.Version));
        Assert.False(account.SetExternalPurchaseIntegrationCode(" 320.01.001"));
        Assert.Equal(2, account.Version);
        Assert.True(account.SetExternalPurchaseIntegrationCode(""));
        Assert.Null(account.ExternalPurchaseIntegrationCode);
        Assert.Equal("120.01.001", account.ExternalIntegrationCode);
        Assert.Equal(3, account.Version);
        Assert.Throws<ArgumentOutOfRangeException>(() => account.SetExternalPurchaseIntegrationCode(
            new string('K', CompanyPartyAccount.ExternalIntegrationCodeMaximumLength + 1)));
        Assert.Null(account.ExternalPurchaseIntegrationCode);
        Assert.Equal(3, account.Version);
    }
}
