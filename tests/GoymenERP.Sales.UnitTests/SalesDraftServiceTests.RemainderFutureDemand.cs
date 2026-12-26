using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// S15 (kural; AG-058-41, SAT-D314/D315, KLN-D28 (4)) — an approved remainder change releases, in the decision's own
/// transaction, the future-supply allocation the line no longer needs: the owner is asked with the line's new open demand
/// (new quantity − shipped). The business example 100 kg / 40 shipped / 60 future is scaled onto the synthetic 2.25 kg line
/// (0.9 shipped and loaded): reduced to 1.8 → open 0.9 (20 % of the line released by Inventory), the remainder cancelled →
/// open 0 (every future allocation released). An increase asks no owner; an allocation never refuses the request; the owner's
/// terminal refusal (PhysicalReleaseUnavailable) is the key's recorded answer; an owner that cannot answer leaves the approval
/// undone (503). The fake store's rollback is SYNTHETIC; the same-transaction and savepoint behaviour is real-SQL evidence.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    private const decimal RemainderShipped = 0.9m;

    [Theory]
    [InlineData("Revise", "1.8", "0.9")]
    [InlineData("Cancel", null, "0")]
    public async Task An_approved_remainder_reduction_releases_the_future_demand_the_line_no_longer_needs(string kind, string? quantity,
        string open)
    {
        var (world, order, line) = await RemainderReductionWorldAsync();
        var participant = Assert.IsType<FakeFutureDemandReduction>(world.FutureDemandReduction);
        await world.Service().RequestRemainderChangeAsync(order, new SalesDraftRemainderChangeRequest("5", line, kind, quantity, "SENTETIK kalan"),
            Metadata("s15-request"));

        var approved = await world.Service().ApproveRemainderChangeAsync(order, 1, new SalesDraftRemainderDecisionRequest("6", null),
            Metadata("s15-approve"));

        var request = Assert.Single(participant.Requests);
        var demand = Assert.Single(request.Lines);
        Assert.Equal((order, line, KgUnit), (request.OrderId, demand.OrderLineId, demand.DemandUnitId));
        Assert.Equal(decimal.Parse(open, System.Globalization.CultureInfo.InvariantCulture),
            decimal.Parse(demand.NewOpenQuantityText, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(SalesOrderFutureDemandReductionTextsV1.RemainderChangeApproved, request.ReasonText);
        Assert.Equal((SalesPermissionManifestV1.OrdersApprove, "s15-approve"),
            (request.Envelope.PermissionCode, request.Envelope.IdempotencyKey));
        Assert.Equal(1, world.Store.RemainderReleaseTransactions);
        Assert.Equal("7", approved.Detail.Draft.Version);

        // The same key replays the decision: no second release.
        var replay = await world.Service().ApproveRemainderChangeAsync(order, 1, new SalesDraftRemainderDecisionRequest("6", null),
            Metadata("s15-approve"));
        Assert.True(replay.IsReplay);
        Assert.Single(participant.Requests);
    }

    [Fact]
    public async Task An_approved_remainder_increase_asks_no_owner()
    {
        var (world, order, line) = await RemainderReductionWorldAsync();
        var participant = Assert.IsType<FakeFutureDemandReduction>(world.FutureDemandReduction);
        await world.Service().RequestRemainderChangeAsync(order, new SalesDraftRemainderChangeRequest("5", line, "Revise", "3", "SENTETIK artış"),
            Metadata("s15-increase-request"));

        await world.Service().ApproveRemainderChangeAsync(order, 1, new SalesDraftRemainderDecisionRequest("6", null), Metadata("s15-increase"));

        Assert.Empty(participant.Requests);
    }

    [Fact]
    public async Task An_active_allocation_no_longer_refuses_the_request()
    {
        var (world, order, line) = await RemainderReductionWorldAsync();
        world.Allocations = new FakeAllocations(id => new SalesOrderAllocationReadAnswerV1(Company, id, [new(line, 1, 0.5m)]));

        var requested = await world.Service().RequestRemainderChangeAsync(order,
            new SalesDraftRemainderChangeRequest("5", line, "Cancel", null, "SENTETIK kalan"), Metadata("s15-allocated-request"));

        Assert.Equal("6", requested.Detail.Draft.Version);
    }

    [Fact]
    public async Task The_owners_terminal_refusal_is_the_keys_recorded_answer_and_the_approval_is_not_completed()
    {
        var (world, order, line) = await RemainderReductionWorldAsync();
        var participant = Assert.IsType<FakeFutureDemandReduction>(world.FutureDemandReduction);
        await world.Service().RequestRemainderChangeAsync(order, new SalesDraftRemainderChangeRequest("5", line, "Cancel", null, "SENTETIK kalan"),
            Metadata("s15-physical-request"));
        participant.Failure = new SalesFutureAllocationReleaseException(409, "inventory_physical_release_unavailable", terminal: true);

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ApproveRemainderChangeAsync(order, 1,
            new SalesDraftRemainderDecisionRequest("6", null), Metadata("s15-physical")));

        Assert.Equal((409, "inventory_physical_release_unavailable"), (refused.Status, refused.Code));
        Assert.Equal("futureSupplyAllocations", Assert.Single(refused.Errors!).Field);
        // The key's recorded answer: the same key gets the same refusal without asking the owner again.
        var again = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ApproveRemainderChangeAsync(order, 1,
            new SalesDraftRemainderDecisionRequest("6", null), Metadata("s15-physical")));
        Assert.Equal(refused.Code, again.Code);
        Assert.Single(participant.Requests);
    }

    [Fact]
    public async Task An_owner_that_cannot_answer_or_is_not_composed_leaves_the_approval_undone_and_unrecorded()
    {
        var (world, order, line) = await RemainderReductionWorldAsync();
        var participant = Assert.IsType<FakeFutureDemandReduction>(world.FutureDemandReduction);
        await world.Service().RequestRemainderChangeAsync(order, new SalesDraftRemainderChangeRequest("5", line, "Revise", "1.8", "SENTETIK kalan"),
            Metadata("s15-unavailable-request"));
        participant.Failure = new SalesFutureAllocationReleaseException(503, "service_unavailable", terminal: false);

        var unavailable = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ApproveRemainderChangeAsync(order, 1,
            new SalesDraftRemainderDecisionRequest("6", null), Metadata("s15-unavailable")));
        Assert.Equal(503, unavailable.Status);

        var (uncomposed, uncomposedOrder, uncomposedLine) = await RemainderReductionWorldAsync();
        uncomposed.FutureDemandReduction = null;
        await uncomposed.Service().RequestRemainderChangeAsync(uncomposedOrder,
            new SalesDraftRemainderChangeRequest("5", uncomposedLine, "Revise", "1.8", "SENTETIK kalan"), Metadata("s15-uncomposed-request"));
        var notComposed = await Assert.ThrowsAsync<SalesDraftServiceException>(() => uncomposed.Service().ApproveRemainderChangeAsync(
            uncomposedOrder, 1, new SalesDraftRemainderDecisionRequest("6", null), Metadata("s15-uncomposed")));
        Assert.Equal((503, SalesDraftProblemCodesV1.RevisionImpactUnavailable), (notComposed.Status, notComposed.Code));
    }

    /// <summary>An approved two-line order whose 2.25 kg second line is partly shipped (0.9 loaded and shipped), version 5.</summary>
    private static async Task<(World World, Guid Order, Guid Line)> RemainderReductionWorldAsync()
    {
        var world = new World();
        var approved = await ApprovedTwoLineAsync(world);
        // The production approve name: the host participant admits only the approval and customer-acceptance names.
        world.Bindings = world.Bindings with { ApprovePermission = SalesPermissionManifestV1.OrdersApprove };
        var line = approved.Lines[1].LineId;
        world.Loadings = new FixedRemainderLoading(line);
        world.Allocations = new FakeAllocations(id => new SalesOrderAllocationReadAnswerV1(Company, id, []));
        return (world, approved.Draft.Id, line);
    }

    private sealed class FixedRemainderLoading(Guid line) : ISalesOrderLoadingReadPortV1
    {
        public Task<SalesOrderLoadingReadAnswerV1> ReadOrderLoadingAsync(Guid orderId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SalesOrderLoadingReadAnswerV1(Company, orderId,
                [new(line, KgUnit, 1, RemainderShipped, RemainderShipped, RemainderShipped, RemainderShipped, null,
                    [new SalesShipmentRequestShippedV1(FitRequest, RemainderShipped)])]));
    }
}
