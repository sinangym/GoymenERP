using System.Text.Json;
using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Fixtures;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using static GoymenERP.Product.UnitTests.ProductSalesEligibilityServiceTests;

namespace GoymenERP.Product.UnitTests;

/// <summary>
/// B2a pin (#1260 review A P3-2): a family-less active card in a candidate window is answered by the real family policy
/// as its own field error (<c>familyId</c> <c>required</c>), so the sales, stock and purchase candidate searches skip that
/// card and still return the other card; the whole list is never 503. The other card's family answer is a double that
/// passes; the family-less card's answer is the shipped policy over the synthetic released definition.
/// </summary>
public sealed class ProductFamilyLessCandidateTests
{
    private static readonly Guid FamilyLessId = Guid.Parse("59c57d4c-9890-4dad-823c-b3b4030b4200");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static ProductStoredRecord Eligible() => StoredProduct() with
    {
        Purchasable = new(true, 1),
        ReferencesJson = JsonSerializer.Serialize(new ProductReferences(Units: new(Stock: StockUnitId, Sales: SalesUnitId,
            Purchase: SalesUnitId)), Json),
    };

    private static ProductStoredRecord FamilyLess() => Eligible() with { Id = FamilyLessId, Code = "PSQL-2" };

    [Fact]
    public async Task A_family_less_card_is_skipped_by_the_sales_candidates_and_the_other_card_is_still_listed()
    {
        var world = new World();
        var records = new Records();
        var eligibility = new ProductSalesEligibilityService(world.Company, world.User, world.Authorization, records,
            new MixedPolicy(), new ProductUnitProfileAdapter(world.Settings, world.Company));
        var service = new ProductSalesCandidateService(world.Company, world.User, world.Authorization, records, eligibility,
            new ProductUnitProfileAdapter(world.Settings, world.Company));

        var result = await service.SearchAsync(new(null, On), default);

        Assert.Equal([ProductId], result.Items.Select(item => item.ProductId));
        Assert.Contains(FamilyLessId, records.Asked);
    }

    [Fact]
    public async Task A_family_less_card_is_skipped_by_the_stock_candidates_and_the_other_card_is_still_listed()
    {
        var world = new World();
        var records = new Records();
        var eligibility = new ProductStockEligibilityService(world.Company, world.User, world.Authorization, records,
            new MixedPolicy(), new ProductUnitProfileAdapter(world.Settings, world.Company));
        var service = new ProductStockCandidateService(world.Company, world.User, world.Authorization, records, eligibility,
            new ProductUnitProfileAdapter(world.Settings, world.Company));

        var result = await service.SearchAsync(new(null, On), default);

        Assert.Equal([ProductId], result.Items.Select(item => item.ProductId));
        Assert.Contains(FamilyLessId, records.Asked);
    }

    [Fact]
    public async Task A_family_less_card_is_skipped_by_the_purchase_candidates_and_the_other_card_is_still_listed()
    {
        var world = new World();
        var records = new Records();
        var eligibility = new ProductPurchaseEligibilityService(world.Company, world.User, world.Authorization, records,
            new MixedPolicy(), new ProductUnitProfileAdapter(world.Settings, world.Company));
        var service = new ProductPurchaseCandidateService(world.Company, world.User, world.Authorization, records, eligibility);

        var result = await service.SearchAsync(new(null, On), default);

        Assert.Equal([ProductId], result.Items.Select(item => item.ProductId));
        Assert.Contains(FamilyLessId, records.Asked);
    }

    [Fact]
    public async Task The_stock_eligibility_answers_a_family_less_card_with_its_own_familyId_error_not_a_503()
    {
        // What the opening batch's product port turns into a line issue (InventoryOpeningHostPortTests).
        var world = new World { Record = null };
        var records = new Records();
        var eligibility = new ProductStockEligibilityService(world.Company, world.User, world.Authorization, records,
            new MixedPolicy(), new ProductUnitProfileAdapter(world.Settings, world.Company));

        var answer = await eligibility.EvaluateAsync(new ProductStockSelectionV1(FamilyLessId, ProductSalesEligibilityServiceTests.Version, On), default);

        Assert.Null(answer.Snapshot);
        Assert.Contains(new ProductFieldError(ProductFamilyDefinitionRulesV2.FamilyIdField, ProductFamilyPolicyCodesV1.Required), answer.Errors);
    }

    /// <summary>The family-less card meets the shipped policies; the other card's family answer passes.</summary>
    private sealed class MixedPolicy : IProductPurchaseFamilyRequirementPolicyV1
    {
        private readonly ProductFamilyRequirementPolicyV2 sales = new(new Definition());
        private readonly ProductPurchaseFamilyRequirementPolicyV1 purchase = new(new Definition());

        public async Task<IReadOnlyList<ProductFieldError>> ValidateAsync(ProductCardView card, CancellationToken cancellationToken)
        {
            if (card.Product.Id != FamilyLessId) return [];
            var salesErrors = await sales.ValidateAsync(card, cancellationToken);
            var purchaseErrors = await purchase.ValidateAsync(card, cancellationToken);
            // Both shipped policies answer the family-less card on the card itself.
            Assert.Contains(salesErrors, error => error.Field == ProductFamilyDefinitionRulesV2.FamilyIdField);
            Assert.Contains(purchaseErrors, error => error.Field == ProductFamilyDefinitionRulesV2.FamilyIdField);
            return salesErrors;
        }
    }

    private sealed class Definition : IProductFamilyDefinitionSourceV2
    {
        public Task<ProductFamilyDefinitionV2> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(ProductTechnicalCardFixture.Definition());
    }

    private sealed class Records : IProductSalesRecordReader, IProductSalesCandidateReader, IProductStockCandidateReader,
        IProductPurchaseRecordReader, IProductPurchaseCandidateReader
    {
        private readonly ProductStoredRecord[] window = [FamilyLess(), Eligible()];
        public List<Guid> Asked { get; } = [];

        private Task<ProductStoredRecord?> Read(Guid id)
        {
            Asked.Add(id);
            return Task.FromResult(window.SingleOrDefault(record => record.Id == id));
        }

        public Task<ProductStoredRecord?> ReadForSalesSelectionAsync(ProductSalesReadScope scope, Guid productId,
            CancellationToken cancellationToken) => Read(productId);
        public Task<ProductStoredRecord?> ReadAsync(ProductPurchaseReadScope scope, Guid productId,
            CancellationToken cancellationToken) => Read(productId);
        public Task<ProductSalesCandidateWindow> ReadAsync(ProductSalesReadScope scope, ProductSalesCandidateQueryV1 query,
            CancellationToken cancellationToken) => Task.FromResult(new ProductSalesCandidateWindow(window, false));
        public Task<ProductStockCandidateWindow> ReadAsync(ProductStockReadScope scope, ProductStockCandidateQueryV1 query,
            CancellationToken cancellationToken) => Task.FromResult(new ProductStockCandidateWindow(window, false));
        public Task<ProductPurchaseCandidateWindow> ReadAsync(ProductPurchaseReadScope scope, ProductPurchaseCandidateQueryV1 query,
            CancellationToken cancellationToken) => Task.FromResult(new ProductPurchaseCandidateWindow(window, false));
    }
}
