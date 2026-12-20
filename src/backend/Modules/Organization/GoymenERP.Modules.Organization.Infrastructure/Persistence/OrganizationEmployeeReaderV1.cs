using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Organization.Application.Contracts;

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence;

/// <summary>
/// The host's <see cref="IOrganizationEmployeeReaderV1"/>: the server-resolved company's employees and their latest versions.
/// No Organization permission is applied (the consumer authorizes its own read). Another company or no user is
/// <see cref="UnauthorizedAccessException"/>; an unreadable store or malformed data is <c>Unavailable</c>.
/// </summary>
internal sealed class OrganizationEmployeeReaderV1(OrganizationDbContext database, ICompanyContext companyContext,
    ICurrentUser currentUser) : IOrganizationEmployeeReaderV1
{
    public async Task<OrganizationEmployeeLookupV1> GetAsync(Guid companyId, Guid employeeId,
        CancellationToken cancellationToken = default)
    {
        RequireAccess(companyId, cancellationToken);
        if (employeeId == Guid.Empty)
        {
            return new OrganizationEmployeeLookupV1(OrganizationEmployeeLookupOutcomeV1.NotFound, null);
        }

        try
        {
            var snapshot = await OrganizationEmployeeReads.LoadOneAsync(database, employeeId, cancellationToken);
            return snapshot is null
                ? new OrganizationEmployeeLookupV1(OrganizationEmployeeLookupOutcomeV1.NotFound, null)
                : Answer(snapshot, companyId);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new OrganizationEmployeeLookupV1(OrganizationEmployeeLookupOutcomeV1.Unavailable, null);
        }
    }

    public async Task<OrganizationEmployeeLookupV1> FindByUserAsync(Guid companyId, Guid userId,
        CancellationToken cancellationToken = default)
    {
        RequireAccess(companyId, cancellationToken);
        if (userId == Guid.Empty)
        {
            return new OrganizationEmployeeLookupV1(OrganizationEmployeeLookupOutcomeV1.NotFound, null);
        }

        try
        {
            var linked = (await OrganizationEmployeeReads.LoadAsync(database, cancellationToken))
                .Where(snapshot => snapshot.Latest is { Active: true } latest && latest.UserId == userId)
                .ToArray();
            return linked.Length switch
            {
                0 => new OrganizationEmployeeLookupV1(OrganizationEmployeeLookupOutcomeV1.NotFound, null),
                1 => Answer(linked[0], companyId),
                _ => new OrganizationEmployeeLookupV1(OrganizationEmployeeLookupOutcomeV1.Unavailable, null),
            };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new OrganizationEmployeeLookupV1(OrganizationEmployeeLookupOutcomeV1.Unavailable, null);
        }
    }

    public async Task<IReadOnlyList<OrganizationEmployeeV1>?> ListActiveAsync(Guid companyId,
        CancellationToken cancellationToken = default)
    {
        RequireAccess(companyId, cancellationToken);
        try
        {
            var employees = new List<OrganizationEmployeeV1>();
            foreach (var snapshot in await OrganizationEmployeeReads.LoadAsync(database, cancellationToken))
            {
                if (snapshot.Latest is not { Active: true })
                {
                    continue;
                }

                var answer = Answer(snapshot, companyId);
                if (answer.Outcome != OrganizationEmployeeLookupOutcomeV1.Found || answer.Employee is null)
                {
                    return null;
                }

                employees.Add(answer.Employee);
            }

            return employees.OrderBy(employee => employee.Code, StringComparer.Ordinal).ToArray();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    private static OrganizationEmployeeLookupV1 Answer(EmployeeSnapshot snapshot, Guid companyId)
    {
        if (snapshot.Latest is not { Version: > 0 } latest || snapshot.Employee.CompanyId != companyId
            || latest.CompanyId != companyId || string.IsNullOrWhiteSpace(latest.Name)
            || !OrganizationEmployeeService.IsCode(snapshot.Employee.Code))
        {
            return new OrganizationEmployeeLookupV1(OrganizationEmployeeLookupOutcomeV1.Unavailable, null);
        }

        var employee = new OrganizationEmployeeV1(snapshot.Employee.Id, snapshot.Employee.Code, latest.Name, latest.UserId,
            latest.Active, latest.Version);
        return new OrganizationEmployeeLookupV1(
            latest.Active ? OrganizationEmployeeLookupOutcomeV1.Found : OrganizationEmployeeLookupOutcomeV1.Inactive, employee);
    }

    private void RequireAccess(Guid companyId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId) || !companyContext.IsResolved
            || companyContext.CompanyId == Guid.Empty || companyId != companyContext.CompanyId
            || !currentUser.CanAccessCompany(companyId))
        {
            throw new UnauthorizedAccessException();
        }
    }
}
