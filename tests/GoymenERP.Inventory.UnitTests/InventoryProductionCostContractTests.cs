using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Inventory.UnitTests;

public sealed class InventoryProductionCostContractTests
{
    [Fact]
    public void Closing_totals_balance_to_the_kurus_with_the_scrap_that_left_as_an_expense()
    {
        var totals = new InventoryManufacturingCostTotalsV1(1000m, 20m, [new(Guid.NewGuid(), 40m)]);
        Assert.True(totals.Balances([900m, 60m, null]));
        Assert.False(totals.Balances([900m, 60.01m]));
        Assert.False((totals with { ProcessLossKg = -1m }).Balances([960m]));
        Assert.False(new InventoryManufacturingCostTotalsV1(960m, 0m, [new(Guid.NewGuid(), -40m)]).Balances([1000m]));
    }

    [Fact]
    public void The_material_event_keeps_the_agreed_names_and_says_waiting_without_a_number()
    {
        var json = JsonSerializer.Serialize(new InventoryProductionMaterialRecordedV1(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1,
            ProductionMaterialDirectionV1.Issue, null, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Company", Guid.NewGuid(), "10",
            ProductionMaterialTlStatusV1.Waiting, null, null, InventoryAccountClassV1.Unknown, StockOriginV1.Period, DateTimeOffset.UnixEpoch,
            "SENTETIK", "SENTETIK-KAYDEDEN"), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var document = JsonDocument.Parse(json);
        Assert.Equal(["companyId", "orderId", "movementId", "revision", "direction", "sourceMovementId", "labelId", "productId", "locationId",
            "ownerKind", "ownerId", "quantityKg", "tlStatus", "tlAmount", "tlAmountRounded", "accountClass", "origin", "occurredAtUtc",
            "correlationId", "recordedBy"], document.RootElement.EnumerateObject().Select(property => property.Name));
        Assert.Equal("Issue", document.RootElement.GetProperty("direction").GetString());
        Assert.Equal("Waiting", document.RootElement.GetProperty("tlStatus").GetString());
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("tlAmount").ValueKind);
    }

    [Theory]
    [InlineData("resale", "Trade")]
    [InlineData("production-input", "Production")]
    [InlineData("service", "Unknown")]
    [InlineData(null, "Unknown")]
    public void The_invoice_purpose_gives_the_class(string? purpose, string expected) =>
        Assert.Equal(expected, InventoryAccountClassV1.OfPurpose(purpose));

    [Fact]
    public void Goods_of_two_known_classes_conflict_and_an_unknown_one_only_makes_the_result_unknown()
    {
        Assert.True(InventoryAccountClassV1.Conflict(["Trade", "Production"]));
        Assert.False(InventoryAccountClassV1.Conflict(["Trade", "Unknown", "Trade"]));
        Assert.Equal("Unknown", InventoryAccountClassV1.Common(["Trade", "Unknown"]));
        Assert.Equal("Trade", InventoryAccountClassV1.Common(["Trade", "Trade"]));
        Assert.Equal("Unknown", InventoryAccountClassV1.Common([]));
    }

    [Theory]
    [InlineData(true, false, "FinishedProduced")]
    [InlineData(false, true, "SemiFinished")]
    [InlineData(true, true, null)]
    [InlineData(false, false, null)]
    [InlineData(null, true, null)]
    [InlineData(true, null, null)]
    public void The_product_card_names_the_class_of_an_output_only_when_it_has_one_use(bool? sellable, bool? input, string? expected) =>
        Assert.Equal(expected, InventoryAccountClassV1.OfCard(sellable, input));
}
