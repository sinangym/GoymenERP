using GoymenERP.Api.ManufacturingRuntime;
using GoymenERP.Api.ProductRuntime;
using GoymenERP.Modules.Identity.Infrastructure.Services;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Infrastructure.Persistence;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

public sealed class ManufacturingCostRuntimeCompositionTests
{
    [Fact]
    public async Task Enabling_Product_after_host_composition_resolves_the_Manufacturing_command_graph_without_starting_another_host()
    {
        ServiceDescriptor[]? captured = null;
        await using var original = new GoymenErpApiFactory();
        await using var normal = original.WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services => captured = services.ToArray()));
        // Initialize only the existing in-memory host. The captured registrations are
        // unchanged; the diagnostic composition below has no host or running services.
        _ = normal.Services;
        IServiceCollection clone = new ServiceCollection();
        foreach (var descriptor in captured ?? throw new InvalidOperationException("Final test registrations were not captured."))
            clone.Add(descriptor);

        const string testingConnection = "Server=testing;Database=testing;User Id=testing;Password=testing;";
        // Match Manufacturing Run.StartAsync's late Product-runtime enablement and
        // the SQL factory's final price-list composition, without opening SQL.
        clone.RemoveAll<ProductRuntimeOptions>();
        clone.AddSingleton(new ProductRuntimeOptions(testingConnection,
            new ProductPilotIssuerBinding(Guid.NewGuid(), Guid.NewGuid()), new byte[32]));
        SqlServerRelationalApiFactory.EnsureFinalProductPriceListHostComposition(clone, testingConnection);
        await using var provider = clone.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await using var scope = provider.CreateAsyncScope();
        Assert.Same(scope.ServiceProvider.GetRequiredService<ProductReadStore>(),
            scope.ServiceProvider.GetRequiredService<IProductSalesRecordReader>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ManufacturingCommandService>());
    }

    [Fact]
    public async Task The_normal_host_uses_actual_cost_readers_and_one_order_store_and_generation_host_per_scope()
    {
        await using var factory = new GoymenErpApiFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var store = services.GetRequiredService<ManufacturingStore>();
        Assert.Same(store, services.GetRequiredService<IManufacturingNonKgInputStoreV1>());
        Assert.Same(store, services.GetRequiredService<IManufacturingCostGenerationStoreV1>());
        Assert.Same(store, services.GetRequiredService<IManufacturingOrderReopeningStoreV1>());
        var host = services.GetRequiredService<ManufacturingCostGenerationHost>();
        Assert.Same(host, services.GetRequiredService<IManufacturingClosedOrderCostRecognitionPortV1>());
        Assert.Same(host, services.GetRequiredService<IManufacturingOrderReopeningInventoryPortV1>());
        Assert.IsType<ManufacturingInventoryCostMovementReader>(services.GetRequiredService<IManufacturingCostMovementReadPortV1>());
        Assert.IsType<ManufacturingInputRatePriorityReaderV1>(services.GetRequiredService<IManufacturingInputRatePriorityReadPortV1>());
        Assert.IsType<ManufacturingSettingsScrapCostPolicyReader>(services.GetRequiredService<IManufacturingScrapCostPolicyReadPortV1>());
        Assert.IsType<ManufacturingScrapUsdRateReader>(services.GetRequiredService<IManufacturingScrapUsdRateReadPortV1>());
        Assert.IsType<ManufacturingCostCompositionSourceV1>(services.GetRequiredService<IManufacturingScrapCostDistributionSourceV1>());
        Assert.IsType<ManufacturingScrapCostDistributionPort>(services.GetRequiredService<IManufacturingScrapCostDistributionPortV1>());
        Assert.IsType<ManufacturingProductionCostPort>(services.GetRequiredService<IManufacturingProductionCostPortV2>());
        Assert.IsType<ManufacturingReopeningAccountingPeriodStatusPortV1>(services.GetRequiredService<IManufacturingReopeningAccountingPeriodStatusPortV1>());
        Assert.NotNull(services.GetRequiredService<ManufacturingInventoryCostGenerationFactoryV1>());
        Assert.NotNull(services.GetRequiredService<ManufacturingCommandService>());
    }
}
