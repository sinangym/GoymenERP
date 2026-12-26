using System.Reflection;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;
using static GoymenERP.Sales.UnitTests.SalesContractCommitmentServiceTests;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// A5 (K3 review findings p2-a/p2-b, 20 Dec 2026): the shipment request service's K3 skeleton, service level, over SYNTHETIC in-memory
/// owners — the permission fence, the key's replay (one effect), the same key with another body, a stale version and the
/// above-line refusal (recorded terminal answers, replayed), another company's order (404), R6's determination cap (422, not
/// recorded), the shipped quantity a revision and a withdrawal need (no delivery owner → 503; A4: a shipment in another unit
/// without a verified conversion → 503 for the command, "not known" in the view). Example: 8 t requested, 5 t shipped → 3 t open;
/// the remainder withdrawn → the request stays at the shipped 5 t. The store's SQL behaviour is the real-SQL facts'.
/// </summary>
public sealed class SalesShipmentRequestServiceTests
{
    private static readonly Guid CompanyA = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid CompanyB = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Tonne = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid Kilogram = Guid.Parse("66666666-6666-4666-8666-666666666667");
    private static readonly DateOnly Wanted = new(2026, 12, 22);
    private static readonly DateTimeOffset T0 = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_request_is_recorded_once_and_the_same_key_replays_it()
    {
        var world = new World();
        var (order, line) = world.Order("30");

        var first = await world.Service().RequestAsync(order, line, new("0", "8", Wanted), Metadata("sr-request"));
        var again = await world.Service().RequestAsync(order, line, new("0", "8", Wanted), Metadata("sr-request"));

        Assert.Equal(("8", "1"), (first.Line.RequestedQuantity, first.Line.Version));
        Assert.True(again.IsReplay);
        Assert.Equal(first.OriginalCorrelationId, again.OriginalCorrelationId);
        Assert.Equal(1, world.Requests.Writes);
        Assert.Single(world.Requests.Ledger(line).Revisions);
    }

    [Fact]
    public async Task Requested_8_t_with_5_t_shipped_is_3_t_open_and_the_withdrawn_remainder_keeps_the_shipped_5_t()
    {
        var world = new World();
        var (order, line) = world.Order("30");
        var requested = await world.Service().RequestAsync(order, line, new("0", "8", Wanted), Metadata("sr-request"));
        var requestId = Assert.Single(requested.Line.Requests).RequestId;
        world.Deliveries.Shipped(order, line, Tonne, 5m, requestId);

        var view = Assert.Single((await world.Service().GetOrderRequestsAsync(order)).Lines);
        var withdrawn = await world.Service().WithdrawRemainderAsync(order, line, requestId, new("1", "SENTETIK geri çekme"),
            Metadata("sr-withdraw"));

        Assert.Equal(("8", "3", true), (view.RequestedQuantity, view.OpenRequestedQuantity, view.ShippedKnown));
        Assert.Equal(("5", "0"), (withdrawn.Line.RequestedQuantity, withdrawn.Line.OpenRequestedQuantity));
    }

    [Fact]
    public async Task AG_049_an_order_line_whose_shipped_total_cannot_be_read_answers_unknown_buckets_never_0()
    {
        var world = new World();
        var (order, line) = world.Order("30");
        await world.Service().RequestAsync(order, line, new("0", "8", Wanted), Metadata("ag049-unknown"));

        world.WithoutDeliveries = true;
        var unknown = Assert.Single((await world.Service().GetOrderRequestsAsync(order)).QuantityBuckets!);
        Assert.Equal(new SalesQuantityBucketsV1("0", null, null, null, null, null, null, null), unknown.Buckets);

        // The same line with the owner answering: the 8 are open and nothing is shipped.
        world.WithoutDeliveries = false;
        var known = Assert.Single((await world.Service().GetOrderRequestsAsync(order)).QuantityBuckets!);
        Assert.Equal(new SalesQuantityBucketsV1("0", "22", "8", "0", "0", "0", "0", "30"), known.Buckets);
    }

