using GoymenERP.Modules.Organization.Application.Contracts;

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence;

/// <summary>
/// The module default of <see cref="IOrganizationFixedAssetClassSourceV1"/>: no class source is wired, so every class is
/// unavailable (fail closed). The host replaces it with the Settings reference list adapter.
/// </summary>
internal sealed class UnavailableOrganizationFixedAssetClassSourceV1 : IOrganizationFixedAssetClassSourceV1
{
    public Task<OrganizationFixedAssetClassOutcomeV1> GetAsync(Guid companyId, Guid classId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(OrganizationFixedAssetClassOutcomeV1.Unavailable);
    }

    public Task<IReadOnlyList<OrganizationFixedAssetChoiceV1>?> ListActiveAsync(Guid companyId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<OrganizationFixedAssetChoiceV1>?>(null);
    }
}
