using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;

namespace GoymenERP.Modules.Inventory.Infrastructure;

/// <summary>
/// The list for whoever may see stock costs (<see cref="ErpPermissions.InventoryAverageCostRead"/>, company-wide), measured before
/// and after the read.
/// </summary>
internal sealed class InventoryWaitingShipmentCostService(ICompanyContext company, ICurrentUser user,
    IErpAuthorityRevalidationService authority, InventoryDbContext db) : IInventoryWaitingShipmentCostListV1
{
    public async Task<InventoryWaitingShipmentCostPageV1> ReadAsync(Guid? after = null, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(null, cancellationToken);
        if (after == Guid.Empty)
        {
            throw new InventoryWaitingShipmentCostException(400, InventoryWaitingShipmentCostCodesV1.InvalidQuery);
        }

        InventoryWaitingShipmentCostPageV1? page;
        try
        {
            page = await new InventoryWaitingShipmentCostReader(db).ReadAsync(scope.CompanyId, after,
                InventoryWaitingShipmentCostApiV1.PageSize, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw Unavailable(exception);
        }

        await RequireAsync(scope, cancellationToken);
        return page ?? throw new InventoryWaitingShipmentCostException(400, InventoryWaitingShipmentCostCodesV1.InvalidQuery);
    }

    private async Task<Scope> RequireAsync(Scope? expected, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId))
        {
            throw new InventoryWaitingShipmentCostException(expected is null ? 401 : 403);
        }

        if (!company.IsResolved || company.CompanyId == Guid.Empty)
        {
            throw new InventoryWaitingShipmentCostException(403);
        }

        var scope = new Scope(company.CompanyId, user.UserId);
        PermissionScope grant;
        try
        {
            grant = await authority.RevalidatePermissionScopeAsync(ErpPermissions.InventoryAverageCostRead, scope.CompanyId,
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw Unavailable(exception);
        }

        if (!grant.IsGranted || !grant.IsCompanyWide || expected is not null && expected != scope || !user.IsAuthenticated
            || user.UserId != scope.ActorId || !company.IsResolved || company.CompanyId != scope.CompanyId)
        {
            throw new InventoryWaitingShipmentCostException(403);
        }

        return scope;
    }

    private static InventoryWaitingShipmentCostException Unavailable(Exception exception) =>
        new(503, InventoryWaitingShipmentCostCodesV1.Unavailable, exception);

    private sealed record Scope(Guid CompanyId, string ActorId);
}
