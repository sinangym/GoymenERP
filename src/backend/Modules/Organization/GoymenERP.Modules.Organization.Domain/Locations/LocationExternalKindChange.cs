using GoymenERP.Modules.Organization.Domain.Common;

namespace GoymenERP.Modules.Organization.Domain.Locations;

/// <summary>One change of an external warehouse's kind: old, new, who, when and why. Append-only.</summary>
public sealed class LocationExternalKindChange : ICompanyOwnedRecord
{
    public LocationExternalKindChange(Guid companyId, Guid locationId, long locationVersion, ExternalWarehouseKind? previousKind,
        ExternalWarehouseKind kind, string changedBy, DateTimeOffset changedAtUtc, string reason)
    {
        CompanyId = companyId;
        LocationId = locationId;
        LocationVersion = locationVersion;
        PreviousKind = previousKind;
        Kind = kind;
        ChangedBy = changedBy;
        ChangedAtUtc = changedAtUtc;
        Reason = reason;
    }

    private LocationExternalKindChange()
    {
    }

    public Guid CompanyId { get; private set; }

    public Guid LocationId { get; private set; }

    /// <summary>The location's version after the change.</summary>
    public long LocationVersion { get; private set; }

    public ExternalWarehouseKind? PreviousKind { get; private set; }

    public ExternalWarehouseKind Kind { get; private set; }

    public string ChangedBy { get; private set; } = string.Empty;

    public DateTimeOffset ChangedAtUtc { get; private set; }

    public string Reason { get; private set; } = string.Empty;
}
