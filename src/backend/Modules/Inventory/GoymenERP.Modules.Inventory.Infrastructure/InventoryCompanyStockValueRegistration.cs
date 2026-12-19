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
}
