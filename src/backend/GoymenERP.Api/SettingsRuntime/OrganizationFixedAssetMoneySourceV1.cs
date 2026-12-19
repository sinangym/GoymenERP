using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.SettingsRuntime;

/// <summary>
/// İP-15 (Sinan #1189 7874116494): the host adapter that answers Organization's acquisition-amount question from the Settings
/// money profile of <see cref="OrganizationFixedAssetAcquisitionV1.OperationV1"/>. Only an active profile of the same company,
/// currency and operation in force on the date is answered; everything else (no authored profile, another company, a
/// Settings refusal) is <c>null</c> (fail closed). No scale is invented.
/// </summary>
internal sealed class OrganizationFixedAssetMoneySourceV1(ISettingsPrerequisiteProvider profiles) : IOrganizationFixedAssetMoneySourceV1
{
    /// <summary>The Settings money currency identities (the authoring catalog's list); a profile is still required per currency.</summary>
    public IReadOnlyList<OrganizationFixedAssetChoiceV1> Currencies { get; } = MoneyProfileAuthoringCatalogV1.Currencies
        .Select(currency => new OrganizationFixedAssetChoiceV1(currency.CurrencyId, currency.Code, currency.DisplayLabel))
        .ToArray();

    public async Task<OrganizationFixedAssetMoneyProfileV1?> GetAsync(Guid companyId, Guid currencyId, DateOnly effectiveOn,
        CancellationToken cancellationToken)
    {
        MoneyProfileV1 profile;
        try
        {
            profile = await profiles.GetMoneyProfileAsync(currencyId, OrganizationFixedAssetAcquisitionV1.OperationV1,
                effectiveOn, cancellationToken);
        }
        catch (SettingsPrerequisiteException)
        {
            return null;
        }

        return profile.CompanyId == companyId && profile.CurrencyId == currencyId
            && string.Equals(profile.Operation, OrganizationFixedAssetAcquisitionV1.OperationV1, StringComparison.Ordinal)
            && profile.IsActive && profile.EffectiveFrom <= effectiveOn
            && (profile.EffectiveThrough is not { } through || through >= effectiveOn)
            && profile.Scale is >= 0 and <= 28 && profile.CurrencyCode.Length == 3
            ? new OrganizationFixedAssetMoneyProfileV1(currencyId, profile.CurrencyCode, profile.Scale,
                profile.Profile.ProfileId, profile.Profile.Version)
            : null;
    }
}
