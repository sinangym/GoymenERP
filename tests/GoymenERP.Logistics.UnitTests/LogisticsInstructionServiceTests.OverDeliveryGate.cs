using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Logistics.UnitTests;

/// <summary>
/// WP4 (SAT-D475): the Sales over-delivery gate of the definite shipment. The gate is asked on every execution with the order
/// line's shipped total before the shipment, the attempted quantity and the shipper; Held (a request waits) and Blocked are
/// recorded terminal 409s with no stock exit; a missing, failing or off-question port is a 503 that records nothing.
/// </summary>
public sealed partial class LogisticsInstructionServiceTests
{
    [Fact]
    public async Task A_shipment_in_the_approval_band_stops_with_a_recorded_refusal_and_no_stock_exit_until_the_request_is_approved()
    {
        var (world, runner, id, line) = await LoadedWorldAsync();
        world.Store.ExtraShipped = 3m;
        world.OverDeliveryGate = new FakeOverDeliveryGate { Result = SalesOverDeliveryGateResultV1.Held, RequestNo = 1 };

        var refused = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() =>
            world.Service(runner).RecordShipmentAsync(id, line, Shipment(), Metadata("ship-over-held")));

        Assert.Equal((409, LogisticsOverDeliveryGateCodesV1.ApprovalPending), (refused.Status, refused.Code));
        Assert.Single(world.Store.Refusals);
        Assert.Empty(runner.Stock.Requests);
        var question = Assert.Single(world.OverDeliveryGate.Requests);
        Assert.Equal((3m, 2m, id, Actor), (question.ShippedBefore, question.Quantity, question.LoadingInstructionId, question.Envelope.ActorId));
        Assert.Equal(0m, question.LoadApprovedExcess);
        Assert.NotEqual(Guid.Empty, question.ShipmentId);

