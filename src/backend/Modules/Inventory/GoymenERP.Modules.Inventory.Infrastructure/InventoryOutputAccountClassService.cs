using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Modules.Inventory.Infrastructure;

/// <summary>
/// The authority fence of an output's accounting class, measured fresh before the store is called and again before it saves or answers.
/// ASSUMPTION-URTV6-1: whoever approves stock counts gives the class nobody chose when the output was recorded.
/// </summary>
internal sealed class InventoryOutputAccountClassService(ICompanyContext company, ICurrentUser user,
    IErpAuthorityRevalidationService authority, IInventoryOutputAccountClassStoreV1 store) : IInventoryOutputAccountClassServiceV1
{
    private const string Permission = ErpPermissions.InventoryStockCountApprove;

    public async Task<InventoryOutputAccountClassResultV1> SetAsync(Guid labelId, SetInventoryOutputAccountClassV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transport);
        var scope = await RequireAsync(null, cancellationToken);
        return await store.SetOutputAccountClassAsync(labelId, request,
            transport with { ActorId = scope.ActorId, PermissionCode = Permission, RoleCodes = scope.RoleCodes },
            token => RequireAsync(scope, token), cancellationToken);
    }

    public async Task<InventoryOutputsWithoutAccountClassV1> ReadOpenAsync(CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(null, cancellationToken);
        var open = await store.ReadOutputsWithoutAccountClassAsync(cancellationToken);
        await RequireAsync(scope, cancellationToken);
        return open;
    }

    private async Task<Scope> RequireAsync(Scope? expected, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId))
            throw new InventoryTransferException(401, InventoryTransferCodesV1.Unauthenticated);
        var scope = expected ?? new Scope(company.IsResolved ? company.CompanyId : Guid.Empty, user.UserId, []);
        if (scope.CompanyId == Guid.Empty || !Matches(scope)) throw Forbidden();
        var measured = await authority.RevalidatePermissionScopeAsync(Permission, scope.CompanyId, cancellationToken);
        return measured.IsGranted && measured.IsCompanyWide && Matches(scope)
            ? scope with { RoleCodes = [.. measured.RoleCodes.Order(StringComparer.Ordinal)] } : throw Forbidden();
    }

    private bool Matches(Scope scope) => user.IsAuthenticated && string.Equals(user.UserId, scope.ActorId, StringComparison.Ordinal)
        && company.IsResolved && company.CompanyId == scope.CompanyId && user.CanAccessCompany(scope.CompanyId);

    private static InventoryTransferException Forbidden() => new(403, InventoryTransferCodesV1.Forbidden);

    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes);
}
