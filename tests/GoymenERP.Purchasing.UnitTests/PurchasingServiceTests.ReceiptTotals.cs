using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>hubvogal H-12 through the service: the list item and the order READ carry the per-unit totals and the receipt badge; a command answer never does. SENTETIK.</summary>
public sealed partial class PurchasingServiceTests
{
    [Fact]
    public async Task The_list_and_the_order_read_carry_the_unit_totals_and_receipt_badge_and_a_command_answer_does_not()
    {
        var world = new World();
        var created = await world.Service().CreateOrderAsync(OrderOf(null, null, "12.5"), Metadata("k-h12-totals"));

        Assert.Null(created.Detail.Order.QuantityTotals);
        Assert.Null(created.Detail.Order.ReceiptState);
        var json = System.Text.Json.JsonSerializer.Serialize(created, PurchasingJson.Options);
        Assert.DoesNotContain("quantityTotals", json, StringComparison.Ordinal);
        Assert.DoesNotContain("receiptState", json, StringComparison.Ordinal);

        var item = Assert.Single((await world.Service().GetOrderListAsync(new PurchaseOrderListQuery())).Items);
        Assert.Equal([new PurchaseOrderQuantityTotalView(KgUnit, "Kilogram", "12.5", "0", "12.5")], item.QuantityTotals);
        Assert.Equal(PurchaseOrderReceiptStatesV1.None, item.ReceiptState);

        var detail = await world.Service().GetOrderDetailAsync(item.Id);
        Assert.Equal(item.QuantityTotals, detail.Order.QuantityTotals);
        Assert.Equal(PurchaseOrderReceiptStatesV1.None, detail.Order.ReceiptState);
    }
}