        // The same key replays the recorded refusal without asking the gate again.
        await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() =>
            world.Service(runner).RecordShipmentAsync(id, line, Shipment(), Metadata("ship-over-held")));
        Assert.Single(world.OverDeliveryGate.Requests);

        // Approved (the Sales gate now passes): a new attempt ships.
        world.OverDeliveryGate.Result = SalesOverDeliveryGateResultV1.Pass;
        world.OverDeliveryGate.RequestNo = null;
        var shipped = await world.Service(runner).RecordShipmentAsync(id, line, Shipment(), Metadata("ship-over-approved"));
        Assert.Equal("2", shipped.Detail.Lines[0].Shipped);
        Assert.Single(runner.Stock.Requests);
    }

    [Fact]
    public async Task A_shipment_in_the_block_band_is_a_recorded_refusal()
    {
        var (world, runner, id, line) = await LoadedWorldAsync();
        world.OverDeliveryGate = new FakeOverDeliveryGate { Result = SalesOverDeliveryGateResultV1.Blocked };

        var refused = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() =>
            world.Service(runner).RecordShipmentAsync(id, line, Shipment(), Metadata("ship-over-blocked")));

        Assert.Equal((409, LogisticsOverDeliveryGateCodesV1.Blocked), (refused.Status, refused.Code));
        Assert.Single(world.Store.Refusals);
        Assert.Empty(runner.Stock.Requests);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("fault")]
    [InlineData("unavailable")]
    [InlineData("other-line")]
    [InlineData("held-without-number")]
    public async Task An_unusable_over_delivery_gate_is_unavailable_and_records_nothing(string mode)
    {
        var (world, runner, id, line) = await LoadedWorldAsync();
        world.OverDeliveryGate = mode switch
        {
            "missing" => null,
            "fault" => new FakeOverDeliveryGate { Fault = new InvalidOperationException("SENTETIK") },
            "unavailable" => new FakeOverDeliveryGate { Result = SalesOverDeliveryGateResultV1.Unavailable },
            "other-line" => new FakeOverDeliveryGate { AnswerLineId = Guid.NewGuid() },
            _ => new FakeOverDeliveryGate { Result = SalesOverDeliveryGateResultV1.Held },
        };

        var refused = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() =>
            world.Service(runner).RecordShipmentAsync(id, line, Shipment(), Metadata("ship-over-" + mode)));

        Assert.Equal((503, LogisticsOverDeliveryGateCodesV1.GateUnavailable), (refused.Status, refused.Code));
        Assert.Empty(world.Store.Refusals);
        Assert.Empty(runner.Stock.Requests);
        Assert.Equal(0, runner.Commits);
    }

    [Theory]
    // SAT-D543: two sales managers close it with one approval; a plan-excess-only approver, the shipper's own approval or an
    // unregistered reading leaves the Sales question as it was.
    [InlineData("holds", 25)]
    [InlineData("plan-excess-only", 0)]
    [InlineData("shipper-approved", 0)]
    [InlineData("unreadable", 0)]
    // SAT-D216: an approver who shipped this order line earlier, or a shipment with no named actor.
    [InlineData("earlier-shipper", 0)]
    [InlineData("unknown-shipper", 0)]
    [InlineData("other-earlier-shipper", 25)]
    public async Task The_loads_plan_excess_passes_to_the_sales_gate_only_from_an_approver_who_may_approve_over_delivery(
        string mode, int expected)
    {
        var (world, runner, id, line) = await LoadedWorldAsync();
        world.Store.Instruction(id).Lines[0].RestoreApprovedPlanExcessCapacity(
            GoymenERP.BuildingBlocks.Quantities.Quantity<GoymenERP.Modules.Logistics.Domain.Quantities.LogisticsQuantityRefusals>
                .Positive(25m, world.Store.Instruction(id).Lines[0].InstructedQuantity.Unit));
        IReadOnlyList<LogisticsPlanExcessUseV1> uses = [new(Guid.NewGuid(), "2", "25")];
        await world.Service(runner).RecordLoadAsync(id, line, new("4", Guid.NewGuid(), "30", "Measured", PlanExcessUses: uses), Metadata("load-excess"));
        var approver = mode == "shipper-approved" ? Actor : "SENTETIK-approver";
        var at = DateTimeOffset.UtcNow;
        world.Store.PlanExcessItems = [new(Company, Guid.NewGuid(), id, line, Order, OrderLine, KgUnit, "2", "3", "Approved", "10", "25",
            "25", "0", "SENTETIK", "SENTETIK-proposer", at, approver, at, "0", "25")];
        world.OverDeliveryGate = new FakeOverDeliveryGate();
        world.OverDeliveryApprovers = mode == "unreadable" ? null : new FakeApprovers(mode != "plan-excess-only");
        if (mode.EndsWith("shipper", StringComparison.Ordinal))
        {
            world.OrderDeliveries.Lines = [new(OrderLine, KgUnit, 1m, 0m, mode switch
            {
                "earlier-shipper" => ["SENTETIK-approver"],
                "other-earlier-shipper" => ["SENTETIK-other"],
                _ => null,
            })];
        }

        await world.Service(runner).RecordShipmentAsync(id, line, Shipment() with
        {
            ExpectedVersion = "5", Quantity = "35", PlanExcessUses = uses,
        }, Metadata("ship-excess"));

        // Instructed 10, shipped 35: the 25 another person approved.
        Assert.Equal((35m, (decimal)expected),
            (world.OverDeliveryGate.Requests[0].Quantity, world.OverDeliveryGate.Requests[0].LoadApprovedExcess));
    }

    private sealed class FakeOrderDeliveries : ISalesOrderDeliveryReadPortV1
    {
        public IReadOnlyList<SalesOrderLineDeliveryV1> Lines { get; set; } = [];

        public Task<SalesOrderDeliveryReadAnswerV1> ReadOrderDeliveriesAsync(Guid orderId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SalesOrderDeliveryReadAnswerV1(Company, orderId, Lines));
    }

    private sealed class FakeApprovers(bool holds) : ILogisticsSalesOverDeliveryApproverPortV1
    {
        public Task<bool> MayApproveOverDeliveryAsync(Guid companyId, string actorId, string approverId,
            CancellationToken cancellationToken) => Task.FromResult(holds);
    }

    /// <summary>The Sales owner's over-delivery gate answer for the asked line unless a test plants another.</summary>
    private sealed class FakeOverDeliveryGate : ISalesOverDeliveryGatePortV1
    {
        public SalesOverDeliveryGateResultV1 Result { get; set; } = SalesOverDeliveryGateResultV1.Pass;
        public int? RequestNo { get; set; }
        public Guid? AnswerLineId { get; set; }
        public Exception? Fault { get; set; }
        public List<SalesOverDeliveryGateRequestV1> Requests { get; } = [];

        public Task<SalesOverDeliveryGateReadV1> EvaluateAsync(SalesOverDeliveryGateRequestV1 request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            if (Fault is { } fault) throw fault;
            return Task.FromResult(new SalesOverDeliveryGateReadV1(request.OrderId, AnswerLineId ?? request.LineId, Result, RequestNo,
                SalesOverDeliveryGateContractV1.Version));
        }
    }
}
