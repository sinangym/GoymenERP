using System.Text.Json;
using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using static GoymenERP.Product.UnitTests.ProductSalesEligibilityServiceTests;

namespace GoymenERP.Product.UnitTests;

public sealed class ProductBaseUnitStockEligibilityTests
{
    private static readonly Guid FamilyId = Guid.Parse("b2750000-0000-4000-8000-000000000001");
    private static readonly Guid TemplateId = Guid.Parse("b2750000-0000-4000-8000-000000000002");
    private static ProductFamilyDefinitionV2 Definition() => new(
        [new(FamilyId, "SYN-NONSTEEL", "Synthetic material", "Synthetic kind", "Synthetic type", "Synthetic form",
            ProductFamilyRuleSetsV2.StockableNonSteel, "SYNTHETIC-URN-D27")],
        [new(TemplateId, "1", "SYN-NONSTEEL", "Synthetic no-formula template", new HashSet<Guid> { FamilyId }, [], "SYNTHETIC-URN-D27")], []);
    private static World NonSteel()
    {
        var record = StoredProduct() with { FamilyId = FamilyId,
            ReferencesJson = JsonSerializer.Serialize(new ProductReferences(TemplateId, "1", null,
                new(Stock: StockUnitId)), new JsonSerializerOptions(JsonSerializerDefaults.Web)) };
        var world = new World { Record = record };
        world.Settings.KilogramUnits.Clear();
        world.Settings.Shape = (_, p) => p with { UnitCode = "SYN-UNIT", DimensionCode = "SYN-COUNT", Scale = 0 };
        return world;
    }
    private static ProductStockEligibilityService Service(World world, DefinitionSource? source) => new(world.Company, world.User,
        world.Authorization, world.Records, world.Family, new ProductUnitProfileAdapter(world.Settings, world.Company), source);
    private static ProductStockSelectionV1 Selection => new(ProductId, ProductSalesEligibilityServiceTests.Version, On);

