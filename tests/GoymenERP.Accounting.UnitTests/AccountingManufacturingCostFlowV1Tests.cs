using GoymenERP.Modules.Accounting.Application;
using Flow = GoymenERP.Modules.Accounting.Application.AccountingManufacturingCostFlowV1;
using Kind = GoymenERP.Modules.Accounting.Application.ManufacturingCostMovementKindV1;
using Role = GoymenERP.Modules.Accounting.Application.ManufacturingCostRoleV1;
using Stock = GoymenERP.Modules.Accounting.Application.ManufacturingStockClassV1;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>FNS-D278: the 7/A flow as a target model. Every figure is SENTETIK and none describes a practice seen in Mikro.</summary>
public sealed class AccountingManufacturingCostFlowV1Tests
{
    private static readonly Guid Steel = Id(1), Profile = Id(2), Order = Id(3);
    private static readonly DateOnly December = new(2026, 12, 31), January = new(2027, 1, 31);

    [Fact]
    public void The_whole_flow_moves_the_same_TL_from_trade_stock_to_the_cost_of_sales()
    {
        // 1,000 kg at 30 TL; 600 kg go to production, 100 kg are sold as they are; half of the finished goods is sold.
        var flow = Flow.From(
            [
                Move(10, Kind.Entry, 1, 1000m, 30000m, Stock.Trade), Move(11, Kind.TradeToProduction, 2, 600m, 18000m), Issue(12, 3, 600m, 18000m),
                Output(13, 5, 580m, 18000m), Move(14, Kind.Sale, 8, 290m, 9000m, Stock.Finished, Profile), Move(15, Kind.Sale, 9, 100m, 3000m, Stock.Trade),
            ],
            [new(Id(20), December, Order, Labour: 1200m, Overhead: 600m, ToFinished: 1800m, ToSold: 900m)], [December]);

        Assert.Empty(flow.Pending);
        Assert.Equal((0m, 0m, 0m, 0m), (flow.Balance(Role.ProductionStock), flow.Balance(Role.WorkInProgress), flow.Balance(Role.MaterialExpense), flow.Balance(Role.MaterialAbsorbed)));
        Assert.Equal((9900m, 9900m, 3000m), (flow.Balance(Role.FinishedGoods), flow.Balance(Role.CostOfFinishedSales), flow.Balance(Role.CostOfTradeSales)));
        Assert.Equal((-21000m, -1200m, -600m), (flow.Balance(Role.TradeStock), flow.Balance(Role.LabourAbsorbed), flow.Balance(Role.OverheadAbsorbed)));
        Assert.Equal(0m, Enum.GetValues<Role>().Sum(role => flow.Balance(role)));
        Assert.Equal((300m, 9000m), Balance(flow, Steel, Stock.Trade));
        var order = Assert.Single(flow.Orders);
        Assert.Equal((600m, 580m, 0m, false, false), (order.IssuedKg, order.OutputKg, order.LeftInProgress, order.MaterialOnly, order.CostOpen));
    }

    [Fact]
    public void Unfinished_work_stays_in_progress_over_the_period_end_and_only_an_output_moves_it()
    {
        ManufacturingCostMovementV1[] december = [Move(10, Kind.Entry, 1, 600m, 18000m, Stock.Production), Issue(12, 3, 600m, 18000m), Output(13, 5, 290m, 9000m)];
        var closed = Flow.From(december, [], [December]);

        Assert.Equal((9000m, 9000m), (closed.Balance(Role.WorkInProgress), closed.Balance(Role.FinishedGoods)));
        Assert.Equal((0m, 0m), (closed.Balance(Role.MaterialExpense), closed.Balance(Role.MaterialAbsorbed)));
        Assert.Equal((9000m, true), (Assert.Single(closed.Orders).LeftInProgress, closed.Orders[0].MaterialOnly));

        var next = Flow.From([.. december, Output(14, 12, 290m, 9000m) with { Day = new(2027, 1, 12) }], [], [December, January]);

        Assert.Equal((9000m, 0m), (next.Balance(Role.WorkInProgress, December), next.Balance(Role.WorkInProgress)));
        // January spent no material, so it closes none.
        Assert.Single(next.Entries, entry => entry.Debit == Role.MaterialAbsorbed);
    }

    [Fact]
    public void Steel_bought_for_production_needs_no_transfer_and_steel_issued_to_production_is_never_sold_as_trade_goods()
    {
        var flow = Flow.From([Move(10, Kind.Entry, 1, 500m, 15000m, Stock.Production), Issue(12, 3, 500m, 15000m), Move(15, Kind.Sale, 4, 500m, 15000m, Stock.Trade)], [], []);

        Assert.DoesNotContain(flow.Entries, entry => entry.Debit is Role.ProductionStock or Role.CostOfTradeSales);
        Assert.Equal(Flow.TransferNeeded, Assert.Single(flow.Pending).Reason);
        Assert.Equal((0m, 0m), Balance(flow, Steel, Stock.Production));
    }

