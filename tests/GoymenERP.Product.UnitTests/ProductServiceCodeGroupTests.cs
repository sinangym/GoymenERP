using System.Text.Json;
using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Product.UnitTests;

/// <summary>
/// B2c-1, SINAN-CEVAP 2026-12-09 on Issue #1189 (comment 7560369948; KIM-D67, KIM-D108, KIM-D125): an HZM (service) card
/// has no stock unit and no family; its sales and purchase units are among kg, sefer, saat and adet (SINAN-CEVAP 7568477609
/// "Hizmette de kg olsun"; ton is used on no card); it is sellable
/// by its code group, and its sales snapshot carries no stock unit. Other groups are unchanged.
/// </summary>
public sealed class ProductServiceCodeGroupTests
{
    private static readonly Guid Kilogram = SettingsUnitIdentitiesV1.Kilogram;
    private static readonly Guid Piece = SettingsUnitIdentitiesV1.Piece;

    [Fact]
    public void The_service_group_is_HZM_its_trade_units_are_kg_sefer_saat_and_adet_and_it_needs_no_family()
    {
        Assert.Equal(ProductInitialCodeGroupV1.HzmGroupId, ProductServiceCodeGroupV1.HzmGroupId);
        Assert.Equal(Guid.Parse("06c8b876-2a0c-5abd-a210-bcb78c66c1fa"), ProductServiceCodeGroupV1.HzmGroupId);
        Assert.True(ProductServiceCodeGroupV1.IsService(ProductInitialCodeGroupV1.HzmGroupId));
        Assert.All(new[] { ProductInitialCodeGroupV1.SacGroupId, ProductInitialCodeGroupV1.BrpGroupId,
                ProductInitialCodeGroupV1.InsGroupId, ProductInitialCodeGroupV1.HadGroupId, ProductInitialCodeGroupV1.HrdGroupId },
            group => Assert.False(ProductServiceCodeGroupV1.IsService(group)));
        Assert.Equal(new HashSet<Guid> { SettingsUnitIdentitiesV1.Kilogram, SettingsUnitIdentitiesV1.Trip,
            SettingsUnitIdentitiesV1.Hour, SettingsUnitIdentitiesV1.Piece }, ProductServiceTradeUnitsV1.UnitIds);
        Assert.DoesNotContain(ProductInitialCodeGroupV1.HzmGroupId, ProductInitialCodeGroupV1.FamilyRequiredForActivationGroupIds);
    }

    [Fact]
    public void Every_service_trade_unit_has_an_approved_profile_in_every_company_from_the_decision_day_and_ton_has_none()
    {
        // SINAN-CEVAP 2026-12-09 on Issue #1189 (7564357876): saat (2 decimals) is opened like sefer; SINAN-CEVAP 7568477609
        // ("Hizmette de kg olsun"): kg replaces ton, which carries no profile. An HZM card's unit among kg, sefer, saat and adet is
        // usable in GDC, GSP and GIN.
        var decision = new DateOnly(2026, 12, 9);
        var expected = new Dictionary<Guid, (bool, int)>
        {
            [SettingsUnitIdentitiesV1.Kilogram] = (true, 3), [SettingsUnitIdentitiesV1.Hour] = (false, 2),
            [SettingsUnitIdentitiesV1.Trip] = (false, 0), [SettingsUnitIdentitiesV1.Piece] = (false, 0),
        };
        foreach (var company in new[] { ApprovedUnitProfileCatalog.GdcCompanyId, ApprovedUnitProfileCatalog.GspCompanyId,
                     ApprovedUnitProfileCatalog.GinCompanyId })
        {
            foreach (var unit in ProductServiceTradeUnitsV1.UnitIds)
            {
                var profile = ApprovedUnitProfileCatalog.Approved.VersionFor(company, unit, decision);
                Assert.NotNull(profile);
                Assert.True(profile!.IsActive);
                Assert.Equal(expected[unit], (profile.IsKilogram, profile.Scale));
            }
            Assert.Null(ApprovedUnitProfileCatalog.Approved.VersionFor(company, SettingsUnitIdentitiesV1.Tonne, decision));
        }
    }

    [Fact]
    public async Task A_catalog_that_does_not_answer_service_trade_units_refuses_every_one_of_them()
    {
        // #1279 B P3-3: the interface default is fail-closed (false), never a guessed yes.
        IProductReferenceCatalog legacy = new LegacyCatalog();
        foreach (var unit in ProductServiceTradeUnitsV1.UnitIds.Append(SettingsUnitIdentitiesV1.Tonne))
            Assert.False(await legacy.IsServiceTradeUnitValidAsync(unit, default));
    }

