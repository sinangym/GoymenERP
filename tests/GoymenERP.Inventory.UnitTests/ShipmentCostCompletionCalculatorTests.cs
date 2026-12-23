using GoymenERP.Modules.Inventory.Domain.Costing;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>
/// SAT-D323 (5) worked example, SENTETIK: 12,000 kg at 30 TL and 10 kg without a cost are in stock; 12,040 kg leave on the scale, 40 kg
/// of them a weighing difference. The 10 kg turn out to cost 90 TL.
/// </summary>
public sealed class ShipmentCostCompletionCalculatorTests
{
    private static readonly Guid FirstUnpriced = Guid.Parse("a1000000-0000-4000-8000-000000000001");
    private static readonly Guid SecondUnpriced = Guid.Parse("a1000000-0000-4000-8000-000000000002");

    [Fact]
    public void The_shipment_and_its_weighing_difference_take_the_average_of_the_stock_they_left_and_the_pool_gives_up_the_rest()
    {
        var completed = Calculate(Basis((FirstUnpriced, 10m)), Known((FirstUnpriced, 90m)), Pool(10m, 90m));

        Assert.Equal((ShipmentCostCompletionStatus.Completed, 30.05m), (completed.Status, completed.UnitCost));
        Assert.Equal((361_802m, 1_202m, -600m),
            (Value(completed.ShipmentValue), Value(completed.WeighingEntryValue), Value(completed.PoolDifference)));
        // The 10 kg left behind now stand at 300 TL, as they would (to the kuruş of the average) had nothing waited.
        Assert.Equal((10m, 30m), (Value(completed.Applied!.Position.QuantityKg), completed.Applied.Position.AverageCostPerKg));
        Assert.Equal(0, completed.Applied.UnabsorbedDifference.Sign);
        // Nothing of this shipment is in the cost of sales yet: 360,000 from the pool, 1,202 entered, 600 more from the pool.
        Assert.Equal(361_802m, Value(completed.CostOfSalesAdjustment));
    }

    /// <summary>
    /// SAT-D534 worked example: 100 kg at 30 TL and 100 kg without a cost are in stock and the second leaves. Its invoice says 40 TL and
    /// itself charges 4,000 TL to the cost of sales; the average of the day of the sale is 35 TL, so the shipment costs 3,500 TL.
    /// </summary>
    [Theory]
    [InlineData(100, -500, 35)]
    [InlineData(0, 0, 30)]
    public void What_the_late_invoice_already_charged_is_not_charged_again(int leftKg, int adjustment, int average)
    {
        var basis = new ShipmentCostBasis(200m, ExactCostRatio.Of(100m), ExactCostRatio.Of(3_000m),
            [new ShipmentCostBasisPart(FirstUnpriced, 1, ExactCostRatio.Of(100m))]);

        var completed = ShipmentCostCompletionCalculator.Calculate(basis, Known((FirstUnpriced, 40m)), 100m, 0m, ExactCostRatio.Of(0m),
            ExactCostRatio.Of(4_000m), Pool(leftKg, 30m), shipmentCancelled: false);

        Assert.Equal((35m, 3_500m, 500m), (completed.UnitCost, Value(completed.ShipmentValue), Value(completed.PoolDifference)));
        // Without stock left to carry the 500 TL they stay in the cost of sales, as SAT-D413 says for a late invoice.
        Assert.Equal((adjustment, average), (Value(completed.CostOfSalesAdjustment), completed.Applied!.Position.AverageCostPerKg));
    }

    /// <summary>3 kg took 10 TL; the late cost charged 3.33 TL of 3.33333, so 9.99667 TL really left the stock.</summary>
    [Fact]
    public void Returns_bring_back_exactly_what_their_shipment_took_without_the_rounding_that_stayed_in_the_stock()
    {
        var rounding = ExactCostRatio.Of(10m).Divide(3m).Subtract(ExactCostRatio.Of(3.33m));

        var unit = ShipmentCostCompletionCalculator.ReturnUnitCost(ExactCostRatio.Of(10m), rounding, 3m);

        var taken = ExactCostRatio.Of(10m).Subtract(rounding);
        Assert.Equal(0, unit.Multiply(1.001m).Add(unit.Multiply(1.999m)).CompareTo(taken));
        Assert.Equal(9.9967m, taken.Round(4));
        // Charged above the exact share: more left the stock, more comes back.
        Assert.Equal(10.004m, Value(ShipmentCostCompletionCalculator.ReturnUnitCost(ExactCostRatio.Of(10m), ExactCostRatio.Of(-0.004m), 1m)));
        Assert.Equal(0, ShipmentCostCompletionCalculator.ReturnUnitCost(ExactCostRatio.Of(0m), ExactCostRatio.Of(0.004m), 1m).Sign);
        Assert.Throws<ArgumentOutOfRangeException>(() => ShipmentCostCompletionCalculator.ReturnUnitCost(ExactCostRatio.Of(1m), rounding, 0m));
    }

    [Fact]
    public void A_later_receipt_changes_neither_the_unit_cost_nor_the_difference_and_only_shares_it()
    {
        // 5,000 kg at 40 TL came in after the shipment: 200,900 TL in stock, less the same 600 TL.
        var pool = new ExactAverageCostPool(ExactCostRatio.Of(10m), 90m).Add(ExactCostRatio.Of(5_000m), ExactCostRatio.Of(200_000m));

        var completed = Calculate(Basis((FirstUnpriced, 10m)), Known((FirstUnpriced, 90m)), pool);

        Assert.Equal((30.05m, -600m), (completed.UnitCost, Value(completed.PoolDifference)));
        Assert.Equal(39.98m, completed.Applied!.Position.AverageCostPerKg);
    }

