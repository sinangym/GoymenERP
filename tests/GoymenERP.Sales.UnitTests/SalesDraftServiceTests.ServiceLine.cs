namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// B2c-1, SINAN-CEVAP 2026-12-09 on Issue #1189 (comment 7560369948; KIM-D108): the Product owner answers a service (HZM)
/// card with no stock unit. Sales keeps that null on the line's product snapshot and stores the draft; the other
/// bindings are checked as before.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    [Fact]
    public async Task A_service_product_without_a_stock_unit_is_stored_as_a_draft_line_with_no_stock_binding()
    {
        // SINAN-CEVAP 2026-12-09 (#1189 7564357876): the line is in the card's own sales unit (here saat; 7568477609 adds kg).
        var world = ServiceWorld();
        var hour = Modules.Settings.Application.Contracts.V1.SettingsUnitIdentitiesV1.Hour;

        var response = await world.Service().CreateDraftAsync(ServiceRequest(hour, "1.25"), Metadata("SENTETIK-service-line"));

        Assert.False(response.IsReplay);
        var line = Assert.Single(Assert.Single(world.Store.Drafts).Lines);
        Assert.Null(line.Product.StockUnit);
        Assert.Equal((hour, hour), (line.Product.SalesUnit.UnitId, line.Product.OrderUnit.UnitId));
        Assert.Equal((Product, "1.25"), (response.Detail.Lines[0].ProductId, response.Detail.Lines[0].Quantity));
    }

    [Fact]
    public async Task A_stocked_product_still_keeps_its_stock_binding_on_the_draft_line()
    {
        var world = new World();

        await world.Service().CreateDraftAsync(Request(), Metadata("SENTETIK-stocked-line"));

        var line = Assert.Single(Assert.Single(world.Store.Drafts).Lines);
        Assert.Equal((Company, KgUnit), (line.Product.StockUnit!.CompanyId, line.Product.StockUnit.UnitId));
    }
}
