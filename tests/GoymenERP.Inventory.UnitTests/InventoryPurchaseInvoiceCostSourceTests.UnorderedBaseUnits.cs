using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;

namespace GoymenERP.Inventory.UnitTests;

public sealed partial class InventoryPurchaseInvoiceCostSourceTests
{
    [Fact]
    public void Partial_base_invoice_cost_keeps_exact_genuine_material_shares_and_excludes_service_net()
    {
        var source = UnorderedCostSource(); var line = source.Lines![0]; var receipt = line.UnorderedGoodsCostSource!;
        var second = receipt with { ReviewId = Guid.NewGuid(), AcceptanceId = Guid.NewGuid(), AcceptanceLineId = Guid.NewGuid(),
            ReceiptId = Guid.NewGuid(), MovementId = Guid.NewGuid(), LabelId = Guid.NewGuid(), MatchedQuantity = 2m, AcceptedQuantity = 4m };
        var first = receipt with { MatchedQuantity = 1m, AcceptedQuantity = 3m };
        var service = new InventoryPurchaseInvoiceCostLineV1(Guid.NewGuid(), 2, "Service", "service", 17m, null);
        source = source with { Net = source.Net + 17m, Lines = [line with { UnorderedGoodsCostSource = null, UnorderedGoodsCostShares = [first, second] }, service] };
        var result = Read(source); var retained = result.UnorderedReceipts!; Assert.Empty(result.Receipts); Assert.Equal(2, retained.Count);
        var exact = retained.Aggregate(ExactCostRatio.Of(0m), (sum, share) => sum.Add(share.TlNetValue.Value()));
        Assert.Equal(0, exact.CompareTo(ExactCostRatio.Of(line.Net!.Value)));
        Assert.Equal(0, retained.Single(x => x.Source.AcceptanceId == first.AcceptanceId).TlNetValue.Value()
            .CompareTo(ExactCostRatio.Of(line.Net!.Value).Divide(3m)));
        Assert.DoesNotContain(retained, x => x.Source.AcceptanceId == Guid.Empty);
    }

    [Fact]
    public void One_actual_unordered_receipt_can_supply_two_distinct_fiscal_invoice_lines_without_combining_their_values()
    {
        var source = SplitUnorderedCostSource(6m);
        var shares = Read(source).UnorderedReceipts!;
        Assert.Equal(2, shares.Count);
        Assert.Equal(2, shares.Select(x => x.InvoiceLineId).Distinct().Count());
        Assert.Single(shares.Select(x => x.Source.AcceptanceId).Distinct());
        Assert.Equal(new[] { 4m, 6m }, shares.Select(x => x.Source.MatchedQuantity));
        Assert.Equal(0, shares[0].TlNetValue.Value().CompareTo(ExactCostRatio.Of(40m)));
        Assert.Equal(0, shares[1].TlNetValue.Value().CompareTo(ExactCostRatio.Of(120m)));

        // Distinct lines of one native acceptance have independent physical identity and capacity.
        var firstLine = source.Lines![0]; var secondLine = source.Lines[1];
        var firstReceipt = firstLine.UnorderedGoodsCostShares![0] with { AcceptedQuantity = 4m };
        var secondReceipt = secondLine.UnorderedGoodsCostShares![0] with { AcceptanceLineId = Guid.NewGuid(),
            ReceiptId = Guid.NewGuid(), MovementId = Guid.NewGuid(), LabelId = Guid.NewGuid(), AcceptedQuantity = 6m };
        source = source with { Lines = [firstLine with { UnorderedGoodsCostShares = [firstReceipt] },
            secondLine with { UnorderedGoodsCostShares = [secondReceipt] }] };
        var independent = Read(source).UnorderedReceipts!;
        Assert.Equal(2, independent.Select(x => (x.Source.AcceptanceId, x.Source.AcceptanceLineId)).Distinct().Count());
        Assert.Single(independent.Select(x => x.Source.AcceptanceId).Distinct());
        Assert.Equal(0, independent.Single(x => x.InvoiceLineId == firstLine.LineId).TlNetValue.Value().CompareTo(ExactCostRatio.Of(40m)));
        Assert.Equal(0, independent.Single(x => x.InvoiceLineId == secondLine.LineId).TlNetValue.Value().CompareTo(ExactCostRatio.Of(120m)));

        // One fiscal line may itself use both physical lines; the shared acceptance header is no duplicate.
        source = source with { Lines = [firstLine with { Net = 160m, UnorderedGoodsCostShares = [firstReceipt, secondReceipt],
            QuantityProof = firstLine.QuantityProof! with { Quantity = 10m } }] };
        var oneLine = Read(source).UnorderedReceipts!;
        Assert.Equal(2, oneLine.Count); Assert.Single(oneLine.Select(x => x.InvoiceLineId).Distinct());
        Assert.Equal(0, oneLine.Aggregate(ExactCostRatio.Of(0m), (sum, value) => sum.Add(value.TlNetValue.Value())).CompareTo(ExactCostRatio.Of(160m)));
    }

