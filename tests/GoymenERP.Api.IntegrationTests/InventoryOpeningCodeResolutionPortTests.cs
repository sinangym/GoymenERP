using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Counterparty.Application.Contracts;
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
        var port = new InventoryOpeningCodeResolutionPortV1(locations, products, new OwnerCodes());

        var resolvedLocations = await port.ResolveLocationsAsync(Company, locationCodes, default);
        var resolvedProducts = await port.ResolveProductsAsync(productCodes, default);

        Assert.Equal([1000, 1000, 500], locations.CallSizes);
        Assert.Equal([1000, 1], products.CallSizes);
        Assert.Equal(locationCodes, resolvedLocations.Select(location => location.Code));
        Assert.Equal(productCodes, resolvedProducts.Select(product => product.ProductCode));
        Assert.All(locations.Companies, company => Assert.Equal(Company, company));
    }

    [Fact]
    public async Task An_owner_fault_is_the_owners_closed_unavailable_answer()
    {
        var port = new InventoryOpeningCodeResolutionPortV1(new LocationCodes(fail: true), new ProductCodes(fail: true),
            new OwnerCodes(fail: true));

        var location = await Assert.ThrowsAsync<InventoryOpeningServiceException>(
            () => port.ResolveLocationsAsync(Company, ["SENTETIK-L1"], default));
        var product = await Assert.ThrowsAsync<InventoryOpeningServiceException>(
            () => port.ResolveProductsAsync(["SENTETIK-P1"], default));

        Assert.Equal((503, InventoryOpeningCodesV1.LocationUnavailable), (location.Status, location.Code));
        Assert.Equal((503, InventoryOpeningCodesV1.ProductEligibilityUnavailable), (product.Status, product.Code));
        var owner = await Assert.ThrowsAsync<InventoryOpeningServiceException>(() => port.ResolveOwnersAsync(["SENTETIK-C1"], default));
        Assert.Equal((503, InventoryOpeningCodesV1.OwnerAccountUnavailable), (owner.Status, owner.Code));
    }

    [Fact]
    public async Task B5_owner_codes_are_resolved_in_parts_with_party_and_account_activity_folded_and_a_refusal_stays_forbidden()
    {
        var owners = new OwnerCodes();
        var port = new InventoryOpeningCodeResolutionPortV1(new LocationCodes(), new ProductCodes(), owners);
        var codes = Enumerable.Range(1, 1001).Select(index => $"SENTETIK-C{index:D4}").ToArray();

        var resolved = await port.ResolveOwnersAsync(codes, default);

        Assert.Equal([1000, 1], owners.CallSizes);
        Assert.Equal(codes, resolved.Select(owner => owner.Code));
        // An account active under a passive card (and the reverse) is not an active owner.
        Assert.Equal(codes.Length - 2, resolved.Count(owner => owner.IsActive));
        // Review A P2-1: the customer role the core requires of an owner is carried through.
        Assert.Equal(["SENTETIK-C0003"], resolved.Where(owner => !owner.HasCustomerRole).Select(owner => owner.Code));
        // SINAN-CEVAP 7547327950: the supplier role is carried through as well.
        Assert.Equal(["SENTETIK-C0003"], resolved.Where(owner => owner.HasSupplierRole).Select(owner => owner.Code));
        var denied = await Assert.ThrowsAsync<InventoryOpeningServiceException>(() =>
            new InventoryOpeningCodeResolutionPortV1(new LocationCodes(), new ProductCodes(), new OwnerCodes(deny: true))
                .ResolveOwnersAsync(["SENTETIK-C1"], default));
        Assert.Equal((403, InventoryOpeningCodesV1.Forbidden), (denied.Status, denied.Code));
    }

    private sealed class OwnerCodes(bool fail = false, bool deny = false) : ICounterpartyOpeningPartyCodeResolverV1
    {
        public List<int> CallSizes { get; } = [];

        public Task<IReadOnlyList<CounterpartyOpeningPartyCodeV1>> ResolveAsync(IReadOnlyCollection<string> codes,
            CancellationToken cancellationToken = default)
        {
            if (deny) throw new UnauthorizedAccessException("synthetic: counterparty.parties.read is not granted");
            if (fail) throw new InvalidOperationException("synthetic: Cari is unavailable");
            if (codes.Count > 1000) throw new InvalidOperationException("synthetic: more than one host part");
            CallSizes.Add(codes.Count);
            return Task.FromResult<IReadOnlyList<CounterpartyOpeningPartyCodeV1>>([.. codes.Select(code =>
                new CounterpartyOpeningPartyCodeV1(code, CounterpartyOpeningPartyCodeV1.MatchedByPartyCode, Guid.NewGuid(), code,
                    "SENTETIK", code != "SENTETIK-C0001", Guid.NewGuid(), code != "SENTETIK-C0002",
                    code == "SENTETIK-C0003" ? [CounterpartyOpeningPartyCodeV1.SupplierRole] : [CounterpartyOpeningPartyCodeV1.CustomerRole]))]);
        }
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

    private sealed class ProductCodes(bool fail = false) : IProductCurrentCodeResolverV1
    {
        public List<int> CallSizes { get; } = [];

        public Task<IReadOnlyList<ProductCurrentCodeV1>> ResolveAsync(IReadOnlyCollection<string> productCodes,
            CancellationToken cancellationToken = default)
        {
            if (fail) throw new InvalidOperationException("synthetic: Product is unavailable");
            if (productCodes.Count > 1000) throw new InvalidOperationException("synthetic: more than the owner's 1000 codes");
            CallSizes.Add(productCodes.Count);
            return Task.FromResult<IReadOnlyList<ProductCurrentCodeV1>>(
                [.. productCodes.Select(code => new ProductCurrentCodeV1(code, Guid.NewGuid(), "1", 1))]);
        }
    }
}