    [Fact]
    public void Trade_steel_issued_without_a_transfer_waits_and_so_does_the_output_of_its_order()
    {
        ManufacturingCostMovementV1[] facts = [Move(10, Kind.Entry, 1, 500m, 15000m, Stock.Trade), Issue(12, 3, 200m, 6000m), Output(13, 5, 190m, 6000m)];
        var waiting = Flow.From(facts, [], [December]);

        Assert.Empty(waiting.Entries);
        Assert.Equal([Flow.TransferNeeded, Flow.MaterialCostPending], waiting.Pending.Select(item => item.Reason));
        Assert.True(Assert.Single(waiting.Orders).CostOpen);

        var done = Flow.From([facts[0], Move(11, Kind.TradeToProduction, 2, 200m, 6000m), .. facts[1..]], [], [December]);
        Assert.Empty(done.Pending);
        Assert.Equal((300m, 9000m), Balance(done, Steel, Stock.Trade));
        Assert.Equal(6000m, done.Balance(Role.FinishedGoods));
    }

    [Fact]
    public void A_material_without_a_cost_never_makes_finished_goods_at_zero()
    {
        ManufacturingCostMovementV1[] With(decimal? cost) => [Move(10, Kind.Entry, 1, 400m, 12000m, Stock.Production), Issue(11, 2, 300m, 9000m),
            Issue(12, 3, 100m, cost), Output(13, 5, 390m, 12000m)];
        var open = Flow.From(With(null), [], []);

        Assert.Equal([Flow.CostPending, Flow.MaterialCostPending], open.Pending.Select(item => item.Reason));
        Assert.Equal((0m, 9000m), (open.Balance(Role.FinishedGoods), open.Balance(Role.WorkInProgress)));
        var known = Flow.From(With(3000m), [], []);
        Assert.Empty(known.Pending);
        Assert.Equal((12000m, 0m), (known.Balance(Role.FinishedGoods), known.Balance(Role.WorkInProgress)));
    }

    [Fact]
    public void A_repeated_record_counts_once_and_a_changed_one_is_refused()
    {
        ManufacturingCostMovementV1[] facts = [Move(10, Kind.Entry, 1, 600m, 18000m, Stock.Production), Issue(12, 3, 600m, 18000m)];
        ManufacturingConversionCostV1 conversion = new(Id(20), December, Order, 100m, 0m, 0m, 0m);

        Assert.Equal(Flow.From(facts, [conversion], [December]).Entries, Flow.From([.. facts, .. facts], [conversion, conversion], [December, December]).Entries);
        Assert.Throws<ArgumentException>(() => Flow.From([.. facts, facts[1] with { Amount = 17999m }], [], []));
    }

    [Fact]
    public void Customer_steel_a_reservation_slitting_and_outside_work_bring_no_value_into_our_accounts()
    {
        var flow = Flow.From(
            [
                Move(10, Kind.Entry, 1, 600m, 18000m, Stock.Production), Move(20, Kind.Reservation, 1, 600m, 18000m), Move(21, Kind.Slitting, 2, 600m, 18000m),
                Move(22, Kind.OutsideProcessing, 2, 600m, 18000m), Issue(23, 3, 250m, null) with { CustomerOwned = true }, Issue(12, 3, 600m, 18000m),
            ], [], []);

        Assert.Empty(flow.Pending);
        Assert.Equal((2, 18000m), (flow.Entries.Count, flow.Balance(Role.WorkInProgress)));
        Assert.Equal((600m, 250m), (Assert.Single(flow.Orders).IssuedKg, flow.Orders[0].CustomerKg));
    }

    [Fact]
    public void Opening_finished_goods_are_sold_without_touching_any_order_and_an_output_cannot_exceed_its_order()
    {
        var flow = Flow.From([Move(10, Kind.Entry, 1, 50m, 2500m, Stock.Finished, Profile), Move(11, Kind.Sale, 2, 50m, 2500m, Stock.Finished, Profile),
            Move(12, Kind.Entry, 2, 10m, 300m, Stock.Production), Issue(13, 3, 10m, 300m), Output(14, 4, 10m, 300.01m)], [], []);

        Assert.Equal((2500m, 300m), (flow.Balance(Role.CostOfFinishedSales), flow.Balance(Role.WorkInProgress)));
        Assert.Equal(Flow.ExceedsProgress, Assert.Single(flow.Pending).Reason);
    }

