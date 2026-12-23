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
            ExactCostRatio.Of(360_000m), Pool(10m, 90m), shipmentCancelled: false);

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
        ShipmentCostCompletionCalculator.Calculate(basis, costs, 12_040m, 40m, ExactCostRatio.Of(360_000m), pool, cancelled);

    private static ShipmentCostBasis Basis(params (Guid Movement, decimal Kg)[] unpriced) => new(12_000m + unpriced.Sum(part => part.Kg),
        ExactCostRatio.Of(12_000m), ExactCostRatio.Of(360_000m),
        [.. unpriced.Select(part => new ShipmentCostBasisPart(part.Movement, 1, ExactCostRatio.Of(part.Kg)))]);

    private static Dictionary<(Guid, int), ExactCostRatio> Known(params (Guid Movement, decimal Unit)[] costs) =>
        costs.ToDictionary(cost => (cost.Movement, 1), cost => ExactCostRatio.Of(cost.Unit));

    private static ExactAverageCostPool Pool(decimal kg, decimal average) => new(ExactCostRatio.Of(kg), average);

    private static decimal Value(ExactCostRatio? ratio) => ratio!.TryToDecimal(out var value) ? value : throw new InvalidOperationException();
}
