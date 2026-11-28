using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;

namespace GoymenERP.Inventory.UnitTests;

public sealed partial class InventoryPurchaseInvoiceCostSourceTests
{
    [Fact]
    public void Genuine_partial_unordered_cost_sources_remain_retryable_without_silent_legacy_projection()
    {
        var source = UnorderedCostSource(); var line = source.Lines![0];
        var partial = line.UnorderedGoodsCostSource! with { MatchedQuantity = 1, AcceptedQuantity = 3 };
        source = source with { Lines = [line with { UnorderedGoodsCostSource = null, UnorderedGoodsCostShares = [partial] }] };
        Assert.Equal("purchase_invoice_unordered_cost_pending", Assert.Throws<InvalidOperationException>(() => Read(source)).Message);
        Assert.Contains("\"acceptedQuantity\":3", JsonSerializer.Serialize(source, Json), StringComparison.Ordinal);
    }
    [Fact]
    public void Whole_unordered_source_uses_actual_frozen_fiscal_quantity_and_net_without_PO_kg_or_tax_allocation()
    {
        var source = UnorderedCostSource(); var result = Read(source);
        Assert.Empty(result.Receipts);
        var share = Assert.Single(result.UnorderedReceipts!);
        Assert.Equal(source.Lines![0].LineId, share.InvoiceLineId);
        Assert.Equal(0, share.TlNetValue.Value().CompareTo(ExactCostRatio.Of(100.01m)));
        Assert.Equal(3m, share.Source.MatchedQuantity);
        Assert.DoesNotContain("orderId", JsonSerializer.Serialize(share, Json), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("kilogram", JsonSerializer.Serialize(share, Json), StringComparison.OrdinalIgnoreCase);
    }
    [Fact]
    public void Foreign_unordered_source_uses_only_frozen_functional_net_and_does_not_choose_an_exchange_rate()
    {
        var source = UnorderedCostSource();
        source = source with { CurrencyId = Guid.NewGuid(), Net = 10m, FunctionalNet = 400.01m,
            Lines = [source.Lines![0] with { Net = 10m, FunctionalNet = 400.01m }] };
        Assert.Equal(0, Assert.Single(Read(source).UnorderedReceipts!).TlNetValue.Value().CompareTo(ExactCostRatio.Of(400.01m)));
    }
    [Theory]
    [InlineData("missing-fiscal")] [InlineData("profile")] [InlineData("quantity")] [InlineData("source-version")]
    [InlineData("label-version")] [InlineData("mixed-PO")] [InlineData("many-lines")]
    public void Unknown_changed_partial_or_mixed_source_stays_retryable_instead_of_admitting_zero_cost(string fault)
    {
        var source = UnorderedCostSource(); var line = source.Lines![0]; var receipt = line.UnorderedGoodsCostSource!;
        line = fault switch
        {
            "missing-fiscal" => line with { QuantityProof = null },
            "profile" => line with { UnorderedGoodsCostSource = receipt with { UnitProfileVersion = 2 } },
            "quantity" => line with { UnorderedGoodsCostSource = receipt with { MatchedQuantity = 2m } },
            "source-version" => line with { UnorderedGoodsCostSource = receipt with { SourceInvoiceVersion = source.Version } },
            "label-version" => line with { UnorderedGoodsCostSource = receipt with { LabelVersion = "02" } },
            "mixed-PO" => line with { GoodsCostSource = Source().Lines![0].GoodsCostSource },
            _ => line
        };
        source = source with { Lines = fault == "many-lines" ? [line, line with { LineId = Guid.NewGuid() }] : [line] };
        Assert.Equal("purchase_invoice_unordered_cost_pending", Assert.Throws<InvalidOperationException>(() => Read(source)).Message);
    }
    [Fact]
    public void Legacy_line_projection_keeps_the_old_null_omitted_surface()
    {
        var json = JsonSerializer.Serialize(Source(), Json);
        Assert.DoesNotContain("unorderedGoodsCostSource", json);
        Assert.DoesNotContain("quantityProof", json);
    }
    private static InventoryPurchaseInvoiceCostSourceV1 UnorderedCostSource()
    {
        var invoice = Source(); var line = invoice.Lines![0]; var product = Guid.NewGuid(); var unit = Guid.NewGuid(); var profile = Guid.NewGuid();
        return invoice with { Lines = [line with { GoodsCostSource = null,
            UnorderedGoodsCostSource = new(Guid.NewGuid(), new string('b', 64), 1, Guid.NewGuid(), Guid.NewGuid(), 1,
                Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "2", product, "1", unit, profile, 1, 0, 3m),
            QuantityProof = new(line.LineId, product, unit, 3m, profile, 1, 0) }] };
    }
}
