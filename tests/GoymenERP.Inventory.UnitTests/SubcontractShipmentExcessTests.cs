using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Transfers;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>kural: only the real weight of coils that cannot be divided may exceed a subcontract order. SENTETIK.</summary>
public sealed class SubcontractShipmentExcessTests
{
    private static readonly Guid Steel = Guid.Parse("81000000-0000-0000-0000-000000000001");
    private static readonly Guid Other = Guid.Parse("81000000-0000-0000-0000-000000000002");

    [Theory]
    [InlineData(10000, 0, "5200,5200", 10000, 400, true)]
    [InlineData(10000, 0, "5000,5000,400", 10000, 400, false)]
    [InlineData(10000, 5200, "5200", 4800, 400, true)]
    [InlineData(10000, 10000, "400", 0, 400, false)]
    [InlineData(10000, 10400, "5000", 0, 5400, false)]
    [InlineData(10000, 0, "5000,5000", 10000, 0, false)]
    [InlineData(10000, 0, "5000,4999.999", 10000, 0, false)]
    [InlineData(10000, 0, "5000,5000.001", 10000, 0.001, true)]
    [InlineData(10000, 0, "10400", 10000, 400, true)]
    public void Coils_exceed_the_order_only_when_it_stays_short_without_any_one_of_them(decimal ordered, decimal sent, string coils,
        decimal remaining, decimal excess, bool unavoidable)
    {
        var pieces = coils.Split(',').Select((kg, index) => Coil(decimal.Parse(kg, System.Globalization.CultureInfo.InvariantCulture), $"SYN-{index}"));

        var row = Assert.Single(SubcontractShipmentExcess.Evaluate([new(Steel, ordered)], [new(Steel, sent)], [], [.. pieces]));

        Assert.Equal((remaining, excess, unavoidable), (row.RemainingKg, row.ExcessKg, row.IsUnavoidable));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(" ", false)]
    [InlineData("SYN-1", true)]
    public void A_label_without_a_coil_number_or_with_counted_pieces_is_divisible(string? coil, bool countsPieces)
    {
        var row = Assert.Single(SubcontractShipmentExcess.Evaluate([new(Steel, 10000m)], [], [],
            [Coil(5200m, "SYN-0"), new(Guid.NewGuid(), Steel, 5200m, coil, countsPieces)]));

        Assert.Equal((400m, false), (row.ExcessKg, row.IsUnavoidable));
    }

    [Fact]
    public void A_short_product_does_not_hide_the_excess_of_another()
    {
        var rows = SubcontractShipmentExcess.Evaluate([new(Steel, 4000m), new(Steel, 1000m), new(Other, 9000m)], [], [],
            [Coil(5200m, "SYN-0"), new(Guid.NewGuid(), Other, 100m, null, false)]);

        Assert.Equal([(Steel, 5000m, 200m, true), (Other, 9000m, 0m, false)],
            rows.Select(row => (row.ProductId, row.OrderedKg, row.ExcessKg, row.IsUnavoidable)));
    }

    [Fact]
    public void A_product_the_order_does_not_name_has_no_ordered_kilograms()
    {
        var row = Assert.Single(SubcontractShipmentExcess.Evaluate([new(Other, 9000m)], [], [], [Coil(5200m, "SYN-0")]));

        // Nothing was ordered, so nothing is unavoidable; the label check of the order refuses it before this rule.
        Assert.Equal((0m, 5200m, false), (row.OrderedKg, row.ExcessKg, row.IsUnavoidable));
    }

    [Fact]
    public void An_empty_shipment_a_repeated_label_and_no_weight_are_not_compared()
    {
        var coil = Coil(1m, "SYN-0");
        Assert.Throws<InventoryRuleException>(() => SubcontractShipmentExcess.Evaluate([], [], [], []));
        Assert.Throws<InventoryRuleException>(() => SubcontractShipmentExcess.Evaluate([], [], [], [coil, coil]));
        Assert.Throws<InventoryRuleException>(() => SubcontractShipmentExcess.Evaluate([], [], [], [coil with { Kilograms = 0m }]));
    }

    /// <summary>LOJ-D33: only a confirmed unprocessed return gives kilograms back, never more than was sent.</summary>
    [Theory]
    [InlineData(10000, 0, 0)] // sent, nothing came back unprocessed (2.000 processed give nothing)
    [InlineData(10000, 2000, 2000)]
    [InlineData(12000, 2000, 0)] // the returned 2.000 left again
    [InlineData(12000, 4000, 2000)] // and came back once more
    [InlineData(0, 0, 10000)]
    public void An_unprocessed_return_may_be_sent_again_and_only_once(decimal sent, decimal returned, decimal remaining)
    {
        var row = Assert.Single(SubcontractShipmentExcess.Remaining([new(Steel, 6000m), new(Steel, 4000m)], [new(Steel, sent)], [new(Steel, returned)]));
        Assert.Equal((10000m, sent, returned, remaining), (row.OrderedKg, row.SentKg, row.ReturnedKg, row.RemainingKg));

        var loose = SubcontractShipmentExcess.Evaluate([new(Steel, 10000m)], [new(Steel, sent)], [new(Steel, returned)],
            [new(Guid.NewGuid(), Steel, remaining + 0.001m, null, false)]);
        Assert.Equal((remaining, 0.001m), (Assert.Single(loose).RemainingKg, loose[0].ExcessKg));
    }

    [Fact]
    public void More_than_was_sent_never_comes_back()
    {
        Assert.Throws<InventoryRuleException>(() => SubcontractShipmentExcess.Remaining([new(Steel, 10m)], [new(Steel, 5m)], [new(Steel, 5.001m)]));
        Assert.Throws<InventoryRuleException>(() => SubcontractShipmentExcess.Remaining([new(Steel, 10m)], [new(Steel, 5m)], [new(Other, 1m)]));
    }

    private static SubcontractShipmentPiece Coil(decimal kilograms, string number) => new(Guid.NewGuid(), Steel, kilograms, number, false);
}
