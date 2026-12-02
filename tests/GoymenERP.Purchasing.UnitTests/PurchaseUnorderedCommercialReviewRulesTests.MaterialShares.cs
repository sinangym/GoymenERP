using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Purchasing.UnitTests;

public sealed partial class PurchaseUnorderedCommercialReviewRulesTests
{
    [Fact]
    public void Commercial_partial_review_freezes_actual_invoice_price_and_genuine_receipt_quantity_without_expected_PO_net()
    {
        var world = World(); var request = world.Request with { MatchedQuantity = "4" };
        var record = PurchaseUnorderedCommercialReviewRulesV1.Prepare(world.Invoice, world.Receipt, request, "reviewer", Now);
        Assert.Equal(10m, record.Facts.Quantity); Assert.Equal(100m, record.Facts.Amounts.Net);
        Assert.Equal(new PurchaseUnorderedCommercialShareV1(10m, 4m), record.Facts.Share);
        Assert.Equal(10m, record.Facts.QuantityProof.Quantity);
        Assert.DoesNotContain("expectedNet", JsonSerializer.Serialize(record, PurchasingJson.Options), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("0")] [InlineData("11")] [InlineData("4.5")] [InlineData("04")]
    public void Commercial_partial_review_rejects_invalid_excess_or_unapproved_fractional_share(string quantity)
    {
        var world = World();
        Assert.Throws<PurchasingServiceException>(() => PurchaseUnorderedCommercialReviewRulesV1.Prepare(world.Invoice,
            world.Receipt, world.Request with { MatchedQuantity = quantity }, "reviewer", Now));
    }

    [Fact]
    public void Historical_whole_commercial_review_keeps_old_request_and_facts_shape()
    {
        var world = World(); var record = PurchaseUnorderedCommercialReviewRulesV1.Prepare(world.Invoice, world.Receipt, world.Request, "reviewer", Now);
        var json = JsonSerializer.Serialize(record, PurchasingJson.Options);
        Assert.DoesNotContain("matchedQuantity", json); Assert.DoesNotContain("\"share\"", json);
        Assert.Null(record.Facts.Share);
    }
}
