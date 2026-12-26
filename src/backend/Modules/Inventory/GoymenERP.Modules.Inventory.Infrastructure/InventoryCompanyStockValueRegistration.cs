using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Modules.Inventory.Infrastructure;

/// <summary>
/// İP-08 / M1b owner read registration: the current company stock value port. It adds no route, no permission name (it
/// measures the existing <c>inventory.average-cost.read</c>) and no grant.
/// </summary>
public static class InventoryCompanyStockValueRegistration
{
    public static IServiceCollection AddInventoryCompanyStockValueRead(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<IInventoryCompanyStockValueReadPortV1, InventoryCompanyStockValueReadPort>();
        return services;
    }

    /// <summary>Q-19 owner read: whether a non-opening stock movement exists. No route, permission name or grant.</summary>
    public static IServiceCollection AddInventoryNonOpeningMovementRead(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddScoped<IInventoryNonOpeningMovementReadPortV1, InventoryNonOpeningMovementReadPort>();
        return services;
    }

    /// <summary>
    /// Q-19 küçük paket (a) owner read: the approved opening-count batches' counted-on dates (dates only). No route,
    /// permission name or grant.
    /// </summary>
    public static IServiceCollection AddInventoryApprovedOpeningCountDatesRead(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddScoped<IInventoryApprovedOpeningCountDatesReadPortV1, InventoryApprovedOpeningCountDatesReadPort>();
        return services;
    }

    /// <summary>
    /// Q-19 v2.4 owner fence: the opening approval holds the company's stock writes for its save and re-reads the
    /// non-opening movements and the stock value under that hold. No route, permission name or grant.
    /// </summary>
    public static IServiceCollection AddInventoryOpeningApprovalStockFence(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<IInventoryOpeningApprovalStockFencePortV1, InventoryOpeningApprovalStockFencePort>();
        return services;
    }
}
