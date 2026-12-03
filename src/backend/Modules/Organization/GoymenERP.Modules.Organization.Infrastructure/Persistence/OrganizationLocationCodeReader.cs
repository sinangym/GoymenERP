using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Organization.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence;

/// <summary>
/// One tenant-filtered, no-tracking batch read of location identities by code (P2-b). This module read carries no user
/// permission: the consuming module authorizes its own command.
/// </summary>
internal sealed class OrganizationLocationCodeReader(
    OrganizationDbContext dbContext,
    ICompanyContext companyContext)
    : IOrganizationLocationCodeReaderV1
{
    private const int MaximumCodes = 1000;
    private const int MaximumCodeLength = 64;

    public async Task<IReadOnlyList<OrganizationLocationCodeV1>> ReadAsync(
        Guid companyId,
        IReadOnlyCollection<string> locationCodes,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequireCompany(companyId);
        ArgumentNullException.ThrowIfNull(locationCodes);

        // Snapshot once so the validated batch is exactly the batch translated into the one SQL query.
        var requested = locationCodes.ToArray();
        if (requested.Length is < 1 or > MaximumCodes
            || requested.Any(code => string.IsNullOrWhiteSpace(code) || code.Length > MaximumCodeLength || code != code.Trim())
            || requested.Distinct(StringComparer.OrdinalIgnoreCase).Count() != requested.Length)
        {
            throw new OrganizationLocationCodeQueryException();
        }

        var rows = await dbContext.Locations
            .AsNoTracking()
            .Where(location => requested.Contains(location.Code))
            .OrderBy(location => location.Code)
            .Select(location => new OrganizationLocationCodeV1(
                location.Id,
                location.Code,
                location.IsActive,
                location.IsExternal))
            .ToListAsync(cancellationToken);

        // Query filters protect the SQL read; this second live fence keeps captured rows from being released if the
        // request company changed while the query awaited.
        RequireCompany(companyId);
        return rows;
    }

    private void RequireCompany(Guid companyId)
    {
        if (!companyContext.IsResolved
            || companyContext.CompanyId == Guid.Empty
            || companyId == Guid.Empty
            || companyId != companyContext.CompanyId)
        {
            throw new OrganizationCompanyContextMismatchException();
        }
    }
}
