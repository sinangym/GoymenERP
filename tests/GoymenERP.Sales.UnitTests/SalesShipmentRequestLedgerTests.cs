using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// AG-109 — sürümlü sevk talebi (DEC-SAL-003, K-04), the domain half: 8 t requested and 5 t shipped leaves 3 t open; the line's
/// requests never exceed the line (the same quantity is never requested twice); a request keeps its id and a revision moves only its
/// difference; withdrawing the remainder keeps the shipped part and re-opens the line's right; a request needs an approved open
/// line; the strict restore. Nothing here touches stock. Every identity is synthetic.
/// </summary>
public sealed class SalesShipmentRequestLedgerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 20, 9, 0, 0, TimeSpan.FromHours(3));
    private static readonly DateOnly Monday = new(2026, 12, 21);
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Order = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid OrderLine = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid Ton = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private const string Seller = "synthetic-seller";

    private static SalesShipmentRequestLedger Empty() => SalesShipmentRequestLedger.Empty(Company, Order, OrderLine, Ton, T0);

    private static SalesShipmentRequestLine Line(decimal quantity = 20m, bool open = true) =>
        new(Company, Order, OrderLine, Ton, quantity, 3, open);

    private static string CodeOf(Action action) => Assert.Throws<SalesRuleException>(action).Code;

    [Fact]
    public void Eight_requested_and_five_shipped_leaves_three_open()
    {
        var ledger = Empty();
        var request = Guid.NewGuid();
        ledger.Request(0, request, Line(), 8m, Monday, "SENTETIK depo", 0m, Seller, T0);

        // S29 recorded link: the 5 t were shipped on lines opened for this request.
        var shipped = new SalesLineShipped(5m, new Dictionary<Guid, decimal> { [request] = 5m });
        var status = Assert.Single(ledger.Statuses(shipped));
        Assert.Equal(5m, status.Shipped);
        Assert.Equal(3m, status.Open);
        Assert.Equal(3m, ledger.OpenQuantity(shipped));
        Assert.Equal(1, ledger.Version);
    }

    [Fact]
    public void The_requests_of_a_line_never_exceed_the_line_and_a_refusal_moves_nothing()
    {
        var ledger = Empty();
        ledger.Request(0, Guid.NewGuid(), Line(20m), 12m, Monday, null, 0m, Seller, T0);

        Assert.Equal(SalesRuleCodes.ShipmentRequestExceedsLine,
            CodeOf(() => ledger.Request(1, Guid.NewGuid(), Line(20m), 9m, Monday, null, 0m, Seller, T0)));
        Assert.Equal(12m, ledger.RequestedQuantity);
        Assert.Equal(1, ledger.Version);

        ledger.Request(1, Guid.NewGuid(), Line(20m), 8m, Monday, null, 0m, Seller, T0);
        Assert.Equal(20m, ledger.RequestedQuantity);
    }

    [Fact]
    public void A_revision_keeps_the_id_and_moves_only_the_difference()
    {
        var ledger = Empty();
        var request = Guid.NewGuid();
        ledger.Request(0, request, Line(30m), 20m, Monday, null, 0m, Seller, T0);

        var revision = ledger.Revise(1, request, Line(30m), 22m, Monday.AddDays(1), "SENTETIK şantiye", 0m, Seller, null, T0);

        Assert.Equal(request, revision.RequestId);
        Assert.Equal(2, revision.Revision);
        Assert.Equal(2m, revision.Delta);
        Assert.Equal(22m, ledger.RequestedQuantity);
        Assert.Single(ledger.Requests);
    }

    [Fact]
    public void A_revision_never_goes_below_what_was_shipped_against_the_request()
    {
        var ledger = Empty();
        var request = Guid.NewGuid();
        ledger.Request(0, request, Line(), 8m, Monday, null, 0m, Seller, T0);

        Assert.Equal(SalesRuleCodes.ShipmentRequestQuantityInvalid,
            CodeOf(() => ledger.Revise(1, request, Line(), 4m, Monday, null, new SalesLineShipped(5m, new Dictionary<Guid, decimal> { [request] = 5m }), Seller, null, T0)));
    }

    [Fact]
    public void Withdrawing_the_remainder_keeps_the_shipped_part_and_reopens_the_line()
    {
        var ledger = Empty();
        var request = Guid.NewGuid();
        ledger.Request(0, request, Line(10m), 8m, Monday, null, 0m, Seller, T0);
        Assert.Equal(SalesRuleCodes.ShipmentRequestExceedsLine,
            CodeOf(() => ledger.Request(1, Guid.NewGuid(), Line(10m), 5m, Monday, null, 0m, Seller, T0)));

        var shipped = new SalesLineShipped(5m, new Dictionary<Guid, decimal> { [request] = 5m });
        var withdrawn = ledger.WithdrawRemainder(1, request, shipped, Seller, "SENTETIK müşteri kalanı istemiyor", T0);

        Assert.Equal(5m, withdrawn.Quantity);
        Assert.Equal(-3m, withdrawn.Delta);
        Assert.Equal(0m, ledger.OpenQuantity(shipped));
        ledger.Request(2, Guid.NewGuid(), Line(10m), 5m, Monday, null, 0m, Seller, T0);
        Assert.Equal(10m, ledger.RequestedQuantity);
    }

    [Fact]
    public void Shipments_serve_only_the_request_their_lines_were_opened_for()
    {
        var ledger = Empty();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        ledger.Request(0, first, Line(), 4m, Monday, null, 0m, Seller, T0);
        ledger.Request(1, second, Line(), 6m, Monday, null, 0m, Seller, T0);

        // S29 recorded link: 7 t shipped, 4 t for the first request and 3 t for the second.
        var statuses = ledger.Statuses(new SalesLineShipped(7m, new Dictionary<Guid, decimal> { [first] = 4m, [second] = 3m }));

        Assert.Equal([4m, 3m], statuses.Select(item => item.Shipped));
        Assert.Equal([0m, 3m], statuses.Select(item => item.Open));
        // The same 7 t without links serve neither request.
        Assert.Equal([0m, 0m], ledger.Statuses(7m).Select(item => item.Shipped));
    }

    [Fact]
    public void A_request_needs_an_open_line_and_a_positive_exact_quantity()
    {
        var ledger = Empty();

        Assert.Equal(SalesRuleCodes.StateConflict,
            CodeOf(() => ledger.Request(0, Guid.NewGuid(), Line(open: false), 1m, Monday, null, 0m, Seller, T0)));
        Assert.Equal(SalesRuleCodes.ShipmentRequestQuantityInvalid,
            CodeOf(() => ledger.Request(0, Guid.NewGuid(), Line(), 0m, Monday, null, 0m, Seller, T0)));
        Assert.Equal(SalesRuleCodes.ShipmentRequestQuantityInvalid,
            CodeOf(() => ledger.Request(0, Guid.NewGuid(), Line(), 1.0001m, Monday, null, 0m, Seller, T0)));
        Assert.Throws<SalesVersionConflictException>(() => ledger.Request(1, Guid.NewGuid(), Line(), 1m, Monday, null, 0m, Seller, T0));
    }

    [Fact]
    public void Restore_replays_the_revisions_and_refuses_a_disagreeing_total()
    {
        var ledger = Empty();
        var request = Guid.NewGuid();
        ledger.Request(0, request, Line(30m), 20m, Monday, null, 0m, Seller, T0);
        ledger.Revise(1, request, Line(30m), 22m, Monday, null, 0m, Seller, null, T0);

        var restored = SalesShipmentRequestLedger.Restore(Company, Order, OrderLine, Ton, 22m, T0, 2, T0, ledger.Revisions);
        Assert.Equal(22m, restored.RequestedQuantity);
        Assert.Empty(restored.PendingRevisions);
        Assert.Throws<InvalidOperationException>(() =>
            SalesShipmentRequestLedger.Restore(Company, Order, OrderLine, Ton, 20m, T0, 2, T0, ledger.Revisions));
    }

    [Fact]
    public void A_bound_line_takes_requests_only_up_to_its_determined_product_quantity()
    {
        var ledger = Empty();
        var request = Guid.NewGuid();
        var bound = Line(30m) with { DeterminedQuantity = 20m };
        ledger.Request(0, request, bound, 20m, Monday, null, 0m, Seller, T0);

        Assert.Equal(SalesRuleCodes.ShipmentRequestAboveDetermination,
            CodeOf(() => ledger.Revise(1, request, bound, 22m, Monday, null, 0m, Seller, null, T0)));
        Assert.Equal(20m, ledger.RequestedQuantity);

        // After the product determination is revised to 22 t the same revision is accepted (only +2 t moves).
        var revised = ledger.Revise(1, request, bound with { DeterminedQuantity = 22m }, 22m, Monday, null, 0m, Seller, null, T0);
        Assert.Equal(2m, revised.Delta);
    }
}
