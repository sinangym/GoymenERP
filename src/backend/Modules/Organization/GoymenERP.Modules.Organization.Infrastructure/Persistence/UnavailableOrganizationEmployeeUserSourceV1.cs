using GoymenERP.Modules.Organization.Application.Contracts;

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence;

/// <summary>The module default: no Identity source is wired, so a user link is unavailable (fail closed).</summary>
internal sealed class UnavailableOrganizationEmployeeUserSourceV1 : IOrganizationEmployeeUserSourceV1
{
    public Task<bool?> IsActiveMemberAsync(Guid companyId, string actorId, Guid userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<bool?>(null);
    }

    public Task<OrganizationEmployeeUserChoicesViewV1?> SearchAsync(Guid companyId, string actorId, string? query,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<OrganizationEmployeeUserChoicesViewV1?>(null);
    }

    public Task<IReadOnlyDictionary<Guid, string>?> ResolveAsync(Guid companyId, string actorId, IReadOnlyList<Guid> userIds,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyDictionary<Guid, string>?>(null);
    }
}
