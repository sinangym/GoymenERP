using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.CustomerReturns;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>SAT-D546: 1.000 kg, 100 pieces came back. SENTETIK.</summary>
public sealed class CustomerReturnStockTests
{
    private static readonly CustomerReturnStock Counted = CustomerReturnStock.Received(1000m, 100);
    private static readonly CustomerReturnStock Weighed = CustomerReturnStock.Received(1000m, null);

    [Fact]
    public void Goods_are_decided_and_sent_back_in_parts_until_nothing_is_left()
    {
        var first = Decided(Counted, new(600m, 60), new(100m, 10));
        Assert.Equal((new ReturnedGoods(300m, 30), new ReturnedGoods(100m, 10)), (first.Waiting, first.ToSendBack));
        var last = Decided(first, new(0m, 0), new(300m, 30));
        Assert.True(last.Waiting.IsNothing);
        var sent = SentBack(SentBack(last, new(150m, 15)), new(250m, 25));
        Assert.Equal((true, new ReturnedGoods(600m, 60)), (sent.ToSendBack.IsNothing, sent.Accepted));
        Assert.Equal(CustomerReturnStockRefusal.ExceedsRejected, sent.SendBack(new(1m, 1)).Refusal);
        Assert.Equal(CustomerReturnStockRefusal.ExceedsWaiting, sent.Decide(new(1m, 1), new(0m, 0)).Refusal);
    }

    [Theory]
    [InlineData(0, 0, 0, 0, CustomerReturnStockRefusal.Invalid)] // nothing decided
    [InlineData(10, 0, 0, 0, CustomerReturnStockRefusal.Invalid)] // kilograms without a piece
    [InlineData(0, 1, 0, 0, CustomerReturnStockRefusal.Invalid)] // a piece without kilograms
    [InlineData(-1, 1, 5, 1, CustomerReturnStockRefusal.Invalid)]
    [InlineData(900, 90, 101, 10, CustomerReturnStockRefusal.ExceedsWaiting)]
    [InlineData(900, 90, 50, 11, CustomerReturnStockRefusal.ExceedsWaiting)]
    [InlineData(900, 90, 50, 10, CustomerReturnStockRefusal.ExceedsWaiting)] // the last pieces leave 50 kg behind
    [InlineData(900, 90, 100, 9, CustomerReturnStockRefusal.ExceedsWaiting)] // the last kilograms leave a piece behind
    public void A_decision_that_does_not_fit_what_waits_is_refused(int acceptedKg, int accepted, int rejectedKg, int rejected,
        CustomerReturnStockRefusal expected)
    {
        var (stock, refusal) = Counted.Decide(new(acceptedKg, accepted), new(rejectedKg, rejected));
        Assert.Null(stock);
        Assert.Equal(expected, refusal);
    }

    [Fact]
    public void Pieces_are_given_exactly_when_the_goods_are_counted_and_kilograms_have_three_decimals()
    {
        Assert.Equal(CustomerReturnStockRefusal.Invalid, Counted.Decide(new(10m, null), new(0m, null)).Refusal);
        Assert.Equal(CustomerReturnStockRefusal.Invalid, Weighed.Decide(new(10m, 1), new(0m, 0)).Refusal);
        Assert.Equal(CustomerReturnStockRefusal.Invalid, Weighed.Decide(new(0.0001m, null), new(0m, null)).Refusal);
        var decided = Decided(Weighed, new(999.999m, null), new(0.001m, null));
        Assert.True(decided.Waiting.IsNothing);
        Assert.Equal(CustomerReturnStockRefusal.Invalid, decided.SendBack(new(0m, null)).Refusal);
        Assert.True(SentBack(decided, new(0.001m, null)).ToSendBack.IsNothing);
    }

    [Fact]
    public void Only_rejected_goods_are_sent_back()
    {
        Assert.Equal(CustomerReturnStockRefusal.ExceedsRejected, Counted.SendBack(new(10m, 1)).Refusal);
        Assert.Equal(CustomerReturnStockRefusal.ExceedsRejected, Decided(Counted, new(1000m, 100), new(0m, 0)).SendBack(new(10m, 1)).Refusal);
    }

    [Theory]
    [InlineData(StockMovementKind.CustomerReturnSendBack, StockDirection.Out)]
    [InlineData(StockMovementKind.CustomerReturnSendBackCancellation, StockDirection.In)]
    public void A_sending_and_its_cancellation_move_one_line_of_blocked_stock(StockMovementKind kind, StockDirection way)
    {
        var position = InventoryFixture.Position(block: BlockState.Blocked);
        Assert.Equal(kind, Move(new StockMovementLine(position, way, Kilograms.Positive(10m))).Kind);
        Assert.Throws<InventoryRuleException>(() => Move(new StockMovementLine(InventoryFixture.Position(), way, Kilograms.Positive(10m))));
        Assert.Throws<InventoryRuleException>(() => Move(new StockMovementLine(position,
            way == StockDirection.In ? StockDirection.Out : StockDirection.In, Kilograms.Positive(10m))));

        StockMovement Move(StockMovementLine line) => new(Guid.NewGuid(), InventoryFixture.CompanyA, kind, new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero),
            new StockSourceReference("SENTETIK", Guid.NewGuid(), Guid.NewGuid()), [line], CostResult.NotCalculated);
    }

    private static CustomerReturnStock Decided(CustomerReturnStock stock, ReturnedGoods accepted, ReturnedGoods rejected) =>
        stock.Decide(accepted, rejected).Stock!;

    private static CustomerReturnStock SentBack(CustomerReturnStock stock, ReturnedGoods goods) => stock.SendBack(goods).Stock!;
}
