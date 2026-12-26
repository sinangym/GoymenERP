using GoymenERP.Modules.Logistics.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Logistics.UnitTests;

/// <summary>
/// S29 recorded request–shipment link: an instruction line opened for a Sales shipment request carries
/// its id, an explicit "independent shipment" carries the declaration, and a line of an order line with an open request must name
/// one of them (no silent guess). A request of another company, order line or unit is refused.
/// </summary>
public sealed partial class LogisticsInstructionServiceTests
{
    private static readonly Guid RequestA = Guid.Parse("a1a1a1a1-0000-4000-8000-000000000001");
    private static readonly Guid RequestB = Guid.Parse("a1a1a1a1-0000-4000-8000-000000000002");

    private static CreateLoadingInstructionRequest LinkedRequest(Guid? requestId, bool? independent = null, Guid? orderLine = null) =>
        new(Party, Account, Day,
            [new LoadingInstructionLineRequest(Guid.NewGuid(), Order, orderLine ?? OrderLine, KgUnit, "1.25", requestId, independent)]);

    private static SalesShipmentRequestPortItemV1 Item(Guid requestId, decimal quantity, Guid? company = null, Guid? orderLine = null,
        Guid? unit = null) =>
        new(company ?? Company, Order, orderLine ?? OrderLine, requestId, 1, unit ?? KgUnit, quantity, Day, null, DateTimeOffset.UnixEpoch);

    [Fact]
    public async Task S29_a_line_opened_for_a_request_of_the_same_order_line_records_its_id()
    {
        var world = new World { ShipmentRequests = new FakeShipmentRequests { Items = [Item(RequestA, 10m), Item(RequestB, 5m)] } };

        var response = await world.Service().CreateInstructionAsync(LinkedRequest(RequestB), Metadata("s29-linked"));

        var view = Assert.Single(response.Detail.Lines);
        Assert.Equal((RequestB, (bool?)null), (view.SalesShipmentRequestId, view.IndependentShipment));
        var line = Assert.Single(world.Store.LastInstruction().Lines);
        Assert.Equal(LoadingRequestLink.ToRequest(RequestB), line.RequestLink);
        Assert.False(line.RequestLink.IsIndependentShipment);
    }

    [Fact]
    public async Task S29_an_order_line_with_an_open_request_refuses_a_line_that_names_neither_a_request_nor_independent()
    {
        var world = new World { ShipmentRequests = new FakeShipmentRequests { Items = [Item(RequestA, 10m)] } };

        var refused = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() =>
            world.Service().CreateInstructionAsync(LinkedRequest(null), Metadata("s29-none")));

