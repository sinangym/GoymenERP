using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Organization.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence;

public sealed partial class OrganizationCompanyOpeningV1
{
    // The same explicit group operation as the existing pending-company setup list; no operational access.
    public async Task<CompanySetupStatusCompaniesV1> ReadStatusCompaniesAsync(int pageIndex, CancellationToken cancellationToken = default)
    {
        const int pageSize = 25;
        if (pageIndex < 0 || pageIndex > int.MaxValue / pageSize) throw new ArgumentException("Invalid page index.");
        var scope = await RequireAsync(CompanySetupGroupOperationV1.AssignFirstAdmin, null, cancellationToken);
        var rows = await database.Companies.AsNoTracking().OrderBy(company => company.Code).ThenBy(company => company.Id)
            .Skip(pageIndex * pageSize).Take(pageSize + 1)
            .Select(company => new CompanySetupCompanyV1(company.Id, company.Code, company.LegalName,
                company.LifecycleState, company.Version)).ToListAsync(cancellationToken);
        await StillAsync(scope, null, cancellationToken);
        return new(pageIndex, rows.Count > pageSize, rows.Take(pageSize).ToArray());
    }
}
