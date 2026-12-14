using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>
/// KLN-D130 (Sinan #1189 7698644929; #1370 review P2-1, P3-5): the order rejection and the preparer's resubmission through the
/// service — the rejection under the order approve name, the resubmission under the order create name (and neither under the
/// other), the setup 503 of an unbound name, the fence before the write, the terminal refusals recorded under the key and replayed,
/// the same key with another body, company isolation, and the mixed approval path's refusal of a marked order. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class PurchasingServiceTests
{
    private const string RejectionReason = "SENTETIK fiyat teyidi eksik";
    private static readonly Guid OtherAccessibleCompany = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");

    [Fact]
    public async Task An_approver_rejects_under_the_approve_name_the_preparer_resubmits_under_the_create_name_and_each_key_replays()
    {
        var world = new World();
        var id = await DraftOrderAsync(world);
        world.Authority.Measured.Clear();

        var rejected = await world.AsApprover(() => world.Service().RejectOrderAsync(id, new RejectPurchaseOrderRequest("2", RejectionReason),
            Metadata("k-reject", correlation: "reject-1")));

        Assert.Equal(("Draft", "3", false), (rejected.Detail.Order.Status, rejected.Detail.Order.Version, rejected.IsReplay));
        Assert.Equal((Approver, RejectionReason), (rejected.Detail.Rejection!.RejectedBy, rejected.Detail.Rejection.Reason));
        Assert.Contains(ApprovePermission, world.Authority.Measured);
        Assert.DoesNotContain(CreatePermission, world.Authority.Measured);
        var rejectEnvelope = world.Store.Envelopes.Last();
        Assert.Equal((Approver, ApprovePermission, "k-reject"), (rejectEnvelope.ActorId, rejectEnvelope.PermissionCode, rejectEnvelope.IdempotencyKey));
        Assert.Equal(("purchasing.purchase-order.rejected.v1", "Reject"), (world.Store.Audits.Last().EventType, world.Store.Audits.Last().Operation));

        var rejectReplay = await world.AsApprover(() => world.Service().RejectOrderAsync(id, new RejectPurchaseOrderRequest("2", RejectionReason),
            Metadata("k-reject", correlation: "reject-2")));
        Assert.Equal((true, "reject-1", "3"), (rejectReplay.IsReplay, rejectReplay.OriginalCorrelationId, rejectReplay.Detail.Order.Version));
        var otherReason = await world.AsApprover(() => Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().RejectOrderAsync(id,
            new RejectPurchaseOrderRequest("2", "SENTETIK baska gerekce"), Metadata("k-reject", correlation: "reject-3"))));
        Assert.Equal((409, PurchasingProblemCodesV1.SameKeyPayloadMismatch), (otherReason.Status, otherReason.Code));
        Assert.Single(world.Store.Transitions, item => item.Command == PurchasingCommands.OrderRejectV1);

        world.Authority.Measured.Clear();
        var resubmitted = await world.Service().ResubmitOrderAsync(id, new ResubmitPurchaseOrderRequest("3"),
            Metadata("k-resubmit", correlation: "resubmit-1"));

        Assert.Equal(("Draft", "4", false), (resubmitted.Detail.Order.Status, resubmitted.Detail.Order.Version, resubmitted.IsReplay));
        Assert.Null(resubmitted.Detail.Rejection);
        Assert.Contains(CreatePermission, world.Authority.Measured);
        Assert.DoesNotContain(ApprovePermission, world.Authority.Measured);
        var resubmitEnvelope = world.Store.Envelopes.Last();
        Assert.Equal((Actor, CreatePermission, "k-resubmit"), (resubmitEnvelope.ActorId, resubmitEnvelope.PermissionCode, resubmitEnvelope.IdempotencyKey));
        Assert.Equal(("purchasing.purchase-order.resubmitted.v1", "Resubmit"), (world.Store.Audits.Last().EventType, world.Store.Audits.Last().Operation));

        var resubmitReplay = await world.Service().ResubmitOrderAsync(id, new ResubmitPurchaseOrderRequest("3"),
            Metadata("k-resubmit", correlation: "resubmit-2"));
        Assert.Equal((true, "resubmit-1", "4"), (resubmitReplay.IsReplay, resubmitReplay.OriginalCorrelationId, resubmitReplay.Detail.Order.Version));
        Assert.Single(world.Store.Transitions, item => item.Command == PurchasingCommands.OrderResubmitV1);

        // Back in the approval inbox: another actor approves the resubmitted order.
        var approved = await world.AsApprover(() => world.Service().ApproveOrderAsync(id, new ApprovePurchaseOrderRequest("4"), Metadata("k-approve")));
        Assert.Equal(("Approved", "5"), (approved.Detail.Order.Status, approved.Detail.Order.Version));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Each_return_command_needs_its_own_name_and_the_other_name_alone_is_refused_before_the_replay_read(bool reject)
    {
        var world = new World();
        var id = reject ? await DraftOrderAsync(world) : await RejectedOrderAsync(world);
        var required = reject ? ApprovePermission : CreatePermission;
        var other = reject ? CreatePermission : ApprovePermission;
        var replays = world.Store.Replays;

        world.Authority.Denied.Add(required);
        var denied = await Assert.ThrowsAsync<PurchasingServiceException>(() => ReturnAsync(world, reject, id, "k-swap"));

        Assert.Equal((403, "forbidden", required), (denied.Status, denied.Code, world.Authority.LastPermission));
        Assert.Equal(replays, world.Store.Replays);
        Assert.DoesNotContain(world.Store.Envelopes, envelope => envelope.IdempotencyKey == "k-swap");
        Assert.Empty(world.Store.Refusals);

        // The other name is not needed: refused alone, the command still runs under its own name.
        world.Authority.Denied.Clear();
        world.Authority.Denied.Add(other);
        var done = await ReturnAsync(world, reject, id, "k-swap");
        Assert.Equal(reject ? "3" : "4", done.Detail.Order.Version);
        Assert.Equal(required, world.Store.Envelopes.Last().PermissionCode);
        Assert.DoesNotContain(other, world.Store.Envelopes.Where(envelope => envelope.IdempotencyKey == "k-swap").Select(envelope => envelope.PermissionCode));
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(true, "purchasing.orders.synthetic-unregistered")]
    [InlineData(false, null)]
    [InlineData(false, "purchasing.orders.synthetic-unregistered")]
    public async Task An_unbound_or_unregistered_return_name_is_a_setup_503_and_writes_nothing(bool reject, string? name)
    {
        var world = new World();
        var id = reject ? await DraftOrderAsync(world) : await RejectedOrderAsync(world);
        var transitions = world.Store.Transitions.Count;
        world.Bindings = reject ? world.Bindings with { ApprovePermission = name } : world.Bindings with { CreatePermission = name };

        var unbound = await Assert.ThrowsAsync<PurchasingServiceException>(() => ReturnAsync(world, reject, id, "k-unbound"));

        Assert.Equal((503, PurchasingProblemCodesV1.PermissionUnregistered), (unbound.Status, unbound.Code));
        Assert.Equal(transitions, world.Store.Transitions.Count);
        Assert.Empty(world.Store.Refusals);
        Assert.Equal(reject ? "2" : "3", (await world.Service().GetOrderDetailAsync(id)).Order.Version);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_grant_lost_after_the_replay_read_refuses_the_return_before_the_write_and_records_nothing(bool reject)
    {
        var world = new World();
        var id = reject ? await DraftOrderAsync(world) : await RejectedOrderAsync(world);
        var (transitions, audits) = (world.Store.Transitions.Count, world.Store.Audits.Count);
        world.Store.OnReplayRead = () => world.Authority.Granted = false;

        var denied = await Assert.ThrowsAsync<PurchasingServiceException>(() => ReturnAsync(world, reject, id, "k-late"));

        Assert.Equal((403, "forbidden"), (denied.Status, denied.Code));
        Assert.Equal((transitions, audits), (world.Store.Transitions.Count, world.Store.Audits.Count));
        Assert.DoesNotContain(world.Store.Envelopes, envelope => envelope.IdempotencyKey == "k-late");
        Assert.Empty(world.Store.Refusals);
        world.Store.OnReplayRead = null;
        world.Authority.Granted = true;
        var detail = await world.Service().GetOrderDetailAsync(id);
        Assert.Equal((reject ? "2" : "3", reject), (detail.Order.Version, detail.Rejection is null));
    }

    [Theory]
    [InlineData(true, "permission")]
    [InlineData(true, "actor")]
    [InlineData(true, "company")]
    [InlineData(false, "permission")]
    [InlineData(false, "actor")]
    [InlineData(false, "company")]
    public async Task A_terminal_return_refusal_rechecks_the_original_authority_before_it_is_recorded(bool reject, string drift)
    {
        var world = new World();
        var id = reject ? await DraftOrderAsync(world) : await RejectedOrderAsync(world);
        var transitions = world.Store.Transitions.Count;
        world.Store.BeforeMutation = () =>
        {
            switch (drift)
            {
                case "permission":
                    world.Authority.Granted = false;
                    break;
                case "actor":
                    world.User.CurrentActor = "synthetic-other-actor";
                    break;
                case "company":
                    world.Company.CurrentCompanyId = OtherAccessibleCompany;
                    break;
            }
        };

        // A stale version: terminal, but the fence before the record refuses first.
        var denied = await Assert.ThrowsAsync<PurchasingServiceException>(() => ReturnAsync(world, reject, id, "k-terminal-fence", version: "1"));

        Assert.Equal((403, "forbidden", false, null), (denied.Status, denied.Code, denied.IsReplay, denied.OriginalCorrelationId));
        Assert.Empty(world.Store.Refusals);
        Assert.Equal(transitions, world.Store.Transitions.Count);
    }

    [Fact]
    public async Task The_preparer_rejecting_their_own_order_is_a_terminal_409_replayed_under_the_key_and_another_body_is_the_payload_mismatch()
    {
        var world = new World();
        var id = await DraftOrderAsync(world);
        var otherOrder = await DraftOrderAsync(world);

        var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().RejectOrderAsync(id,
            new RejectPurchaseOrderRequest("2", RejectionReason), Metadata("k-self-reject", correlation: "self-1")));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderSameActor, false, "actor", PurchasingRuleCodes.OrderSameActor),
            (refused.Status, refused.Code, refused.IsReplay, refused.Errors[0].Field, refused.Errors[0].Code));
        var recorded = Assert.Single(world.Store.Refusals);
        Assert.Equal((PurchasingCommands.OrderRejectV1, PurchasingProblemCodesV1.OrderSameActor), (recorded.Command, recorded.Refusal.Code));

        var again = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().RejectOrderAsync(id,
            new RejectPurchaseOrderRequest("2", RejectionReason), Metadata("k-self-reject", correlation: "self-2")));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderSameActor, true, "self-1"), (again.Status, again.Code, again.IsReplay, again.OriginalCorrelationId));

        var otherReason = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().RejectOrderAsync(id,
            new RejectPurchaseOrderRequest("2", "SENTETIK baska gerekce"), Metadata("k-self-reject")));
        Assert.Equal((409, PurchasingProblemCodesV1.SameKeyPayloadMismatch), (otherReason.Status, otherReason.Code));
        var otherTarget = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().RejectOrderAsync(otherOrder,
            new RejectPurchaseOrderRequest("2", RejectionReason), Metadata("k-self-reject")));
        Assert.Equal((409, PurchasingProblemCodesV1.SameKeyPayloadMismatch), (otherTarget.Status, otherTarget.Code));

        Assert.Single(world.Store.Refusals);
        Assert.DoesNotContain(world.Store.Transitions, item => item.Command == PurchasingCommands.OrderRejectV1);
        var detail = await world.Service().GetOrderDetailAsync(id);
        Assert.Equal(("Draft", "2", true), (detail.Order.Status, detail.Order.Version, detail.Rejection is null));
    }

    [Fact]
    public async Task Only_the_preparer_resubmits_another_actor_is_not_preparer_replayed_under_the_key_and_another_body_is_the_payload_mismatch()
    {
        var world = new World();
        var id = await RejectedOrderAsync(world);

        var refused = await world.AsApprover(() => Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ResubmitOrderAsync(id,
            new ResubmitPurchaseOrderRequest("3"), Metadata("k-not-preparer", correlation: "other-1"))));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderNotPreparer, false, "actor", PurchasingRuleCodes.OrderNotPreparer),
            (refused.Status, refused.Code, refused.IsReplay, refused.Errors[0].Field, refused.Errors[0].Code));
        Assert.Equal("purchasing_order_not_preparer", refused.Code);
        var recorded = Assert.Single(world.Store.Refusals);
        Assert.Equal((PurchasingCommands.OrderResubmitV1, PurchasingProblemCodesV1.OrderNotPreparer), (recorded.Command, recorded.Refusal.Code));

        var again = await world.AsApprover(() => Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ResubmitOrderAsync(id,
            new ResubmitPurchaseOrderRequest("3"), Metadata("k-not-preparer", correlation: "other-2"))));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderNotPreparer, true, "other-1"), (again.Status, again.Code, again.IsReplay, again.OriginalCorrelationId));

        var otherVersion = await world.AsApprover(() => Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ResubmitOrderAsync(id,
            new ResubmitPurchaseOrderRequest("4"), Metadata("k-not-preparer"))));
        Assert.Equal((409, PurchasingProblemCodesV1.SameKeyPayloadMismatch), (otherVersion.Status, otherVersion.Code));

        Assert.Single(world.Store.Refusals);
        var detail = await world.Service().GetOrderDetailAsync(id);
        Assert.Equal(("3", Approver), (detail.Order.Version, detail.Rejection!.RejectedBy));

        // The preparer still resubmits under a new key.
        var resubmitted = await world.Service().ResubmitOrderAsync(id, new ResubmitPurchaseOrderRequest("3"), Metadata("k-preparer"));
        Assert.Equal(("4", true), (resubmitted.Detail.Order.Version, resubmitted.Detail.Rejection is null));
    }

    [Fact]
    public async Task A_marked_order_is_not_rejected_again_or_approved_and_an_unmarked_order_has_nothing_to_resubmit_each_recorded()
    {
        var world = new World();
        var id = await RejectedOrderAsync(world);

        var twice = await world.AsApprover(() => Assert.ThrowsAsync<PurchasingServiceException>(() =>
            world.Service().RejectOrderAsync(id, new RejectPurchaseOrderRequest("3", RejectionReason), Metadata("k-reject-twice"))));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderRejected, "status", PurchasingRuleCodes.OrderRejected),
            (twice.Status, twice.Code, twice.Errors[0].Field, twice.Errors[0].Code));
        var stale = await world.AsApprover(() => Assert.ThrowsAsync<PurchasingServiceException>(() =>
            world.Service().RejectOrderAsync(id, new RejectPurchaseOrderRequest("2", RejectionReason), Metadata("k-reject-stale"))));
        Assert.Equal((409, PurchasingProblemCodesV1.VersionConflict, "expectedVersion"), (stale.Status, stale.Code, stale.Errors[0].Field));

        var unmarked = await DraftOrderAsync(world);
        var nothing = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            world.Service().ResubmitOrderAsync(unmarked, new ResubmitPurchaseOrderRequest("2"), Metadata("k-resubmit-unmarked")));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderNotRejected, "status", PurchasingRuleCodes.OrderNotRejected),
            (nothing.Status, nothing.Code, nothing.Errors[0].Field, nothing.Errors[0].Code));

        var detail = await world.Service().GetOrderDetailAsync(id);
        Assert.Equal(("Draft", "3", Approver), (detail.Order.Status, detail.Order.Version, detail.Rejection!.RejectedBy));

        // Last: the fake's guarded approval rolls the version back by reflection, which clears the mark in memory (the SQL save
        // never commits a refused approval).
        var approve = await world.AsApprover(() => Assert.ThrowsAsync<PurchasingServiceException>(() =>
            world.Service().ApproveOrderAsync(id, new ApprovePurchaseOrderRequest("3"), Metadata("k-approve-marked"))));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderRejected, "status"), (approve.Status, approve.Code, approve.Errors[0].Field));
        Assert.Equal(
            [PurchasingCommands.OrderRejectV1, PurchasingCommands.OrderRejectV1, PurchasingCommands.OrderResubmitV1, PurchasingCommands.OrderApproveV1],
            world.Store.Refusals.Select(item => item.Command).ToArray());
        Assert.Equal(("Draft", "3"), ((await world.Service().GetOrderDetailAsync(id)).Order.Status, (await world.Service().GetOrderDetailAsync(id)).Order.Version));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Another_companys_order_is_not_found_and_an_inaccessible_company_is_refused_before_the_replay_read(bool reject)
    {
        var world = new World();
        world.Store.VisibleCompany = () => world.Company.CurrentCompanyId;
        var id = reject ? await DraftOrderAsync(world) : await RejectedOrderAsync(world);
        var transitions = world.Store.Transitions.Count;

        world.Company.CurrentCompanyId = OtherAccessibleCompany;
        var missing = await Assert.ThrowsAsync<PurchasingServiceException>(() => ReturnAsync(world, reject, id, "k-other-company"));
        Assert.Equal((404, "not_found"), (missing.Status, missing.Code));
        Assert.Empty(world.Store.Refusals);
        Assert.Equal(transitions, world.Store.Transitions.Count);

        world.Company.CurrentCompanyId = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
        var replays = world.Store.Replays;
        var forbidden = await Assert.ThrowsAsync<PurchasingServiceException>(() => ReturnAsync(world, reject, id, "k-inaccessible"));
        Assert.Equal((403, "forbidden"), (forbidden.Status, forbidden.Code));
        Assert.Equal(replays, world.Store.Replays);

        world.Company.CurrentCompanyId = Company;
        var detail = await world.Service().GetOrderDetailAsync(id);
        Assert.Equal((reject ? "2" : "3", reject), (detail.Order.Version, detail.Rejection is null));
        Assert.Equal(transitions, world.Store.Transitions.Count);
    }

    [Fact]
    public async Task The_mixed_approval_path_refuses_a_rejected_parent_as_a_recorded_terminal_409()
    {
        // #1370 review P3-5: the service-membership approval reaches the same mark through the domain and answers it as terminal.
        var f = MixedPreviewFixture();
        var parent = f.Source.Parent.Order;
        parent.Reject(3, Approver, RejectionReason, DateTimeOffset.UtcNow);
        var child = f.Source.Services[0];
        f.World.Store.MixedClean = true;
        f.World.Store.MixedCommand = (_, envelope, _) =>
        {
            // The store's mixed transition: the domain refuses the marked parent before any service selection is measured.
            parent.ApproveSelectedServiceOrders(4, Account, f.Source.Services, [], envelope.ActorId, DateTimeOffset.UtcNow, Guid.NewGuid(),
                new Dictionary<Guid, PurchaseOrderLineTheoreticalKilograms>());
            throw new InvalidOperationException("SENTETIK: a marked parent is never approved.");
        };

        var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => MixedPreviewService(f.World, f.Preparation).ApproveOrderAsync(parent.Id,
            new ApprovePurchaseOrderRequest("4") { MixedServices = [new(child.OrderId, "2", child.Lines.Select(x => x.LineId).ToArray())] },
            Metadata("mixed-marked")));

        Assert.Equal((409, PurchasingProblemCodesV1.OrderRejected, false, "order", PurchasingRuleCodes.OrderRejected),
            (refused.Status, refused.Code, refused.IsReplay, refused.Errors[0].Field, refused.Errors[0].Code));
        var recorded = Assert.Single(f.World.Store.Refusals);
        Assert.Equal((PurchasingCommands.OrderApproveV1, PurchasingProblemCodesV1.OrderRejected), (recorded.Command, recorded.Refusal.Code));
        Assert.Equal((4L, PurchaseOrderStatus.Draft, true), (parent.Version, parent.Status, parent.Approval is null));
        Assert.Equal(Approver, parent.Rejection!.RejectedBy);
    }

    private static Task<PurchaseOrderResponse> ReturnAsync(World world, bool reject, Guid id, string key, string? version = null) => reject
        ? world.AsApprover(() => world.Service().RejectOrderAsync(id, new RejectPurchaseOrderRequest(version ?? "2", RejectionReason), Metadata(key)))
        : world.Service().ResubmitOrderAsync(id, new ResubmitPurchaseOrderRequest(version ?? "3"), Metadata(key));

    private static async Task<Guid> DraftOrderAsync(World world) =>
        (await world.Service().CreateOrderAsync(OrderOf(null, null, "5"), Metadata($"k-create-{Guid.NewGuid():N}"))).Detail.Order.Id;

    private static async Task<Guid> RejectedOrderAsync(World world)
    {
        var id = await DraftOrderAsync(world);
        await world.AsApprover(() => world.Service().RejectOrderAsync(id, new RejectPurchaseOrderRequest("2", RejectionReason),
            Metadata($"k-reject-{id:N}")));
        return id;
    }

    private sealed partial class FakeStore
    {
        /// <summary>#1370 P2-1: when set, the plain order mutation and the detail read see only this company's orders (the SQL query filter).</summary>
        public Func<Guid>? VisibleCompany { get; set; }

        private bool IsVisible(StoredPurchaseOrder stored) => VisibleCompany is null || stored.Order.CompanyId == VisibleCompany();
    }
}