    [Fact]
    public void A_reversal_mirrors_the_entries_of_its_original_once_and_clears_what_waited()
    {
        ManufacturingCostMovementV1[] facts = [Move(10, Kind.Entry, 1, 600m, 18000m, Stock.Production), Issue(12, 3, 600m, 18000m), Output(13, 5, 580m, 18000m)];
        var back = Reversal(30, 13);
        var reopened = Flow.From([.. facts, back, back], [], []);

        Assert.Equal((0m, 18000m, 0m), (reopened.Balance(Role.FinishedGoods), reopened.Balance(Role.WorkInProgress), Assert.Single(reopened.Orders).OutputKg));
        Assert.Equal(Flow.OriginalMissing, Assert.Single(Flow.From([.. facts, back, Reversal(31, 13)], [], []).Pending).Reason);
        var cleared = Flow.From([facts[0], Issue(12, 3, 600m, null), Reversal(30, 12)], [], []);
        Assert.Empty(cleared.Pending);
        Assert.False(Assert.Single(cleared.Orders).CostOpen);
    }

    [Fact]
    public void An_entry_of_an_unknown_class_waits_and_is_not_taken_for_trade_goods()
    {
        var flow = Flow.From([Move(10, Kind.Entry, 1, 100m, 3000m)], [], []);

        Assert.Equal(Flow.ClassUnknown, Assert.Single(flow.Pending).Reason);
        Assert.Empty(flow.Classes);
    }

    /// <summary>
    /// 100 kg at 30 for trade and 100 kg at 40 for production, and the production part is issued. One average of 35 empties the kilos and
    /// leaves 500 TL behind; an average per class or a depot of its own leaves nothing. A depot that holds both is one average again. The
    /// way is not chosen here; a remainder is shown and no entry is made for it.
    /// </summary>
    [Theory]
    [InlineData("product", true, 500)]
    [InlineData("class", false, 0)]
    [InlineData("depot", true, 0)]
    [InlineData("depot", false, 500)]
    public void Only_an_average_of_its_own_leaves_no_TL_without_kilos(string averagedBy, bool ownDepot, int left)
    {
        (Stock Class, int Depot, decimal Kg, decimal Amount)[] stock = [(Stock.Trade, 1, 100m, 3000m), (Stock.Production, ownDepot ? 2 : 1, 100m, 4000m)];
        var pool = stock.Where(item => averagedBy switch { "class" => item.Class == Stock.Production, "depot" => item.Depot == stock[1].Depot, _ => true }).ToArray();
        var cost = 100m * pool.Sum(item => item.Amount) / pool.Sum(item => item.Kg);
        var flow = Flow.From([Move(10, Kind.Entry, 1, 100m, 3000m, Stock.Trade), Move(11, Kind.Entry, 1, 100m, 4000m, Stock.Production), Issue(12, 3, 100m, cost)], [], []);

        var production = Assert.Single(flow.Classes, item => item.Class == Stock.Production);
        Assert.Equal((0m, (decimal)left, left != 0), (production.QuantityKg, production.Amount, production.Unexplained));
        Assert.Equal(2, flow.Entries.Count);
    }

    [Fact]
    public void A_mixed_purchase_a_transfer_and_an_issue_keep_the_kilos_and_the_value_of_each_class()
    {
        // 60 kg for production at 40 and 40 kg for trade at 30; the transfer takes the average of the class it leaves.
        ManufacturingCostMovementV1[] facts = [Move(10, Kind.Entry, 1, 60m, 2400m, Stock.Production), Move(11, Kind.Entry, 1, 40m, 1200m, Stock.Trade), Move(12, Kind.TradeToProduction, 2, 10m, 300m)];
        var moved = Flow.From(facts, [], []);

        Assert.Equal(((70m, 2700m), (30m, 900m)), (Balance(moved, Steel, Stock.Production), Balance(moved, Steel, Stock.Trade)));
        Assert.Equal((100m, 3600m), (moved.Classes.Sum(item => item.QuantityKg), moved.Classes.Sum(item => item.Amount)));

        var issued = Flow.From([.. facts, Issue(13, 3, 10m, 385.71m)], [], []);
        Assert.Equal(((60m, 2314.29m), (30m, 900m)), (Balance(issued, Steel, Stock.Production), Balance(issued, Steel, Stock.Trade)));
        Assert.Equal(385.71m, issued.Balance(Role.WorkInProgress));
    }

