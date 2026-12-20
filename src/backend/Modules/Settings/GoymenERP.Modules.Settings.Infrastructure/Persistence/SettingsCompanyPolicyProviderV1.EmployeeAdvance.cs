using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// İP-15 3b-1 (S28.2): the advance policy in force for the caller's company. No recorded version is Missing (an advance can
/// be drafted, never approved); an unreadable or malformed one is Unavailable. Nothing is defaulted.
/// </summary>
public sealed partial class SettingsCompanyPolicyProviderV1 : ISettingsEmployeeAdvancePolicyProviderV1
{
    public async Task<SettingsEmployeeAdvancePolicyReadV1> GetEmployeeAdvancePolicyAsync(Guid companyId,
        CancellationToken cancellationToken = default)
    {
        var actor = _currentUser.UserId;
        CompanyPolicyVersionRow? row;
        try
        {
            row = await LatestAsync(companyId, CompanyPolicyKeysV1.FinanceEmployeeAdvancePolicy, cancellationToken);
            RequireAccess(companyId, cancellationToken);
        }
        catch (SettingsPrerequisiteException)
        {
            return new(SettingsEmployeeAdvancePolicyOutcomeV1.Unavailable, null, null, null, 0);
        }

        if (actor != _currentUser.UserId) return new(SettingsEmployeeAdvancePolicyOutcomeV1.Unavailable, null, null, null, 0);
        if (row is null) return new(SettingsEmployeeAdvancePolicyOutcomeV1.Missing, null, null, null, 0);
        if (!SettingsCompanyPolicyAdministration.ValidAdvance(row))
            return new(SettingsEmployeeAdvancePolicyOutcomeV1.Unavailable, null, null, null, 0);
        return new(SettingsEmployeeAdvancePolicyOutcomeV1.Available, row.CurrencyId, row.AmountText, row.WholeNumberValue, row.Version);
    }
}