    [Fact]
    public async Task S29_the_legacy_note_flag_is_set_only_while_a_shipment_recorded_before_the_link_exists()
    {
        var world = new World();
        var (order, line) = world.Order("30");
        var requested = await world.Service().RequestAsync(order, line, new("0", "10", Wanted), Metadata("sr-legacy"));
        var requestId = Assert.Single(requested.Line.Requests).RequestId;

        // An explicitly independent 3 t (no link, not unmarked) leaves the flag false and serves no request.
        world.Deliveries.Shipped(order, line, Tonne, 3m);
        var independent = Assert.Single((await world.Service().GetOrderRequestsAsync(order)).Lines);
        Assert.Equal(("10", false), (independent.OpenRequestedQuantity, independent.HasUnlinkedLegacyShipment));

        // Half-migrated line: 5 t shipped before the link + 4 t for the request. Only the linked 4 t serve it; the note shows.
        world.Deliveries.ShippedBeforeTheLink(order, line, Tonne, 5m);
        world.Deliveries.Shipped(order, line, Tonne, 4m, requestId);
        var mixed = Assert.Single((await world.Service().GetOrderRequestsAsync(order)).Lines);
        var request = Assert.Single(mixed.Requests);
        Assert.Equal(("4", "6", "6", true), (request.ShippedQuantity, request.OpenQuantity, mixed.OpenRequestedQuantity,
            mixed.HasUnlinkedLegacyShipment));
    }

    [Fact]
    public async Task R6_a_request_above_the_bound_share_is_refused_and_not_recorded()
    {
        var world = new World { Determination = 20m };
        var (order, line) = world.Order("30");

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().RequestAsync(order, line, new("0", "22", Wanted), Metadata("sr-above-share")));
        var within = await world.Service().RequestAsync(order, line, new("0", "20", Wanted), Metadata("sr-above-share"));

