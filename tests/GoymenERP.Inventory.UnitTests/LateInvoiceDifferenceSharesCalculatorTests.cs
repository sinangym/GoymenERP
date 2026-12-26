using GoymenERP.Modules.Inventory.Domain.Costing;

namespace GoymenERP.Inventory.UnitTests;

public sealed class LateInvoiceDifferenceSharesCalculatorTests
{
    [Fact]
    public void A_difference_is_shared_by_the_received_kilograms()
    {
        Assert.Equal([120m, 80m], Split(200m, 3000m, 60m, 40m));
        Assert.Equal([-120m, -80m], Split(-200m, 3000m, 60m, 40m));
        Assert.Equal([200m], Split(200m, 3000m, 100m));
        Assert.Equal([0m, 0m], Split(0m, 3000m, 60m, 40m));
    }

    [Fact]
    public void The_largest_part_takes_the_last_kurus_and_the_total_stays_exact()
    {
        // Three equal parts of 100.00: the first of them takes the kuruş.
        Assert.Equal([33.34m, 33.33m, 33.33m], Split(100m, 3000m, 1m, 1m, 1m));
        Assert.Equal([33.33m, 66.67m], Split(100m, 90m, 1m, 2m));
        // A difference with more than two decimals keeps them in the largest part.
        Assert.Equal([1.67m, 3.3345m], Split(5.0045m, 90m, 1m, 2m));
    }

    [Fact]
    public void No_part_becomes_worth_less_than_nothing_by_a_rounded_kurus()
    {
        var shares = LateInvoiceDifferenceSharesCalculator.Split(ExactCostRatio.Of(-0.02m), ExactCostRatio.Of(0.02m),
            [ExactCostRatio.Of(1m), ExactCostRatio.Of(2m)]);
        Assert.Equal(0, shares[0].Add(ExactCostRatio.Of(0.02m).Divide(3m)).Sign);
        Assert.Equal(0, shares[0].Add(shares[1]).CompareTo(ExactCostRatio.Of(-0.02m)));
    }

    [Fact]
    public void A_part_without_kilograms_is_refused()
    {
        Assert.Throws<ArgumentException>(() => Split(1m, 1m));
        Assert.Throws<ArgumentException>(() => Split(1m, 1m, 1m, 0m));
    }

    private static decimal[] Split(decimal difference, decimal previous, params decimal[] kilograms) =>
        [.. LateInvoiceDifferenceSharesCalculator.Split(ExactCostRatio.Of(difference), ExactCostRatio.Of(previous),
            [.. kilograms.Select(ExactCostRatio.Of)]).Select(share => share.TryToDecimal(out var value) ? value : throw new InvalidOperationException())];
}
