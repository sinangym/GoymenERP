using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence;

/// <summary>The employee reads the service and the reader share; every query runs under the company query filter.</summary>
internal static class OrganizationEmployeeReads
{
    public static async Task<EmployeeSnapshot[]> LoadAsync(OrganizationDbContext database, CancellationToken cancellationToken)
    {
        var employees = await database.Employees.AsNoTracking().ToArrayAsync(cancellationToken);
        if (employees.Length == 0)
        {
            return [];
        }

        var versions = await database.EmployeeVersions.AsNoTracking().ToArrayAsync(cancellationToken);
        var latest = versions.GroupBy(version => version.EmployeeId)
            .ToDictionary(group => group.Key, group => group.MaxBy(version => version.Version)!);
        return employees.OrderBy(employee => employee.Code, StringComparer.Ordinal)
            .Select(employee => new EmployeeSnapshot(employee, latest.GetValueOrDefault(employee.Id)))
            .ToArray();
    }

    public static async Task<EmployeeSnapshot?> LoadOneAsync(OrganizationDbContext database, Guid employeeId,
        CancellationToken cancellationToken)
    {
        var employee = await database.Employees.AsNoTracking().SingleOrDefaultAsync(row => row.Id == employeeId, cancellationToken);
        if (employee is null)
        {
            return null;
        }

        var latest = await database.EmployeeVersions.AsNoTracking()
            .Where(version => version.EmployeeId == employeeId)
            .OrderByDescending(version => version.Version)
            .FirstOrDefaultAsync(cancellationToken);
        return new EmployeeSnapshot(employee, latest);
    }
}