        Assert.Equal((409, LogisticsProblemCodesV1.OrderLineState), (refused.Status, refused.Code));
        Assert.Contains(refused.Errors, error => error.Field == "lines[0].salesShipmentRequestId"
            && error.Code == LogisticsInstructionService.ShipmentRequestRequiredCode);
        Assert.Empty(world.Store.Envelopes);
    }

    [Fact]
    public async Task S29_an_explicit_independent_shipment_is_recorded_beside_open_requests()
    {
        var world = new World { ShipmentRequests = new FakeShipmentRequests { Items = [Item(RequestA, 10m)] } };

        await world.Service().CreateInstructionAsync(LinkedRequest(null, independent: true), Metadata("s29-independent"));

        var line = Assert.Single(world.Store.LastInstruction().Lines);
        Assert.Equal(LoadingRequestLink.Independent, line.RequestLink);
    }

    [Fact]
    public async Task S29_a_request_already_shipped_in_full_on_its_linked_lines_is_not_open_and_needs_no_choice()
    {
        var world = new World { ShipmentRequests = new FakeShipmentRequests { Items = [Item(RequestA, 10m)] } };
        world.Store.LinkedShipped[RequestA] = 10m;

        await world.Service().CreateInstructionAsync(LinkedRequest(null), Metadata("s29-served"));

        Assert.True(Assert.Single(world.Store.LastInstruction().Lines).RequestLink.IsUnmarked);
    }

    [Fact]
    public async Task S29_a_request_of_another_order_line_company_or_unit_or_an_unknown_one_is_refused_as_a_mismatch()
    {
        var otherLine = Guid.Parse("a1a1a1a1-0000-4000-8000-0000000000aa");
        foreach (var (item, named) in new[]
                 {
                     (Item(RequestA, 10m, orderLine: otherLine), RequestA),
                     (Item(RequestA, 10m, unit: Guid.Parse("a1a1a1a1-0000-4000-8000-0000000000bb")), RequestA),
                     (Item(RequestA, 10m), RequestB),
                 })
        {
            var world = new World { ShipmentRequests = new FakeShipmentRequests { Items = [item] } };
            var refused = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() =>
                world.Service().CreateInstructionAsync(LinkedRequest(named), Metadata("s29-mismatch")));
            Assert.Equal((409, LogisticsProblemCodesV1.OrderLineState), (refused.Status, refused.Code));
            Assert.Contains(refused.Errors, error => error.Code == LogisticsInstructionService.ShipmentRequestMismatchCode);
            Assert.Empty(world.Store.Envelopes);
        }

        // Another company's request in the owner's answer is a malformed owner answer, never a usable link.
        var foreign = new World
        {
            ShipmentRequests = new FakeShipmentRequests { Items = [Item(RequestA, 10m, company: Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"))] },
        };
        var invalid = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() =>
            foreign.Service().CreateInstructionAsync(LinkedRequest(RequestA), Metadata("s29-foreign")));
        Assert.Equal((503, LogisticsProblemCodesV1.ReferenceProviderInvalid), (invalid.Status, invalid.Code));
    }

    [Fact]
    public async Task S29_without_the_sales_port_a_named_request_is_503_and_an_unmarked_or_independent_line_is_accepted()
    {
        var world = new World();
        var unavailable = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() =>
            world.Service().CreateInstructionAsync(LinkedRequest(RequestA), Metadata("s29-port-absent")));
        Assert.Equal((503, LogisticsProblemCodesV1.SalesProviderUnavailable), (unavailable.Status, unavailable.Code));

        await world.Service().CreateInstructionAsync(LinkedRequest(null, independent: true), Metadata("s29-port-absent-independent"));
        Assert.Equal(LoadingRequestLink.Independent, Assert.Single(world.Store.LastInstruction().Lines).RequestLink);

        var failing = new World { ShipmentRequests = new FakeShipmentRequests { Throws = true } };
        var outage = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() =>
            failing.Service().CreateInstructionAsync(LinkedRequest(null), Metadata("s29-port-fails")));
        Assert.Equal((503, LogisticsProblemCodesV1.SalesProviderUnavailable), (outage.Status, outage.Code));
    }

    [Fact]
    public async Task S29_the_approved_lines_list_carries_each_lines_open_requests_and_omits_them_without_the_sales_port()
    {
        var world = new World { ShipmentRequests = new FakeShipmentRequests { Items = [Item(RequestA, 10m), Item(RequestB, 5m)] } };
        world.Store.LinkedShipped[RequestA] = 4m;
        world.Store.LinkedShipped[RequestB] = 5m;

        var item = Assert.Single((await world.Service().GetApprovedOrderLinesAsync(new LogisticsApprovedOrderLinesQuery())).Items);

        // A has 6 still open; B is shipped in full on its linked lines and is not offered.
        var open = Assert.Single(item.OpenShipmentRequests!);
        Assert.Equal((RequestA, 1, "6", Day), (open.RequestId, open.Revision, open.OpenQuantity, open.RequestedDate));
        // A stored decimal(18,3) answer is shown as canonical text, never with its storage scale.
        Assert.Equal(("1000", "2.5", "0.125"), (LogisticsInstructionService.OpenText(1000.000m), LogisticsInstructionService.OpenText(2.500m),
            LogisticsInstructionService.OpenText(0.125m)));
        Assert.Null(Assert.Single((await new World().Service().GetApprovedOrderLinesAsync(new LogisticsApprovedOrderLinesQuery())).Items)
            .OpenShipmentRequests);

        var failing = new World { ShipmentRequests = new FakeShipmentRequests { Throws = true } };
        var outage = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() =>
            failing.Service().GetApprovedOrderLinesAsync(new LogisticsApprovedOrderLinesQuery()));
        Assert.Equal((503, LogisticsProblemCodesV1.SalesProviderUnavailable), (outage.Status, outage.Code));
    }

    [Fact]
    public void S29_the_wire_refuses_an_empty_request_id_and_a_request_together_with_the_independent_declaration()
    {
        const string Line = "\"lineId\":\"a1a1a1a1-0000-4000-8000-0000000000c1\",\"sourceOrderId\":\"55555555-5555-4555-8555-555555555555\","
            + "\"sourceOrderLineId\":\"66666666-6666-4666-8666-666666666666\",\"unitId\":\"77777777-7777-4777-8777-777777777777\",\"quantity\":\"1\"";
        string Body(string extra) => "{\"customerPartyId\":\"33333333-3333-4333-8333-333333333333\",\"companyAccountId\":"
            + "\"44444444-4444-4444-8444-444444444444\",\"effectiveOn\":\"2026-12-22\",\"lines\":[{" + Line + extra + "}]}";

        Assert.Null(LogisticsJson.ReadCreate(Body("")).Lines[0].SalesShipmentRequestId);
        Assert.Equal(RequestA, LogisticsJson.ReadCreate(Body($",\"salesShipmentRequestId\":\"{RequestA}\"")).Lines[0].SalesShipmentRequestId);
        Assert.True(LogisticsJson.ReadCreate(Body(",\"independentShipment\":true")).Lines[0].IndependentShipment);
        Assert.Throws<System.Text.Json.JsonException>(() =>
            LogisticsJson.ReadCreate(Body(",\"salesShipmentRequestId\":\"00000000-0000-0000-0000-000000000000\"")));
        Assert.Throws<System.Text.Json.JsonException>(() =>
            LogisticsJson.ReadCreate(Body($",\"salesShipmentRequestId\":\"{RequestA}\",\"independentShipment\":true")));
    }

    [Fact]
    public void S29_the_link_is_one_request_or_the_declaration_never_both_and_a_stored_pair_with_both_is_corrupt()
    {
        Assert.True(LoadingRequestLink.None.IsUnmarked);
        Assert.Equal(LoadingRequestLink.ToRequest(RequestA), LoadingRequestLink.Restore(RequestA, false));
        Assert.Equal(LoadingRequestLink.Independent, LoadingRequestLink.Restore(null, true));
        Assert.Equal(LoadingRequestLink.None, LoadingRequestLink.Restore(null, false));
        Assert.Throws<InvalidOperationException>(() => LoadingRequestLink.Restore(RequestA, true));
        Assert.Throws<ArgumentException>(() => LoadingRequestLink.ToRequest(Guid.Empty));
    }

    private sealed class FakeShipmentRequests : ISalesShipmentRequestReadPortV1
    {
        public IReadOnlyList<SalesShipmentRequestPortItemV1> Items { get; init; } = [];
        public bool Throws { get; init; }

        public Task<IReadOnlyList<SalesShipmentRequestPortItemV1>> ReadOrderShipmentRequestsAsync(Guid orderId,
            CancellationToken cancellationToken = default) =>
            Throws ? throw new InvalidOperationException("synthetic outage")
                : Task.FromResult<IReadOnlyList<SalesShipmentRequestPortItemV1>>([.. Items.Where(item => item.OrderId == orderId)]);
    }

    private sealed partial class FakeStore
    {
        public Dictionary<Guid, decimal> LinkedShipped { get; } = [];

        public LoadingInstruction LastInstruction() => _instructions[^1].Instruction;

        public Task<IReadOnlyDictionary<Guid, decimal>?> ReadRequestLinkedShippedAsync(IReadOnlyCollection<Guid> requestIds,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<Guid, decimal>?>(requestIds.ToDictionary(id => id, id => LinkedShipped.GetValueOrDefault(id)));
    }
}