    [Fact]
    public async Task A_service_draft_with_only_service_units_is_valid_and_its_stock_role_is_never_asked()
    {
        var catalog = new Catalog(ProductServiceCodeGroupV1.HzmGroupId);
        var validated = await new ProductDraftValidator(catalog).ValidateCreateAsync(new("SENTETIK nakliye hizmeti",
            catalog.Group.Id, References: new(Units: new(Purchase: SettingsUnitIdentitiesV1.Trip, Sales: Piece))));

        Assert.Equal((SettingsUnitIdentitiesV1.Trip, Piece, (Guid?)null),
            (validated.References.Units!.Purchase, validated.References.Units.Sales, validated.References.Units.Stock));
        Assert.Equal([SettingsUnitIdentitiesV1.Trip, Piece], catalog.ServiceUnits);
        Assert.Empty(catalog.StockUnits);
        Assert.Empty(catalog.PlainUnits);
    }

    [Fact]
    public async Task A_service_draft_refuses_a_stock_unit_a_family_and_a_unit_outside_the_service_units()
    {
        var catalog = new Catalog(ProductServiceCodeGroupV1.HzmGroupId);
        var exception = await Assert.ThrowsAsync<ProductValidationException>(() => new ProductDraftValidator(catalog)
            .ValidateCreateAsync(new("SENTETIK hizmet", catalog.Group.Id, FamilyId: Guid.NewGuid(),
                References: new(Units: new(Stock: Kilogram, Purchase: SettingsUnitIdentitiesV1.Tonne, Sales: Piece)))));

        Assert.Contains(new ProductFieldError("familyId", "invalid_reference"), exception.Errors);
        Assert.Contains(new ProductFieldError("references.units.stock", "invalid_reference"), exception.Errors);
        Assert.Contains(new ProductFieldError("references.units.purchase", "invalid_reference"), exception.Errors);
        Assert.DoesNotContain(exception.Errors, error => error.Field == "references.units.sales");
        // The stock binding is refused by the group, never sent to the kilogram check.
        Assert.Empty(catalog.StockUnits);
    }

    [Fact]
    public async Task A_stockable_draft_keeps_the_kilogram_stock_check_and_never_asks_the_service_units()
    {
        var catalog = new Catalog(ProductInitialCodeGroupV1.SacGroupId);
        await new ProductDraftValidator(catalog).ValidateCreateAsync(new("SENTETIK sac", catalog.Group.Id,
            References: new(Units: new(Stock: Kilogram, Sales: Kilogram, Purchase: Piece))));

        Assert.Equal([Kilogram], catalog.StockUnits);
        Assert.Equal([Piece, Kilogram], catalog.PlainUnits);
        Assert.Empty(catalog.ServiceUnits);
    }

    [Fact]
    public async Task A_service_card_is_sellable_without_a_family_and_its_snapshot_carries_no_stock_unit()
    {
        var world = new ProductSalesEligibilityServiceTests.World { Record = ServiceRecord(new(Sales: Piece)) };

        var result = await world.Service().EvaluateAsync(
            ProductSalesEligibilityServiceTests.Selection with { OrderUnitId = Piece }, default);

        Assert.Empty(result.Errors);
        var snapshot = Assert.IsType<ProductSalesSnapshotV1>(result.Snapshot);
        Assert.Null(snapshot.StockUnit);
        Assert.Equal((Piece, Piece), (snapshot.SalesUnit.UnitId, snapshot.OrderUnit.UnitId));
        // No family policy for a service card; only its sales unit profile is read, behind the fences.
        Assert.Equal(0, world.Family.Calls);
        Assert.Equal([(Piece, ProductSalesEligibilityServiceTests.On)], world.Settings.Requests);
        Assert.Equal(3, world.Authorization.Calls);
    }