    [Fact]
    public void The_difference_no_stock_carries_any_more_is_reported_as_unabsorbed()
    {
        var gone = Calculate(Basis((FirstUnpriced, 10m)), Known((FirstUnpriced, 90m)), Pool(0m, 90m));
        Assert.Equal((0, -600m), (gone.Applied!.AbsorbedDifference.Sign, Value(gone.Applied.UnabsorbedDifference)));

        // 4 kg at 90 TL carry only 360 TL of it; the average stops at zero and never turns negative.
        var partly = Calculate(Basis((FirstUnpriced, 10m)), Known((FirstUnpriced, 90m)), Pool(4m, 90m));
        Assert.Equal((-360m, -240m, 0m), (Value(partly.Applied!.AbsorbedDifference), Value(partly.Applied.UnabsorbedDifference),
            partly.Applied.Position.AverageCostPerKg));
    }

    [Fact]
    public void It_waits_until_every_part_has_a_cost_and_names_the_missing_one()
    {
        var basis = Basis((FirstUnpriced, 10m), (SecondUnpriced, 20m));

        var waiting = Calculate(basis, Known((FirstUnpriced, 90m)), Pool(10m, 90m));
        Assert.Equal(ShipmentCostCompletionStatus.Waiting, waiting.Status);
        Assert.Equal(SecondUnpriced, Assert.Single(waiting.Missing).SourceMovementId);
        Assert.Null(waiting.UnitCost);
        Assert.Null(waiting.Applied);

        // (360,000 + 900 + 1,200) / 12,030 = 30.09975... and a known zero is a cost, not a missing one.
        Assert.Equal(30.0998m, Calculate(basis, Known((FirstUnpriced, 90m), (SecondUnpriced, 60m)), Pool(30m, 70m)).UnitCost);
        Assert.Equal(30m, Calculate(basis, Known((FirstUnpriced, 90m), (SecondUnpriced, 0m)), Pool(30m, 30m)).UnitCost);
    }

    [Fact]
    public void A_cancelled_shipment_gets_no_cost()
    {
        var cancelled = Calculate(Basis((FirstUnpriced, 10m)), Known((FirstUnpriced, 90m)), Pool(12_010m, 30.05m), cancelled: true);

        Assert.Equal(ShipmentCostCompletionStatus.ShipmentCancelled, cancelled.Status);
        Assert.Null(cancelled.ShipmentValue);
        Assert.Null(cancelled.Applied);
    }

    [Fact]
    public void A_shipment_without_a_weighing_difference_follows_the_same_average()
    {
        var completed = ShipmentCostCompletionCalculator.Calculate(Basis((FirstUnpriced, 10m)), Known((FirstUnpriced, 90m)), 12_000m, 0m,
            ExactCostRatio.Of(360_000m), ExactCostRatio.Of(0m), Pool(10m, 90m), shipmentCancelled: false);

        Assert.Equal((30.05m, 360_600m, 0, -600m), (completed.UnitCost, Value(completed.ShipmentValue),
            completed.WeighingEntryValue!.Sign, Value(completed.PoolDifference)));
    }

    [Fact]
    public void A_basis_that_does_not_reconcile_is_refused()
    {
        var basis = Basis((FirstUnpriced, 10m));
        Assert.Throws<ArgumentException>(() => Calculate(basis with { PhysicalKg = 12_011m }, Known((FirstUnpriced, 90m)), Pool(10m, 90m)));
        Assert.Throws<ArgumentException>(() => Calculate(basis with { Unpriced = [.. basis.Unpriced, .. basis.Unpriced] },
            Known((FirstUnpriced, 90m)), Pool(10m, 90m)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Calculate(basis, Known((FirstUnpriced, -1m)), Pool(10m, 90m)));
    }

    private static ShipmentCostCompletion Calculate(ShipmentCostBasis basis,
        IReadOnlyDictionary<(Guid, int), ExactCostRatio> costs, ExactAverageCostPool pool, bool cancelled = false) =>
        ShipmentCostCompletionCalculator.Calculate(basis, costs, 12_040m, 40m, ExactCostRatio.Of(360_000m), ExactCostRatio.Of(0m), pool, cancelled);

    private static ShipmentCostBasis Basis(params (Guid Movement, decimal Kg)[] unpriced) => new(12_000m + unpriced.Sum(part => part.Kg),
        ExactCostRatio.Of(12_000m), ExactCostRatio.Of(360_000m),
        [.. unpriced.Select(part => new ShipmentCostBasisPart(part.Movement, 1, ExactCostRatio.Of(part.Kg)))]);

    private static Dictionary<(Guid, int), ExactCostRatio> Known(params (Guid Movement, decimal Unit)[] costs) =>
        costs.ToDictionary(cost => (cost.Movement, 1), cost => ExactCostRatio.Of(cost.Unit));

    private static ExactAverageCostPool Pool(decimal kg, decimal average) => new(ExactCostRatio.Of(kg), average);

    private static decimal Value(ExactCostRatio? ratio) => ratio!.TryToDecimal(out var value) ? value : throw new InvalidOperationException();
}
