using System.Text.Json;
using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using static GoymenERP.Product.UnitTests.ProductSalesEligibilityServiceTests;

namespace GoymenERP.Product.UnitTests;

/// <summary>
/// B2c-2 (SINAN-CEVAP 2026-12-09 on Issue #1189, comment 7560369948 item 4; KIM-D67, KIM-D108, KIM-D125): a service (HZM) card is
/// purchasable by its code group without the family policy; its purchase unit is a service trade unit; it is never physically
/// received through the unordered acceptance surface.
/// </summary>
public sealed partial class ProductPurchaseSelectionTests
{
    private static ProductStoredRecord ServiceRecord(Guid purchaseUnit, Guid? stock = null, Guid? familyId = null) => Record() with
    {
        GroupId = ProductServiceCodeGroupV1.HzmGroupId, FamilyId = familyId,
        ReferencesJson = JsonSerializer.Serialize(new ProductReferences(Units: new(Stock: stock, Purchase: purchaseUnit)),
            new JsonSerializerOptions(JsonSerializerDefaults.Web)),
    };

    [Theory]
    [InlineData("kilogram")] [InlineData("trip")] [InlineData("hour")] [InlineData("piece")]
    public async Task A_service_card_is_purchasable_in_a_service_unit_without_asking_the_family_policy(string name)
    {
        var unit = name switch
        {
            "kilogram" => SettingsUnitIdentitiesV1.Kilogram, "trip" => SettingsUnitIdentitiesV1.Trip,
            "hour" => SettingsUnitIdentitiesV1.Hour, _ => SettingsUnitIdentitiesV1.Piece,
        };
        var w = new PurchaseWorld(); w.Reader.Record = ServiceRecord(unit);

        var answer = await w.Service().EvaluateAsync(Selection with { UnitId = unit }, default);

        Assert.Empty(answer.Errors);
        var snapshot = Assert.IsType<ProductPurchaseSnapshotV1>(answer.Snapshot);
        Assert.True(snapshot.IsService);
        Assert.Equal(unit, snapshot.PurchaseUnit.UnitId);
        Assert.Equal(0, w.Common.Family.Calls);
    }

    [Fact]
    public async Task A_goods_card_snapshot_is_not_a_service()
    {
        var answer = await new PurchaseWorld().Service().EvaluateAsync(Selection, default);
        Assert.False(Assert.IsType<ProductPurchaseSnapshotV1>(answer.Snapshot).IsService);
    }

    [Fact]
    public async Task A_service_card_in_ton_or_another_unit_outside_the_service_trade_units_is_refused_before_any_unit_read()
    {
        var w = new PurchaseWorld(); w.Reader.Record = ServiceRecord(SettingsUnitIdentitiesV1.Tonne);

        var answer = await w.Service().EvaluateAsync(Selection with { UnitId = SettingsUnitIdentitiesV1.Tonne }, default);

        Assert.Null(answer.Snapshot);
        Assert.Equal([new ProductFieldError("references.units.purchase", "invalid_reference")], answer.Errors);
        Assert.Empty(w.Common.Settings.Requests);
    }

    [Fact]
    public async Task A_service_card_with_a_stored_stock_unit_or_family_is_refused_never_ignored()
    {
        var w = new PurchaseWorld();
        w.Reader.Record = ServiceRecord(SettingsUnitIdentitiesV1.Hour, stock: StockUnitId, familyId: Guid.NewGuid());

        var answer = await w.Service().EvaluateAsync(Selection with { UnitId = SettingsUnitIdentitiesV1.Hour }, default);

        Assert.Null(answer.Snapshot);
        Assert.Contains(new ProductFieldError("references.units.stock", "invalid_reference"), answer.Errors);
        Assert.Contains(new ProductFieldError("familyId", "invalid_reference"), answer.Errors);
    }

    [Fact]
    public async Task The_unordered_acceptance_surface_refuses_a_service_card_because_it_is_never_received()
    {
        var w = new PurchaseWorld(); w.Reader.Record = ServiceRecord(SettingsUnitIdentitiesV1.Hour);

        var answer = await w.Unordered().EvaluateAsync(Selection with { UnitId = SettingsUnitIdentitiesV1.Hour }, default);

        Assert.Null(answer.Snapshot);
        Assert.Equal([new ProductFieldError("productId", ProductPurchaseEligibilityService.ServiceNotReceivableCode)], answer.Errors);
    }
}
