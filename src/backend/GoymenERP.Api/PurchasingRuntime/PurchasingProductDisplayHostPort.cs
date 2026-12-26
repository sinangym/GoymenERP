using GoymenERP.Modules.Purchasing.Application.Contracts;
using ProductContracts = GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Api.PurchasingRuntime;

/// <summary>
/// UX: host-owned translation from Purchasing's product identity port to Product's price-free purchasing
/// document display (measured by Product under purchasing.orders.read). It grants nothing; an owner failure is Unavailable.
/// </summary>
public sealed class PurchasingProductDisplayHostPort(ProductContracts.IProductPurchasingDocumentDisplayV1 products)
    : IPurchasingProductDisplayPortV1
{
    public async Task<PurchasingProductDisplayV1> ReadAsync(Guid companyId, Guid productId, CancellationToken cancellationToken = default)
    {
        var answer = await products.ReadAsync(companyId, productId, cancellationToken);
        if (answer.CompanyId != companyId || answer.ProductId != productId)
        {
            return new(PurchasingProductDisplayOutcomeV1.Unavailable, productId, null, null, null);
        }

        return answer.Outcome switch
        {
            ProductContracts.ProductPurchasingDocumentDisplayOutcomeV1.Available =>
                new(PurchasingProductDisplayOutcomeV1.Available, productId, answer.ProductVersion, answer.Code, answer.Name),
            ProductContracts.ProductPurchasingDocumentDisplayOutcomeV1.NotFound =>
                new(PurchasingProductDisplayOutcomeV1.NotFound, productId, null, null, null),
            ProductContracts.ProductPurchasingDocumentDisplayOutcomeV1.Forbidden =>
                new(PurchasingProductDisplayOutcomeV1.Forbidden, productId, null, null, null),
            _ => new(PurchasingProductDisplayOutcomeV1.Unavailable, productId, null, null, null),
        };
    }
}

/// <summary>The host composition of Purchasing's product identity port.</summary>
public static class PurchasingProductDisplayHostExtensions
{
    public static IServiceCollection AddPurchasingProductDisplayHost(this IServiceCollection services)
    {
        services.AddScoped<IPurchasingProductDisplayPortV1, PurchasingProductDisplayHostPort>();
        return services;
    }
}
