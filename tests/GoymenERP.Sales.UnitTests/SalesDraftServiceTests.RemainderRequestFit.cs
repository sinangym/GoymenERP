using System.Reflection;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// C5 + S16 + S29/S31 on the remainder change: a remainder request or approval never takes the line below
/// its recorded shipment requests (409 sales_revision_conflicts_requests, not recorded); a bound bağlantı share above the new
/// quantity no longer refuses (S31: the approval releases it, SalesDraftServiceTests.RemainderShareRelease). The synthetic 2.25 kg
/// line is 0.9 loaded and shipped. Off until composed.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    /// <summary>S29 recorded link: the synthetic line's one shipment request; the line's 0.9 shipped was shipped for it.</summary>
    private static readonly Guid FitRequest = Guid.Parse("f1f1f1f1-0000-4000-8000-0000000000f1");

    [Theory]
    [InlineData("Revise", "1.8", 2.0, 0.0, true)]
    [InlineData("Revise", "1.8", 0.0, 2.0, false)]
    [InlineData("Revise", "1.8", 1.8, 1.8, false)]
    [InlineData("Cancel", null, 0.95, 0.0, true)]
    [InlineData("Cancel", null, 0.9, 0.9, false)]
    public async Task A_remainder_request_never_takes_the_line_below_its_shipment_requests_and_a_bound_share_no_longer_refuses(string kind, string? quantity,
        double requested, double determined, bool refused)
    {
        var (world, order, line) = await RemainderFitWorldAsync();
        var service = world.Service().WithRevisionRequestFit(RequestsOf(order, line, (decimal)requested), DeterminationOf((decimal)determined));

        var request = new SalesDraftRemainderChangeRequest("5", line, kind, quantity, "SENTETIK kalan");
        if (refused)
        {
            var conflict = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
                service.RequestRemainderChangeAsync(order, request, Metadata("fit-" + kind + requested + determined)));
            Assert.Equal((409, SalesDraftService.RevisionConflictsRequestsCode), (conflict.Status, conflict.Code));
            Assert.Empty(world.Store.RemainderChanges);
        }
        else
        {
            var recorded = await service.RequestRemainderChangeAsync(order, request, Metadata("fit-" + kind + requested + determined));
            Assert.Equal("6", recorded.Detail.Draft.Version);
        }
    }

    [Fact]
    public async Task A_remainder_approval_measures_the_requests_recorded_after_the_request_again()
    {
        var (world, order, line) = await RemainderFitWorldAsync();
        var requests = new MutableRequests(order, line, 1.0m);
        var service = world.Service().WithRevisionRequestFit(requests.Store, DeterminationOf(0m));
        await service.RequestRemainderChangeAsync(order, new SalesDraftRemainderChangeRequest("5", line, "Revise", "1.8", "SENTETIK kalan"),
            Metadata("fit-approval-request"));

        requests.Requested = 2.0m;
        var conflict = await Assert.ThrowsAsync<SalesDraftServiceException>(() => service.ApproveRemainderChangeAsync(order, 1,
            new SalesDraftRemainderDecisionRequest("6", null), Metadata("fit-approval")));

        Assert.Equal((409, SalesDraftService.RevisionConflictsRequestsCode), (conflict.Status, conflict.Code));
    }

    [Fact]
    public async Task Without_the_composed_recheck_a_remainder_request_asks_no_request_or_share_store()
    {
        var (world, order, line) = await RemainderFitWorldAsync();

        var recorded = await world.Service().RequestRemainderChangeAsync(order,
            new SalesDraftRemainderChangeRequest("5", line, "Revise", "1.8", "SENTETIK kalan"), Metadata("fit-off"));

        Assert.Equal("6", recorded.Detail.Draft.Version);
    }

    [Fact]
    public async Task S29_a_shipment_not_linked_to_the_request_leaves_the_request_open_and_raises_the_remainder_floor()
    {
        var (world, order, line) = await RemainderFitWorldAsync();
        // The 0.9 shipped is independent: a 1.0 request stays fully open, the floor is 0.9 + 1.0 = 1.9 > 1.8.
        world.Loadings = new FakeLoadings(id => new SalesOrderLoadingReadAnswerV1(Company, id,
            [new(line, KgUnit, 1, 0.9m, 0.9m, 0.9m, 0.9m, null, [])]));
        var service = world.Service().WithRevisionRequestFit(RequestsOf(order, line, 1.0m), DeterminationOf(0m));

        var conflict = await Assert.ThrowsAsync<SalesDraftServiceException>(() => service.RequestRemainderChangeAsync(order,
            new SalesDraftRemainderChangeRequest("5", line, "Revise", "1.8", "SENTETIK kalan"), Metadata("fit-s29-independent")));

        Assert.Equal((409, SalesDraftService.RevisionConflictsRequestsCode), (conflict.Status, conflict.Code));
        Assert.Empty(world.Store.RemainderChanges);
    }

    [Fact]
    public async Task S29_a_loading_answer_whose_linked_parts_exceed_the_shipped_total_is_unreadable_and_nothing_changes()
    {
        var (world, order, line) = await RemainderFitWorldAsync();
        world.Loadings = new FakeLoadings(id => new SalesOrderLoadingReadAnswerV1(Company, id,
            [new(line, KgUnit, 1, 0.9m, 0.9m, 0.9m, 0.9m, null, [new SalesShipmentRequestShippedV1(FitRequest, 1.0m)])]));
        var service = world.Service().WithRevisionRequestFit(RequestsOf(order, line, 1.0m), DeterminationOf(0m));

        var unavailable = await Assert.ThrowsAsync<SalesDraftServiceException>(() => service.RequestRemainderChangeAsync(order,
            new SalesDraftRemainderChangeRequest("5", line, "Revise", "1.8", "SENTETIK kalan"), Metadata("fit-s29-malformed")));

        Assert.Equal(503, unavailable.Status);
        Assert.Empty(world.Store.RemainderChanges);
    }

    private static async Task<(World World, Guid Order, Guid Line)> RemainderFitWorldAsync()
    {
        var world = new World();
        var approved = await ApprovedTwoLineAsync(world);
        var line = approved.Lines[1].LineId;
        world.Loadings = new FitLoading(line);
        world.Allocations = new FakeAllocations(id => new SalesOrderAllocationReadAnswerV1(Company, id, []));
        return (world, approved.Draft.Id, line);
    }

    private static ISalesShipmentRequestStore RequestsOf(Guid order, Guid line, decimal requested) => new MutableRequests(order, line, requested).Store;

    private static ISalesContractCommitmentStore DeterminationOf(decimal determined)
    {
        var store = DispatchProxy.Create<ISalesContractCommitmentStore, AnswerProxy>();
        ((AnswerProxy)(object)store).Answer = method => method == nameof(ISalesContractCommitmentStore.FindLineDeterminationAsync)
            ? Task.FromResult<decimal?>(determined == 0m ? null : determined)
            : throw new InvalidOperationException("SENTETIK: only the determination is read");
        return store;
    }

    private sealed class MutableRequests
    {
        public MutableRequests(Guid order, Guid line, decimal requested)
        {
            Requested = requested;
            Store = DispatchProxy.Create<ISalesShipmentRequestStore, AnswerProxy>();
            ((AnswerProxy)(object)Store).Answer = method => method == nameof(ISalesShipmentRequestStore.FindShipmentRequestsAsync)
                ? Task.FromResult(Ledger(order, line, Requested))
                : throw new InvalidOperationException("SENTETIK: only the line's requests are read");
        }

        public decimal Requested { get; set; }

        public ISalesShipmentRequestStore Store { get; }

        private static SalesShipmentRequestLedger? Ledger(Guid order, Guid line, decimal requested)
        {
            if (requested == 0m)
            {
                return null;
            }

            var now = new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
            var ledger = SalesShipmentRequestLedger.Empty(Company, order, line, KgUnit, now);
            ledger.Request(0, FitRequest, new SalesShipmentRequestLine(Company, order, line, KgUnit, 2.25m, 3, true), requested,
                new DateOnly(2026, 12, 21), null, 0m, "synthetic-seller", now);
            return ledger;
        }
    }

    /// <summary>A SYNTHETIC store double answering only the read the remainder check makes.</summary>
    public class AnswerProxy : DispatchProxy
    {
        internal Func<string, object?> Answer { get; set; } = _ => throw new InvalidOperationException("SENTETIK");

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Answer(targetMethod!.Name);
    }

    private sealed class FitLoading(Guid line) : ISalesOrderLoadingReadPortV1
    {
        public Task<SalesOrderLoadingReadAnswerV1> ReadOrderLoadingAsync(Guid orderId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SalesOrderLoadingReadAnswerV1(Company, orderId, [new(line, KgUnit, 1, 0.9m, 0.9m, 0.9m, 0.9m, null,
                [new SalesShipmentRequestShippedV1(FitRequest, 0.9m)])]));
    }
}
