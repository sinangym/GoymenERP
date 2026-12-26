using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Modules.Inventory.Infrastructure;

/// <summary>
/// The authority fence of a changed cost class, measured fresh before the store is called and again before it saves or answers.
/// ASSUMPTION-URTD128-1: whoever records goods receipts gives goods the class nobody chose; whoever approves stock counts changes a class
/// that was given, as for an output's class (URTV6-1).
/// </summary>
internal sealed class InventoryStockCostClassChangeService(ICompanyContext company, ICurrentUser user,
    IErpAuthorityRevalidationService authority, IInventoryStockCostClassChangeStoreV1 store) : IInventoryStockCostClassChangeServiceV1
{
    public Task<InventoryStockCostClassChangeResultV1> GiveAsync(Guid labelId, GiveInventoryStockCostClassV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return StoreAsync(labelId, new(InventoryStockCostClassChangeKindV1.FirstClass, null, request.CostClass, request.Reason), transport,
            ErpPermissions.PurchasingGoodsReceiptsRecord, cancellationToken);
    }

    public Task<InventoryStockCostClassChangeResultV1> ChangeAsync(Guid labelId, ChangeInventoryStockCostClassV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        // The first class has its own command and its own permission.
        if (request.Kind == InventoryStockCostClassChangeKindV1.FirstClass || request.FromCostClass is null)
            throw new InventoryTransferException(400, InventoryTransferCodesV1.ValidationFailed);
        return StoreAsync(labelId, new(request.Kind, request.FromCostClass, request.ToCostClass, request.Reason), transport,
            ErpPermissions.InventoryStockCountApprove, cancellationToken);
    }

    public async Task<InventoryStockCostClassViewV1> ReadAsync(Guid labelId, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(ErpPermissions.InventoryLabelsRead, null, cancellationToken);
        await RequireAsync(ErpPermissions.InventoryBalancesRead, scope, cancellationToken);
        var view = await store.ReadStockCostClassAsync(labelId, cancellationToken);
        await RequireAsync(ErpPermissions.InventoryLabelsRead, scope, cancellationToken);
        await RequireAsync(ErpPermissions.InventoryBalancesRead, scope, cancellationToken);
        if (view is null) throw new InventoryTransferException(404, InventoryLabelGenealogyCodesV1.LabelNotFound);
        if (view.Command is null) return view;
        var measured = await authority.RevalidatePermissionScopeAsync(view.Command == InventoryStockCostClassCommandV1.Give
            ? ErpPermissions.PurchasingGoodsReceiptsRecord : ErpPermissions.InventoryStockCountApprove, scope.CompanyId, cancellationToken);
        return view with { Allowed = measured.IsGranted && measured.IsCompanyWide };
    }

    private async Task<InventoryStockCostClassChangeResultV1> StoreAsync(Guid labelId, InventoryStockCostClassMoveV1 move,
        InventoryCommandMetadata transport, string permission, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transport);
        var scope = await RequireAsync(permission, null, cancellationToken);
        return await store.ChangeStockCostClassAsync(labelId, move,
            transport with { ActorId = scope.ActorId, PermissionCode = permission, RoleCodes = scope.RoleCodes },
            token => RequireAsync(permission, scope, token), cancellationToken);
    }

    private async Task<Scope> RequireAsync(string permission, Scope? expected, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId))
            throw new InventoryTransferException(401, InventoryTransferCodesV1.Unauthenticated);
        var scope = expected ?? new Scope(company.IsResolved ? company.CompanyId : Guid.Empty, user.UserId, []);
        if (scope.CompanyId == Guid.Empty || !Matches(scope)) throw Forbidden();
        var measured = await authority.RevalidatePermissionScopeAsync(permission, scope.CompanyId, cancellationToken);
        return measured.IsGranted && measured.IsCompanyWide && Matches(scope)
            ? scope with { RoleCodes = [.. measured.RoleCodes.Order(StringComparer.Ordinal)] } : throw Forbidden();
    }

    private bool Matches(Scope scope) => user.IsAuthenticated && string.Equals(user.UserId, scope.ActorId, StringComparison.Ordinal)
        && company.IsResolved && company.CompanyId == scope.CompanyId && user.CanAccessCompany(scope.CompanyId);

    private static InventoryTransferException Forbidden() => new(403, InventoryTransferCodesV1.Forbidden);

    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes);
}
