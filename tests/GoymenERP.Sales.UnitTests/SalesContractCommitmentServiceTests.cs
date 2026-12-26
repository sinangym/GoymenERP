using System.Reflection;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.SalesContracts;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// A5 (K3 review findings p2-a/p2-b/p1-a, 20 Dec 2026): the bağlantı service's K3 skeleton, service level, over SYNTHETIC in-memory
/// owners — the permission fence (401, 403, the unregistered increase-approval name 503), the key's replay (a single effect), the
/// same key with another body (409), a stale version (the recorded terminal 409 and its replay), another company's contract (404),
/// the S16/S29 floor read (no delivery owner → 503; a shipment in another unit without a verified conversion → 503, A4) and the
/// AG-110 figures. proje kuralı examples: 100 t bağlantı with 20 t determined → 80 t undetermined; 20 → 22 t moves only +2;
/// 8 t requested with 5 t shipped → 3 t open. The store's SQL behaviour (one save, line lock, constraints) is the real-SQL facts'.
/// </summary>
public sealed class SalesContractCommitmentServiceTests
{
    private static readonly Guid CompanyA = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid CompanyB = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Tonne = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid Kilogram = Guid.Parse("66666666-6666-4666-8666-666666666667");
    private static readonly Guid Currency = Guid.Parse("5a1e0f24-7c3b-4d8e-9fa0-1b2c3d4e5f11");
    private static readonly Guid MoneyProfile = Guid.Parse("5a1e0f24-7c3b-4d8e-9fa0-1b2c3d4e5f12");
    private static readonly Guid UnitProfile = Guid.Parse("5a1e0f24-7c3b-4d8e-9fa0-1b2c3d4e5f13");
    private static readonly Guid Product = Guid.Parse("5a1e0f24-7c3b-4d8e-9fa0-1b2c3d4e5f14");
    private static readonly DateOnly Day = new(2026, 12, 20);
    private static readonly DateOnly From = new(2026, 9, 1);
    private static readonly DateTimeOffset T0 = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
    private const string Seller = "SENTETIK-a5-seller";
    private const string Preparer = "SENTETIK-a5-preparer";
    private const string Approver = "SENTETIK-a5-approver";

    [Fact]
    public async Task A_100_t_baglanti_with_20_t_determined_shows_80_t_undetermined_and_the_same_key_binds_once()
    {
        var world = new World();
        var (contractId, order, line) = await world.ContractWithOrderAsync("30");

        var bound = await world.Service().BindAllocationAsync(contractId, new("1", order, line, "20"), Metadata("a5-bind"));
        var again = await world.Service().BindAllocationAsync(contractId, new("1", order, line, "20"), Metadata("a5-bind"));

        Assert.Equal(("100", "20", "80"), (bound.Commitment.CommittedQuantity, bound.Commitment.AllocatedQuantity,
            bound.Commitment.ProductUndeterminedQuantity));
        Assert.False(bound.IsReplay);
        Assert.True(again.IsReplay);
        Assert.Equal(bound.OriginalCorrelationId, again.OriginalCorrelationId);
        Assert.Single(world.Commitments.Stored(contractId).Revisions);
        Assert.Equal(1, world.Commitments.Writes);
    }

    [Fact]
    public async Task A_revision_from_20_to_22_t_moves_the_baglanti_by_plus_2_only()
    {
        var world = new World();
        var (contractId, order, line) = await world.ContractWithOrderAsync("30");
        var bound = await world.Service().BindAllocationAsync(contractId, new("1", order, line, "20"), Metadata("a5-bind"));
        var allocation = Assert.Single(bound.Commitment.Allocations).AllocationId;
        world.Deliveries.Shipped(order, line, Tonne, 0m);

        var revised = await world.Service().ReviseAllocationAsync(contractId, allocation, new("2", "22"), Metadata("a5-revise"));

        var last = Assert.Single(revised.Commitment.Allocations).Revisions[^1];
        Assert.Equal(("22", "2"), (last.Quantity, last.Delta));
        Assert.Equal(("22", "78"), (revised.Commitment.AllocatedQuantity, revised.Commitment.ProductUndeterminedQuantity));
    }

    [Fact]
    public async Task Requested_8_t_with_5_t_shipped_shows_3_t_open_beside_the_shipped_figures()
    {
        var world = new World();
        var (contractId, order, line) = await world.ContractWithOrderAsync("30");
        await world.Service().BindAllocationAsync(contractId, new("1", order, line, "20"), Metadata("a5-bind"));
        var request = world.Requests.Requested(world.Orders.Draft(order), line, 8m);
        world.Deliveries.Shipped(order, line, Tonne, 5m, request);

        var view = await world.Service().GetCommitmentAsync(contractId);

        Assert.Equal(("5", "15", "95", "3"), (view.ShippedQuantity, view.DeterminedNotShippedQuantity, view.NotShippedQuantity,
            view.OpenShipmentRequestQuantity));
    }

