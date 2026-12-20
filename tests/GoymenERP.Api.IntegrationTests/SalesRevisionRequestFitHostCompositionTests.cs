using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-110 Option 3 C5 + S16 (R10 §9.1, UX integration of <c>AddSalesModule</c>): the normal host composes, in one DI scope, the
/// bağlantı and shipment request stores over the SAME scoped Sales store, that store with the host's sales order line lock, and
/// the draft service with the revision re-check against requests and allocations. The safety chain's <c>With*</c> steps return
/// the same <see cref="SalesDraftService"/> instance, so the resolved <see cref="ISalesDraftService"/> is the composed service.
/// SENTETIK: the real Api composition only, no SQL Server and no HTTP.
/// </summary>
public sealed class SalesRevisionRequestFitHostCompositionTests
{
    [Fact]
    public async Task The_normal_host_composes_the_line_lock_the_shared_sales_store_and_the_revision_request_fit_in_one_scope()
    {
        await using var factory = new GoymenErpApiFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;

        var store = services.GetRequiredService<SalesStore>();
        Assert.True(store.HasSalesLineLocks);

        Assert.Same(store, services.GetRequiredService<ISalesShipmentRequestStore>());
        Assert.Same(store, services.GetRequiredService<ISalesContractCommitmentStore>());
        Assert.Same(store, services.GetRequiredService<ISalesOrderDraftStore>());

        var draftService = Assert.IsType<SalesDraftService>(services.GetRequiredService<ISalesDraftService>());
        Assert.Same(services.GetRequiredService<SalesDraftService>(), draftService);
        Assert.True(draftService.HasRevisionRequestFit);

        // The registration runs once: one descriptor per store and service it adds.
        var registrations = factory.Services.GetRequiredService<IServiceProviderIsService>();
        Assert.True(registrations.IsService(typeof(ISalesShipmentRequestService)));
        Assert.True(registrations.IsService(typeof(ISalesContractCommitmentService)));
        Assert.Single(services.GetServices<ISalesShipmentRequestStore>());
        Assert.Single(services.GetServices<ISalesContractCommitmentStore>());
        Assert.Single(services.GetServices<ISalesShipmentRequestService>());
        Assert.Single(services.GetServices<ISalesContractCommitmentService>());
    }
}
