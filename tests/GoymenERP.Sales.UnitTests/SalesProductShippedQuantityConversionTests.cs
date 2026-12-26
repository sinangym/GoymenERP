using System.Reflection;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Domain.UnitConversion;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using static GoymenERP.Sales.UnitTests.SalesContractCommitmentServiceTests;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// A4 / S29 candidate (NOT registered): Product's card conversion is accepted for a sales shipment only when exact and on the order
/// line's own product card version, and the answer names its versioned source; anything else is unknown (fail-closed). SYNTHETIC.
/// </summary>
public sealed class SalesProductShippedQuantityConversionTests
{
    private static readonly Guid Kilogram = Guid.Parse("66666666-6666-4666-8666-666666666667");
    private static readonly Guid Tonne = Guid.Parse("66666666-6666-4666-8666-666666666666");

    [Theory]
    [InlineData("exact", true)]
    [InlineData("other-card-version", false)]
    [InlineData("piece-remainder", false)]
    [InlineData("no-source", false)]
    [InlineData("refused", false)]
    public async Task Only_an_exact_conversion_on_the_lines_own_card_version_counts_and_names_its_source(string answer, bool converted)
    {
        var company = new FakeCompany();
        company.Set(Guid.Parse("11111111-1111-4111-8111-111111111111"));
        var orders = new MemoryOrders(company);
        var draft = orders.Approved(Guid.NewGuid(), Guid.NewGuid(), "30");
        var line = Assert.Single(draft.Lines);
        var adapter = new SalesProductShippedQuantityConversion(new Card(answer, line.Product.ProductId, line.Product.ProductVersion),
            orders.Store, TimeProvider.System);

        var result = await adapter.ConvertAsync(draft.Id, line.Id, 8000m, Kilogram, Tonne);

        Assert.Equal(converted, result.Converted);
        if (converted)
        {
            Assert.Equal(8m, result.Quantity);
            Assert.StartsWith($"product:{line.Product.ProductId:D}@{line.Product.ProductVersion};contract:v1;formula:F-7", result.Source);
        }
        else
        {
            Assert.Equal((null, null), (result.Quantity, result.Source));
        }
    }

    /// <summary>A SYNTHETIC Product owner answering one of the shapes the adapter must tell apart.</summary>
    private sealed class Card(string answer, Guid productId, string productVersion) : IProductPurchaseUnitConversionV1
    {
        public Task<ProductPurchaseUnitConversionReadV1> ReadAsync(Guid productId, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("SENTETIK");

        public Task<ProductPurchaseWeighbridgeResultV1> CheckWeighbridgeAsync(ProductPurchaseWeighbridgeRequestV1 request,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("SENTETIK");

        public Task<ProductPurchaseUnitConversionResultV1> ConvertAsync(ProductPurchaseUnitConversionRequestV1 request,
            CancellationToken cancellationToken = default)
        {
            var source = new ProductPurchaseUnitConversionSourceV1(Guid.Empty, productId,
                answer == "other-card-version" ? productVersion + "1" : productVersion, null, default, [], "F-7", 3, 4, null, null, null, null);
            return Task.FromResult(answer switch
            {
                "refused" => new ProductPurchaseUnitConversionResultV1(ProductPurchaseUnitConversionOutcomeV1.Refused, null, null, null, null),
                "no-source" => new ProductPurchaseUnitConversionResultV1(ProductPurchaseUnitConversionOutcomeV1.Available, 8m, 8000m, null, null),
                "piece-remainder" => new ProductPurchaseUnitConversionResultV1(ProductPurchaseUnitConversionOutcomeV1.Available, 8m, 8000m, 0.4m, source),
                _ => new ProductPurchaseUnitConversionResultV1(ProductPurchaseUnitConversionOutcomeV1.Available, request.Quantity / 1000m, request.Quantity,
                    null, source),
            });
        }
    }
}

/// <summary>A4 / S29 composition: the bağlantı registration resolves the Product-backed conversion (and keeps one already registered).</summary>
public sealed class SalesShippedQuantityConversionRegistrationTests
{
    [Fact]
    public void The_registration_resolves_the_product_backed_conversion_and_does_not_replace_one_already_registered()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(DispatchProxy.Create<ISalesOrderDraftStore, SalesContractCommitmentServiceTests.Answer>());
        GoymenERP.Modules.Sales.Infrastructure.SalesContractCommitmentRegistration.AddSalesContractCommitmentsAndShipmentRequests(services);
        using (var provider = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services))
        using (var scope = provider.CreateScope())
        {
            Assert.IsType<SalesProductShippedQuantityConversion>(scope.ServiceProvider.GetRequiredService<ISalesShippedQuantityConversionPortV1>());
        }

        var preset = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        var mine = DispatchProxy.Create<ISalesShippedQuantityConversionPortV1, SalesContractCommitmentServiceTests.Answer>();
        preset.AddSingleton(mine);
        GoymenERP.Modules.Sales.Infrastructure.SalesContractCommitmentRegistration.AddSalesContractCommitmentsAndShipmentRequests(preset);
        Assert.Single(preset, item => item.ServiceType == typeof(ISalesShippedQuantityConversionPortV1));
    }
}
