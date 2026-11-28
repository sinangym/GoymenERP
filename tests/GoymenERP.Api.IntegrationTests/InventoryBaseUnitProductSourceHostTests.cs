using GoymenERP.Api.InventoryRuntime;
using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

public sealed class InventoryBaseUnitProductSourceHostTests
{
    [Fact]
    public async Task Native_typed_base_unit_owner_identity_is_adapted_without_a_kilogram_or_a_conversion()
    {
        var company = new AiReportingOtifToolTests.TestCompany();
        var owner = new Source();
        var result = await new ProductOwnerInventoryBaseUnitSourceV1(owner, company).ReadAsync(owner.Answer!.ProductId, "7", new(2026, 11, 28));
        Assert.NotNull(result);
        Assert.Equal((owner.Answer.UnitId, owner.Answer.UnitProfileId, 3L, 0, false),
            (result.UnitId, result.UnitProfileId, result.UnitProfileVersion, result.QuantityScale, result.IsKilogram));
        Assert.Equal(1, owner.Reads);
        Assert.Equal((owner.Answer.ProductId, "7", new DateOnly(2026, 11, 28)), owner.Selection);
    }
    [Theory]
    [InlineData("company")] [InlineData("version")] [InlineData("category")] [InlineData("legacy-rule")]
    [InlineData("profile")] [InlineData("date")] [InlineData("errors")]
    public async Task Foreign_stale_or_nonbase_unit_owner_answers_are_never_adopted(string fault)
    {
        var owner = new Source();
        owner.Answer = fault switch
        {
            "company" => owner.Answer! with { CompanyId = TestCompanyIds.CompanyB },
            "version" => owner.Answer! with { ProductVersion = "8" },
            "category" => owner.Answer! with { Category = (ProductStockCategoryV2)0 },
            "legacy-rule" => owner.Answer! with { FamilyRuleSet = ProductFamilyRuleSetsV2.GdcBandCoil },
            "profile" => owner.Answer! with { UnitProfileId = Guid.Empty },
            "date" => owner.Answer! with { EffectiveOn = new(2026, 11, 27) },
            _ => owner.Answer,
        };
        if (fault == "errors") owner.Errors = [new("productId", "unavailable")];
        Assert.Null(await new ProductOwnerInventoryBaseUnitSourceV1(owner, new AiReportingOtifToolTests.TestCompany())
            .ReadAsync(owner.Answer!.ProductId, "7", new(2026, 11, 28)));
    }
    [Fact]
    public async Task Company_drift_during_the_owner_read_never_releases_a_snapshot()
    {
        var company = new AiReportingOtifToolTests.TestCompany();
        var owner = new Source { After = () => company.Set(TestCompanyIds.CompanyB) };
        Assert.Null(await new ProductOwnerInventoryBaseUnitSourceV1(owner, company)
            .ReadAsync(owner.Answer!.ProductId, "7", new(2026, 11, 28)));
    }
    private sealed class Source : IProductStockEligibilityV2
    {
        public ProductStockSnapshotV2? Answer { get; set; } = new(TestCompanyIds.CompanyA, Guid.NewGuid(), "7", Guid.NewGuid(),
            ProductFamilyRuleSetsV2.StockableNonSteel, "SYNTHETIC-URN-D27", Guid.NewGuid(), "2",
            ProductStockCategoryV2.StockableNonSteelMaterial, Guid.NewGuid(), Guid.NewGuid(), 3, 0, false, new(2026, 11, 28));
        public IReadOnlyList<ProductFieldError> Errors { get; set; } = [];
        public int Reads { get; private set; }
        public (Guid Product, string Version, DateOnly Date) Selection { get; private set; }
        public Action? After { get; init; }
        public Task<ProductStockEligibilityV2> EvaluateBaseUnitAsync(ProductStockSelectionV1 selection, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); Reads++;
            Selection = (selection.ProductId, selection.ExpectedProductVersion, selection.EffectiveOn);
            After?.Invoke(); return Task.FromResult(new ProductStockEligibilityV2(Answer, Errors));
        }
    }
}
