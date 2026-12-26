using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Modules.Inventory.Infrastructure;

/// <summary>
/// Z-05 preview: the opening batch's own authority check under the existing opening cost submit permission, the pure file
/// reader, and the same check again after the read (a grant revoked meanwhile releases nothing). Nothing is stored.
/// </summary>
public sealed class InventoryOpeningCostFilePreviewService(ICompanyContext companyContext, ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority) : IInventoryOpeningCostFilePreviewServiceV1
{
    public async Task<InventoryOpeningCostFilePreviewV1> PreviewAsync(string fileName, byte[] content, CancellationToken cancellationToken = default)
    {
        var (companyId, actorId) = await RequireAsync(cancellationToken);
        var name = (fileName ?? "").Trim();
        if (name.Length is 0 or > InventoryOpeningCostFileApiV1.FileNameMaximumLength || name.Any(char.IsControl))
            throw new InventoryOpeningCostFileException(InventoryOpeningCostFileCodesV1.FileInvalid);
        var preview = InventoryOpeningCostFileReader.Read(companyId, content ?? []);
        var again = await RequireAsync(cancellationToken);
        if (again.CompanyId != companyId || !string.Equals(again.ActorId, actorId, StringComparison.Ordinal))
            throw new InventoryOpeningCostFileAccessException(403);
        return preview;
    }

    private async Task<(Guid CompanyId, string ActorId)> RequireAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId)) throw new InventoryOpeningCostFileAccessException(401);
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || !currentUser.CanAccessCompany(companyContext.CompanyId))
            throw new InventoryOpeningCostFileAccessException(403);
        var permission = InventoryPermissionManifestV1.OpeningCostSubmit;
        if (!ErpPermissions.IsKnown(permission)) throw new InventoryOpeningCostFileAccessException(503);
        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        var granted = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (!granted.IsGranted || !granted.IsCompanyWide || !companyContext.IsResolved || companyContext.CompanyId != companyId
            || !string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal))
            throw new InventoryOpeningCostFileAccessException(403);
        return (companyId, actorId);
    }
}
