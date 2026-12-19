using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.SettingsRuntime;

/// <summary>
/// İP-15 / FNS-D152: the host adapter that answers Organization's fixed asset class question from the Settings owner's
/// reference list (<see cref="ISettingsReferenceListReaderV1"/>, kind FixedAssetClass). It carries no authority; the Settings
/// access refusal (another company, no user) and every other failure answer <c>Unavailable</c> (fail closed).
/// </summary>
internal sealed class OrganizationFixedAssetClassSourceV1(ISettingsReferenceListReaderV1 reader) : IOrganizationFixedAssetClassSourceV1
{
    public async Task<OrganizationFixedAssetClassOutcomeV1> GetAsync(Guid companyId, Guid classId,
        CancellationToken cancellationToken)
    {
        SettingsReferenceListLookupV1 lookup;
        try
        {
            lookup = await reader.GetAsync(companyId, SettingsReferenceListKindV1.FixedAssetClass, classId, cancellationToken);
        }
        catch (SettingsPrerequisiteException)
        {
            return OrganizationFixedAssetClassOutcomeV1.Unavailable;
        }

        return lookup.Outcome switch
        {
            SettingsReferenceListLookupOutcomeV1.Found => OrganizationFixedAssetClassOutcomeV1.Found,
            SettingsReferenceListLookupOutcomeV1.NotFound => OrganizationFixedAssetClassOutcomeV1.NotFound,
            SettingsReferenceListLookupOutcomeV1.Inactive => OrganizationFixedAssetClassOutcomeV1.Inactive,
            _ => OrganizationFixedAssetClassOutcomeV1.Unavailable,
        };
    }

    public async Task<IReadOnlyList<OrganizationFixedAssetChoiceV1>?> ListActiveAsync(Guid companyId,
        CancellationToken cancellationToken)
    {
        try
        {
            var list = await reader.ListAsync(companyId, SettingsReferenceListKindV1.FixedAssetClass, cancellationToken);
            return list.Enabled && list.CompanyId == companyId
                ? list.Entries.Where(entry => entry.Active)
                    .Select(entry => new OrganizationFixedAssetChoiceV1(entry.Id, entry.Code, entry.Name))
                    .ToArray()
                : null;
        }
        catch (SettingsPrerequisiteException)
        {
            return null;
        }
    }
}
