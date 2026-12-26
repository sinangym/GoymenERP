using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Modules.Inventory.Infrastructure;

/// <summary>
/// SAT-D546: the authority fence of customer-return goods, company-wide and measured fresh before the store is called and again before
/// it saves or answers. ASSUMPTION-SATD546-1: until a permission of its own is registered, deciding asks for
/// <see cref="ErpPermissions.InventoryStockCountApprove"/>, the approval of a changed stock.
/// </summary>
internal sealed class InventoryCustomerReturnStockService(ICompanyContext company, ICurrentUser user,
    IErpAuthorityRevalidationService authority, IInventoryCustomerReturnStockStoreV1 store) : IInventoryCustomerReturnStockServiceV1
{
    public async Task<InventoryCustomerReturnStockResultV1> DecideAsync(Guid customerReturnId, DecideInventoryCustomerReturnStockV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default)
    {
        const string permission = ErpPermissions.InventoryStockCountApprove;
        var scope = await RequireAsync(permission, null, cancellationToken);
        return await store.DecideCustomerReturnStockAsync(customerReturnId, request, Derived(transport, permission, scope),
            token => RequireAsync(permission, scope, token), cancellationToken);
    }

    public async Task<InventoryCustomerReturnStockV1> ReadAsync(Guid customerReturnId, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(ErpPermissions.InventoryBalancesRead, null, cancellationToken);
        var stock = await store.ReadCustomerReturnStockAsync(customerReturnId, cancellationToken);
        await RequireAsync(ErpPermissions.InventoryBalancesRead, scope, cancellationToken);
        return stock ?? throw new InventoryCustomerReturnStockException(404, InventoryCustomerReturnStockCodesV1.NotFound);
    }

    public async Task<InventoryOpenCustomerReturnStocksV1> ReadOpenAsync(CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(ErpPermissions.InventoryBalancesRead, null, cancellationToken);
        var open = await store.ReadOpenCustomerReturnStocksAsync(cancellationToken);
        await RequireAsync(ErpPermissions.InventoryBalancesRead, scope, cancellationToken);
        return open;
    }

    private static InventoryCommandMetadata Derived(InventoryCommandMetadata transport, string permission, Scope scope) =>
        transport with { ActorId = scope.ActorId, PermissionCode = permission, RoleCodes = scope.RoleCodes };

    private async Task<Scope> RequireAsync(string permission, Scope? expected, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId))
        {
            throw new InventoryCustomerReturnStockException(401, InventoryCustomerReturnStockCodesV1.Unauthenticated);
        }

        var scope = expected ?? new Scope(company.CompanyId, user.UserId, []);
        if (scope.CompanyId == Guid.Empty || !Matches(scope))
        {
            throw Forbidden();
        }

        var measured = await authority.RevalidatePermissionScopeAsync(permission, scope.CompanyId, cancellationToken);
        return measured.IsGranted && measured.IsCompanyWide && Matches(scope)
            ? scope with { RoleCodes = [.. measured.RoleCodes.Order(StringComparer.Ordinal)] }
            : throw Forbidden();
    }

    private bool Matches(Scope scope) => user.IsAuthenticated && string.Equals(user.UserId, scope.ActorId, StringComparison.Ordinal)
        && company.IsResolved && company.CompanyId == scope.CompanyId && user.CanAccessCompany(scope.CompanyId);

    private static InventoryCustomerReturnStockException Forbidden() => new(403, InventoryCustomerReturnStockCodesV1.Forbidden);

    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes);
}
