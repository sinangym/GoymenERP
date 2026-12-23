namespace GoymenERP.Modules.Organization.Application.Contracts;

/// <summary><c>ExternalKind</c>: <c>Subcontractor</c>, <c>Storage</c>, or null (internal, or an external card without a chosen kind).</summary>
public sealed record OrganizationTransferDestinationV1(
    Guid LocationId,
    bool IsActive,
    bool IsExternal,
    Guid? OperatorPartyId,
    long LocationVersion,
    string? ExternalKind = null);

public interface IOrganizationTransferDestinationSourceV1
{
    Task<OrganizationTransferDestinationV1?> ReadAsync(
        Guid companyId,
        Guid locationId,
        CancellationToken cancellationToken = default);
}