        Assert.Equal((422, SalesRuleCodes.ShipmentRequestAboveDetermination), (refused.Status, refused.Code));
        Assert.Equal("20", within.Line.RequestedQuantity);
        Assert.Equal(0, world.Requests.Refusals);
    }

    [Fact]
    public async Task A_request_above_the_line_and_a_stale_version_are_the_keys_recorded_answers_and_replay()
    {
        var world = new World();
        var (order, line) = world.Order("30");

        var above = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().RequestAsync(order, line, new("0", "31", Wanted), Metadata("sr-above-line")));
        var aboveAgain = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().RequestAsync(order, line, new("0", "31", Wanted), Metadata("sr-above-line")));
        var stale = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().RequestAsync(order, line, new("4", "5", Wanted), Metadata("sr-stale")));
        var staleAgain = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().RequestAsync(order, line, new("4", "5", Wanted), Metadata("sr-stale")));

        Assert.Equal((422, SalesShipmentRequestProblemCodesV1.ExceedsLine, false), (above.Status, above.Code, above.IsReplay));
        Assert.Equal((422, above.Code, true), (aboveAgain.Status, aboveAgain.Code, aboveAgain.IsReplay));
        Assert.Equal((409, SalesDraftProblemCodesV1.VersionConflict, false), (stale.Status, stale.Code, stale.IsReplay));
        Assert.True(staleAgain.IsReplay);
        Assert.Equal(2, world.Requests.Refusals);
        Assert.Equal(0, world.Requests.Writes);
    }

    [Fact]
    public async Task The_same_key_with_another_body_is_refused_and_the_first_request_stands()
    {
        var world = new World();
        var (order, line) = world.Order("30");
        await world.Service().RequestAsync(order, line, new("0", "8", Wanted), Metadata("sr-same-key"));

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().RequestAsync(order, line, new("0", "9", Wanted), Metadata("sr-same-key")));

        Assert.Equal((409, SalesDraftProblemCodesV1.SameKeyPayloadMismatch), (refused.Status, refused.Code));
        Assert.Equal(8m, world.Requests.Ledger(line).RequestedQuantity);
    }

    [Theory]
    [InlineData("unauthenticated", 401)]
    [InlineData("no-company", 403)]
    [InlineData("foreign-company", 403)]
    [InlineData("denied", 403)]
    public async Task The_permission_fence_refuses_before_anything_is_written(string fault, int status)
    {
        var world = new World();
        var (order, line) = world.Order("30");
        world.Fault(fault);

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().RequestAsync(order, line, new("0", "8", Wanted), Metadata("sr-fence-" + fault)));

        Assert.Equal(status, refused.Status);
        Assert.Equal(0, world.Requests.Writes);
    }

    [Fact]
    public async Task Another_companys_order_is_not_found_and_nothing_is_written()
    {
        var world = new World();
        var (order, line) = world.Order("30");
        world.Company.Set(CompanyB);
        world.User.Companies.Add(CompanyB);

        var request = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().RequestAsync(order, line, new("0", "8", Wanted), Metadata("sr-foreign")));
        var read = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().GetOrderRequestsAsync(order));

        Assert.Equal((404, 404), (request.Status, read.Status));
        Assert.Equal(0, world.Requests.Writes);
    }

    [Fact]
    public async Task S29e_a_request_records_the_lines_shipped_quantity_and_without_a_readable_one_is_503()
    {
        var world = new World();
        var (order, line) = world.Order("30");
        world.Deliveries.Shipped(order, line, Tonne, 8m);

        var recorded = await world.Service().RequestAsync(order, line, new("0", "10", Wanted), Metadata("sr-e-request"));
        Assert.Equal(8m, Assert.Single(world.Requests.Ledger(line).Revisions).ShippedBefore);
        Assert.Equal("10", recorded.Line.OpenRequestedQuantity);

        var (other, otherLine) = world.Order("30");
        world.Deliveries.Shipped(other, otherLine, Kilogram, 2000m);
        var unknownUnit = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().RequestAsync(other, otherLine, new("0", "5", Wanted), Metadata("sr-e-unit")));
        world.WithoutDeliveries = true;
        var noOwner = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().RequestAsync(other, otherLine, new("0", "5", Wanted), Metadata("sr-e-owner")));

        Assert.Equal((503, 503), (unknownUnit.Status, noOwner.Status));
        Assert.Equal(1, world.Requests.Writes);
    }

    [Fact]
    public async Task A6_a_blank_reason_is_422_validation_failed_on_reason_never_a_raw_rule_code()
    {
        var world = new World();
        var (order, line) = world.Order("30");
        var requested = await world.Service().RequestAsync(order, line, new("0", "8", Wanted), Metadata("sr-a6-request"));

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().WithdrawRemainderAsync(order, line,
            Assert.Single(requested.Line.Requests).RequestId, new("1", "   "), Metadata("sr-a6-reason")));

        Assert.Equal((422, "validation_failed"), (refused.Status, refused.Code));
        Assert.Equal(("reason", SalesRuleCodes.ContractReasonRequired), (Assert.Single(refused.Errors!).Field, refused.Errors![0].Code));
    }

    [Fact]
    public async Task S29e_a_shipment_recorded_between_the_requests_read_and_its_save_refuses_it_as_concurrent()
    {
        var world = new World();
        var (order, line) = world.Order("30");
        world.Deliveries.Shipped(order, line, Tonne, 8m);
        world.Requests.BeforeFence = () => world.Deliveries.Shipped(order, line, Tonne, 2m);

        var raced = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().RequestAsync(order, line, new("0", "10", Wanted), Metadata("sr-e-race")));

        Assert.Equal((409, SalesDraftProblemCodesV1.ConcurrentChange), (raced.Status, raced.Code));
        Assert.Equal(0, world.Requests.Writes);
    }

    [Fact]
    public async Task A_revision_without_the_delivery_owner_is_503_and_nothing_changes()
    {
        var world = new World();
        var (order, line) = world.Order("30");
        var requested = await world.Service().RequestAsync(order, line, new("0", "8", Wanted), Metadata("sr-request"));
        world.WithoutDeliveries = true;

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ReviseAsync(order, line,
            Assert.Single(requested.Line.Requests).RequestId, new("1", "6", Wanted), Metadata("sr-no-owner")));

        Assert.Equal(503, refused.Status);
        Assert.Equal(8m, world.Requests.Ledger(line).RequestedQuantity);
    }

    [Fact]
    public async Task A4_a_shipment_in_another_unit_without_a_verified_conversion_holds_the_revision_and_is_not_known_in_the_view()
    {
        var world = new World();
        var (order, line) = world.Order("30");
        var requested = await world.Service().RequestAsync(order, line, new("0", "8", Wanted), Metadata("sr-request"));
        world.Deliveries.Shipped(order, line, Kilogram, 5000m);

        var held = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ReviseAsync(order, line,
            Assert.Single(requested.Line.Requests).RequestId, new("1", "6", Wanted), Metadata("sr-unit")));
        var view = Assert.Single((await world.Service().GetOrderRequestsAsync(order)).Lines);

        Assert.Equal(503, held.Status);
        Assert.False(view.ShippedKnown);
        Assert.Equal(8m, world.Requests.Ledger(line).RequestedQuantity);
    }

    private static SalesCommandMetadata Metadata(string key) => new(key, "SENTETIK-sr-correlation-" + key, null, T0);

    private sealed class World
    {
        public FakeCompany Company { get; } = new();

        public FakeUser User { get; } = new();

        public FakeAuthority Authority { get; } = new();

        public MemoryOrders Orders { get; }

        public MemoryRequestStore Requests { get; }

        public FakeDeliveries Deliveries { get; }

        public decimal? Determination { get; init; }

        public bool WithoutDeliveries { get; set; }

        public World()
        {
            Company.Set(CompanyA);
            User.Companies.Add(CompanyA);
            Orders = new MemoryOrders(Company);
            Requests = new MemoryRequestStore(Company);
            Deliveries = new FakeDeliveries(Company);
        }

        public (Guid Order, Guid Line) Order(string quantity)
        {
            var draft = Orders.Approved(Guid.NewGuid(), Guid.NewGuid(), quantity);
            return (draft.Id, Assert.Single(draft.Lines).Id);
        }

        public void Fault(string fault)
        {
            switch (fault)
            {
                case "unauthenticated": User.Authenticated = false; break;
                case "no-company": Company.Set(Guid.Empty); break;
                case "foreign-company": User.Companies.Clear(); User.Companies.Add(CompanyB); break;
                case "denied": Authority.Granted = false; break;
            }
        }

        public SalesShipmentRequestService Service()
        {
            var correlation = new CorrelationContext();
            correlation.Set("SENTETIK-sr-service", null, "Web", null, null);
            ISalesContractCommitmentStore? determinations = null;
            if (Determination is { } determined)
            {
                determinations = DispatchProxy.Create<ISalesContractCommitmentStore, Answer>();
                ((Answer)(object)determinations).Respond = (name, _) => name == nameof(ISalesContractCommitmentStore.FindLineDeterminationAsync)
                    ? Task.FromResult<decimal?>(determined)
                    : throw new InvalidOperationException("SENTETIK: only the determination is read");
            }

            return new SalesShipmentRequestService(Company, User, Authority, correlation, Requests, Orders.Store,
                WithoutDeliveries ? null : Deliveries, determinations);
        }
    }

    /// <summary>A SYNTHETIC in-memory request store with the attempt rules (replay, same key other body, recorded refusals).</summary>
    private sealed class MemoryRequestStore(FakeCompany company) : ISalesShipmentRequestStore
    {
        private readonly Dictionary<Guid, SalesShipmentRequestLedger> ledgers = [];
        private readonly Dictionary<(string Command, string Key), (string Actor, string Hash, Guid Line, SalesDraftTerminalRefusal? Refusal,
            string Correlation)> attempts = [];

        public int Writes { get; private set; }

        public int Refusals { get; private set; }

        /// <summary>Runs inside the save, after the shipped fence (a shipment recorded meanwhile is simulated BEFORE it).</summary>
        public Action? BeforeFence { get; set; }

        public Action? BeforeWrite { get; set; }

        public SalesShipmentRequestLedger Ledger(Guid line) => Copy(ledgers[line]);

        public Task<SalesShipmentRequestReplay?> FindShipmentRequestReplayAsync(SalesDraftWriteEnvelope envelope, string requestHash,
            string commandName, CancellationToken cancellationToken = default)
        {
            if (!attempts.TryGetValue((commandName, envelope.IdempotencyKey), out var attempt))
            {
                return Task.FromResult<SalesShipmentRequestReplay?>(null);
            }

            Same(attempt.Actor, attempt.Hash, envelope, requestHash);
            return Task.FromResult<SalesShipmentRequestReplay?>(new(attempt.Refusal is null ? Copy(ledgers[attempt.Line]) : null,
                attempt.Refusal, attempt.Correlation));
        }

        public Task<SalesShipmentRequestStoreResult> ChangeShipmentRequestsAsync(SalesDraftWriteEnvelope envelope, string requestHash,
            string commandName, Guid orderId, Guid orderLineId, Guid unitId, Action<SalesShipmentRequestLedger, DateTimeOffset> mutate,
            SalesDraftStateAudit audit, SalesOrderVersionFence orderFence, CancellationToken cancellationToken = default,
            SalesDeterminationFence? determinationFence = null, SalesShippedFence? shippedFence = null)
        {
            BeforeFence?.Invoke();
            if (shippedFence is not null && shippedFence.ReadAgainAsync(cancellationToken).GetAwaiter().GetResult() != shippedFence.Expected)
            {
                throw new SalesDraftStoreException(SalesDraftStoreCodes.ConcurrentChange, "SENTETIK: shipped moved");
            }

            BeforeWrite?.Invoke();
            var ledger = ledgers.TryGetValue(orderLineId, out var stored)
                ? Copy(stored)
                : SalesShipmentRequestLedger.Empty(company.CompanyId, orderId, orderLineId, unitId, T0);
            var before = ledger.Version;
            mutate(ledger, T0);
            if (ledger.Version != before + 1)
            {
                throw new InvalidOperationException("SENTETIK: one version step");
            }

            ledgers[orderLineId] = ledger;
            attempts[(commandName, envelope.IdempotencyKey)] = (envelope.ActorId, requestHash, orderLineId, null, envelope.CorrelationId);
            Writes++;
            return Task.FromResult(new SalesShipmentRequestStoreResult(Copy(ledger), SalesDraftWriteOutcome.Recorded, envelope.CorrelationId));
        }

        public Task RecordShipmentRequestRefusalAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
            Guid orderLineId, SalesDraftTerminalRefusal refusal, CancellationToken cancellationToken = default)
        {
            attempts[(commandName, envelope.IdempotencyKey)] = (envelope.ActorId, requestHash, orderLineId, refusal, envelope.CorrelationId);
            Refusals++;
            return Task.CompletedTask;
        }

        public Task<SalesShipmentRequestLedger?> FindShipmentRequestsAsync(Guid orderLineId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ledgers.TryGetValue(orderLineId, out var ledger) && ledger.CompanyId == company.CompanyId ? Copy(ledger) : null);

        public Task<IReadOnlyList<SalesShipmentRequestLedger>> ListOrderShipmentRequestsAsync(Guid orderId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SalesShipmentRequestLedger>>(
                [.. ledgers.Values.Where(ledger => ledger.OrderId == orderId && ledger.CompanyId == company.CompanyId).Select(Copy)]);

        private static void Same(string actor, string hash, SalesDraftWriteEnvelope envelope, string requestHash)
        {
            if (actor != envelope.ActorId || hash != requestHash)
            {
                throw new SalesDraftStoreException(SalesDraftStoreCodes.SameKeyPayloadMismatch, "SENTETIK: same key, other body");
            }
        }

        private static SalesShipmentRequestLedger Copy(SalesShipmentRequestLedger ledger) =>
            SalesShipmentRequestLedger.Restore(ledger.CompanyId, ledger.OrderId, ledger.OrderLineId, ledger.UnitId, ledger.RequestedQuantity,
                ledger.CreatedAtUtc, ledger.Version, ledger.UpdatedAtUtc, ledger.Revisions);
    }
}
