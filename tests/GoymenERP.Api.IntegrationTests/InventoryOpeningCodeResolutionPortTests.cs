using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// P2-b review A P2-1: the host adapter resolves an opening file's codes in owner-sized parts (each owner reads at most
/// 1000 distinct codes per call), so a 20 000-line file never turns into a whole-preview 503; an owner fault is still the
/// owner's closed 503. SENTETIK codes only.
/// </summary>
public sealed class InventoryOpeningCodeResolutionPortTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");

    [Fact]
    public async Task More_than_one_owner_batch_of_codes_is_resolved_in_parts_and_every_answer_is_kept()
    {
        var locationCodes = Enumerable.Range(1, 2500).Select(index => $"SENTETIK-L{index:D4}").ToArray();
        var productCodes = Enumerable.Range(1, 1001).Select(index => $"SENTETIK-P{index:D4}").ToArray();
        var locations = new LocationCodes();
        var products = new ProductCodes();
        var port = new InventoryOpeningCodeResolutionPortV1(locations, products);

        var resolvedLocations = await port.ResolveLocationsAsync(Company, locationCodes, default);
        var resolvedProducts = await port.ResolveProductsAsync(productCodes, default);

        Assert.Equal([1000, 1000, 500], locations.CallSizes);
        Assert.Equal([1000, 1], products.CallSizes);
        Assert.Equal(locationCodes, resolvedLocations.Select(location => location.Code));
        Assert.Equal(productCodes, resolvedProducts.Select(product => product.LegacyCode));
        Assert.All(locations.Companies, company => Assert.Equal(Company, company));
    }

    [Fact]
    public async Task An_owner_fault_is_the_owners_closed_unavailable_answer()
    {
        var port = new InventoryOpeningCodeResolutionPortV1(new LocationCodes(fail: true), new ProductCodes(fail: true));

        var location = await Assert.ThrowsAsync<InventoryOpeningServiceException>(
            () => port.ResolveLocationsAsync(Company, ["SENTETIK-L1"], default));
        var product = await Assert.ThrowsAsync<InventoryOpeningServiceException>(
            () => port.ResolveProductsAsync(["SENTETIK-P1"], default));

        Assert.Equal((503, InventoryOpeningCodesV1.LocationUnavailable), (location.Status, location.Code));
        Assert.Equal((503, InventoryOpeningCodesV1.ProductEligibilityUnavailable), (product.Status, product.Code));
    }

    private sealed class LocationCodes(bool fail = false) : IOrganizationLocationCodeReaderV1
    {
        public List<int> CallSizes { get; } = [];

        public List<Guid> Companies { get; } = [];

        public Task<IReadOnlyList<OrganizationLocationCodeV1>> ReadAsync(Guid companyId, IReadOnlyCollection<string> locationCodes,
            CancellationToken cancellationToken = default)
        {
            if (fail) throw new InvalidOperationException("synthetic: Organization is unavailable");
            // The owner's own limit: more than 1000 codes in one call is a refused query.
            if (locationCodes.Count > 1000) throw new OrganizationLocationCodeQueryException();
            CallSizes.Add(locationCodes.Count);
            Companies.Add(companyId);
            return Task.FromResult<IReadOnlyList<OrganizationLocationCodeV1>>(
                [.. locationCodes.Select(code => new OrganizationLocationCodeV1(Guid.NewGuid(), code, true, false))]);
        }
    }

    private sealed class ProductCodes(bool fail = false) : IProductLegacyCodeResolverV1
    {
        public List<int> CallSizes { get; } = [];

        public Task<IReadOnlyList<ProductLegacyCodeV1>> ResolveAsync(IReadOnlyCollection<string> legacyCodes,
            CancellationToken cancellationToken = default)
        {
            if (fail) throw new InvalidOperationException("synthetic: Product is unavailable");
            if (legacyCodes.Count > 1000) throw new InvalidOperationException("synthetic: more than the owner's 1000 codes");
            CallSizes.Add(legacyCodes.Count);
            return Task.FromResult<IReadOnlyList<ProductLegacyCodeV1>>(
                [.. legacyCodes.Select(code => new ProductLegacyCodeV1(code, Guid.NewGuid(), "SENTETIK-NEW", "1", 1))]);
        }
    }
}
