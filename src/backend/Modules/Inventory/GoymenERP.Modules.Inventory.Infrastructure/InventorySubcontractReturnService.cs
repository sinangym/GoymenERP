using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;

namespace GoymenERP.Modules.Inventory.Infrastructure;

/// <summary>
/// LOJ-D33: the authority fence of returns from a subcontractor, measured fresh before the store is called and again before it saves or
/// answers. ASSUMPTION-LOJD33-1: whoever may receive transfers says whether the goods came back unprocessed.
/// </summary>
internal sealed class InventorySubcontractReturnService(ICompanyContext company, ICurrentUser user,
    IErpAuthorityRevalidationService authority, IInventorySubcontractReturnStoreV1 store) : IInventorySubcontractReturnServiceV1
{
    private const string Permission = ErpPermissions.InventoryStockTransferWrite;

    public async Task<InventorySubcontractReturnResultV1> ReviewAsync(Guid transferId, Guid lineId, ReviewInventorySubcontractReturnV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transport);
        var scope = await RequireAsync(null, cancellationToken);
        return await store.ReviewSubcontractReturnAsync(transferId, lineId, request,
            transport with { ActorId = scope.ActorId, PermissionCode = Permission, RoleCodes = scope.RoleCodes },
            token => RequireAsync(scope, token), cancellationToken);
    }

    public async Task<InventoryOpenSubcontractReturnsV1> ReadOpenAsync(CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(null, cancellationToken);
        var open = await store.ReadOpenSubcontractReturnsAsync(cancellationToken);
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

/// <summary>Purchasing's order against what this module sent and got back.</summary>
internal sealed class InventorySubcontractOrderRemainingReadPort(InventoryStore store, ICompanyContext company,
    IInventorySubcontractOrderReadPortV1? orders) : IInventorySubcontractOrderRemainingReadPortV1
{
    public async Task<InventorySubcontractOrderRemainingV1?> ReadAsync(Guid companyId, Guid subcontractOrderId, CancellationToken cancellationToken = default)
    {
        if (orders is null || companyId == Guid.Empty || !company.IsResolved || company.CompanyId != companyId) throw Unavailable();
        try
        {
            if (await orders.ReadAsync(companyId, subcontractOrderId, cancellationToken) is not { } order) return null;
            if (order.OrderId != subcontractOrderId) throw Unavailable();
            var products = await store.ReadSubcontractRemainingAsync(subcontractOrderId, order.Materials, cancellationToken);
            return new(order.OrderId, order.IsApproved, order.IsOpen, [.. products.Select(row => new InventorySubcontractOrderRemainingProductV1(
                row.ProductId, Text(row.OrderedKg), Text(row.SentKg), Text(row.ReturnedKg), Text(row.RemainingKg)))]);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or InventoryTransferException))
        {
            throw Unavailable(exception);
        }
    }

    private static string Text(decimal kilograms) => Kilograms.Of(kilograms).ToString();

    private static InventoryTransferException Unavailable(Exception? inner = null) => new(503, InventoryTransferCodesV1.Unavailable, inner);
}
