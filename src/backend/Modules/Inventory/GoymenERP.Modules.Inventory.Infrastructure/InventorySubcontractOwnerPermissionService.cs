using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Modules.Inventory.Infrastructure;

/// <summary>
/// Q06: whoever sends transfers records a customer's permission (<see cref="ErpPermissions.InventoryStockTransferWrite"/>); whoever approves
/// subcontract orders decides it (<see cref="ErpPermissions.PurchasingOrdersApprove"/>), never the same person. Each is company-wide, measured
/// fresh before the store is called and again before it saves or answers.
/// </summary>
internal sealed class InventorySubcontractOwnerPermissionService(ICompanyContext company, ICurrentUser user, IErpAuthorityRevalidationService authority,
    IInventorySubcontractOwnerPermissionStoreV1 store, IInventorySubcontractOrderReadPortV1? orders = null) : IInventorySubcontractOwnerPermissionServiceV1
{
    private const string Write = ErpPermissions.InventoryStockTransferWrite;
    private const string Approve = ErpPermissions.PurchasingOrdersApprove;

    public async Task<InventorySubcontractOwnerPermissionResultV1> RecordAsync(RecordInventorySubcontractOwnerPermissionV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(transport);
        var scope = await RequireAsync(Write, null, cancellationToken);
        // The order may still wait for its own approval: its approver sees both.
        var order = await ReadOrderAsync(scope, request.SubcontractOrderId, cancellationToken);
        return await store.RecordSubcontractOwnerPermissionAsync(request, [.. order.MaterialLabelIds], By(transport, Write, scope),
            token => RequireAsync(Write, scope, token), cancellationToken);
    }

    public async Task<InventorySubcontractOwnerPermissionResultV1> DecideAsync(Guid permissionId, DecideInventorySubcontractOwnerPermissionV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(transport);
        var scope = await RequireAsync(Approve, null, cancellationToken);
        return await store.DecideSubcontractOwnerPermissionAsync(permissionId, request, By(transport, Approve, scope),
            token => RequireAsync(Approve, scope, token), cancellationToken);
    }

    public async Task<InventorySubcontractOwnerPermissionsV1> ReadAsync(Guid subcontractOrderId, CancellationToken cancellationToken = default) =>
        await ReadAsync(await MeasureAsync(Write, null, cancellationToken) is null ? Approve : Write, subcontractOrderId, cancellationToken);

    public Task<InventorySubcontractOwnerPermissionsV1> ReadWaitingAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(Approve, null, cancellationToken);

    private async Task<InventorySubcontractOwnerPermissionsV1> ReadAsync(string permission, Guid? orderId, CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(permission, null, cancellationToken);
        var read = await store.ReadSubcontractOwnerPermissionsAsync(orderId, scope.ActorId, cancellationToken);
        await RequireAsync(permission, scope, cancellationToken);
        return read;
    }

    private async Task<InventorySubcontractOrderV1> ReadOrderAsync(Scope scope, Guid orderId, CancellationToken cancellationToken)
    {
        if (orderId == Guid.Empty) throw new InventoryTransferException(400, InventoryTransferCodesV1.ValidationFailed);
        if (orders is null) throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable);
        InventorySubcontractOrderV1? order;
        try
        {
            order = await orders.ReadAsync(scope.CompanyId, orderId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable, exception);
        }

        if (order is null) throw new InventoryTransferException(422, InventoryTransferSubcontractCodesV1.OrderNotFound);
        return order.OrderId == orderId ? order : throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable);
    }

    private static InventoryCommandMetadata By(InventoryCommandMetadata transport, string permission, Scope scope) =>
        transport with { ActorId = scope.ActorId, PermissionCode = permission, RoleCodes = scope.RoleCodes };

    private async Task<Scope> RequireAsync(string permission, Scope? expected, CancellationToken cancellationToken) =>
        await MeasureAsync(permission, expected, cancellationToken) ?? throw Forbidden();

    private async Task<Scope?> MeasureAsync(string permission, Scope? expected, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId))
            throw new InventoryTransferException(401, InventoryTransferCodesV1.Unauthenticated);
        var scope = expected ?? new Scope(company.IsResolved ? company.CompanyId : Guid.Empty, user.UserId, []);
        if (scope.CompanyId == Guid.Empty || !Matches(scope)) throw Forbidden();
        var measured = await authority.RevalidatePermissionScopeAsync(permission, scope.CompanyId, cancellationToken);
        return measured.IsGranted && measured.IsCompanyWide && Matches(scope)
            ? scope with { RoleCodes = [.. measured.RoleCodes.Order(StringComparer.Ordinal)] } : null;
    }

    private bool Matches(Scope scope) => user.IsAuthenticated && string.Equals(user.UserId, scope.ActorId, StringComparison.Ordinal)
        && company.IsResolved && company.CompanyId == scope.CompanyId && user.CanAccessCompany(scope.CompanyId);

    private static InventoryTransferException Forbidden() => new(403, InventoryTransferCodesV1.Forbidden);

    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes);
}
