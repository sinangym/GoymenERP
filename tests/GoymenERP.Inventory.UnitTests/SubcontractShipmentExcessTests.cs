using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Transfers;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>K04-3: only the real weight of coils that cannot be divided may exceed a subcontract order. SENTETIK.</summary>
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

        var row = Assert.Single(SubcontractShipmentExcess.Evaluate([new(Steel, ordered)], [new(Steel, sent)], [.. pieces]));

        Assert.Equal((remaining, excess, unavoidable), (row.RemainingKg, row.ExcessKg, row.IsUnavoidable));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(" ", false)]
    [InlineData("SYN-1", true)]
    public void A_label_without_a_coil_number_or_with_counted_pieces_is_divisible(string? coil, bool countsPieces)
    {
        var row = Assert.Single(SubcontractShipmentExcess.Evaluate([new(Steel, 10000m)], [],
            [Coil(5200m, "SYN-0"), new(Guid.NewGuid(), Steel, 5200m, coil, countsPieces)]));

        Assert.Equal((400m, false), (row.ExcessKg, row.IsUnavoidable));
    }

    [Fact]
    public void A_short_product_does_not_hide_the_excess_of_another()
    {
        var rows = SubcontractShipmentExcess.Evaluate([new(Steel, 4000m), new(Steel, 1000m), new(Other, 9000m)], [],
            [Coil(5200m, "SYN-0"), new(Guid.NewGuid(), Other, 100m, null, false)]);

        Assert.Equal([(Steel, 5000m, 200m, true), (Other, 9000m, 0m, false)],
            rows.Select(row => (row.ProductId, row.OrderedKg, row.ExcessKg, row.IsUnavoidable)));
    }

    [Fact]
    public void A_product_the_order_does_not_name_has_no_ordered_kilograms()
    {
        var row = Assert.Single(SubcontractShipmentExcess.Evaluate([new(Other, 9000m)], [], [Coil(5200m, "SYN-0")]));

        // Nothing was ordered, so nothing is unavoidable; the label check of the order refuses it before this rule.
        Assert.Equal((0m, 5200m, false), (row.OrderedKg, row.ExcessKg, row.IsUnavoidable));
    }

    [Fact]
    public void An_empty_shipment_a_repeated_label_and_no_weight_are_not_compared()
    {
        var coil = Coil(1m, "SYN-0");
        Assert.Throws<InventoryRuleException>(() => SubcontractShipmentExcess.Evaluate([], [], []));
        Assert.Throws<InventoryRuleException>(() => SubcontractShipmentExcess.Evaluate([], [], [coil, coil]));
        Assert.Throws<InventoryRuleException>(() => SubcontractShipmentExcess.Evaluate([], [], [coil with { Kilograms = 0m }]));
    }

    private static SubcontractShipmentPiece Coil(decimal kilograms, string number) => new(Guid.NewGuid(), Steel, kilograms, number, false);
}
