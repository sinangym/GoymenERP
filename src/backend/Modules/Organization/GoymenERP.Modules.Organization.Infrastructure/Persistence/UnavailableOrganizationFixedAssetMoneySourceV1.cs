using GoymenERP.Modules.Organization.Application.Contracts;

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence;

/// <summary>
/// The module default of <see cref="IOrganizationFixedAssetMoneySourceV1"/>: no money profile source is wired, so every
/// amount is refused (fail closed). The host replaces it with the Settings money profile adapter.
/// </summary>
internal sealed class UnavailableOrganizationFixedAssetMoneySourceV1 : IOrganizationFixedAssetMoneySourceV1
{
    public Task<OrganizationFixedAssetMoneyProfileV1?> GetAsync(Guid companyId, Guid currencyId, DateOnly effectiveOn,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<OrganizationFixedAssetMoneyProfileV1?>(null);
    }

    public IReadOnlyList<OrganizationFixedAssetChoiceV1> Currencies => [];
}
