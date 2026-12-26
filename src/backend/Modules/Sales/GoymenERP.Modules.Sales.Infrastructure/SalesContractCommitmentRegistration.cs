using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Modules.Sales.Infrastructure;

/// <summary>
/// AG-079 / AG-108 / AG-109 (SAT-D524, DEC-SAL-003, K-04): the bağlantı and shipment request services over the Sales store, kept out of
/// <see cref="SalesModuleExtensions"/>, whose <c>AddSalesModule</c> calls it once at its end. The delivery owner's read port (Logistics) is optional: without it the S figures
/// are null, a closed order's allocation is not released and a shipment request revision/withdrawal is 503 (never guessed).
/// </summary>
public static class SalesContractCommitmentRegistration
{
    public static IServiceCollection AddSalesContractCommitmentsAndShipmentRequests(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<ISalesContractCommitmentStore>(serviceProvider => serviceProvider.GetRequiredService<SalesStore>());
        services.AddScoped<ISalesShipmentRequestStore>(serviceProvider => serviceProvider.GetRequiredService<SalesStore>());
        services.AddScoped<ISalesShipmentRequestReadPortV1>(serviceProvider => serviceProvider.GetRequiredService<SalesStore>());
        // AG-110 Option 3: the per-line hold Logistics asks before loading or shipping (fail-closed answer, read-only).
        services.AddScoped<ISalesShipmentRequestHoldReadPortV1, SalesShipmentRequestHoldReadPort>();
        // A4 / S29: the verified conversion of a shipment recorded in another unit, over the host's Product card conversion (exact
        // and on the line's own card version only; otherwise unknown → the bağlantı waits).
        services.TryAddScoped<ISalesShippedQuantityConversionPortV1>(serviceProvider => new SalesProductShippedQuantityConversion(
            serviceProvider.GetService<GoymenERP.Modules.Product.Application.Contracts.IProductPurchaseUnitConversionV1>(),
            serviceProvider.GetRequiredService<ISalesOrderDraftStore>(), serviceProvider.GetRequiredService<TimeProvider>()));
        services.AddScoped<ISalesContractCommitmentService>(CreateContractCommitmentService);
        services.AddScoped<ISalesShipmentRequestService>(CreateShipmentRequestService);
        return services;
    }

    // The company context is resolved, never registered (the architecture guard of SalesModuleExtensions' factories).
    private static SalesContractCommitmentService CreateContractCommitmentService(IServiceProvider serviceProvider) =>
        new(
            serviceProvider.GetRequiredService<ICompanyContext>(),
            serviceProvider.GetRequiredService<ICurrentUser>(),
            serviceProvider.GetRequiredService<IErpAuthorityRevalidationService>(),
            serviceProvider.GetRequiredService<ICorrelationContext>(),
            serviceProvider.GetRequiredService<ISalesContractCommitmentStore>(),
            serviceProvider.GetRequiredService<ISalesContractStore>(),
            serviceProvider.GetRequiredService<ISalesOrderDraftStore>(),
            serviceProvider.GetRequiredService<TimeProvider>(),
            serviceProvider.GetService<ISalesOrderDeliveryReadPortV1>(),
            serviceProvider.GetRequiredService<ISalesShipmentRequestStore>(),
            serviceProvider.GetService<ISalesOrderAllocationReadPortV1>(),
            // A4 / S29: optional verified conversion of a shipment recorded in another unit; absent → that shipment is unknown (waits).
            serviceProvider.GetService<ISalesShippedQuantityConversionPortV1>(),
            // SAT-D561: Logistics' accepted returns; absent → "iade edilen" is not known and the share's floor stays the shipped total.
            serviceProvider.GetService<ISalesOrderCustomerReturnReadPortV1>());

    private static SalesShipmentRequestService CreateShipmentRequestService(IServiceProvider serviceProvider) =>
        new(
            serviceProvider.GetRequiredService<ICompanyContext>(),
            serviceProvider.GetRequiredService<ICurrentUser>(),
            serviceProvider.GetRequiredService<IErpAuthorityRevalidationService>(),
            serviceProvider.GetRequiredService<ICorrelationContext>(),
            serviceProvider.GetRequiredService<ISalesShipmentRequestStore>(),
            serviceProvider.GetRequiredService<ISalesOrderDraftStore>(),
            serviceProvider.GetService<ISalesOrderDeliveryReadPortV1>(),
            serviceProvider.GetRequiredService<ISalesContractCommitmentStore>(),
            serviceProvider.GetService<ISalesShippedQuantityConversionPortV1>());
}
