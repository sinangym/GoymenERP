using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Product = GoymenERP.Modules.Product.Application.Contracts;
namespace GoymenERP.Api.IntegrationTests;
public sealed class PurchaseUnorderedBaseUnitProductHostTests
{
    [Fact]
    public async Task Dedicated_NOPO_adapter_translates_only_the_real_typed_approved_Product_snapshot()
    {
        var selection = new ProductPurchaseSelectionV1(Guid.NewGuid(), "9007199254740993", Guid.NewGuid(), new(2026, 11, 28));
        var snapshot = Source(selection); var owner = new Owner(new(snapshot, []));
        var result = await new ProductUnorderedAcceptanceEligibilityPort(owner).EvaluateBaseUnitAsync(selection);
        Assert.Equal(ProductPurchaseEligibilityOutcomeV1.Eligible, result.Outcome);
        Assert.Equal(new Product.ProductStockSelectionV1(selection.ProductId, selection.ExpectedProductVersion, selection.EffectiveOn), Assert.Single(owner.Selections));
        Assert.Equal(new PurchaseUnorderedBaseUnitProductProofV1(snapshot.CompanyId, snapshot.ProductId, snapshot.ProductVersion,
            snapshot.UnitId, snapshot.UnitProfileId, snapshot.UnitProfileVersion, snapshot.QuantityScale, snapshot.IsKilogram, snapshot.EffectiveOn), result.Proof);
        Assert.Empty(result.Errors);
    }
    [Theory]
    [InlineData("product")][InlineData("unit")][InlineData("date")][InlineData("category")][InlineData("family")][InlineData("template")]
    public async Task Product_snapshot_identity_category_and_approved_family_binding_cannot_be_echoed_from_selection(string fault)
    {
        var selection = new ProductPurchaseSelectionV1(Guid.NewGuid(), "3", Guid.NewGuid(), new(2026, 11, 28)); var snapshot = Source(selection);
        snapshot = fault switch { "product" => snapshot with { ProductId = Guid.NewGuid() }, "unit" => snapshot with { UnitId = Guid.NewGuid() },
            "date" => snapshot with { EffectiveOn = selection.EffectiveOn.AddDays(1) }, "category" => snapshot with { Category = (Product.ProductStockCategoryV2)99 },
            "family" => snapshot with { FamilySourceRef = "" }, _ => snapshot with { TemplateId = Guid.Empty } };
        var result = await new ProductUnorderedAcceptanceEligibilityPort(new Owner(new(snapshot, []))).EvaluateBaseUnitAsync(selection);
        Assert.Equal(ProductPurchaseEligibilityOutcomeV1.Unavailable, result.Outcome); Assert.Null(result.Proof); Assert.Empty(result.Errors);
    }
    [Theory]
    [InlineData("denied", ProductPurchaseEligibilityOutcomeV1.Denied)]
    [InlineData("settings-denied", ProductPurchaseEligibilityOutcomeV1.Denied)]
    [InlineData("unavailable", ProductPurchaseEligibilityOutcomeV1.Unavailable)]
    public async Task Product_or_Settings_failure_preserves_denied_and_unavailable_without_exposing_owner_metadata(string failure, ProductPurchaseEligibilityOutcomeV1 expected)
    {
        var selection = new ProductPurchaseSelectionV1(Guid.NewGuid(), "3", Guid.NewGuid(), new(2026, 11, 28));
        var result = await new ProductUnorderedAcceptanceEligibilityPort(new Owner(new(null, [])) { Failure = failure }).EvaluateBaseUnitAsync(selection);
        Assert.Equal(expected, result.Outcome); Assert.Null(result.Proof); Assert.Empty(result.Errors);
    }
    private static Product.ProductStockSnapshotV2 Source(ProductPurchaseSelectionV1 selection) => new(Guid.NewGuid(), selection.ProductId,
        selection.ExpectedProductVersion, Guid.NewGuid(), "stockable-non-steel", "SENTETIK released owner proof", Guid.NewGuid(), "7",
        Product.ProductStockCategoryV2.StockableNonSteelMaterial, selection.UnitId, Guid.NewGuid(), 5, 2, false, selection.EffectiveOn);
    private sealed class Owner(Product.ProductStockEligibilityV2 answer) : Product.IProductUnorderedAcceptanceSelectionV1
    {
        public string? Failure { get; init; } public List<Product.ProductStockSelectionV1> Selections { get; } = [];
        public Task<Product.ProductStockEligibilityV2> EvaluateBaseUnitAsync(Product.ProductStockSelectionV1 selection, CancellationToken token)
        {
            Selections.Add(selection);
            if (Failure == "settings-denied") throw new SettingsPrerequisiteException("settings_access_denied");
            if (Failure is not null) throw new Product.ProductOperationException("private_owner_details", Failure == "denied" ? 403 : 503);
            return Task.FromResult(answer);
        }
        public Task<Product.ProductPurchaseCandidatesV1> SearchAsync(Product.ProductPurchaseCandidateQueryV1 query, CancellationToken token) => throw new NotSupportedException();
        public Task<Product.ProductPurchaseEligibilityV1> EvaluateAsync(Product.ProductPurchaseSelectionV1 selection, CancellationToken token) => throw new NotSupportedException();
    }
}
