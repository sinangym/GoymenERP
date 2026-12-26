using GoymenERP.Modules.Inventory.Domain.Costing;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>SAT-D544.</summary>
public sealed class CancelledInvoiceCostCalculatorTests
{
    [Fact]
    public void The_rest_gets_its_earlier_cost_and_the_sold_part_is_corrected_apart()
    {
        // 1.000 kg at 48, invoiced at 480, 700 kg sold since.
        var result = CancelledInvoiceCostCalculator.ReturnToPreviousCost(new(Of(300m), 480m), Of(432_000m), [500m, 200m]);

        Assert.Equal(48m, result.PreviousUnitCost);
        Assert.Equal(0, result.StockValueEffect.CompareTo(Of(-129_600m)));
        Assert.Equal(new[] { -216_000m, -86_400m }, result.CostOfSalesAdjustments.Select(row => row.Round(6)));
        Assert.Equal(48m, result.Position.AverageCostPerKg);
    }

    [Fact]
    public void Goods_that_were_sold_out_still_get_their_earlier_cost()
    {
        var result = CancelledInvoiceCostCalculator.ReturnToPreviousCost(new(Of(0m), 480m), Of(432_000m), [1000m]);

        Assert.Equal((48m, 0), (result.PreviousUnitCost, result.StockValueEffect.Sign));
        Assert.Equal(-432_000m, Assert.Single(result.CostOfSalesAdjustments).Round(6));
    }

    [Theory]
    [InlineData(500_000, 700)] // More than the goods were ever worth.
    [InlineData(1, 700)] // A thousandth of a kilogram price: not a difference of two recorded averages.
    [InlineData(0, -1)]
    public void An_effect_that_does_not_belong_to_the_stock_is_refused(int effect, int sold) =>
        Assert.ThrowsAny<ArgumentException>(() =>
            CancelledInvoiceCostCalculator.ReturnToPreviousCost(new(Of(299m), 480m), Of(effect), [sold]));

    [Fact]
    public void Every_sale_finds_the_stock_of_its_own_day()
    {
        var (one, two) = (Guid.NewGuid(), Guid.NewGuid());

        var before = CancelledInvoiceCostCalculator.StockBeforeSales(new Dictionary<Guid, decimal> { [one] = 600m, [two] = 400m },
            [(one, 600m), (two, 100m)]);

        Assert.Equal(1000m, before[0].Values.Sum());
        Assert.Equal((two, 400m), (Assert.Single(before[1]).Key, before[1][two]));
        Assert.Throws<ArgumentException>(() => CancelledInvoiceCostCalculator.StockBeforeSales(new Dictionary<Guid, decimal> { [one] = 5m }, [(one, 6m)]));
    }

    private static ExactCostRatio Of(decimal value) => ExactCostRatio.Of(value);
}
