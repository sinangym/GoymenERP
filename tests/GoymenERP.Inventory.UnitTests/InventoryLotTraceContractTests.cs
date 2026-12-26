using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>ALS-D174: which facts of a lot can stand together.</summary>
public sealed class InventoryLotTraceContractTests
{
    private const string Documents = InventoryLotTraceV1.DocumentsPending, Control = InventoryLotTraceV1.QualityControlPending;

    [Theory]
    [InlineData(null, null, null, true)]
    [InlineData("TR", "S235JR", null, true)]
    [InlineData("TR", "S235JR", Control, true)]
    [InlineData(null, null, Documents, true)]
    [InlineData("TR", null, Documents, true)]
    [InlineData("TR", "S235JR", Documents, true)]
    // Goods with a missing fact are not free, and there is nothing to control yet.
    [InlineData("TR", null, null, false)]
    [InlineData(null, "S235JR", null, false)]
    [InlineData("TR", null, Control, false)]
    [InlineData("tr", "S235JR", null, false)]
    [InlineData("TUR", "S235JR", null, false)]
    [InlineData("TR", " S235JR", null, false)]
    [InlineData("TR", "", null, false)]
    [InlineData("TR", "S235\nJR", null, false)]
    [InlineData("TR", "S235JR", "Other", false)]
    public void Goods_are_free_only_with_both_facts(string? origin, string? quality, string? hold, bool valid) =>
        Assert.Equal(valid, InventoryLotTraceV1.IsValid(origin, quality, hold));

    [Fact]
    public void A_declared_quality_has_its_longest_text()
    {
        Assert.True(InventoryLotTraceV1.IsValid("TR", new string('S', InventoryLotTraceV1.MaximumQualityLength), null));
        Assert.False(InventoryLotTraceV1.IsValid("TR", new string('S', InventoryLotTraceV1.MaximumQualityLength + 1), null));
    }

    [Fact]
    public void Dividing_waiting_goods_answers_the_published_codes()
    {
        Assert.Contains(InventoryLotTraceCodesV1.Hold, InventoryLabelTransformationHttpCodesV1.Status409Codes);
        Assert.Contains(InventoryCustomerReturnStockCodesV1.Held, InventoryLabelTransformationHttpCodesV1.Status409Codes);
    }
}
