using GoymenERP.Modules.Inventory.Domain.Costing;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>URT-D128.</summary>
public sealed class WrongCostClassCalculatorTests
{
    private static readonly Guid Sale = Guid.NewGuid();

    [Fact]
    public void The_goods_leave_at_their_own_cost_and_a_sale_since_gets_the_average_without_them()
    {
        // 100 kg at 30; then 100 kg at 40 that were never to sell; 50 kg sold at 35.
        var result = WrongCostClassCalculator.Take(new(Of(150m), 35m), [Entry(100m, 4000m, wrong: true), Exit(50m, 35m)], Of(40m))!;

        Assert.Equal((50m, 30m, 100m, 4000m), (result.Position.QuantityKg.Round(3), result.Position.AverageCostPerKg, result.MovedKilograms.Round(3), result.MovedValue.Round(2)));
        var correction = Assert.Single(result.Corrections);
        Assert.Equal((Sale, 35m, 30m, -250m), (correction.Id, correction.PreviousUnitCost, correction.UnitCost.Round(4), correction.Adjustment.Round(2)));
        Assert.Equal(0, result.RoundingDifference.Sign);
    }

    [Fact]
    public void A_sale_of_the_goods_themselves_costs_what_they_cost()
    {
        var result = WrongCostClassCalculator.Take(new(Of(150m), 35m), [Entry(100m, 4000m, wrong: true), Exit(50m, 35m, wrong: true)], Of(40m))!;

        Assert.Equal((100m, 30m, 50m, 250m), (result.Position.QuantityKg.Round(3), result.Position.AverageCostPerKg, result.MovedKilograms.Round(3),
            Assert.Single(result.Corrections).Adjustment.Round(2)));
    }

    [Fact]
    public void An_invoice_of_other_goods_stays_with_them_and_one_of_the_goods_goes_along()
    {
        // 100 at 30 and 100 at 40; +200 for the others, +100 for the goods: 73 for both in the pool of 200 kg at 36.5.
        var steps = new[] { Entry(100m, 4000m, wrong: true), Value(200m), Value(100m, wrong: true) };

        var result = WrongCostClassCalculator.Take(new(Of(200m), 36.5m), steps, Of(41m))!;

        Assert.Equal((32m, 4100m, 0), (result.Position.AverageCostPerKg, result.MovedValue.Round(2), result.RoundingDifference.Sign));
        Assert.Empty(result.Corrections);
    }

    [Fact]
    public void What_the_rounding_of_averages_left_is_told_and_nothing_else()
    {
        // 100 kg for 1,000 and 200 kg for 1,000: 6.6667.
        var first = Entry(200m, 1000m, recorded: (300m * 6.6667m) - 1000m, wrong: true);

        var result = WrongCostClassCalculator.Take(new(Of(300m), 6.6667m), [first], Of(5m))!;

        Assert.Equal((10m, 1000m, -0.01m), (result.Position.AverageCostPerKg, result.MovedValue.Round(2), result.RoundingDifference.Round(6)));
    }

    [Fact]
    public void Goods_that_were_the_whole_average_leave_it_empty()
    {
        var result = WrongCostClassCalculator.Take(new(Of(100m), 40m), [Entry(100m, 4000m, wrong: true)], Of(40m))!;

        Assert.Equal((0, 100m), (result.Position.QuantityKg.Sign, result.MovedKilograms.Round(3)));
    }

    [Fact]
    public void Changes_that_do_not_lead_back_or_a_cost_that_cannot_be_corrected_are_refused()
    {
        var entry = Entry(100m, 4000m, wrong: true);
        // Production took 50 kg at the common average.
        Assert.Null(WrongCostClassCalculator.Take(new(Of(150m), 35m), [entry, Exit(50m, 35m) with { Correctable = false }], Of(40m)));
        // More was sold than there was without the goods.
        Assert.Null(WrongCostClassCalculator.Take(new(Of(50m), 35m), [entry, Exit(150m, 35m)], Of(40m)));
        // The pool cannot have been worth this before the goods came.
        Assert.Null(WrongCostClassCalculator.Take(new(Of(200m), 10m), [entry], Of(40m)));
        Assert.Null(WrongCostClassCalculator.Take(new(Of(90m), 35m), [entry], Of(40m)));
        Assert.Throws<ArgumentOutOfRangeException>(() => WrongCostClassCalculator.Take(new(Of(200m), 35m), [entry], Of(-1m)));
    }

    private static CostPoolStep Entry(decimal kilograms, decimal value, bool wrong = false, decimal? recorded = null) =>
        new(Guid.NewGuid(), CostPoolStepKind.Entry, Of(kilograms), Of(recorded ?? value), Of(value), wrong);

    private static CostPoolStep Exit(decimal kilograms, decimal unit, bool wrong = false) =>
        new(Sale, CostPoolStepKind.Exit, Of(kilograms), Of(-kilograms * unit), Of(-kilograms * unit), wrong, Correctable: true);

    private static CostPoolStep Value(decimal value, bool wrong = false) =>
        new(Guid.NewGuid(), CostPoolStepKind.Value, Of(0m), Of(value), Of(value), wrong);

    private static ExactCostRatio Of(decimal value) => ExactCostRatio.Of(value);
}
