using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// P2-f1b (FNS-D134; SINAN-CEVAP 7555933914 item 3): the five given cheque / promissory-note names are the Finance
/// owner's strings, registered once, company-wide and not Critical. Registration grants nothing: no role, seed or
/// user receives them here (grant is a human gate).
/// </summary>
public sealed class FinanceGivenInstrumentPermissionRegistrationTests
{
    public static TheoryData<string, string> Permissions => new()
    {
        { FinancePermissionNames.GivenInstrumentRead, ErpPermissions.FinanceGivenInstrumentRead },
        { FinancePermissionNames.GivenInstrumentAmountRead, ErpPermissions.FinanceGivenInstrumentAmountRead },
        { FinancePermissionNames.GivenInstrumentIssue, ErpPermissions.FinanceGivenInstrumentIssue },
        { FinancePermissionNames.GivenInstrumentPay, ErpPermissions.FinanceGivenInstrumentPay },
        { FinancePermissionNames.GivenInstrumentStatusChange, ErpPermissions.FinanceGivenInstrumentStatusChange },
    };

    [Theory]
    [MemberData(nameof(Permissions))]
    public void Owner_names_are_registered_once_company_wide_and_not_critical(
        string ownerName,
        string centralName)
    {
        Assert.Equal(ownerName, centralName);
        Assert.Single(ErpPermissions.All, permission => permission == ownerName);
        Assert.True(ErpPermissions.RequiresCompanyWideScope(ownerName));
        Assert.False(ErpPermissions.IsCritical(ownerName));
    }
}
