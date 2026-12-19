using GoymenERP.Modules.Organization.Domain.Common;

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence;

/// <summary>One employee of a company (İP-15; insert-only). The code is fixed at creation; the rest lives in versions.</summary>
internal sealed class EmployeeRow : ICompanyOwnedRecord
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
}

/// <summary>One immutable version of an employee (insert-only). The latest version is the employee in force.</summary>
internal sealed class EmployeeVersionRow : ICompanyOwnedRecord
{
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public long Version { get; set; }
    public string Name { get; set; } = string.Empty;
    public Guid? UserId { get; set; }
    public bool Active { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}

internal sealed record EmployeeSnapshot(EmployeeRow Employee, EmployeeVersionRow? Latest);
