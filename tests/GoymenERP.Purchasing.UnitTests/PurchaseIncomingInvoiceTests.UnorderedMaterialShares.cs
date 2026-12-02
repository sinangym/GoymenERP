using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Purchasing.UnitTests;

public sealed partial class PurchaseIncomingInvoiceTests
{
    [Fact]
    public void Material_invoice_can_combine_real_partial_acceptance_shares_and_keep_cost_effect_explicitly_typed()
    {
        var invoice = Invoice();
        var first = UnorderedSource(invoice) with { Quantity = 4m, AcceptedQuantity = 8m };
        var second = UnorderedSource(invoice) with { Quantity = 6m, AcceptedQuantity = 10m };
        invoice.MatchUnorderedReceiptShares(1, [first, second], "matcher");
        Assert.Equal(100m, invoice.Amounts.Net); Assert.Empty(invoice.Matches); Assert.Null(invoice.Policy); Assert.Empty(invoice.Variances);
        invoice.Finalize(2, Guid.NewGuid(), "finalizer", Now);
        var restored = JsonSerializer.Deserialize<PurchaseIncomingInvoiceSnapshot>(JsonSerializer.Serialize(PurchaseIncomingInvoiceSnapshot.Capture(invoice)))!.Restore();
        Assert.Equal(new[] { first, second }, restored.UnorderedMatches);
        var line = Assert.Single(PurchaseIncomingInvoiceFinalizationV1.Event(restored).Lines);
        Assert.Null(line.GoodsCostSource); Assert.Null(line.UnorderedGoodsCostSource);
        var shares = Assert.IsAssignableFrom<IReadOnlyList<PurchaseInvoiceUnorderedGoodsCostSourceV1>>(line.UnorderedGoodsCostShares);
        Assert.Equal(new[] { 4m, 6m }, shares.Select(x => x.MatchedQuantity));
        Assert.Equal(new decimal?[] { 8m, 10m }, shares.Select(x => x.AcceptedQuantity));
        Assert.Equal(new[] { first.ReceiptId, second.ReceiptId }, shares.Select(x => x.ReceiptId));
    }

    [Theory]
    [InlineData("excess")]
    [InlineData("missing")]
    [InlineData("wrong-source")]
    [InlineData("legacy-mix")]
    [InlineData("duplicate")]
    public void Material_share_matching_cannot_invent_or_double_claim_a_receipt_quantity(string fault)
    {
        var invoice = Invoice(); var first = UnorderedSource(invoice) with { Quantity = 4m, AcceptedQuantity = 4m };
        var second = UnorderedSource(invoice) with { Quantity = 6m, AcceptedQuantity = 6m };
        var sources = fault switch
        {
            "excess" => new[] { first with { AcceptedQuantity = 3m }, second },
            "missing" => new[] { first },
            "wrong-source" => new[] { first with { ReceiptId = Guid.Empty }, second },
            "legacy-mix" => new[] { first with { AcceptedQuantity = null }, second },
            _ => new[] { first, first }
        };
        Assert.Throws<PurchasingRuleException>(() => invoice.MatchUnorderedReceiptShares(1, sources, "matcher"));
        Assert.Equal(1, invoice.Version); Assert.Empty(invoice.UnorderedMatches);
    }

    [Fact]
    public void Legacy_whole_material_hash_shape_remains_null_omitted_and_cannot_bypass_new_share_guard()
    {
        var invoice = Invoice(); var source = UnorderedSource(invoice);
        Assert.DoesNotContain("AcceptedQuantity", JsonSerializer.Serialize(source));
        invoice.MatchUnordered(1, [source], "matcher"); invoice.Finalize(2, Guid.NewGuid(), "finalizer", Now);
        var line = Assert.Single(PurchaseIncomingInvoiceFinalizationV1.Event(invoice).Lines);
        Assert.NotNull(line.UnorderedGoodsCostSource); Assert.Null(line.UnorderedGoodsCostShares);
        Assert.DoesNotContain("unorderedGoodsCostShares", JsonSerializer.Serialize(line, PurchasingJson.Options));
        var other = Invoice();
        Assert.Throws<PurchasingRuleException>(() => other.MatchUnordered(1, [UnorderedSource(other) with { AcceptedQuantity = 10m }], "matcher"));
    }
}
