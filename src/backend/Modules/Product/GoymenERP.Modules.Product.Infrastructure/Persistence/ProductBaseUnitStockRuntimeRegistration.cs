using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

/// <summary>Registers a distinct typed V2 owner behind the existing host runtime predicate. Creates no family, profile,
/// card, permission, grant, stock or live flag. V1's steel/kg port and composition stay unchanged.</summary>
public static class ProductBaseUnitStockRuntimeRegistration
{
    public static IServiceCollection AddProductBaseUnitStockSelection(this IServiceCollection services,
        Func<IServiceProvider, bool> runtimeEnabled)
    {
        ArgumentNullException.ThrowIfNull(runtimeEnabled);
        services.AddScoped<IProductStockEligibilityV2>(provider => runtimeEnabled(provider)
            ? new ProductStockEligibilityService(provider.GetRequiredService<ICompanyContext>(), provider.GetRequiredService<ICurrentUser>(),
                provider.GetRequiredService<IErpAuthorityRevalidationService>(), provider.GetRequiredService<IProductSalesRecordReader>(),
                provider.GetRequiredService<IProductFamilyRequirementPolicyV1>(), provider.GetRequiredService<ProductUnitProfileAdapter>(),
                provider.GetRequiredService<IProductFamilyDefinitionSourceV2>())
            : new UnavailableBaseUnitStock());
        return services;
    }
    private sealed class UnavailableBaseUnitStock : IProductStockEligibilityV2
    {
        public Task<ProductStockEligibilityV2> EvaluateBaseUnitAsync(ProductStockSelectionV1 selection, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromException<ProductStockEligibilityV2>(new ProductOperationException("product_runtime_unconfigured", 503));
        }
    }
}
