using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// S29 = a with the recorded request–shipment link: a request is served only by the definite shipments
/// of the instruction lines opened for it (<see cref="SalesLineShipped.ByRequest"/>), never more than its quantity (a linked excess
/// counts as independent); a shipment without a link (independent, older than the link, or for another request) serves no request.
/// The floor = shipped + every open request part (<see cref="SalesShipmentRequestLedger.Floor"/>), the single measure of the share
/// decrease and withdrawal, the remainder/revision re-checks and R6's cap. Synthetic tonnes and identities.
/// </summary>
public sealed class SalesShipmentRequestLedgerFloorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 22, 9, 0, 0, TimeSpan.FromHours(3));
    private static readonly DateOnly Wanted = new(2026, 12, 23);
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Order = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid OrderLine = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid Ton = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid RequestA = Guid.Parse("a0000000-0000-4000-8000-00000000000a");
    private static readonly Guid RequestB = Guid.Parse("b0000000-0000-4000-8000-00000000000b");
    private const string Seller = "synthetic-seller";

    private static SalesShipmentRequestLedger Empty() => SalesShipmentRequestLedger.Empty(Company, Order, OrderLine, Ton, T0);

    private static SalesShipmentRequestLine Line(decimal quantity = 30m, decimal? determined = null) =>
        new(Company, Order, OrderLine, Ton, quantity, 3, true) { DeterminedQuantity = determined };

    private static SalesLineShipped Shipped(decimal total, params (Guid Request, decimal Quantity)[] linked) =>
        new(total, linked.ToDictionary(item => item.Request, item => item.Quantity));

    [Fact]
    public void Shipped_8_t_then_a_10_t_request_is_10_t_open_and_the_floor_is_18_t()
    {
        var ledger = Empty();
        ledger.Request(0, RequestA, Line(), 10m, Wanted, null, Shipped(8m), Seller, T0);

        Assert.Equal((10m, 18m), (ledger.OpenQuantity(Shipped(8m)), ledger.Floor(Shipped(8m))));
    }

    [Fact]
    public void An_18_t_request_with_8_t_shipped_for_it_is_10_t_open_and_the_floor_is_18_t()
    {
        var ledger = Empty();
        ledger.Request(0, RequestA, Line(), 18m, Wanted, null, Shipped(0m), Seller, T0);

        var shipped = Shipped(8m, (RequestA, 8m));
        Assert.Equal((10m, 18m), (ledger.OpenQuantity(shipped), ledger.Floor(shipped)));
    }

    [Fact]
    public void A_10_t_request_with_8_t_shipped_for_it_is_2_t_open_and_the_floor_is_10_t()
    {
        var ledger = Empty();
        ledger.Request(0, RequestA, Line(), 10m, Wanted, null, Shipped(0m), Seller, T0);

        var shipped = Shipped(8m, (RequestA, 8m));
        Assert.Equal((2m, 10m), (ledger.OpenQuantity(shipped), ledger.Floor(shipped)));
    }

    [Fact]
    public void A_10_t_request_then_8_t_shipped_for_another_request_or_independent_keeps_the_floor_at_18_t()
    {
        var ledger = Empty();
        ledger.Request(0, RequestA, Line(), 10m, Wanted, null, Shipped(0m), Seller, T0);

        Assert.Equal(18m, ledger.Floor(Shipped(8m)));
        Assert.Equal(18m, ledger.Floor(Shipped(8m, (RequestB, 8m))));
        Assert.Equal(10m, Assert.Single(ledger.Statuses(Shipped(8m, (RequestB, 8m)))).Open);
    }

    [Fact]
    public void A_10_t_request_with_10_t_shipped_for_it_is_closed_and_the_floor_is_10_t_with_no_ghost_quantity()
    {
        var ledger = Empty();
        ledger.Request(0, RequestA, Line(), 10m, Wanted, null, Shipped(0m), Seller, T0);

        var shipped = Shipped(10m, (RequestA, 10m));
        var status = Assert.Single(ledger.Statuses(shipped));
        Assert.Equal((10m, 0m, 10m), (status.Shipped, status.Open, ledger.Floor(shipped)));
    }

    [Fact]
    public void A_linked_shipment_above_its_request_serves_only_the_request_and_the_excess_counts_as_independent()
    {
        var ledger = Empty();
        ledger.Request(0, RequestA, Line(), 10m, Wanted, null, Shipped(0m), Seller, T0);
        ledger.Request(1, RequestB, Line(), 5m, Wanted, null, Shipped(0m), Seller, T0);

        // 12 t shipped on lines opened for A: A is served 10, the 2 t excess never serves B.
        var shipped = Shipped(12m, (RequestA, 12m));
        Assert.Equal([(10m, 0m), (0m, 5m)], ledger.Statuses(shipped).Select(item => (item.Shipped, item.Open)));
        Assert.Equal(17m, ledger.Floor(shipped));
    }

    [Fact]
    public void Two_requests_of_the_same_product_recorded_at_the_same_time_are_each_served_only_by_their_own_shipments()
    {
        var ledger = Empty();
        ledger.Request(0, RequestA, Line(), 10m, Wanted, null, Shipped(0m), Seller, T0);
        ledger.Request(1, RequestB, Line(), 6m, Wanted, null, Shipped(0m), Seller, T0);

        // The second request's shipment is not given to the first, whatever the recording order.
        var shipped = Shipped(4m, (RequestB, 4m));
        Assert.Equal([(0m, 10m), (4m, 2m)], ledger.Statuses(shipped).Select(item => (item.Shipped, item.Open)));
        Assert.Equal(16m, ledger.Floor(shipped));
    }

    [Fact]
    public void A_half_migrated_line_with_an_old_unlinked_shipment_and_a_new_linked_one_counts_only_the_linked_one_for_the_request()
    {
        var ledger = Empty();
        ledger.Request(0, RequestA, Line(), 10m, Wanted, null, Shipped(5m), Seller, T0);

        // 5 t shipped before the link existed (unmarked) + 4 t shipped for A.
        var shipped = new SalesLineShipped(9m, new Dictionary<Guid, decimal> { [RequestA] = 4m }, HasUnmarked: true);
        var status = Assert.Single(ledger.Statuses(shipped));
        Assert.Equal((4m, 6m, 15m), (status.Shipped, status.Open, ledger.Floor(shipped)));
        Assert.True(shipped.HasUnmarked);
    }

    [Fact]
    public void A_cancelled_shipment_is_out_of_the_owner_totals_so_the_request_reopens_by_it()
    {
        var ledger = Empty();
        ledger.Request(0, RequestA, Line(), 10m, Wanted, null, Shipped(0m), Seller, T0);

        Assert.Equal(10m, ledger.Floor(Shipped(8m, (RequestA, 8m))));
        // The 8 t shipment is cancelled: the owner answers 0 shipped and nothing linked.
        Assert.Equal((10m, 10m), (ledger.OpenQuantity(Shipped(0m, (RequestA, 0m))), ledger.Floor(Shipped(0m, (RequestA, 0m)))));
    }

    [Fact]
    public void A_revision_and_a_withdrawal_measure_only_the_linked_part_of_the_request()
    {
        var ledger = Empty();
        ledger.Request(0, RequestA, Line(), 10m, Wanted, null, Shipped(0m), Seller, T0);

        // 8 t independent + 6 t for A: A may go down to 6 but not below; withdrawing the remainder keeps 6.
        var shipped = Shipped(14m, (RequestA, 6m));
        var refused = Assert.Throws<SalesRuleException>(() =>
            ledger.Revise(1, RequestA, Line(), 5m, Wanted, null, shipped, Seller, null, T0));
        Assert.Equal(SalesRuleCodes.ShipmentRequestQuantityInvalid, refused.Code);
        var revised = ledger.Revise(1, RequestA, Line(), 15m, Wanted, null, shipped, Seller, null, T0);
        Assert.Equal((9m, 23m), (ledger.OpenQuantity(shipped), ledger.Floor(shipped)));
        var withdrawn = ledger.WithdrawRemainder(2, RequestA, shipped, Seller, "synthetic reason", T0);
        Assert.Equal((2, 6m, 14m), (revised.Revision, withdrawn.Quantity, ledger.Floor(shipped)));
    }

    [Fact]
    public void R6_the_determined_share_must_cover_shipped_plus_open_requests()
    {
        var ledger = Empty();

        // 20 t determined, 8 t already shipped without a request: a 15 t request would need 23 t.
        var refused = Assert.Throws<SalesRuleException>(() =>
            ledger.Request(0, RequestA, Line(30m, 20m), 15m, Wanted, null, Shipped(8m), Seller, T0));
        ledger.Request(0, RequestA, Line(30m, 20m), 12m, Wanted, null, Shipped(8m), Seller, T0);

        Assert.Equal(SalesRuleCodes.ShipmentRequestAboveDetermination, refused.Code);
        Assert.Equal((12m, 20m), (ledger.RequestedQuantity, ledger.Floor(Shipped(8m))));
    }

    [Fact]
    public void A_plain_shipped_total_names_no_link_so_no_request_is_served_and_the_floor_is_the_largest()
    {
        var ledger = Empty();
        ledger.Request(0, RequestA, Line(), 10m, Wanted, null, Shipped(0m), Seller, T0);

        SalesLineShipped plain = 8m;
        Assert.Equal((null, 18m), (plain.ByRequest, ledger.Floor(plain)));
    }

    [Fact]
    public void A_floor_without_a_ledger_is_the_shipped_quantity_and_a_negative_shipped_quantity_is_refused()
    {
        Assert.Equal(8m, SalesShipmentRequestLedger.FloorOf(null, Shipped(8m)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Empty().Request(0, RequestA, Line(), 1m, Wanted, null, Shipped(-1m), Seller, T0));
    }

    [Fact]
    public void The_restore_keeps_shipped_before_as_a_record_and_refuses_a_revision_that_changes_it()
    {
        var ledger = Empty();
        ledger.Request(0, RequestA, Line(), 10m, Wanted, null, Shipped(8m), Seller, T0);
        ledger.Revise(1, RequestA, Line(), 12m, Wanted, null, Shipped(8m), Seller, null, T0);

        var restored = SalesShipmentRequestLedger.Restore(Company, Order, OrderLine, Ton, 12m, T0, 2, T0, ledger.Revisions);
        Assert.Equal((8m, 12m, 20m), (restored.Revisions[1].ShippedBefore, restored.OpenQuantity(Shipped(8m)), restored.Floor(Shipped(8m))));
        Assert.Throws<InvalidOperationException>(() => SalesShipmentRequestLedger.Restore(Company, Order, OrderLine, Ton, 12m, T0, 2, T0,
            [ledger.Revisions[0], ledger.Revisions[1] with { ShippedBefore = 0m }]));
    }
}