    [Fact]
    public void A_sale_of_own_and_ready_made_goods_uses_two_accounts_and_a_return_changes_only_the_side_it_was_sold_from()
    {
        ManufacturingCostMovementV1[] facts =
        [
            Move(10, Kind.Entry, 1, 6m, 300m, Stock.Finished, Profile), Move(11, Kind.Entry, 1, 4m, 180m, Stock.Trade, Profile),
            Move(12, Kind.Sale, 2, 6m, 300m, Stock.Finished, Profile), Move(13, Kind.Sale, 2, 4m, 180m, Stock.Trade, Profile),
        ];
        var back = Move(14, Kind.SaleReturn, 5, 1m, 45m, product: Profile) with { ReversesId = Id(13) };
        var flow = Flow.From([.. facts, back, back], [], []);

        Assert.Equal((300m, 135m), (flow.Balance(Role.CostOfFinishedSales), flow.Balance(Role.CostOfTradeSales)));
        Assert.Equal(((0m, 0m), (1m, 45m)), (Balance(flow, Profile, Stock.Finished), Balance(flow, Profile, Stock.Trade)));

        Assert.Equal(Flow.ReturnExceedsSale, Assert.Single(Flow.From([.. facts, back, back with { Id = Id(15), QuantityKg = 4m }], [], []).Pending).Reason);
        Assert.Equal(Flow.OriginalMissing, Assert.Single(Flow.From([.. facts, back with { ReversesId = Id(99) }], [], []).Pending).Reason);
        Assert.Equal(Flow.ReturnExceedsSale, Assert.Single(Flow.From([.. facts, back, Reversal(30, 13)], [], []).Pending).Reason);
        // A return taken back frees the sale again.
        Assert.Empty(Flow.From([.. facts, back, Reversal(30, 14), back with { Id = Id(16), Day = new(2026, 12, 21), QuantityKg = 4m, Amount = 180m }], [], []).Pending);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(-100)]
    public void The_invoice_of_steel_that_was_transferred_before_it_moves_only_TL_after_the_kilos(int difference)
    {
        // 20 kg were transferred at 30; the invoice says 35 or 25. The purchase difference itself belongs to the purchase voucher.
        var flow = Flow.From([Move(10, Kind.Entry, 1, 20m, 600m + difference, Stock.Trade), Move(11, Kind.TradeToProduction, 2, 20m, 600m),
            Move(12, Kind.TransferCostDifference, 9, 0m, difference)], [], []);

        Assert.Equal(((0m, 0m), (20m, 600m + difference)), (Balance(flow, Steel, Stock.Trade), Balance(flow, Steel, Stock.Production)));
        Assert.Equal(600m + difference, flow.Balance(Role.ProductionStock));
        Assert.All(flow.Entries, entry => Assert.True(entry.Amount > 0m));
        Assert.Throws<ArgumentException>(() => Flow.From([Move(12, Kind.TransferCostDifference, 9, 1m, 5m)], [], []));
    }

    [Fact]
    public void Shares_give_the_stated_total_exactly_for_any_stated_weights()
    {
        Assert.Equal([33.33m, 33.34m, 33.33m], Flow.Share(100m, [1m, 1m, 1m], 2));
        Assert.Equal([0m, 100m, 0m], Flow.Share(100m, [0m, 5m, 0m], 2));
        Assert.Equal(0.01m, Flow.Share(0.01m, [1m, 1m, 1m, 1m], 2).Sum());
        Assert.Throws<ArgumentException>(() => Flow.Share(100m, [0m], 2));
    }

    [Theory]
    [InlineData(3500, 3400, 100, Flow.ReturnRulePending)]
    [InlineData(3300, 3400, -100, Flow.ReturnRulePending)]
    [InlineData(3400, 3400, 0, null)]
    public void A_return_difference_of_either_sign_names_a_reason_and_makes_no_entry(int document, int cost, int difference, string? reason) =>
        Assert.Equal(((decimal)difference, reason), Flow.ReturnDifference(document, cost));

    private static (decimal, decimal) Balance(Flow flow, Guid product, Stock stock)
    {
        var found = Assert.Single(flow.Classes, item => item.ProductId == product && item.Class == stock);
        return (found.QuantityKg, found.Amount);
    }

    private static ManufacturingCostMovementV1 Move(int id, Kind kind, int day, decimal kg, decimal? amount, Stock stock = Stock.Unknown, Guid? product = null) =>
        new(Id(id), kind, new(2026, 12, day), product ?? Steel, kg, amount, stock);

    private static ManufacturingCostMovementV1 Issue(int id, int day, decimal kg, decimal? amount) => Move(id, Kind.Issue, day, kg, amount) with { OrderId = Order };

    private static ManufacturingCostMovementV1 Output(int id, int day, decimal kg, decimal amount) => Move(id, Kind.Output, day, kg, amount, product: Profile) with { OrderId = Order };

    private static ManufacturingCostMovementV1 Reversal(int id, int original) => Move(id, Kind.Reversal, 20, 1m, null) with { ReversesId = Id(original) };

    private static Guid Id(int number) => Guid.Parse($"d2780000-0000-4000-8000-{number:D12}");
}
