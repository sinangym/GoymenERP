namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// One cost center of a company (İP-15 / FNS-D145; insert-only). Level, department kind, parent and code are fixed when the cost center is
/// created and never change; the name and the active state live in <see cref="CostCenterVersionRow"/>.
/// </summary>
internal sealed class CostCenterRow
{
    public Guid CompanyId { get; set; }
    public Guid EntryId { get; set; }
    public string Level { get; set; } = string.Empty;
    public string? DepartmentKind { get; set; }
    public Guid? ParentEntryId { get; set; }
    public string Code { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
}

/// <summary>One immutable version of a cost center (insert-only). The latest version is the name and state in force.</summary>
internal sealed class CostCenterVersionRow
{
    public Guid CompanyId { get; set; }
    public Guid EntryId { get; set; }
    public long Version { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool Active { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}

/// <summary>A cost center with its latest version, as the reads return it.</summary>
internal sealed record CostCenterSnapshot(CostCenterRow Entry, CostCenterVersionRow? Latest);