    [Theory]
    [InlineData("overclaim")]
    [InlineData("changed-physical-source")]
    public void Split_invoice_lines_cannot_overclaim_or_change_the_same_actual_unordered_receipt(string fault)
    {
        var source = SplitUnorderedCostSource(fault == "overclaim" ? 7m : 6m);
        if (fault == "changed-physical-source")
        {
            var second = source.Lines![1];
            source = source with { Lines = [source.Lines[0], second with
                { UnorderedGoodsCostShares = [second.UnorderedGoodsCostShares![0] with { ReceiptId = Guid.NewGuid() }] }] };
        }
        Assert.Equal("purchase_invoice_unordered_cost_pending", Assert.Throws<InvalidOperationException>(() => Read(source)).Message);
    }

    private static InventoryPurchaseInvoiceCostSourceV1 SplitUnorderedCostSource(decimal secondQuantity)
    {
        var source = UnorderedCostSource(); var line = source.Lines![0];
        var receipt = line.UnorderedGoodsCostSource! with { MatchedQuantity = 4m, AcceptedQuantity = 10m };
        var first = line with { Net = 40m, UnorderedGoodsCostSource = null, UnorderedGoodsCostShares = [receipt],
            QuantityProof = line.QuantityProof! with { Quantity = 4m } };
        var secondId = Guid.NewGuid();
        var second = first with { LineId = secondId, LineNo = 2, Net = 120m,
            UnorderedGoodsCostShares = [receipt with { ReviewId = Guid.NewGuid(), MatchedQuantity = secondQuantity }],
            QuantityProof = first.QuantityProof! with { SourceLineId = secondId, Quantity = secondQuantity } };
        return source with { Net = 160m, Lines = [first, second] };
    }

    [Theory]
    [InlineData("overclaim")] [InlineData("total")] [InlineData("duplicate")] [InlineData("unit")]
    public void Base_partial_projection_keeps_inconsistent_frozen_quantity_or_source_pending(string fault)
    {
        var source = UnorderedCostSource(); var line = source.Lines![0]; var receipt = line.UnorderedGoodsCostSource! with { AcceptedQuantity = 3m };
        var shares = fault switch
        {
            "overclaim" => new[] { receipt with { AcceptedQuantity = 2m } },
            "total" => new[] { receipt with { MatchedQuantity = 2m } },
            "duplicate" => new[] { receipt with { MatchedQuantity = 1m }, receipt with { MatchedQuantity = 2m } },
            _ => new[] { receipt with { UnitProfileVersion = receipt.UnitProfileVersion + 1 } }
        };
        source = source with { Lines = [line with { UnorderedGoodsCostSource = null, UnorderedGoodsCostShares = shares }] };
        Assert.Equal("purchase_invoice_unordered_cost_pending", Assert.Throws<InvalidOperationException>(() => Read(source)).Message);
    }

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
