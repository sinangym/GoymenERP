using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.SettingsRuntime;

/// <summary>
/// İP-15 (Sinan #1189 7874116494): the host adapter that answers Organization's acquisition-amount question from the Settings
/// money profile of <see cref="OrganizationFixedAssetAcquisitionV1.OperationV1"/>. Only an active profile of the same company,
/// currency and operation in force on the date is <c>Found</c>. No authored profile, or none active on the date, is
/// <c>NotFound</c> (a business answer). A Settings read failure or malformed answer (another company, a bad scale) is
/// <c>Unavailable</c>; a Settings access denial is <see cref="UnauthorizedAccessException"/>. No scale is invented.
/// </summary>
internal sealed class OrganizationFixedAssetMoneySourceV1(ISettingsPrerequisiteProvider profiles) : IOrganizationFixedAssetMoneySourceV1
{
    /// <summary>The Settings money currency identities (the authoring catalog's list); a profile is still required per currency.</summary>
    public IReadOnlyList<OrganizationFixedAssetChoiceV1> Currencies { get; } = MoneyProfileAuthoringCatalogV1.Currencies
        .Select(currency => new OrganizationFixedAssetChoiceV1(currency.CurrencyId, currency.Code, currency.DisplayLabel))
        .ToArray();

    private const string AccessDenied = "settings_access_denied";

    public async Task<OrganizationFixedAssetMoneyLookupV1> GetAsync(Guid companyId, Guid currencyId, DateOnly effectiveOn,
        CancellationToken cancellationToken)
    {
        MoneyProfileV1 profile;
        try
        {
            profile = await profiles.GetMoneyProfileAsync(currencyId, OrganizationFixedAssetAcquisitionV1.OperationV1,
                effectiveOn, cancellationToken);
        }
        catch (SettingsPrerequisiteException exception) when (exception.Code == SettingsPrerequisiteCodesV1.MoneyProfileNotFound)
        {
            return Answer(OrganizationFixedAssetMoneyOutcomeV1.NotFound);
        }
        catch (SettingsPrerequisiteException exception) when (exception.Code == AccessDenied)
        {
            throw new UnauthorizedAccessException();
        }
        catch (SettingsPrerequisiteException)
        {
            return Answer(OrganizationFixedAssetMoneyOutcomeV1.Unavailable);
        }

        if (profile.CompanyId != companyId || profile.CurrencyId != currencyId
            || !string.Equals(profile.Operation, OrganizationFixedAssetAcquisitionV1.OperationV1, StringComparison.Ordinal)
            || profile.Scale is < 0 or > GoymenERP.BuildingBlocks.Monetary.Money.MaximumScale || profile.CurrencyCode.Length != 3)
        {
            return Answer(OrganizationFixedAssetMoneyOutcomeV1.Unavailable);
        }

        return profile.IsActive && profile.EffectiveFrom <= effectiveOn
            && (profile.EffectiveThrough is not { } through || through >= effectiveOn)
            ? new OrganizationFixedAssetMoneyLookupV1(OrganizationFixedAssetMoneyOutcomeV1.Found,
                new OrganizationFixedAssetMoneyProfileV1(currencyId, profile.CurrencyCode, profile.Scale,
                    profile.Profile.ProfileId, profile.Profile.Version))
            : Answer(OrganizationFixedAssetMoneyOutcomeV1.NotFound);
    }

    private static OrganizationFixedAssetMoneyLookupV1 Answer(OrganizationFixedAssetMoneyOutcomeV1 outcome) => new(outcome, null);
}
