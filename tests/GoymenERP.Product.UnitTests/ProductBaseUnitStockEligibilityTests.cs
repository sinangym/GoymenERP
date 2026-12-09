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

    [Theory]
    [InlineData("non-steel", ProductFamilyPolicyCodesV1.RuleSetUnavailable)]
    [InlineData("no-family", ProductFamilyPolicyCodesV1.Required)]
    public async Task Ordered_stock_eligibility_refuses_an_uncovered_or_family_less_card_as_its_own_field_error_not_503(
        string fault, string code)
    {
        var world = NonSteel();
        if (fault == "no-family") world.Records.Record = world.Records.Record! with { FamilyId = null };
        var source = new DefinitionSource(Definition());
        var service = new ProductStockEligibilityService(world.Company, world.User, world.Authorization, world.Records,
            new ProductFamilyRequirementPolicyV2(source), new ProductUnitProfileAdapter(world.Settings, world.Company));

        var result = await service.EvaluateAsync(Selection, default);

        Assert.Null(result.Snapshot);
        Assert.Equal(new ProductFieldError("familyId", code), result.Errors[0]);
        Assert.DoesNotContain(result.Errors, error => error.Field.StartsWith("references.attributes", StringComparison.Ordinal));
        Assert.Equal(0, world.Settings.Calls);
    }

    [Fact]
    public async Task Without_a_released_definition_ordered_stock_eligibility_stays_503()
    {
        var world = NonSteel();
        world.Records.Record = world.Records.Record! with { FamilyId = null };
        var service = new ProductStockEligibilityService(world.Company, world.User, world.Authorization, world.Records,
            new ProductFamilyRequirementPolicyV2(new UnavailableProductFamilyDefinitionSourceV2()),
            new ProductUnitProfileAdapter(world.Settings, world.Company));

        var error = await Assert.ThrowsAsync<ProductOperationException>(() => service.EvaluateAsync(Selection, default));

        Assert.Equal((503, UnacceptedProductFamilyRequirementPolicyV1.UnavailableCode), (error.StatusCode, error.Code));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Unordered_base_selection_uses_only_the_fixed_company_receipt_permission_and_rechecks_revocation(bool revoke)
    {
        var world = NonSteel();
        if (revoke) world.Settings.During = () => world.Authorization.Granted = false;
        var service = new ProductStockEligibilityService(world.Company, world.User, world.Authorization, world.Records,
            world.Family, new ProductUnitProfileAdapter(world.Settings, world.Company), new DefinitionSource(Definition()),
            ProductPurchaseReadPurpose.UnorderedAcceptance);
        if (revoke) Assert.Equal(403, (await Assert.ThrowsAsync<ProductOperationException>(() => service.EvaluateBaseUnitAsync(Selection, default))).StatusCode);
        else Assert.NotNull((await service.EvaluateBaseUnitAsync(Selection, default)).Snapshot);
        Assert.NotEmpty(world.Authorization.AskedPermissions);
        Assert.All(world.Authorization.AskedPermissions, p => Assert.Equal(GoymenERP.BuildingBlocks.Security.ErpPermissions.PurchasingGoodsReceiptsRecord, p));
    }

    [Theory]
    [InlineData("none")] [InlineData("grant")] [InlineData("company")] [InlineData("actor")]
    [InlineData("profile")] [InlineData("record")]
    public async Task Native_unordered_owner_reuses_the_real_nonsteel_proof_and_rejects_late_source_changes(string drift)
    {
        var world = NonSteel();
        var unused = new UnusedPurchaseReads();
        var reads = 0;
        if (drift == "grant") world.Settings.During = () => world.Authorization.Granted = false;
        if (drift is "company" or "actor") world.Settings.During = () => world.Change(drift);
        if (drift == "profile") world.Settings.Shape = (_, p) => p with { Profile = p.Profile with { Version = ++reads } };
        if (drift == "record") world.Settings.During = () => world.Records.Record = world.Records.Record! with { Version = 55 };
        IProductUnorderedAcceptanceSelectionV1 owner = new ProductUnorderedAcceptanceSelectionServiceV1(world.Company,
            world.User, world.Authorization, unused, unused, unused, new ProductUnitProfileAdapter(world.Settings, world.Company),
            world.Records, world.Family, new DefinitionSource(Definition()));
        if (drift == "none")
        {
            var answer = await owner.EvaluateBaseUnitAsync(Selection, default);
            Assert.Empty(answer.Errors);
            var proof = Assert.IsType<ProductStockSnapshotV2>(answer.Snapshot);
            Assert.Equal(ProductStockCategoryV2.StockableNonSteelMaterial, proof.Category);
            Assert.Equal((CompanyId, StockUnitId, 9007199254740993L, 0),
                (proof.CompanyId, proof.UnitId, proof.UnitProfileVersion, proof.QuantityScale));
        }
        else Assert.Equal(drift is "grant" or "company" or "actor" ? 403 : 503,
            (await Assert.ThrowsAsync<ProductOperationException>(() => owner.EvaluateBaseUnitAsync(Selection, default))).StatusCode);
        Assert.All(world.Authorization.AskedPermissions, p => Assert.Equal(GoymenERP.BuildingBlocks.Security.ErpPermissions.PurchasingGoodsReceiptsRecord, p));
    }

    private sealed class UnusedPurchaseReads : IProductPurchaseRecordReader, IProductPurchaseCandidateReader, IProductPurchaseFamilyRequirementPolicyV1
    {
        public Task<ProductStoredRecord?> ReadAsync(ProductPurchaseReadScope scope, Guid id, CancellationToken token) => throw new InvalidOperationException("Base proof must use the native stock owner reader.");
        public Task<ProductPurchaseCandidateWindow> ReadAsync(ProductPurchaseReadScope scope, ProductPurchaseCandidateQueryV1 query, CancellationToken token) => throw new InvalidOperationException("No general candidate query during base proof.");
        public Task<IReadOnlyList<ProductFieldError>> ValidateAsync(ProductCardView card, CancellationToken token) => throw new InvalidOperationException("No purchase-family substitute for the released stock proof.");
    }

    [Theory]
    [InlineData("valid")] [InlineData("not-purchasable")] [InlineData("stale")]
    [InlineData("purchase-stock-mismatch")] [InlineData("grant")]
    public async Task Native_NOPO_purchase_and_candidate_paths_use_released_nonsteel_proof_without_the_steel_family_policy(string fault)
    {
        var world = NonSteel();
        var unit = fault == "purchase-stock-mismatch" ? Guid.NewGuid() : StockUnitId;
        world.Records.Record = world.Records.Record! with
        {
            Purchasable = new(fault != "not-purchasable", 1),
            ReferencesJson = JsonSerializer.Serialize(new ProductReferences(TemplateId, "1", null,
                new(Stock: StockUnitId, Purchase: unit)), new JsonSerializerOptions(JsonSerializerDefaults.Web))
        };
        if (fault == "grant") world.Settings.During = () => world.Authorization.Granted = false;
        var reads = new NativeNoPoPurchaseReads(world);
        var owner = new ProductUnorderedAcceptanceSelectionServiceV1(world.Company, world.User, world.Authorization,
            reads, reads, new UnusedPurchaseReads(), new(world.Settings, world.Company),
            world.Records, world.Family, new DefinitionSource(Definition()));
        var selection = new ProductPurchaseSelectionV1(ProductId,
            fault == "stale" ? "1" : ProductSalesEligibilityServiceTests.Version, unit, On);
        if (fault == "grant")
            Assert.Equal(403, (await Assert.ThrowsAsync<ProductOperationException>(() => owner.EvaluateAsync(selection, default))).StatusCode);
        else
        {
            var result = await owner.EvaluateAsync(selection, default);
            if (fault == "valid")
            {
                Assert.Empty(result.Errors); Assert.Equal(StockUnitId, result.Snapshot!.PurchaseUnit.UnitId);
                var candidate = Assert.Single((await owner.SearchAsync(new(null, On), default)).Items);
                Assert.Equal((ProductId, StockUnitId), (candidate.ProductId, candidate.UnitId));
            }
            else
            {
                Assert.Null(result.Snapshot); Assert.NotEmpty(result.Errors);
            }
        }
        Assert.All(world.Authorization.AskedPermissions, p => Assert.Equal(
            GoymenERP.BuildingBlocks.Security.ErpPermissions.PurchasingGoodsReceiptsRecord, p));
    }

    private sealed class NativeNoPoPurchaseReads(World world) : IProductPurchaseRecordReader, IProductPurchaseCandidateReader
    {
        public Task<ProductStoredRecord?> ReadAsync(ProductPurchaseReadScope scope, Guid id, CancellationToken token) =>
            Task.FromResult(world.Records.Record);
        public Task<ProductPurchaseCandidateWindow> ReadAsync(ProductPurchaseReadScope scope, ProductPurchaseCandidateQueryV1 query,
            CancellationToken token) => Task.FromResult(new ProductPurchaseCandidateWindow([world.Records.Record!], false));
    }

    [Fact]
    public async Task Legacy_family_policy_keeps_nonsteel_out_of_steel_V1_paths_even_with_a_kg_binding()
    {
        var world = NonSteel();
        world.Settings.KilogramUnits.Add(StockUnitId);
        var definition = new DefinitionSource(Definition());
        var legacy = new ProductStockEligibilityService(world.Company, world.User, world.Authorization, world.Records,
            new ProductFamilyRequirementPolicyV2(definition), new ProductUnitProfileAdapter(world.Settings, world.Company));
        // The non-steel card is refused on its own family field (no longer a 503 for the whole read).
        var result = await legacy.EvaluateAsync(Selection, default);
        Assert.Null(result.Snapshot);
        Assert.Contains(new ProductFieldError("familyId", ProductFamilyPolicyCodesV1.RuleSetUnavailable), result.Errors);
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

    [Fact]
    public void Nonsteel_template_keeps_its_released_required_dictionary_field_without_inventing_a_coating_none_value()
    {
        var definition = Definition();
        var field = new ProductTemplateFieldV2("syn-material-kind", ProductTemplateFieldKindV2.DictionaryReference,
            null, true, "syn-material-kinds", false, null, null, null);
        definition = definition with
        {
            Templates = [definition.Templates[0] with { Fields = [field] }],
            Entries = [new("syn-material-kinds", "approved", "Synthetic approved kind", ProductDefinitionEntryStatusV2.Approved,
                "SYNTHETIC-URN-D27", null, null, false)]
        };
        ProductFamilyDefinitionRulesV2.RequireWellFormed(definition);
        var template = definition.Templates[0];
        Assert.Contains(ProductFamilyDefinitionRulesV2.ValidateAttributes(definition, template, null, requireComplete: true),
            error => error.Field == "references.attributes.syn-material-kind" && error.Code == ProductFamilyPolicyCodesV1.Required);
        var attributes = new Dictionary<string, JsonElement> { [field.Key] = JsonSerializer.SerializeToElement("approved") };
        Assert.Empty(ProductFamilyDefinitionRulesV2.ValidateAttributes(definition, template, attributes, requireComplete: true));
        attributes[field.Key] = JsonSerializer.SerializeToElement("unreleased");
        Assert.Contains(ProductFamilyDefinitionRulesV2.ValidateAttributes(definition, template, attributes, requireComplete: true),
            error => error.Code == ProductFamilyPolicyCodesV1.NotControlled);
    }

    [Theory]
    [InlineData("steel-role")] [InlineData("required-candidate")] [InlineData("missing-dictionary")]
    [InlineData("unknown-condition")] [InlineData("unknown-parent")] [InlineData("duplicate-key")]
    public void Nonsteel_exception_does_not_bypass_shared_template_structure_or_controlled_reference_guards(string fault)
    {
        var definition = Definition();
        var field = new ProductTemplateFieldV2("syn-material-kind", ProductTemplateFieldKindV2.DictionaryReference,
            null, true, "syn-material-kinds", false, null, null, null);
        field = fault switch
        {
            "steel-role" => field with { Role = ProductTemplateFieldRolesV2.Coating },
            "required-candidate" => field with { AllowsCandidate = true },
            "missing-dictionary" => field with { Dictionary = null },
            "unknown-condition" => field with { AppliesWhenField = "unknown", AppliesWhenCode = "approved" },
            "unknown-parent" => field with { ParentField = "unknown" },
            _ => field,
        };
        definition = definition with { Templates = [definition.Templates[0] with
            { Fields = fault == "duplicate-key" ? [field, field] : [field] }] };
        var refused = Assert.Throws<ProductOperationException>(() => ProductFamilyDefinitionRulesV2.RequireWellFormed(definition));
        Assert.Equal((503, ProductFamilyDefinitionRulesV2.InvalidDefinitionCode), (refused.StatusCode, refused.Code));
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