    [Fact]
    public async Task AG_049_a_share_of_20_with_23_shipped_answers_the_real_23_and_3_over_shipped_not_the_capped_20()
    {
        var world = new World();
        var (contractId, order, line) = await world.ContractWithOrderAsync("30");
        await world.Service().BindAllocationAsync(contractId, new("1", order, line, "20"), Metadata("ag049-bind"));
        world.Deliveries.Shipped(order, line, Tonne, 23m);

        var view = await world.Service().GetCommitmentAsync(contractId);

        Assert.Equal("20", view.ShippedQuantity); // the AG-110 figure stays capped at the share
        Assert.Equal(new SalesQuantityBucketsV1("80", "0", "0", "20", "3", "0", "23", "80"), view.QuantityBuckets);
    }

    [Theory]
    [InlineData("unauthenticated", 401, "unauthenticated")]
    [InlineData("no-company", 403, "forbidden")]
    [InlineData("foreign-company", 403, "forbidden")]
    [InlineData("denied", 403, "forbidden")]
    public async Task The_permission_fence_refuses_before_anything_is_read_or_written(string fault, int status, string code)
    {
        var world = new World();
        var (contractId, order, line) = await world.ContractWithOrderAsync("30");
        world.Fault(fault);

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().BindAllocationAsync(contractId, new("1", order, line, "20"), Metadata("a5-fence-" + fault)));

