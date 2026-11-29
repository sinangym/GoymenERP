using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
namespace GoymenERP.Purchasing.UnitTests;
public sealed partial class PurchaseIncomingInvoiceWorkflowTests
{
    [Theory]
    [InlineData("litre", "volume")][InlineData("metre", "length")]
    public async Task Declared_NOPO_goods_reuse_approved_Product_base_proof_and_exact_frozen_Settings_unit_without_fabricating_kg(string code, string dimension)
    {
        var world = new World(); var request = UnorderedRecordRequest() with { UnitId = Guid.NewGuid(), AcceptedQuantity = "1.25" };
        var masters = new UnorderedMasterPorts(request) { IsKg = false, UnitCode = code, Dimension = dimension, Scale = 2 };
        var product = new NoPoBaseProduct(masters, BaseProductProof(request, masters.BusinessDate));
        var store = new UnorderedMemoryStore(); var service = BaseOccurrenceService(world, masters, product, masters, store);
        var result = await service.RecordOccurrenceAsync(new(request, masters.BusinessDate), Metadata("nopo-native-base-unit"));
        Assert.Equal(request.UnitId, result.Record.Source.UnitId); Assert.Equal("1.25", result.Record.Source.AcceptedQuantity);
        Assert.Equal(request.UnitProfile, result.Record.UnitProfile); Assert.NotNull(store.Saved);
        Assert.Equal(new ProductPurchaseSelectionV1(((PurchaseUnorderedGoodsSubjectV1)request.Subject).ProductId,
            ((PurchaseUnorderedGoodsSubjectV1)request.Subject).ProductVersion, request.UnitId, masters.BusinessDate), Assert.Single(product.Selections));
        Assert.Equal(new[] { "supplier", "product", "unit", "unit" }, masters.Calls);
        Assert.Empty(world.Finance.Offers);
        // The existing ordered/legacy verifier still refuses this physical unit rather than mapping it to kg.
        Assert.Equal(PurchaseUnitCodes.UnitUnsupported, (await new PurchaseUnitVerifier(masters).VerifyAsync(Company, request.UnitId, 1.25m, masters.BusinessDate)).Code);
    }
    [Theory]
    [InlineData("company", 503)][InlineData("product", 503)][InlineData("version", 503)][InlineData("unit", 503)]
    [InlineData("day", 503)][InlineData("profile", 409)][InlineData("profile-version", 409)][InlineData("scale", 503)]
    [InlineData("denied", 403)][InlineData("unavailable", 503)][InlineData("stale", 409)]
    public async Task NOPO_base_owner_identity_date_profile_and_permission_proof_cannot_be_substituted(string fault, int status)
    {
        var world = new World(); var request = UnorderedRecordRequest() with { UnitId = Guid.NewGuid(), AcceptedQuantity = "1.25" };
        var masters = new UnorderedMasterPorts(request) { IsKg = false, UnitCode = "litre", Dimension = "volume", Scale = 2 };
        var proof = BaseProductProof(request, masters.BusinessDate);
        proof = fault switch { "company" => proof with { CompanyId = Guid.NewGuid() }, "product" => proof with { ProductId = Guid.NewGuid() },
            "version" => proof with { ProductVersion = "SENTETIK-stale" }, "unit" => proof with { UnitId = Guid.NewGuid() },
            "day" => proof with { EffectiveOn = proof.EffectiveOn.AddDays(1) }, "profile" => proof with { UnitProfileId = Guid.NewGuid() },
            "profile-version" => proof with { UnitProfileVersion = proof.UnitProfileVersion + 1 }, "scale" => proof with { QuantityScale = 3 }, _ => proof };
        var product = new NoPoBaseProduct(masters, proof);
        if (fault == "denied") product.Answer = new(ProductPurchaseEligibilityOutcomeV1.Denied, null, []);
        if (fault == "unavailable") product.Answer = new(ProductPurchaseEligibilityOutcomeV1.Unavailable, null, []);
        if (fault == "stale") product.Answer = new(ProductPurchaseEligibilityOutcomeV1.Refused, null, [new("expectedProductVersion", "version_conflict")]);
        var store = new UnorderedMemoryStore();
        var error = await Assert.ThrowsAsync<PurchasingServiceException>(() => BaseOccurrenceService(world, masters, product, masters, store)
            .RecordOccurrenceAsync(new(request, masters.BusinessDate), Metadata("nopo-base-owner-refused")));
        Assert.Equal(status, error.Status); Assert.Null(store.Saved); Assert.Empty(world.Finance.Offers);
    }
    [Theory]
    [InlineData("profile", 409)][InlineData("company", 503)][InlineData("inactive", 422)][InlineData("future", 422)]
    [InlineData("expired", 422)][InlineData("quantity-scale", 422)][InlineData("supplier", 409)]
    public async Task NOPO_base_quantity_and_real_effective_profile_or_stale_supplier_stay_fail_closed(string fault, int expected)
    {
        var world = new World(); var request = UnorderedRecordRequest() with { UnitId = Guid.NewGuid(), AcceptedQuantity = fault == "quantity-scale" ? "1.255" : "1.25" };
        var masters = new UnorderedMasterPorts(request) { IsKg = false, UnitCode = "litre", Dimension = "volume", Scale = 2,
            Fault = fault == "supplier" ? "supplier-version" : "" };
        var product = new NoPoBaseProduct(masters, BaseProductProof(request, masters.BusinessDate)); var settings = new NoPoBaseSettings(masters, fault);
        var store = new UnorderedMemoryStore();
        Assert.Equal(expected, (await Assert.ThrowsAsync<PurchasingServiceException>(() => BaseOccurrenceService(world, masters, product, settings, store)
            .RecordOccurrenceAsync(new(request, masters.BusinessDate), Metadata("nopo-base-profile-refused")))).Status);
        Assert.Null(store.Saved); Assert.Empty(world.Finance.Offers);
    }
    [Theory]
    [InlineData("company")][InlineData("authority")]
    public async Task NOPO_base_owner_await_rechecks_live_company_and_authority_before_persisting(string fault)
    {
        var world = new World(); var request = UnorderedRecordRequest() with { UnitId = Guid.NewGuid(), AcceptedQuantity = "1.25" };
        var masters = new UnorderedMasterPorts(request) { IsKg = false, UnitCode = "litre", Dimension = "volume", Scale = 2 };
        var product = new NoPoBaseProduct(masters, BaseProductProof(request, masters.BusinessDate))
        { During = () => { if (fault == "company") world.Company.Set(Guid.NewGuid()); else world.Authority.Denied = PurchasingPermissionManifestV1.GoodsReceiptsRecord; } };
        var store = new UnorderedMemoryStore();
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => BaseOccurrenceService(world, masters, product, masters, store)
            .RecordOccurrenceAsync(new(request, masters.BusinessDate), Metadata("nopo-base-late-fence")))).Status);
        Assert.Null(store.Saved);
    }
    [Fact]
    public async Task NOPO_base_extension_is_default_closed_and_does_not_change_legacy_semantic_occurrence_unit_policy()
    {
        var world = new World(); var request = UnorderedRecordRequest() with { UnitId = Guid.NewGuid() };
        var masters = new UnorderedMasterPorts(request) { IsKg = false, UnitCode = "metre", Dimension = "length" };
        var store = new UnorderedMemoryStore();
        var service = BaseOccurrenceService(world, masters, masters, masters, store);
        Assert.Equal(503, (await Assert.ThrowsAsync<PurchasingServiceException>(() => service.RecordOccurrenceAsync(new(request, masters.BusinessDate), Metadata("nopo-default-base-closed")))).Status);
        Assert.Equal(422, (await Assert.ThrowsAsync<PurchasingServiceException>(() => service.RecordAsync(request, Metadata("nopo-legacy-unit-closed")))).Status);
        Assert.Null(store.Saved);
    }
    private static PurchaseUnorderedBaseUnitProductProofV1 BaseProductProof(RecordPurchaseUnorderedAcceptanceV1 request, DateOnly day)
    {
        var goods = (PurchaseUnorderedGoodsSubjectV1)request.Subject;
        return new(Company, goods.ProductId, goods.ProductVersion, request.UnitId, request.UnitProfile.ProfileId, request.UnitProfile.Version, 2, false, day);
    }
    private static PurchaseUnorderedAcceptanceServiceV1 BaseOccurrenceService(World world, UnorderedMasterPorts masters,
        IPurchaseUnorderedProductEligibilityPortV1 product, ISettingsPrerequisiteProvider settings, UnorderedMemoryStore store) =>
        new(world.Company, world.User, world.Authority, new Correlation(), store, new Clock(),
            new PurchaseUnorderedAcceptancePrerequisitesV1(world.Company, masters, settings, masters, new(settings), product, masters, new OccurrenceDocuments()));
    private sealed class NoPoBaseProduct(UnorderedMasterPorts original, PurchaseUnorderedBaseUnitProductProofV1 proof) : IPurchaseUnorderedProductEligibilityPortV1
    {
        public PurchaseUnorderedBaseUnitEligibilityV1 Answer { get; set; } = new(ProductPurchaseEligibilityOutcomeV1.Eligible, proof, []);
        public Action? During { get; init; } public List<ProductPurchaseSelectionV1> Selections { get; } = [];
        public Task<ProductPurchaseEligibilityAnswerV1> EvaluateAsync(ProductPurchaseSelectionV1 input, CancellationToken token = default) => original.EvaluateAsync(input, token);
        public Task<PurchaseUnorderedBaseUnitEligibilityV1> EvaluateBaseUnitAsync(ProductPurchaseSelectionV1 input, CancellationToken token = default)
        { Selections.Add(input); During?.Invoke(); return Task.FromResult(Answer); }
    }
    private sealed class NoPoBaseSettings(UnorderedMasterPorts original, string fault) : ISettingsPrerequisiteProvider
    {
        private int reads;
        public async Task<UnitProfileV1> GetUnitProfileAsync(Guid unit, DateOnly day, CancellationToken token = default)
        {
            var profile = await original.GetUnitProfileAsync(unit, day, token);
            if (++reads != 2) return profile;
            return fault switch { "profile" => profile with { Profile = new(Guid.NewGuid(), 1) }, "company" => profile with { CompanyId = Guid.NewGuid() },
                "inactive" => profile with { IsActive = false }, "future" => profile with { EffectiveFrom = day.AddDays(1) },
                "expired" => profile with { EffectiveThrough = day.AddDays(-1) }, _ => profile };
        }
        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currency, string operation, DateOnly day, CancellationToken token = default) => throw new NotSupportedException();
        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly day, DateOnly? value, CancellationToken token = default) => throw new NotSupportedException();
    }
}
