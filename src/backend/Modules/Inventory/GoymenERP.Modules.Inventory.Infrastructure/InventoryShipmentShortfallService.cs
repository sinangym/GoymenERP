using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Modules.Inventory.Infrastructure;

/// <summary>
/// SAT-D531: the authority fence of the short shipment weights. Whoever may ship may ask
/// (<see cref="ErpPermissions.LogisticsShipmentsRecord"/>); the Satış Müdürü (SAT-D542) decides and reads the
/// waiting list (<see cref="ErpPermissions.LogisticsWeighingDifferencesApprove"/>; who holds it is a grant). Each is company-wide,
/// measured fresh before the store is called and again before it saves or answers.
/// </summary>
internal sealed class InventoryShipmentShortfallService(ICompanyContext company, ICurrentUser user,
    IErpAuthorityRevalidationService authority, IInventoryShipmentShortfallStoreV1 store) : IInventoryShipmentShortfallServiceV1
{
    public async Task<InventoryShipmentShortfallResultV1> RecordAsync(RecordInventoryShipmentShortfallV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default)
    {
        const string permission = ErpPermissions.LogisticsShipmentsRecord;
        var scope = await RequireAsync(permission, null, cancellationToken);
        return await store.RecordShipmentShortfallAsync(request, Derived(transport, permission, scope),
            token => RequireAsync(permission, scope, token), cancellationToken);
    }

    public async Task<InventoryShipmentShortfallResultV1> DecideAsync(Guid shortfallId, DecideInventoryShipmentShortfallV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default)
    {
        const string permission = ErpPermissions.LogisticsWeighingDifferencesApprove;
        var scope = await RequireAsync(permission, null, cancellationToken);
        return await store.DecideShipmentShortfallAsync(shortfallId, request, Derived(transport, permission, scope),
            token => RequireAsync(permission, scope, token), cancellationToken);
    }

    public async Task<InventoryPendingShipmentShortfallsV1> ReadPendingAsync(CancellationToken cancellationToken = default)
    {
        const string permission = ErpPermissions.LogisticsWeighingDifferencesApprove;
        var scope = await RequireAsync(permission, null, cancellationToken);
        var pending = await store.ReadPendingShipmentShortfallsAsync(cancellationToken);
        await RequireAsync(permission, scope, cancellationToken);
        return pending;
    }

    private static InventoryCommandMetadata Derived(InventoryCommandMetadata transport, string permission, Scope scope) =>
        transport with { ActorId = scope.ActorId, PermissionCode = permission, RoleCodes = scope.RoleCodes };

    private async Task<Scope> RequireAsync(string permission, Scope? expected, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId))
        {
            throw new InventoryShipmentShortfallException(401, InventoryShipmentShortfallCodesV1.Unauthenticated);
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

    private static InventoryShipmentShortfallException Forbidden() => new(403, InventoryShipmentShortfallCodesV1.Forbidden);

    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes);
}