        Assert.Equal((status, code), (refused.Status, refused.Code));
        Assert.Equal(0, world.Commitments.Writes);
    }

    [Fact]
    public async Task Authority_lost_between_the_reads_and_the_write_refuses_and_writes_nothing()
    {
        var world = new World();
        var (contractId, order, line) = await world.ContractWithOrderAsync("30");
        world.Authority.DenyAfter = 1;

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().BindAllocationAsync(contractId, new("1", order, line, "20"), Metadata("a5-lost")));

        Assert.Equal(403, refused.Status);
        Assert.Equal(0, world.Commitments.Writes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_increase_is_decided_only_with_its_own_permission_and_without_it_403_writes_nothing(bool approve)
    {
        var world = new World();
        var (contractId, _, _) = await world.ContractWithOrderAsync("30");
        world.Authority.Denied.Add(ErpPermissions.SalesContractsCommitmentIncreaseApprove);

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => approve
            ? world.Service().ApproveIncreaseAsync(contractId, Guid.NewGuid(), new SalesDraftStateCommandRequest("2"), Metadata("a5-increase"))
            : world.Service().RejectIncreaseAsync(contractId, Guid.NewGuid(), new SalesDraftStateCommandRequest("2"), Metadata("a5-increase")));

        Assert.Equal((403, "forbidden"), (refused.Status, refused.Code));
        Assert.Equal((0, 0), (world.Commitments.Writes, world.Commitments.Refusals));
    }

    [Fact]
    public async Task The_registered_increase_decision_name_without_a_grant_is_403_and_writes_nothing()
    {
        var world = new World();
        var (contractId, _, _) = await world.ContractWithOrderAsync("30");
        world.Authority.Denied.Add(SalesContractCommitmentApiV1.IncreaseApprovePermission);

        var approve = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ApproveIncreaseAsync(contractId,
            Guid.NewGuid(), new SalesDraftStateCommandRequest("2"), Metadata("a5-increase")));
        var reject = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().RejectIncreaseAsync(contractId,
            Guid.NewGuid(), new SalesDraftStateCommandRequest("2", "SENTETIK"), Metadata("a5-increase-reject")));

        Assert.True(ErpPermissions.IsKnown(SalesContractCommitmentApiV1.IncreaseApprovePermission));
        Assert.Equal("sales.contracts.commitment.increase.approve", SalesContractCommitmentApiV1.IncreaseApprovePermission);
        // P3-1: the name is company-wide only (never a narrowed grant) and not Critical (no user decision makes it so).
        Assert.Contains(SalesContractCommitmentApiV1.IncreaseApprovePermission, ErpPermissions.All);
        Assert.Contains(SalesContractCommitmentApiV1.IncreaseApprovePermission, ErpPermissions.CompanyWideOnly);
        Assert.DoesNotContain(SalesContractCommitmentApiV1.IncreaseApprovePermission, ErpPermissions.Critical);
        Assert.Equal((403, 403), (approve.Status, reject.Status));
        Assert.Equal(0, world.Commitments.Writes);
    }

    [Fact]
    public async Task The_same_key_with_another_body_is_refused_and_the_first_effect_stands()
    {
        var world = new World();
        var (contractId, order, line) = await world.ContractWithOrderAsync("30");
        await world.Service().BindAllocationAsync(contractId, new("1", order, line, "20"), Metadata("a5-same-key"));

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().BindAllocationAsync(contractId, new("1", order, line, "21"), Metadata("a5-same-key")));

        Assert.Equal((409, SalesDraftProblemCodesV1.SameKeyPayloadMismatch), (refused.Status, refused.Code));
        Assert.Equal(20m, world.Commitments.Stored(contractId).AllocatedQuantity);
    }

    [Fact]
    public async Task A_stale_version_is_the_keys_recorded_terminal_409_and_the_retry_replays_it()
    {
        var world = new World();
        var (contractId, order, line) = await world.ContractWithOrderAsync("30");

        var stale = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().BindAllocationAsync(contractId, new("7", order, line, "20"), Metadata("a5-stale")));
        var replayed = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().BindAllocationAsync(contractId, new("7", order, line, "20"), Metadata("a5-stale")));

        Assert.Equal((409, SalesDraftProblemCodesV1.VersionConflict, false), (stale.Status, stale.Code, stale.IsReplay));
        Assert.Equal((409, SalesDraftProblemCodesV1.VersionConflict, true), (replayed.Status, replayed.Code, replayed.IsReplay));
        Assert.Equal(1, world.Commitments.Refusals);
        Assert.Equal(0m, world.Commitments.Stored(contractId).AllocatedQuantity);
    }

    [Fact]
    public async Task Another_companys_contract_is_not_found_and_its_owner_is_never_written()
    {
        var world = new World();
        var (contractId, order, line) = await world.ContractWithOrderAsync("30");
        world.Company.Set(CompanyB);
        world.User.Companies.Add(CompanyB);

        var read = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().GetCommitmentAsync(contractId));
        var bind = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().BindAllocationAsync(contractId, new("1", order, line, "20"), Metadata("a5-foreign")));

        Assert.Equal(404, read.Status);
        Assert.Equal((409, SalesContractCommitmentProblemCodesV1.Missing), (bind.Status, bind.Code));
        Assert.Equal(0, world.Commitments.Writes);
    }

    [Fact]
    public async Task Another_companys_baglanti_answers_exactly_like_an_id_that_never_existed()
    {
        var world = new World();
        var (contractId, order, line) = await world.ContractWithOrderAsync("30");
        world.Company.Set(CompanyB);
        world.User.Companies.Add(CompanyB);

        var foreign = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().BindAllocationAsync(contractId, new("1", order, line, "20"), Metadata("a5-leak-foreign")));
        var unknown = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().BindAllocationAsync(Guid.NewGuid(), new("1", order, line, "20"), Metadata("a5-leak-unknown")));
        var foreignRead = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().GetCommitmentAsync(contractId));
        var unknownRead = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().GetCommitmentAsync(Guid.NewGuid()));

        Assert.Equal((unknown.Status, unknown.Code, Fields(unknown)), (foreign.Status, foreign.Code, Fields(foreign)));
        Assert.Equal((unknownRead.Status, unknownRead.Code), (foreignRead.Status, foreignRead.Code));
        Assert.Equal(0, world.Commitments.Writes);

        static string Fields(SalesDraftServiceException exception) =>
            string.Join(",", (exception.Errors ?? []).Select(error => error.Field + ":" + error.Code));
    }

    [Fact]
    public async Task A6_a_blank_withdrawal_reason_is_422_validation_failed_on_reason()
    {
        var world = new World();
        var (contractId, order, line) = await world.ContractWithOrderAsync("30");
        var bound = await world.Service().BindAllocationAsync(contractId, new("1", order, line, "20"), Metadata("a5-bind"));
        world.Deliveries.Shipped(order, line, Tonne, 0m);

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().WithdrawAllocationAsync(contractId,
            Assert.Single(bound.Commitment.Allocations).AllocationId, new("2", "   "), Metadata("a6-reason")));

        Assert.Equal((422, "validation_failed", "reason"), (refused.Status, refused.Code, Assert.Single(refused.Errors!).Field));
    }

    [Fact]
    public async Task S16_a_share_decrease_without_the_delivery_owner_is_503_and_nothing_changes()
    {
        var world = new World();
        var (contractId, order, line) = await world.ContractWithOrderAsync("30");
        var bound = await world.Service().BindAllocationAsync(contractId, new("1", order, line, "20"), Metadata("a5-bind"));
        world.WithoutDeliveries = true;

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ReviseAllocationAsync(contractId,
            Assert.Single(bound.Commitment.Allocations).AllocationId, new("2", "10"), Metadata("a5-no-owner")));

        Assert.Equal(503, refused.Status);
        Assert.Equal(20m, world.Commitments.Stored(contractId).AllocatedQuantity);
    }

    /// <summary>SAT-D561: 25 shipped, 5 accepted back. Below the 25 only with a reason; without one, or unread, nothing moves.</summary>
    [Fact]
    public async Task SAT_D561_a_share_goes_below_the_shipped_total_only_with_a_reason_and_never_while_the_returns_are_unread()
    {
        var world = new World();
        var (contractId, order, line) = await world.ContractWithOrderAsync("30");
        var bound = await world.Service().BindAllocationAsync(contractId, new("1", order, line, "28"), Metadata("d561-bind"));
        var allocation = Assert.Single(bound.Commitment.Allocations).AllocationId;
        world.Deliveries.Shipped(order, line, Tonne, 25m);
        Task<SalesContractCommitmentCommandResult> ReviseAsync(string version, string quantity, string? reason, string key) =>
            world.Service().ReviseAllocationAsync(contractId, allocation, new(version, quantity, reason), Metadata(key));

        world.CustomerReturns = new SyntheticReturns(null);
        var unread = await Assert.ThrowsAsync<SalesDraftServiceException>(() => ReviseAsync("2", "20", "SENTETIK iade", "d561-unread"));
        Assert.Equal((503, "service_unavailable"), (unread.Status, unread.Code));

        world.CustomerReturns = new SyntheticReturns(new(CompanyA, order, [new(line, Tonne, 5m)]));
        foreach (var blank in new[] { null, "  " })
        {
            var silent = await Assert.ThrowsAsync<SalesDraftServiceException>(() => ReviseAsync("2", "20", blank, "d561-silent-" + (blank is null)));
            Assert.Equal((422, SalesRuleCodes.ContractReasonRequired), (silent.Status, Assert.Single(silent.Errors).Code));
        }

        Assert.Equal(28m, world.Commitments.Stored(contractId).AllocatedQuantity);
        // Down to the shipped total itself is an ordinary decrease: no reason asked.
        await ReviseAsync("2", "25", null, "d561-to-shipped");
        await ReviseAsync("3", "20", "SENTETIK iade", "d561-release");
        Assert.Equal(20m, world.Commitments.Stored(contractId).AllocatedQuantity);
    }

    private sealed class SyntheticReturns(SalesOrderCustomerReturnReadAnswerV1? answer) : ISalesOrderCustomerReturnReadPortV1
    {
        public Task<SalesOrderCustomerReturnReadAnswerV1> ReadApprovedReturnsAsync(Guid salesOrderId, CancellationToken cancellationToken = default) =>
            answer is null ? throw new InvalidOperationException("SENTETIK owner outage") : Task.FromResult(answer);
    }

    [Fact]
    public async Task S29_a_share_decrease_below_shipped_plus_open_requests_is_refused_and_above_it_is_recorded()
    {
        var world = new World();
        var (contractId, order, line) = await world.ContractWithOrderAsync("30");
        var bound = await world.Service().BindAllocationAsync(contractId, new("1", order, line, "20"), Metadata("a5-bind"));
        var allocation = Assert.Single(bound.Commitment.Allocations).AllocationId;
        // 18 t requested, 8 t of it shipped for it: the floor is 8 + 10 = 18 t.
        var request = world.Requests.Requested(world.Orders.Draft(order), line, 18m);
        world.Deliveries.Shipped(order, line, Tonne, 8m, request);

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().ReviseAllocationAsync(contractId, allocation, new("2", "12"), Metadata("a5-floor-12")));
        var kept = await world.Service().ReviseAllocationAsync(contractId, allocation, new("2", "18"), Metadata("a5-floor-18"));

        Assert.True(refused.Status is 409 or 422, $"{refused.Status} {refused.Code}");
        Assert.Equal("18", kept.Commitment.AllocatedQuantity);
    }

    [Fact]
    public async Task S29e_8_t_shipped_then_a_10_t_request_holds_the_share_at_18_t()
    {
        var world = new World();
        var (contractId, order, line) = await world.ContractWithOrderAsync("30");
        var bound = await world.Service().BindAllocationAsync(contractId, new("1", order, line, "20"), Metadata("a5-bind"));
        var allocation = Assert.Single(bound.Commitment.Allocations).AllocationId;
        world.Deliveries.Shipped(order, line, Tonne, 8m);
        world.Requests.Requested(world.Orders.Draft(order), line, 10m, shippedBefore: 8m);

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().ReviseAllocationAsync(contractId, allocation, new("2", "12"), Metadata("a5-s29e-12")));
        var kept = await world.Service().ReviseAllocationAsync(contractId, allocation, new("2", "18"), Metadata("a5-s29e-18"));

        Assert.True(refused.Status is 409 or 422, $"{refused.Status} {refused.Code}");
        Assert.Equal("18", kept.Commitment.AllocatedQuantity);
        Assert.Equal("10", (await world.Service().GetCommitmentAsync(contractId)).OpenShipmentRequestQuantity);
    }

    [Fact]
    public async Task S29_a_10_t_request_with_8_t_shipped_for_it_lets_the_share_go_down_to_10_t()
    {
        var world = new World();
        var (contractId, order, line) = await world.ContractWithOrderAsync("30");
        var bound = await world.Service().BindAllocationAsync(contractId, new("1", order, line, "20"), Metadata("a5-bind"));
        var request = world.Requests.Requested(world.Orders.Draft(order), line, 10m, shippedBefore: 0m);
        world.Deliveries.Shipped(order, line, Tonne, 8m, request);

        var lowered = await world.Service().ReviseAllocationAsync(contractId, Assert.Single(bound.Commitment.Allocations).AllocationId,
            new("2", "10"), Metadata("a5-s29e-10"));

        Assert.Equal("10", lowered.Commitment.AllocatedQuantity);
        Assert.Equal("2", (await world.Service().GetCommitmentAsync(contractId)).OpenShipmentRequestQuantity);
    }

    [Fact]
    public async Task S29_a_10_t_request_then_8_t_shipped_for_another_request_or_independent_holds_the_share_at_18_t()
    {
        var world = new World();
        var (contractId, order, line) = await world.ContractWithOrderAsync("30");
        var bound = await world.Service().BindAllocationAsync(contractId, new("1", order, line, "20"), Metadata("a5-bind"));
        world.Requests.Requested(world.Orders.Draft(order), line, 10m);
        world.Deliveries.Shipped(order, line, Tonne, 8m, Guid.NewGuid());

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ReviseAllocationAsync(contractId,
            Assert.Single(bound.Commitment.Allocations).AllocationId, new("2", "12"), Metadata("a5-s29-other-12")));

        Assert.True(refused.Status is 409 or 422, $"{refused.Status} {refused.Code}");
        Assert.Equal("10", (await world.Service().GetCommitmentAsync(contractId)).OpenShipmentRequestQuantity);
    }

    [Fact]
    public async Task A4_a_shipment_recorded_in_another_unit_without_a_verified_conversion_holds_the_decrease_and_with_one_counts()
    {
        var world = new World();
        var (contractId, order, line) = await world.ContractWithOrderAsync("30");
        var bound = await world.Service().BindAllocationAsync(contractId, new("1", order, line, "20"), Metadata("a5-bind"));
        var allocation = Assert.Single(bound.Commitment.Allocations).AllocationId;
        world.Deliveries.Shipped(order, line, Kilogram, 8000m);

        var held = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().ReviseAllocationAsync(contractId, allocation, new("2", "5"), Metadata("a5-unit-held")));
        Assert.Equal(503, held.Status);
        Assert.Null((await world.Service().GetCommitmentAsync(contractId)).ShippedQuantity);

        world.Conversion = new KilogramsToTonnes();
        var below = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().ReviseAllocationAsync(contractId, allocation, new("2", "5"), Metadata("a5-unit-below")));
        Assert.True(below.Status is 409 or 422, $"{below.Status} {below.Code}");
        Assert.Equal("8", (await world.Service().GetCommitmentAsync(contractId)).ShippedQuantity);
    }

    private static SalesCommandMetadata Metadata(string key) => new(key, "SENTETIK-a5-correlation-" + key, null, T0);

    private static MoneyProfileSnapshot Money(Guid company) =>
        new(company, Currency, SalesOrderDraft.MoneyOperation, MoneyProfile, "3", Day, true, From, null, 2);

    /// <summary>
    /// AG-006 (D, 22 Dec 2026): the remaining-commitment report and the commitment read use the caller's own record visibility.
    /// Without the "all sales records" name another salesperson's contract commitment is neither listed nor readable (404) — its
    /// number, customer and quantities never appear; with the name both are listed. The bağlantı's own figures are unchanged.
    /// </summary>
    [Fact]
    public async Task AG006_the_commitment_report_and_read_never_show_another_salespersons_contract_without_the_all_records_name()
    {
        var world = new World();
        var (own, _, _) = await world.ContractWithOrderAsync("10");
        var (other, _, _) = await world.ContractWithOrderAsync("10", preparedBy: "SENTETIK-other-seller");
        world.RecordsAll = ErpPermissions.OrganizationSitesRead;
        world.Authority.Denied.Add(ErpPermissions.OrganizationSitesRead);

        var report = await world.Service().GetRemainingReportAsync();
        Assert.Equal([own], report.Items.Select(item => item.ContractId));
        Assert.Equal("100", Assert.Single(report.Items).CommittedQuantity);
        var hidden = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().GetCommitmentAsync(other));
        Assert.Equal((404, "not_found"), (hidden.Status, hidden.Code));
        Assert.Equal(own, (await world.Service().GetCommitmentAsync(own)).ContractId);

        world.Authority.Denied.Clear();
        Assert.Equal(new[] { own, other }.Order(), (await world.Service().GetRemainingReportAsync()).Items.Select(item => item.ContractId).Order());
        Assert.Equal(other, (await world.Service().GetCommitmentAsync(other)).ContractId);
    }

    private sealed class World
    {
        private readonly Dictionary<Guid, SalesContract> contracts = [];

        public FakeCompany Company { get; } = new();

        public FakeUser User { get; } = new();

        public FakeAuthority Authority { get; } = new();

        public MemoryCommitments Commitments { get; }

        public MemoryOrders Orders { get; }

        public MemoryRequests Requests { get; }

        public FakeDeliveries Deliveries { get; }

        public ISalesShippedQuantityConversionPortV1? Conversion { get; set; }

        public bool WithoutDeliveries { get; set; }

        /// <summary>SAT-D561: Logistics' accepted returns; null = not composed.</summary>
        public ISalesOrderCustomerReturnReadPortV1? CustomerReturns { get; set; }

        /// <summary>AG-006: a catalogued stand-in for the "all sales records" name so the separation is in force (D's pattern).</summary>
        public string? RecordsAll { get; set; }

        public World()
        {
            Company.Set(CompanyA);
            User.Companies.Add(CompanyA);
            Commitments = new MemoryCommitments(Company);
            Orders = new MemoryOrders(Company);
            Requests = new MemoryRequests(Company);
            Deliveries = new FakeDeliveries(Company);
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

        public SalesContractCommitmentService Service()
        {
            var correlation = new CorrelationContext();
            correlation.Set("SENTETIK-a5-service", null, "Web", null, null);
            var contractStore = DispatchProxy.Create<ISalesContractStore, Answer>();
            ((Answer)(object)contractStore).Respond = (name, args) => name switch
            {
                nameof(ISalesContractStore.FindContractAsync) =>
                    Task.FromResult(contracts.TryGetValue((Guid)args[0]!, out var found) && found.CompanyId == Company.CompanyId ? found : null),
                // AG-006: the store answers only what the given visibility sees (D's store contract).
                nameof(ISalesContractStore.ListContractsAsync) => Task.FromResult<IReadOnlyList<SalesContract>>([.. contracts.Values
                    .Where(item => item.CompanyId == Company.CompanyId && ((RecordVisibilityV1)args[1]!).Sees(item.CreatedBy))]),
                _ => throw new InvalidOperationException("SENTETIK: only the contract is read"),
            };
            return new SalesContractCommitmentService(Company, User, Authority, correlation, Commitments, contractStore, Orders.Store,
                TimeProvider.System, WithoutDeliveries ? null : Deliveries, Requests.Store, null, Conversion, CustomerReturns)
            {
                RecordsAllReadPermission = RecordsAll ?? SalesDraftServiceBindings.ProposedRecordsAllRead,
            };
        }

        /// <summary>An active contract with a 100 t bağlantı and a customer's approved 1-line order (Rev.0 approved by another).</summary>
        public async Task<(Guid Contract, Guid Order, Guid Line)> ContractWithOrderAsync(string quantity, string preparedBy = Seller)
        {
            var party = Guid.NewGuid();
            var account = Guid.NewGuid();
            var contract = SalesContract.Create(Guid.NewGuid(), CompanyA, 1, party, account, Money(CompanyA), new DateOnly(2026, 12, 1), null,
                [new SalesContractInstallmentInput(new DateOnly(2027, 1, 1), 1000m)], null, null, null, preparedBy, T0);
            contracts[contract.Id] = contract;
            var recorded = await Service().RecordCommitmentAsync(contract.Id, new RecordSalesContractCommitmentRequest(Tonne, "100"),
                Metadata("a5-record-" + contract.Id.ToString("N")));
            Assert.Equal("100", recorded.Commitment.CommittedQuantity);
            Commitments.Writes = 0;
            var draft = Orders.Approved(party, account, quantity);
            return (contract.Id, draft.Id, Assert.Single(draft.Lines).Id);
        }
    }

    public sealed class FakeCompany : ICompanyContext
    {
        public bool IsResolved => CompanyId != Guid.Empty;

        public Guid CompanyId { get; private set; }

        public void Set(Guid companyId) => CompanyId = companyId;
    }

    public sealed class FakeUser : ICurrentUser
    {
        public bool Authenticated { get; set; } = true;

        public HashSet<Guid> Companies { get; } = [];

        public bool IsAuthenticated => Authenticated;

        public string? UserId => Authenticated ? Seller : null;

        public IReadOnlySet<Guid> AllowedCompanyIds => Companies;

        public bool CanAccessCompany(Guid companyId) => Companies.Contains(companyId);
    }

    public sealed class FakeAuthority : IErpAuthorityRevalidationService
    {
        public bool Granted { get; set; } = true;

        /// <summary>Permission names this actor does not hold (AG-006: the "all sales records" name).</summary>
        public HashSet<string> Denied { get; } = [];

        /// <summary>Grants this many measurements, then denies (authority lost mid-command); null = always as <see cref="Granted"/>.</summary>
        public int? DenyAfter { get; set; }

        private int measured;

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default)
        {
            measured++;
            var granted = Granted && !Denied.Contains(permission) && (DenyAfter is not { } limit || measured <= limit);
            return Task.FromResult(granted
                ? new PermissionScope(true, true, new HashSet<string>(["SENTETIK-SALES"]), new HashSet<Guid>(), new HashSet<Guid>(),
                    new HashSet<Guid>())
                : PermissionScope.Denied);
        }
    }

    /// <summary>A SYNTHETIC in-memory commitment store with the attempt rules (ADR-011): replay, same key other body, refusals.</summary>
    public sealed class MemoryCommitments(ICompanyContext company) : ISalesContractCommitmentStore
    {
        private readonly Dictionary<Guid, SalesContractCommitment> items = [];
        private readonly Dictionary<(string Command, string Key), (string Actor, string Hash, Guid Contract, SalesDraftTerminalRefusal? Refusal,
            string Correlation)> attempts = [];

        public int Writes { get; set; }

        public int Refusals { get; private set; }

        public SalesContractCommitment Stored(Guid contractId) => Copy(items[contractId]);

        public Task<SalesContractCommitmentReplay?> FindCommitmentReplayAsync(SalesDraftWriteEnvelope envelope, string requestHash,
            string commandName, CancellationToken cancellationToken = default)
        {
            if (!attempts.TryGetValue((commandName, envelope.IdempotencyKey), out var attempt))
            {
                return Task.FromResult<SalesContractCommitmentReplay?>(null);
            }

            Same(attempt, envelope, requestHash);
            return Task.FromResult<SalesContractCommitmentReplay?>(new(attempt.Refusal is null ? Copy(items[attempt.Contract]) : null,
                attempt.Refusal, attempt.Correlation));
        }

        public Task<SalesContractCommitmentStoreResult> StoreCommitmentAsync(SalesDraftWriteEnvelope envelope, string requestHash,
            SalesContractCommitment commitment, SalesDraftStateAudit audit, CancellationToken cancellationToken = default)
        {
            items[commitment.ContractId] = commitment;
            attempts[(SalesContractCommitmentCommands.RecordV1, envelope.IdempotencyKey)] =
                (envelope.ActorId, requestHash, commitment.ContractId, null, envelope.CorrelationId);
            Writes++;
            return Task.FromResult(new SalesContractCommitmentStoreResult(Copy(commitment), SalesDraftWriteOutcome.Recorded,
                envelope.CorrelationId));
        }

        public Task<SalesContractCommitmentStoreResult?> ChangeCommitmentAsync(SalesDraftWriteEnvelope envelope, string requestHash,
            string commandName, Guid contractId, Action<SalesContractCommitment, DateTimeOffset> mutate, SalesDraftStateAudit audit,
            SalesOrderVersionFence? orderFence = null, CancellationToken cancellationToken = default,
            IReadOnlyList<SalesShipmentRequestLedgerFence>? requestFences = null)
        {
            if (attempts.TryGetValue((commandName, envelope.IdempotencyKey), out var attempt))
            {
                Same(attempt, envelope, requestHash);
                if (attempt.Refusal is not null)
                {
                    throw new SalesDraftStoreException(SalesDraftStoreCodes.ConcurrentChange, "SENTETIK: a refusal is recorded");
                }

                return Task.FromResult<SalesContractCommitmentStoreResult?>(new(Copy(items[attempt.Contract]),
                    SalesDraftWriteOutcome.Replayed, attempt.Correlation));
            }

            if (!items.TryGetValue(contractId, out var stored) || stored.CompanyId != company.CompanyId)
            {
                return Task.FromResult<SalesContractCommitmentStoreResult?>(null);
            }

            var item = Copy(stored);
            var before = item.Version;
            mutate(item, T0);
            if (item.Version != before + 1)
            {
                throw new InvalidOperationException("SENTETIK: one version step");
            }

            items[contractId] = item;
            attempts[(commandName, envelope.IdempotencyKey)] = (envelope.ActorId, requestHash, contractId, null, envelope.CorrelationId);
            Writes++;
            return Task.FromResult<SalesContractCommitmentStoreResult?>(new(Copy(item), SalesDraftWriteOutcome.Recorded,
                envelope.CorrelationId));
        }

        public Task RecordCommitmentRefusalAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName, Guid contractId,
            SalesDraftTerminalRefusal refusal, CancellationToken cancellationToken = default)
        {
            attempts[(commandName, envelope.IdempotencyKey)] = (envelope.ActorId, requestHash, contractId, refusal, envelope.CorrelationId);
            Refusals++;
            return Task.CompletedTask;
        }

        public Task<SalesContractCommitment?> FindCommitmentAsync(Guid contractId, CancellationToken cancellationToken = default) =>
            Task.FromResult(items.TryGetValue(contractId, out var item) && item.CompanyId == company.CompanyId ? Copy(item) : null);

        public Task<decimal?> FindLineDeterminationAsync(Guid orderLineId, CancellationToken cancellationToken = default) =>
            Task.FromResult(items.Values.Where(item => item.CompanyId == company.CompanyId).SelectMany(item => item.Revisions)
                .LastOrDefault(revision => revision.OrderLineId == orderLineId)?.Quantity);

        public Task<IReadOnlyList<SalesContractCommitment>> ListCommitmentsAsync(int limit, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SalesContractCommitment>>(
                [.. items.Values.Where(item => item.CompanyId == company.CompanyId).Take(limit).Select(Copy)]);

        public Task ReleaseShareWithinRemainderAsync(SalesDraftWriteEnvelope envelope, SalesRemainderShareRelease release,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("SENTETIK: not a remainder test");

        private static void Same((string Actor, string Hash, Guid Contract, SalesDraftTerminalRefusal? Refusal, string Correlation) attempt,
            SalesDraftWriteEnvelope envelope, string requestHash)
        {
            if (attempt.Actor != envelope.ActorId || attempt.Hash != requestHash)
            {
                throw new SalesDraftStoreException(SalesDraftStoreCodes.SameKeyPayloadMismatch, "SENTETIK: same key, other body");
            }
        }

        private static SalesContractCommitment Copy(SalesContractCommitment item)
        {
            var copy = SalesContractCommitment.Restore(item.ContractId, item.CompanyId, item.PartyId, item.CompanyAccountId, item.UnitId,
                item.CommittedQuantity, item.AllocatedQuantity, item.CreatedBy, item.CreatedAtUtc, item.Version, item.UpdatedAtUtc,
                item.Revisions);
            copy.RestoreIncreaseProposals(item.IncreaseProposals);
            return copy;
        }
    }

    /// <summary>SYNTHETIC approved orders of the context company (Rev.0 submitted by the preparer, approved by another person).</summary>
    public sealed class MemoryOrders
    {
        private readonly Dictionary<Guid, SalesOrderDraft> drafts = [];

        public MemoryOrders(ICompanyContext company)
        {
            Store = DispatchProxy.Create<ISalesOrderDraftStore, Answer>();
            ((Answer)(object)Store).Respond = (name, args) => name == nameof(ISalesOrderDraftStore.FindDraftAsync)
                ? Task.FromResult(drafts.TryGetValue((Guid)args[0]!, out var draft) && draft.CompanyId == company.CompanyId ? draft : null)
                : throw new InvalidOperationException("SENTETIK: only the order is read");
        }

        public ISalesOrderDraftStore Store { get; }

        public SalesOrderDraft Draft(Guid id) => drafts[id];

        public SalesOrderDraft Approved(Guid party, Guid account, string quantity)
        {
            var header = new SalesDraftHeader(party, account, Currency, Day, Day.AddDays(10), DueTerms: TestDueTerms.PointDue30);
            var draft = SalesOrderDraft.Create(Guid.NewGuid(), CompanyA, "SO-A5-" + drafts.Count, header, Money(CompanyA), T0);
            var unit = new UnitProfileSnapshot(CompanyA, Tonne, "t", "weight", UnitProfile, "4", true, 3, 3, true, From, null);
            var binding = new UnitBindingSnapshot(CompanyA, Tonne, UnitProfile, "4");
            var product = new ProductSnapshot(Product, "7", "GDC-A5", "Sentetik bant", Day, binding, binding, binding);
            draft.AddLine(draft.Version, new SalesDraftLineInput(Guid.NewGuid(), product, unit, quantity,
                decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture), Day.AddDays(3)), T0);
            draft.RestoreCreator(Preparer);
            draft.Submit(draft.Version, Preparer, T0);
            draft.Approve(draft.Version, Approver, T0);
            drafts[draft.Id] = draft;
            return draft;
        }
    }

    /// <summary>SYNTHETIC shipment request ledgers (only the read the bağlantı makes).</summary>
    public sealed class MemoryRequests
    {
        private readonly Dictionary<Guid, SalesShipmentRequestLedger> ledgers = [];

        public MemoryRequests(ICompanyContext company)
        {
            Store = DispatchProxy.Create<ISalesShipmentRequestStore, Answer>();
            ((Answer)(object)Store).Respond = (name, args) => name == nameof(ISalesShipmentRequestStore.FindShipmentRequestsAsync)
                ? Task.FromResult(ledgers.TryGetValue((Guid)args[0]!, out var ledger) && ledger.CompanyId == company.CompanyId ? ledger : null)
                : throw new InvalidOperationException("SENTETIK: only the line's requests are read");
        }

        public ISalesShipmentRequestStore Store { get; }

        /// <summary>A request recorded when <paramref name="shippedBefore"/> t were already shipped on the line (S29 rule (e)).</summary>
        public Guid Requested(SalesOrderDraft draft, Guid line, decimal quantity, decimal shippedBefore = 0m)
        {
            var ledger = SalesShipmentRequestLedger.Empty(CompanyA, draft.Id, line, Tonne, T0);
            var requestId = Guid.NewGuid();
            ledger.Request(0, requestId, SalesShipmentRequestLine.Of(draft, line)!, quantity, Day.AddDays(1), null, shippedBefore, Seller, T0);
            ledgers[line] = ledger;
            return requestId;
        }
    }

    /// <summary>SYNTHETIC delivery owner: the definite shipped totals per order line and unit.</summary>
    public sealed class FakeDeliveries(ICompanyContext company) : ISalesOrderDeliveryReadPortV1
    {
        private readonly Dictionary<Guid, List<SalesOrderLineDeliveryV1>> lines = [];

        /// <summary>S29: <paramref name="forRequest"/> names the request the shipment's instruction line was opened for.</summary>
        public void Shipped(Guid order, Guid line, Guid unit, decimal quantity, Guid? forRequest = null) =>
            (lines.TryGetValue(order, out var list) ? list : lines[order] = []).Add(new(line, unit, quantity, 0m, null,
                forRequest is { } request ? [new SalesShipmentRequestShippedV1(request, quantity)] : [], 0m));

        /// <summary>S29: a shipment recorded before the link existed (neither linked nor declared independent).</summary>
        public void ShippedBeforeTheLink(Guid order, Guid line, Guid unit, decimal quantity) =>
            (lines.TryGetValue(order, out var list) ? list : lines[order] = []).Add(new(line, unit, quantity, 0m, null, [], quantity));

        public Task<SalesOrderDeliveryReadAnswerV1> ReadOrderDeliveriesAsync(Guid orderId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SalesOrderDeliveryReadAnswerV1(company.CompanyId, orderId,
                lines.TryGetValue(orderId, out var list) ? [.. list] : []));
    }

    /// <summary>SYNTHETIC verified conversion: kilograms to tonnes (÷ 1000), nothing else.</summary>
    private sealed class KilogramsToTonnes : ISalesShippedQuantityConversionPortV1
    {
        public Task<SalesShippedQuantityConversionV1> ConvertAsync(Guid orderId, Guid orderLineId, decimal quantity, Guid fromUnitId,
            Guid toUnitId, CancellationToken cancellationToken = default) =>
            Task.FromResult(fromUnitId == Kilogram && toUnitId == Tonne
                ? new SalesShippedQuantityConversionV1(true, quantity / 1000m)
                : SalesShippedQuantityConversionV1.Unknown);
    }

    public class Answer : DispatchProxy
    {
        internal Func<string, object?[], object?> Respond { get; set; } = (_, _) => throw new InvalidOperationException("SENTETIK");

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Respond(targetMethod!.Name, args ?? []);
    }
}