    [Fact]
    public async Task A_real_active_card_and_released_nonsteel_template_produce_the_actual_base_unit_profile()
    {
        var world = NonSteel();
        var source = new DefinitionSource(Definition());
        var result = await Service(world, source).EvaluateBaseUnitAsync(Selection, default);
        Assert.Empty(result.Errors);
        var proof = Assert.IsType<ProductStockSnapshotV2>(result.Snapshot);
        Assert.Equal((CompanyId, ProductId, ProductSalesEligibilityServiceTests.Version, FamilyId, TemplateId, "1", StockUnitId, 9007199254740993L, 0, false),
            (proof.CompanyId, proof.ProductId, proof.ProductVersion, proof.FamilyId, proof.TemplateId, proof.TemplateVersion,
                proof.UnitId, proof.UnitProfileVersion, proof.QuantityScale, proof.IsKilogram));
        Assert.Equal(ProductStockCategoryV2.StockableNonSteelMaterial, proof.Category);
        Assert.Equal(ProductFamilyRuleSetsV2.StockableNonSteel, proof.FamilyRuleSet);
        Assert.Equal(2, world.Records.Reads);
        Assert.Equal(2, world.Settings.Calls);
        Assert.Equal(2, source.Calls);
        Assert.All(world.Authorization.AskedPermissions, p => Assert.Equal(ProductPermissionManifestV1.OperationalSelectionRead, p));
        Assert.DoesNotContain("quantityKg", JsonSerializer.Serialize(proof), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Legacy_family_policy_keeps_nonsteel_out_of_steel_V1_paths_even_with_a_kg_binding()
    {
        var world = NonSteel();
        world.Settings.KilogramUnits.Add(StockUnitId);
        var definition = new DefinitionSource(Definition());
        var legacy = new ProductStockEligibilityService(world.Company, world.User, world.Authorization, world.Records,
            new ProductFamilyRequirementPolicyV2(definition), new ProductUnitProfileAdapter(world.Settings, world.Company));
        var error = await Assert.ThrowsAsync<ProductOperationException>(() => legacy.EvaluateAsync(Selection, default));
        Assert.Equal(503, error.StatusCode);
        Assert.Equal(0, world.Settings.Calls);
    }

    [Fact]
    public async Task No_definition_composition_is_unavailable_without_a_default_family_or_profile()
    {
        var world = NonSteel();
        Assert.Equal(503, (await Assert.ThrowsAsync<ProductOperationException>(() =>
            Service(world, null).EvaluateBaseUnitAsync(Selection, default))).StatusCode);
        Assert.Equal(0, world.Records.Reads);
        Assert.Equal(0, world.Settings.Calls);
    }

    [Theory]
    [InlineData("company")] [InlineData("actor")] [InlineData("revoked")]
    public async Task Existing_scope_fence_guards_base_unit_owner_reads(string drift)
    {
        var world = NonSteel();
        world.Records.During = () => world.Change(drift);
        Assert.Equal(403, (await Assert.ThrowsAsync<ProductOperationException>(() =>
            Service(world, new(Definition())).EvaluateBaseUnitAsync(Selection, default))).StatusCode);
        Assert.Equal(0, world.Settings.Calls);
    }

    [Theory]
    [InlineData("inactive")] [InlineData("scale")] [InlineData("time")]
    public async Task Nonusable_or_unrepresentable_profiles_do_not_get_a_snapshot(string fault)
    {
        var world = NonSteel();
        world.Settings.Shape = (_, p) => fault == "inactive" ? p with { IsActive = false }
            : fault == "time" ? p with { DimensionCode = "time" } : p with { Scale = 29 };
        var result = await Service(world, new(Definition())).EvaluateBaseUnitAsync(Selection, default);
        Assert.Null(result.Snapshot);
        Assert.Contains(result.Errors, x => x.Field == "references.units.stock");
    }

    [Theory]
    [InlineData("definition")] [InlineData("record")] [InlineData("profile")]
    public async Task Inflight_source_changes_cannot_be_released_as_one_snapshot(string drift)
    {
        var world = NonSteel();
        var source = new DefinitionSource(Definition());
        var reads = 0;
        if (drift == "definition") source.ChangeOnReread = true;
        if (drift == "record") world.Settings.During = () => world.Records.Record = world.Records.Record! with { Version = 55 };
        if (drift == "profile") world.Settings.Shape = (_, p) => p with { Profile = p.Profile with { Version = ++reads } };
        Assert.Equal(503, (await Assert.ThrowsAsync<ProductOperationException>(() =>
            Service(world, source).EvaluateBaseUnitAsync(Selection, default))).StatusCode);
    }

    [Fact]
    public void Nonsteel_schema_does_not_relax_existing_steel_templates_or_accept_unknown_rulesets()
    {
        ProductFamilyDefinitionRulesV2.RequireWellFormed(Definition());
        var definition = Definition();
        Assert.Throws<ProductOperationException>(() => ProductFamilyDefinitionRulesV2.RequireWellFormed(definition with
            { Families = [definition.Families[0] with { RuleSet = ProductFamilyRuleSetsV2.GdcBandCoil }] }));
        Assert.Throws<ProductOperationException>(() => ProductFamilyDefinitionRulesV2.RequireWellFormed(definition with
            { Families = [definition.Families[0] with { RuleSet = "unsupported" }] }));
    }

    private sealed class DefinitionSource(ProductFamilyDefinitionV2 definition) : IProductFamilyDefinitionSourceV2
    {
        public int Calls { get; private set; }
        public bool ChangeOnReread { get; set; }
        public Task<ProductFamilyDefinitionV2> GetAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); Calls++;
            return Task.FromResult(ChangeOnReread && Calls > 1 ? definition with
                { Families = [definition.Families[0] with { SourceRef = "changed" }] } : definition);
        }
    }
}