    [Theory]
    [InlineData("stock", "references.units.stock")]
    [InlineData("family", "familyId")]
    [InlineData("tonne-sales", "references.units.sales")]
    [InlineData("other-order-unit", "orderUnitId")]
    public async Task A_service_card_that_is_not_what_the_decision_describes_is_refused_and_no_snapshot_is_made(
        string fault, string field)
    {
        var record = fault switch
        {
            "stock" => ServiceRecord(new(Stock: Kilogram, Sales: Piece)),
            "family" => ServiceRecord(new(Sales: Piece), familyId: Guid.NewGuid()),
            "tonne-sales" => ServiceRecord(new(Sales: SettingsUnitIdentitiesV1.Tonne)),
            _ => ServiceRecord(new(Sales: Piece)),
        };
        var world = new ProductSalesEligibilityServiceTests.World { Record = record };
        var orderUnit = fault switch { "tonne-sales" => SettingsUnitIdentitiesV1.Tonne, "other-order-unit" => SettingsUnitIdentitiesV1.Trip, _ => Piece };

        var result = await world.Service().EvaluateAsync(
            ProductSalesEligibilityServiceTests.Selection with { OrderUnitId = orderUnit }, default);

        Assert.Null(result.Snapshot);
        Assert.Contains(result.Errors, error => error.Field == field);
        Assert.Equal(0, world.Family.Calls);
        Assert.Equal(0, world.Settings.Calls);
    }

    [Fact]
    public void The_sales_preconditions_do_not_ask_a_service_card_for_a_stock_unit_but_still_ask_every_other_card()
    {
        var selection = ProductSalesEligibilityServiceTests.Selection with { OrderUnitId = Piece };
        var service = ServiceRecord(new(Sales: Piece));
        Assert.Empty(ProductSalesPreconditions.Check(Card(service), selection));

        var stocked = ProductSalesEligibilityServiceTests.StoredProduct(units: new(Sales: Piece));
        Assert.Contains(new ProductFieldError("references.units.stock", "invalid_reference"),
            ProductSalesPreconditions.Check(Card(stocked), selection));
    }

    private static ProductCardView Card(ProductStoredRecord record) =>
        new(ProductDraftView.FromProduct(record.RestoreProduct()), record.RestoreReferences());

    private static ProductStoredRecord ServiceRecord(ProductUnitReferences units, Guid? familyId = null) =>
        new(ProductSalesEligibilityServiceTests.ProductId, "HZM-1", "SENTETIK nakliye hizmeti",
            ProductServiceCodeGroupV1.HzmGroupId, null, familyId, new(true, 1), new(true, 1), new(null, 0), new(null, 0), 1,
            long.Parse(ProductSalesEligibilityServiceTests.Version), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
            JsonSerializer.Serialize(new ProductReferences(Units: units), new JsonSerializerOptions(JsonSerializerDefaults.Web)));

    private sealed class Catalog(Guid groupId) : IProductReferenceCatalog
    {
        public ProductCodeGroup Group { get; } = new(groupId, "Sentetik grup", "HZM");
        public List<Guid> StockUnits { get; } = [];
        public List<Guid> PlainUnits { get; } = [];
        public List<Guid> ServiceUnits { get; } = [];

        public Task<ProductCodeGroup?> GetCodeGroupAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(id == Group.Id ? Group : null);
        public Task<bool> IsClassificationValidAsync(Guid groupId, Guid? classId, Guid? familyId,
            CancellationToken cancellationToken) => Task.FromResult(classId is null);
        public Task<bool> IsUnitValidAsync(Guid id, bool requiresKilogram, CancellationToken cancellationToken)
        {
            PlainUnits.Add(id);
            return Task.FromResult(true);
        }
        public Task<bool> IsStockUnitValidAsync(Guid id, Guid? familyId, CancellationToken cancellationToken)
        {
            StockUnits.Add(id);
            return Task.FromResult(id == Kilogram);
        }
        public Task<bool> IsServiceTradeUnitValidAsync(Guid id, CancellationToken cancellationToken)
        {
            ServiceUnits.Add(id);
            return Task.FromResult(ProductServiceTradeUnitsV1.UnitIds.Contains(id));
        }
        public Task<bool> IsTrackingPolicyValidAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<IReadOnlyList<ProductFieldError>> ValidateTemplateAsync(Guid? familyId, ProductReferences references,
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ProductFieldError>>([]);
    }

    private sealed class LegacyCatalog : IProductReferenceCatalog
    {
        public Task<ProductCodeGroup?> GetCodeGroupAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult<ProductCodeGroup?>(null);
        public Task<bool> IsClassificationValidAsync(Guid groupId, Guid? classId, Guid? familyId, CancellationToken cancellationToken) =>
            Task.FromResult(true);
        public Task<bool> IsUnitValidAsync(Guid id, bool requiresKilogram, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<bool> IsTrackingPolicyValidAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<IReadOnlyList<ProductFieldError>> ValidateTemplateAsync(Guid? familyId, ProductReferences references,
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ProductFieldError>>([]);
    }
}
