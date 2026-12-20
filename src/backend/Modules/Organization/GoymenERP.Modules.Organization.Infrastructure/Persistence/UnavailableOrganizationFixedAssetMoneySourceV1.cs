using GoymenERP.Modules.Organization.Application.Contracts;

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence;

/// <summary>
/// The module default of <see cref="IOrganizationFixedAssetMoneySourceV1"/>: no money profile source is wired, so every
/// amount is unavailable (fail closed: the 409 money-profile refusal, not stored under the key). The host replaces it with the Settings money profile adapter.
/// </summary>
internal sealed class UnavailableOrganizationFixedAssetMoneySourceV1 : IOrganizationFixedAssetMoneySourceV1
{
    public Task<OrganizationFixedAssetMoneyLookupV1> GetAsync(Guid companyId, Guid currencyId, DateOnly effectiveOn,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new OrganizationFixedAssetMoneyLookupV1(OrganizationFixedAssetMoneyOutcomeV1.Unavailable, null));
    }

    public IReadOnlyList<OrganizationFixedAssetChoiceV1> Currencies => [];
}
