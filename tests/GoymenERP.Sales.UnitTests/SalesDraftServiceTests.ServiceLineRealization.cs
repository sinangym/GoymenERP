using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// Sinan on Issue #1189 ("Onaylı miktar faturalanınca"): a service (HZM) line of a normal order is realized by its finalized
/// invoiced quantity against its target (approved basis − cancelled − closed): equal → Completed, some → Partial, none →
/// NotStarted, an unreadable target or read → Unreadable (fail-closed). Stock lines are unchanged; a mixed order is realized
/// when both are; subcontract orders are unchanged.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    private static void ServiceRealizationOwners(World world, Func<decimal?> billed, Guid lineId, List<Guid>? asked = null)
    {
        world.Deliveries = new FakeDeliveries(order => new(Company, order, []));
        world.CustomerReturns = new FakeCustomerReturns(order => new(Company, order, []));
        world.OwnerAxes = new FakeOwnerAxes(order => Complete(order));
        world.InvoicedQuantities = new FakeInvoicedQuantities(order =>
        {
            asked?.Add(order);
            return billed() is not { } quantity
                ? new(Company, order, SalesOrderInvoicedQuantityReadOutcomeV1.Unavailable, [], null)
                : new(Company, order, SalesOrderInvoicedQuantityReadOutcomeV1.Available,
                    quantity == 0m ? [] : [new(Guid.NewGuid(), Guid.NewGuid(), lineId, KgUnit, quantity, "Normal", new string('b', 64), Guid.NewGuid(), 2)],
                    InvoiceQuantityToken);
        });
    }

    [Theory]
    [InlineData(10, "Completed", "None", "0", true)]
    [InlineData(4, "Partial", "Under", "6", false)]
    [InlineData(0, "NotStarted", "Under", "10", false)]
    public async Task A_service_line_is_realized_when_its_finalized_invoiced_quantity_reaches_its_target(int billed, string state,
        string direction, string deviation, bool ready)
    {
        var (invoicing, service) = await ServiceInvoicingAsync($"svr-{billed}");
        var world = invoicing.World;
        var lineId = service.Lines[0].LineId;
        ServiceRealizationOwners(world, () => billed, lineId);

        var status = await world.Service().GetDraftStatusAsync(service.Draft.Id);

        Assert.Equal((state, ready), (status.Realization.State, status.ReadyToClose));
        var line = Assert.Single(status.Realization.Lines);
        // The shipped figures stay the delivery owner's (a service line never ships); no tolerance band applies.
        Assert.Equal(("10", "0", "0", state, direction, deviation, (string?)null),
            (line.Ordered, line.Shipped, line.Delivered, line.State, line.Direction, line.Deviation, line.Band));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(12)]
    public async Task An_unreadable_or_inconsistent_invoiced_quantity_leaves_the_service_line_unjudged(int? billed)
    {
        var (invoicing, service) = await ServiceInvoicingAsync($"svr-u{billed}");
        var world = invoicing.World;
        ServiceRealizationOwners(world, () => billed, service.Lines[0].LineId);

        var status = await world.Service().GetDraftStatusAsync(service.Draft.Id);

        Assert.Equal(("Unreadable", false), (status.Realization.State, status.ReadyToClose));
        var line = Assert.Single(status.Realization.Lines);
        // The existing whole-axis Unreadable shape: only the identity and the quantity it would be measured against.
        Assert.Equal(("Unreadable", (string?)null, (string?)null, (string?)null), (line.State, line.Shipped, line.Direction, line.Deviation));
        Assert.Null(status.Realization.Tolerance);
    }

    [Theory]
    [InlineData(10, 10, "Completed", true, true)]
    [InlineData(10, 4, "Partial", false, true)]
    [InlineData(0, 10, "Partial", false, true)]
    // Review B P2-1: no tolerance in force — the partly shipped stock line is unjudged (PolicyUnavailable), the service line
    // needs no tolerance and keeps its own state; the axis is PolicyUnavailable (never complete).
    [InlineData(5, 4, "PolicyUnavailable", false, false)]
    [InlineData(5, 10, "PolicyUnavailable", false, false)]
    public async Task A_stock_and_service_order_is_realized_only_when_both_lines_are(int shipped, int billed, string state, bool ready,
        bool withPolicy)
    {
        var invoicing = await InvoiceWorld.CreateAsync();
        var world = invoicing.World;
        world.Products.ServiceProducts.Add(ServiceProduct);
        world.SalesPolicies = withPolicy ? new FakeSalesPolicies(Ladder123()) : null;
        var created = (await world.Service().CreateDraftAsync(new CreateSalesOrderDraftRequest("Order", Party, Account, Day, Currency,
            [
                new SalesOrderDraftLineRequest(Guid.NewGuid(), Product, "7", KgUnit, "10"),
                new SalesOrderDraftLineRequest(Guid.NewGuid(), ServiceProduct, "7", KgUnit, "10", UnitPrice: "60.00", PriceUnitId: KgUnit),
            ], DueTerms: TestDueTerms.PointDue30Wire), Metadata($"svm-{shipped}-{billed}-create"))).Detail;
        var submitted = (await world.Service().SubmitDraftAsync(created.Draft.Id, Command(created.Draft.Version),
            Metadata($"svm-{shipped}-{billed}-submit"))).Detail;
        var approved = (await WithIndependentApproverAsync(world, () => world.Service().ApproveDraftAsync(created.Draft.Id,
            Command(submitted.Draft.Version), Metadata($"svm-{shipped}-{billed}-approve")))).Detail;
        var order = (await world.Service().RecordCustomerAcceptanceAsync(approved.Draft.Id, Command(approved.Draft.Version),
            Metadata($"svm-{shipped}-{billed}-accept"))).Detail;
        var stock = order.Lines.Single(line => line.LineNo == 1).LineId;
        var service = order.Lines.Single(line => line.LineNo == 2).LineId;
        ServiceRealizationOwners(world, () => billed, service);
        world.Deliveries = new FakeDeliveries(id => new(Company, id, shipped == 0 ? [] : [new(stock, KgUnit, shipped, shipped)]));

        var status = await world.Service().GetDraftStatusAsync(order.Draft.Id);

        Assert.Equal((state, ready), (status.Realization.State, status.ReadyToClose));
        Assert.Equal(!withPolicy ? "PolicyUnavailable" : shipped == 10 ? "Completed" : "NotStarted",
            status.Realization.Lines.Single(line => line.LineId == stock).State);
        var serviceLine = status.Realization.Lines.Single(line => line.LineId == service);
        Assert.Equal(billed == 10 ? ("Completed", "None", "0") : ("Partial", "Under", "6"),
            (serviceLine.State, serviceLine.Direction, serviceLine.Deviation));
        Assert.Null(serviceLine.Band);
        if (!withPolicy) Assert.Null(status.Realization.Tolerance);
    }

    [Fact]
    public async Task A_subcontract_order_keeps_its_realization_and_never_reads_the_invoiced_quantity()
    {
        var (invoicing, service) = await ServiceInvoicingAsync("svr-sub", subcontract: true);
        var world = invoicing.World;
        var asked = new List<Guid>();
        ServiceRealizationOwners(world, () => 10m, service.Lines[0].LineId, asked);

        var status = await world.Service().GetDraftStatusAsync(service.Draft.Id);

        Assert.Equal("NotStarted", status.Realization.State);
        Assert.Empty(asked);
    }
}
