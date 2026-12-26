using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;
using GoymenERP.Modules.Purchasing.Domain.Services;
using Xunit;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>Pure native transition/contract evidence. No store, durable membership, command, audit or SQL acceptance.</summary>
public sealed class PurchaseMixedOrderApprovalTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 8, 0, 0, TimeSpan.Zero);
    private const string ParentMaker = "SENTETIK-parent-maker";
    private const string ServiceMaker = "SENTETIK-service-maker";
    private const string Checker = "SENTETIK-checker";

    [Fact]
    public void Explicit_membership_freezes_native_child_identity_version_and_all_lines_without_moving_acceptance()
    {
        var f = Fixture(); var ids = f.Service.Lines.Select(x => x.LineId).ToArray();
        Bind(f, [new(f.Service.OrderId, f.Service.Version, ids)]);
        ids[0] = Guid.NewGuid();
        var bound = Assert.Single(f.Parent.Order.ServiceMemberships);
        Assert.Equal((f.Parent.Order.CompanyId, f.Parent.Order.Id, f.Parent.CompanyAccountId, f.Service.OrderId, 1L),
            (bound.CompanyId, bound.PurchaseOrderId, bound.CompanyAccountId, bound.ServiceOrderId, bound.PreparedVersion));
        Assert.Equal(f.Service.Lines.Select(x => x.LineId), bound.LineIds);
        Assert.Equal(3, f.Parent.Order.Version); Assert.Equal(PurchaseOrderStatus.Draft, f.Parent.Order.Status);
        Assert.Empty(f.Parent.Order.Acceptances); Assert.Empty(f.Service.Acceptances);
        Assert.All(f.Service.Lines, x => Assert.Equal(0m, x.AcceptedQuantity));
    }

    [Theory]
    [InlineData("company")] [InlineData("supplier")] [InlineData("account")] [InlineData("currency")]
    [InlineData("version")] [InlineData("foreign-id")] [InlineData("foreign-line")] [InlineData("missing-line")] [InlineData("duplicate-line")]
    public void Similar_supplier_or_date_never_substitutes_exact_child_membership(string fault)
    {
        var f = Fixture(); var service = f.Service;
        if (fault == "company") service = service with { CompanyId = Guid.NewGuid() };
        if (fault == "supplier") service = service with { SupplierPartyId = Guid.NewGuid() };
        if (fault == "account") service = service with { CompanyAccountId = Guid.NewGuid() };
        if (fault == "currency") service = service with { Money = service.Money with { CurrencyId = Guid.NewGuid() } };
        var ids = service.Lines.Select(x => x.LineId).ToArray();
        if (fault == "foreign-line") ids[0] = Guid.NewGuid();
        if (fault == "missing-line") ids = ids.Take(1).ToArray();
        if (fault == "duplicate-line") ids[1] = ids[0];
        var selection = new PurchaseOrderServiceSelection(fault == "foreign-id" ? Guid.NewGuid() : service.OrderId,
            fault == "version" ? 2 : 1, ids);
        Assert.Throws<ArgumentException>(() => PurchaseMixedOrderBindingV1.Bind(new(f.Parent, [service], [selection]), 2, Now));
        Assert.Empty(f.Parent.Order.ServiceMemberships); Assert.Equal(2, f.Parent.Order.Version);
    }

    [Fact]
    public void A_later_invalid_child_leaves_no_partial_membership_or_parent_version_change()
    {
        var f = Fixture(); var second = f.Service with { OrderId = Guid.NewGuid(), CompanyAccountId = Guid.NewGuid() };
        Assert.Throws<ArgumentException>(() => PurchaseMixedOrderBindingV1.Bind(new(f.Parent, [f.Service, second],
            [Selection(f.Service), Selection(second)]), 2, Now));
        Assert.Empty(f.Parent.Order.ServiceMemberships); Assert.Equal(2, f.Parent.Order.Version);
    }

    [Fact]
    public void Mixed_transition_reuses_both_native_approvals_and_keeps_service_number_and_separate_partial_acceptance()
    {
        var f = Fixture(); Bind(f);
        var child = Assert.Single(Approve(f));
        Assert.Equal((PurchaseOrderStatus.Approved, 4L, Checker), (f.Parent.Order.Status, f.Parent.Order.Version, f.Parent.Order.Approval!.ApprovedBy));
        Assert.Equal((PurchaseServiceOrderStatus.Approved, 2L, Checker, f.Service.DocumentNumber),
            (child.Status, child.Version, child.ApprovedBy, child.DocumentNumber));
        Assert.Empty(f.Parent.Order.Acceptances); Assert.Empty(child.Acceptances); Assert.Empty(f.Service.Acceptances);
        var accepted = PurchaseServiceOrder.Accept(child, 2, Guid.NewGuid(), child.Lines[0].LineId, 1m,
            child.BusinessDate, "SENTETIK-receiver", "SENTETIK partial", Now);
        Assert.Single(accepted.Acceptances); Assert.Equal(1m, accepted.Lines[0].AcceptedQuantity);
        Assert.Empty(f.Parent.Order.Acceptances); Assert.Empty(child.Acceptances);
    }

    [Theory]
    [InlineData(ParentMaker)] [InlineData(ServiceMaker)]
    public void Either_native_maker_refusal_preserves_both_unapproved_records(string actor)
    {
        var f = Fixture(); Bind(f);
        if (actor == ServiceMaker)
            Assert.Equal(PurchaseServiceOrder.SameActor, Assert.Throws<PurchaseServiceOrderException>(() => Approve(f, actor)).Code);
        else Assert.Equal(PurchasingRuleCodes.OrderSameActor, Assert.Throws<PurchasingRuleException>(() => Approve(f, actor)).Code);
        Assert.Equal((PurchaseOrderStatus.Draft, 3L), (f.Parent.Order.Status, f.Parent.Order.Version));
        Assert.Null(f.Parent.Order.Approval); Assert.Equal(PurchaseServiceOrderStatus.Draft, f.Service.Status); Assert.Null(f.Service.ApprovedBy);
    }

    [Theory]
    [InlineData("parent")] [InlineData("child")]
    public void Both_native_expected_versions_are_preserved(string stale)
    {
        var f = Fixture(); Bind(f);
        if (stale == "parent") Assert.Throws<PurchasingVersionConflictException>(() => f.Parent.Order.ApproveWithServiceOrders(
            2, f.Parent.CompanyAccountId, [f.Service], Checker, Now, f.Service.Money.CurrencyId, new Dictionary<Guid, PurchaseOrderLineTheoreticalKilograms>()));
        else Assert.Equal(PurchaseServiceOrder.VersionConflict, Assert.Throws<PurchaseServiceOrderException>(() =>
            f.Parent.Order.ApproveWithServiceOrders(3, f.Parent.CompanyAccountId, [f.Service with { Version = 2 }], Checker, Now,
                f.Service.Money.CurrencyId, new Dictionary<Guid, PurchaseOrderLineTheoreticalKilograms>())).Code);
        Assert.Equal(PurchaseOrderStatus.Draft, f.Parent.Order.Status); Assert.Null(f.Parent.Order.Approval);
    }

    [Fact]
    public void Linked_order_cannot_use_single_owner_approval_or_silently_rebind_supplier_after_approval()
    {
        var f = Fixture(); Bind(f);
        Assert.Equal(PurchaseOrder.ServiceMembershipUnavailable, Assert.Throws<PurchasingRuleException>(() => f.Parent.Order.Approve(3, Checker, Now)).Code);
        Approve(f);
        Assert.Equal(PurchaseOrder.ServiceMembershipUnavailable, Assert.Throws<PurchasingRuleException>(() => f.Parent.Order.ReviseSupplier(
            4, Guid.NewGuid(), PurchaseOrderInvoiceHistory.None, ParentMaker, "SENTETIK correction", Now)).Code);
        Assert.Throws<PurchasingRuleException>(() => f.Parent.Order.BindServiceOrders(4, f.Parent.CompanyAccountId,
            [f.Service], [Selection(f.Service)], Now));
        Assert.Equal(f.Service.SupplierPartyId, f.Parent.Order.SupplierPartyId); Assert.Single(f.Parent.Order.ServiceMemberships);
        Assert.Empty(f.Parent.Order.SupplierRevisions);
    }

    [Theory]
    [InlineData("account")] [InlineData("line")]
    public void Approval_cannot_replace_the_account_or_full_child_line_membership_seen_at_binding(string changed)
    {
        var f = Fixture(); Bind(f); var child = f.Service;
        if (changed == "account") child = child with { CompanyAccountId = Guid.NewGuid() };
        else child = child with { Lines = [child.Lines[0], child.Lines[1] with { LineId = Guid.NewGuid() }] };
        Assert.Throws<ArgumentException>(() => f.Parent.Order.ApproveWithServiceOrders(3, f.Parent.CompanyAccountId,
            [child], Checker, Now, f.Service.Money.CurrencyId, new Dictionary<Guid, PurchaseOrderLineTheoreticalKilograms>()));
        Assert.Equal(PurchaseOrderStatus.Draft, f.Parent.Order.Status); Assert.Null(f.Parent.Order.Approval);
        Assert.Empty(f.Parent.Order.Acceptances);
    }

    [Fact]
    public void Legacy_create_body_and_hash_have_no_membership_admission_and_unlinked_approval_remains_native()
    {
        var f = Fixture();
        var request = new CreatePurchaseOrderRequest(f.Service.SupplierPartyId, f.Service.CompanyAccountId, null,
            f.Service.BusinessDate, []);
        var legacy = new { request.SupplierPartyId, request.CompanyAccountId, request.SourceRequestId, request.EffectiveOn, request.Lines };
        Assert.Equal(JsonSerializer.Serialize(legacy, PurchasingJson.Options), JsonSerializer.Serialize(request, PurchasingJson.Options));
        Assert.Equal(PurchasingRequestHash.Compute(PurchasingCommands.OrderCreateV1, legacy),
            PurchasingRequestHash.Compute(PurchasingCommands.OrderCreateV1, request));
        f.Parent.Order.Approve(2, Checker, Now);
        Assert.Equal((PurchaseOrderStatus.Approved, 3L), (f.Parent.Order.Status, f.Parent.Order.Version));
        Assert.Empty(f.Parent.Order.ServiceMemberships);
    }

    [Fact]
    public async Task Missing_owned_participant_never_calls_fence_or_reports_a_durable_success()
    {
        var f = Fixture(); var fences = 0;
        IPurchaseMixedOrderApprovalParticipantV1 participant = new UnconfiguredParticipant();
        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() => participant.ApproveWithinOwnerAsync(
            new(f.Parent, [f.Service], [Selection(f.Service)]), 2,
            new(Checker, PurchasingPermissionManifestV1.OrdersApprove, [], "SENTETIK-corr", null, "SENTETIK-key", "Web"), Now,
            _ => { fences++; return Task.CompletedTask; }));
        Assert.Equal(503, refusal.Status); Assert.Equal(0, fences);
        Assert.Equal(PurchaseOrderStatus.Draft, f.Parent.Order.Status); Assert.Equal(PurchaseServiceOrderStatus.Draft, f.Service.Status);
    }

    [Fact]
    public void Fresh_complete_child_selection_does_not_rewrite_the_original_binding_baseline()
    {
        var f = Fixture(); Bind(f); var baseline = f.Parent.Order.ServiceMemberships[0];
        var changed = f.Service with { Version = 2, Lines = [f.Service.Lines[0], f.Service.Lines[1] with { LineId = Guid.NewGuid() }] };
        Assert.Equal(PurchaseServiceOrder.VersionConflict, Assert.Throws<PurchaseServiceOrderException>(() => Approve(f with { Service = f.Service with { Version = 2 } })).Code);
        Assert.Equal(PurchaseOrderStatus.Draft, f.Parent.Order.Status);
        var approved = f.Parent.Order.ApproveSelectedServiceOrders(3, f.Parent.CompanyAccountId, [changed], [Selection(changed)],
            Checker, Now, changed.Money.CurrencyId, new Dictionary<Guid, PurchaseOrderLineTheoreticalKilograms>());
        Assert.Equal((4L, PurchaseOrderStatus.Approved), (f.Parent.Order.Version, f.Parent.Order.Status));
        Assert.Equal((3L, PurchaseServiceOrderStatus.Approved), (approved[0].Version, approved[0].Status));
        Assert.Same(baseline, Assert.Single(f.Parent.Order.ServiceMemberships));
        Assert.Equal(1L, baseline.PreparedVersion); Assert.Equal(f.Service.Lines.Select(x => x.LineId), baseline.LineIds);
    }

    [Theory]
    [InlineData("version")] [InlineData("line")] [InlineData("duplicate")]
    public void Fresh_selection_rejects_stale_or_partial_child_intent_before_mutating_parent(string changed)
    {
        var f = Fixture(); Bind(f); var selection = Selection(f.Service);
        if (changed == "version") selection = selection with { ExpectedVersion = 2 };
        if (changed == "line") selection = selection with { LineIds = [selection.LineIds[0]] };
        var failure = Record.Exception(() => f.Parent.Order.ApproveSelectedServiceOrders(3, f.Parent.CompanyAccountId, [f.Service],
            changed == "duplicate" ? [selection, selection] : [selection], Checker, Now, f.Service.Money.CurrencyId,
            new Dictionary<Guid, PurchaseOrderLineTheoreticalKilograms>()));
        Assert.True(failure is ArgumentException or PurchaseServiceOrderException, failure?.ToString());
        Assert.Equal((3L, PurchaseOrderStatus.Draft), (f.Parent.Order.Version, f.Parent.Order.Status)); Assert.Null(f.Parent.Order.Approval);
    }

    [Fact]
    public void Approved_mixed_date_only_schedule_preserves_native_approval_membership_and_child_amounts_without_reapproval()
    {
        var f = Fixture(); Bind(f);
        var children = Approve(f);
        var order = f.Parent.Order; var approval = order.Approval; var approvalVersion = order.ApprovalVersion;
        var members = JsonSerializer.Serialize(order.ServiceMemberships);
        var childBefore = JsonSerializer.Serialize(children);
        var money = order.Money; var line = order.Lines[0]; var quantity = line.Quantity;
        var nextDay = new DateOnly(2026, 12, 1); var laterDay = new DateOnly(2026, 12, 2);
        order.SetLineDeliverySchedule(4, line.Id,
            [new(Guid.NewGuid(), Quantity.Of(1m, quantity.Unit), nextDay),
             new(Guid.NewGuid(), Quantity.Of(3m, quantity.Unit), laterDay)], ParentMaker, Now.AddHours(1));
        Assert.Equal((5L, PurchaseOrderStatus.Approved), (order.Version, order.Status));
        Assert.Same(approval, order.Approval); Assert.Equal(approvalVersion, order.ApprovalVersion);
        Assert.Same(money, order.Money); Assert.Equal(quantity, line.Quantity);
        Assert.Equal(members, JsonSerializer.Serialize(order.ServiceMemberships));
        Assert.Equal(childBefore, JsonSerializer.Serialize(children));
        Assert.Equal(new[] { 1m, 3m }, line.DeliverySchedule.Select(x => x.Quantity.Value));
    }

    private static readonly PurchaseOrderLineApprovalLimits Limits = new(1_000m, 5_000m);

    [Fact]
    public void The_rate_question_counts_the_lines_of_a_bound_service_order_and_is_not_answered_without_them()
    {
        var f = Fixture(); Bind(f); var order = f.Parent.Order;
        Assert.Throws<PurchasingRuleException>(() => order.RateMovesExpenseLine());
        order.BindServiceOrderLines([f.Service]);
        Assert.True(order.RateMovesExpenseLine());
        order.BindServiceOrderLines([f.Service with { Lines = [.. f.Service.Lines.Select(line => line with { Rejected = true })] }]);
        Assert.False(order.RateMovesExpenseLine());
    }

    /// <summary>AG-031 part 5: the last line decision leaves the order to its own approval, which drops the refused service line.</summary>
    [Fact]
    public void The_lines_of_a_bound_service_order_are_decided_one_by_one_and_the_orders_approval_drops_the_refused_one()
    {
        var f = Fixture(); Bind(f); var order = f.Parent.Order; var (kept, refused) = (f.Service.Lines[0].LineId, f.Service.Lines[1].LineId);
        Assert.Throws<PurchasingRuleException>(() => Classify(f, kept)); // The service order has not been read.
        order.BindServiceOrderLines([f.Service]);
        Classify(f, kept); Classify(f, refused);
        Decide(f, order.Lines[0].Id, true); Decide(f, kept, true);
        Assert.False(order.AreLinesDecided(Limits, order.Money!.CurrencyId));
        Assert.Equal(PurchasingRuleCodes.OrderSameActor, Assert.Throws<PurchasingRuleException>(() => Decide(f, refused, true, ParentMaker)).Code);
        Assert.Equal(PurchaseOrderLineDecisionOutcome.Waiting, Decide(f, refused, false));
        Assert.Equal(PurchaseOrderStatus.Draft, order.Status);
        Assert.True(order.AreLinesDecided(Limits, order.Money.CurrencyId));
        Assert.Equal([refused], order.RejectedServiceLineIds(f.Service));
        // Its preparer does not complete it either.
        Assert.Equal(PurchasingRuleCodes.OrderSameActor, Assert.Throws<PurchasingRuleException>(() => Complete(f, ParentMaker)).Code);

        var child = Assert.Single(Complete(f));

        Assert.Equal((PurchaseOrderStatus.Approved, PurchaseServiceOrderStatus.Approved, false), (order.Status, child.Status, child.IsDropped));
        Assert.Equal([false, true], child.Lines.Select(line => line.Rejected));
        Assert.Equal(PurchaseServiceOrder.StateConflict, Assert.Throws<PurchaseServiceOrderException>(() => PurchaseServiceOrder.Accept(child, child.Version,
            Guid.NewGuid(), refused, 1m, child.BusinessDate, "SENTETIK-receiver", "SENTETIK", Now)).Code);
        Assert.Single(PurchaseServiceOrder.Accept(child, child.Version, Guid.NewGuid(), kept, 1m, child.BusinessDate, "SENTETIK-receiver", "SENTETIK", Now).Acceptances);
    }

    [Fact]
    public void One_refused_line_of_an_own_material_subcontract_drops_the_whole_document()
    {
        var f = Fixture(subcontract: true); Bind(f); var order = f.Parent.Order; order.BindServiceOrderLines([f.Service]);
        foreach (var line in f.Service.Lines) Classify(f, line.LineId);
        Decide(f, order.Lines[0].Id, true); Decide(f, f.Service.Lines[1].LineId, true);
        Assert.All(order.ApprovalLines().Where(line => line.Service is not null), line => Assert.True(order.RefusalDropsWholeDocument(line)));

        Decide(f, f.Service.Lines[0].LineId, false);

        Assert.True(order.AreLinesDecided(Limits, order.Money!.CurrencyId));
        Assert.True(order.LineDecisions[^1].Service!.WholeDocument);
        var child = Assert.Single(Complete(f));
        Assert.True(child.IsDropped);
        Assert.False(child.IsOpen);
        Assert.Equal(PurchaseOrderStatus.Approved, order.Status);
    }

    [Fact]
    public void An_edited_service_order_is_decided_again_and_an_order_with_no_approved_line_returns_to_its_preparer()
    {
        var f = Fixture(); Bind(f); var order = f.Parent.Order; order.BindServiceOrderLines([f.Service]);
        foreach (var line in f.Service.Lines) Classify(f, line.LineId);
        Decide(f, order.Lines[0].Id, false);
        foreach (var line in f.Service.Lines) if (line != f.Service.Lines[^1]) Decide(f, line.LineId, false);
        // The approver saw version 1: the lines of version 2 wait again.
        order.BindServiceOrderLines([f.Service with { Version = 2 }]);
        Assert.Equal(PurchaseOrderLineApprovalStep.Owner, order.NextLineApprovalStep(f.Service.Lines[0].LineId, Limits, order.Money!.CurrencyId));
        order.BindServiceOrderLines([f.Service]);

        Assert.Equal(PurchaseOrderLineDecisionOutcome.OrderRejected, Decide(f, f.Service.Lines[^1].LineId, false));

        Assert.Equal((PurchaseOrderStatus.Draft, Checker), (order.Status, order.Rejection!.RejectedBy));
        Assert.False(order.AreLinesDecided(Limits, order.Money.CurrencyId));
    }

    /// <summary>AG-031 review: nobody decides a line of a service order they prepared or revised, not even after another person's revision.</summary>
    [Fact]
    public void Who_prepared_or_revised_the_bound_service_order_never_decides_its_lines()
    {
        const string oldMaker = "SENTETIK-old-maker", taxEditor = "SENTETIK-tax-editor";
        var f = Fixture(subcontract: true); Bind(f); var order = f.Parent.Order; var line = f.Service.Lines[0].LineId;
        var first = f.Service with { PreparedBy = oldMaker };
        var taxed = f.Service with { Lines = [.. f.Service.Lines.Select(item => item with { Tax = item.Tax! with { Change = new("1", null, null, taxEditor, "SENTETIK", Now) } })] };
        order.BindServiceOrderLines([f.Service], [first, taxed]);
        Classify(f, line);
        foreach (var author in new[] { ServiceMaker, oldMaker, taxEditor, ParentMaker })
        foreach (var approved in new[] { true, false })
            Assert.Equal(PurchasingRuleCodes.OrderSameActor, Assert.Throws<PurchasingRuleException>(() => Decide(f, line, approved, author)).Code);
        Assert.Empty(order.LineDecisions);

        // Their document is not the order's goods line.
        Decide(f, order.Lines[0].Id, true, ServiceMaker);
        Decide(f, line, true);
        Assert.Equal(ServiceMaker, order.LineDecisions[^1].Service!.PreparedBy);
    }

    /// <summary>ALS-D165: A changes the supplier, B enters the service line's new price. B decides neither that line nor the order.</summary>
    [Fact]
    public void Who_prices_a_service_line_after_a_supplier_change_decides_neither_the_line_nor_the_order()
    {
        const string pricer = "SENTETIK-pricer";
        var f = Fixture(subcontract: true); Bind(f); var order = f.Parent.Order;
        var (changed, other) = (f.Service.Lines[0].LineId, f.Service.Lines[1].LineId);
        var revised = f.Service with { SupplierRevisionOrigin = new(order.Id, 5, new string('A', 64)),
            Lines = [.. f.Service.Lines.Select(line => line with { UnitPrice = null })] };
        var priced = PurchaseServiceOrder.SetSupplierRevisionPrices(revised, revised.Version, new Dictionary<Guid, decimal> { [changed] = 7m }, pricer, "SENTETIK", Now);
        priced = PurchaseServiceOrder.SetSupplierRevisionPrices(priced, priced.Version, new Dictionary<Guid, decimal> { [other] = 8m }, ServiceMaker, "SENTETIK", Now);
        order.BindServiceOrderLines([priced], [f.Service]);
        Classify(f, changed); Classify(f, other);

        foreach (var approved in new[] { true, false })
            Assert.Equal(PurchasingRuleCodes.OrderSameActor, Assert.Throws<PurchasingRuleException>(() => Decide(f, changed, approved, pricer)).Code);
        Assert.Equal(PurchasingRuleCodes.OrderSameActor, Assert.Throws<PurchasingRuleException>(() => order.RequireNotOneOfItsAuthors(pricer)).Code);
        Assert.Empty(order.LineDecisions);
        order.RequireNotOneOfItsAuthors(Checker);
        // The line somebody else priced is not theirs, and an independent person decides this one.
        Decide(f, other, true, pricer);
        Decide(f, changed, true);
    }

    /// <summary>ALS-D165: a new price of one service line leaves its sibling's approval; anything else about the document does not.</summary>
    [Fact]
    public void A_service_lines_approval_outlives_only_the_price_changes_of_its_siblings()
    {
        const string pricer = "SENTETIK-pricer";
        var f = Fixture(subcontract: true); Bind(f); var order = f.Parent.Order; order.BindServiceOrderLines([f.Service]);
        var (kept, changed) = (f.Service.Lines[0], f.Service.Lines[1]);
        Classify(f, kept.LineId); Classify(f, changed.LineId);
        Decide(f, kept.LineId, true); Decide(f, changed.LineId, true);
        var priced = Next(f.Service, changed with { UnitPrice = changed.UnitPrice + 1m, PricedBy = pricer });
        var back = Next(priced, changed);

        Assert.Equal((1, 0), Bound(priced, f.Service));
        Assert.Contains(pricer, order.AuthorsOf(Line(changed)));
        Assert.DoesNotContain(pricer, order.AuthorsOf(Line(kept)));
        // The same amount again is a new price too, and a version nobody can read is not taken as unchanged.
        Assert.Equal((1, 0), Bound(back, f.Service, priced));
        Assert.Equal((0, 0), Bound(back, f.Service));
        Assert.Equal((0, 0), Bound(Next(f.Service, changed with { Tax = changed.Tax! with { VatPercent = 1m } }), f.Service));
        Assert.Equal((0, 0), Bound(Next(f.Service, changed with { Quantity = changed.Quantity + 1m }), f.Service));
        Assert.Equal((0, 0), Bound(Next(f.Service, changed) with { ExpectedOutputs = [f.Service.ExpectedOutputs[0] with { ExpectedQuantityKg = 1m }] }, f.Service));
        Assert.Equal((0, 0), Bound(Next(f.Service, changed) with { SupplierPartyId = Guid.NewGuid() }, f.Service));

        static PurchaseServiceOrderState Next(PurchaseServiceOrderState before, PurchaseServiceLine line) => before with { Version = before.Version + 1,
            Lines = [.. before.Lines.Select(item => item.LineId == line.LineId ? line : item)] };
        PurchaseOrderApprovalLine Line(PurchaseServiceLine line) => order.FindApprovalLine(line.LineId)!;
        (int Kept, int Changed) Bound(PurchaseServiceOrderState now, params PurchaseServiceOrderState[] history)
        {
            order.BindServiceOrderLines([now], history);
            return (order.DecisionsOn(Line(kept)).Length, order.DecisionsOn(Line(changed)).Length);
        }
    }

    /// <summary>ALS-D158: goods may already be out with a service that was approved once or accepted in part, so no refusal drops it.</summary>
    [Theory]
    [InlineData("approved")]
    [InlineData("reopened by a price revision")]
    [InlineData("reopened by a tax revision")]
    [InlineData("accepted in part")]
    public void A_service_that_was_approved_once_or_started_is_not_dropped_by_a_refusal(string state)
    {
        var f = Fixture(subcontract: true); Bind(f); var order = f.Parent.Order; var line = f.Service.Lines[0];
        var (now, history) = state switch
        {
            "approved" => (f.Service with { Status = PurchaseServiceOrderStatus.Approved, ApprovedBy = Checker }, (PurchaseServiceOrderState[])[]),
            "reopened by a price revision" => (f.Service with { PriceRevision = 1 }, []),
            "reopened by a tax revision" => (f.Service with { Version = 3 }, [f.Service with { Version = 2, Status = PurchaseServiceOrderStatus.Approved, ApprovedBy = Checker }]),
            _ => (f.Service with { Version = 3, Lines = [line with { AcceptedQuantity = 1m }, f.Service.Lines[1]],
                Acceptances = [new(Guid.NewGuid(), line.LineId, 1m, f.Service.BusinessDate, "SENTETIK-receiver", "SENTETIK", Now, 3)] }, []),
        };
        order.BindServiceOrderLines([now], history);
        Classify(f, line.LineId);

        Assert.Equal(PurchasingRuleCodes.LineServiceStarted, Assert.Throws<PurchasingRuleException>(() => Decide(f, line.LineId, false)).Code);

        Assert.Empty(order.LineDecisions);
        Decide(f, line.LineId, true);
    }

    /// <summary>ALS-D158: the refusal decides the undecided sibling too, and the sibling is in no limit total any more.</summary>
    [Fact]
    public void Refusing_a_subcontract_line_whose_sibling_still_waits_drops_both_and_can_return_the_order()
    {
        var f = Fixture(subcontract: true); Bind(f); var order = f.Parent.Order; order.BindServiceOrderLines([f.Service]);
        var (refused, waiting) = (f.Service.Lines[0].LineId, f.Service.Lines[1].LineId);
        Classify(f, refused); Classify(f, waiting);
        Assert.Equal(16m, order.LineApprovalAmount(PurchaseOrderLineApprovalKind.Department, order.Money!.CurrencyId));
        Decide(f, order.Lines[0].Id, false);

        Assert.Equal(PurchaseOrderLineDecisionOutcome.OrderRejected, Decide(f, refused, false));

        Assert.Equal(0m, order.LineApprovalAmount(PurchaseOrderLineApprovalKind.Department, order.Money.CurrencyId));
        Assert.True(order.IsRejected(order.FindApprovalLine(waiting)!));
        Assert.Equal(Checker, order.Rejection!.RejectedBy);
    }

    private static void Classify(MixedFixture f, Guid line) => f.Parent.Order.ClassifyLine(f.Parent.Order.Version, line,
        PurchaseOrderLineApprovalKind.Department, Guid.NewGuid(), ParentMaker, Now);
    private static PurchaseOrderLineDecisionOutcome Decide(MixedFixture f, Guid line, bool approved, string actor = Checker) => f.Parent.Order.DecideLine(
        f.Parent.Order.Version, line, PurchaseOrderLineApprovalStep.Owner, approved, actor, approved ? null : "SENTETIK gerek yok", Now, Limits,
        f.Service.Money.CurrencyId, new Dictionary<Guid, PurchaseOrderLineTheoreticalKilograms>());
    private static IReadOnlyList<PurchaseServiceOrderState> Complete(MixedFixture f, string actor = Checker) => f.Parent.Order.ApproveWithServiceOrders(
        f.Parent.Order.Version, f.Parent.CompanyAccountId, [f.Service], actor, Now, f.Service.Money.CurrencyId, new Dictionary<Guid, PurchaseOrderLineTheoreticalKilograms>());

    private sealed class UnconfiguredParticipant : IPurchaseMixedOrderApprovalParticipantV1 { }
    private static PurchaseOrderServiceSelection Selection(PurchaseServiceOrderState service) => new(service.OrderId, service.Version, service.Lines.Select(x => x.LineId).ToArray());
    private static void Bind(MixedFixture f, IReadOnlyList<PurchaseOrderServiceSelection>? selections = null) =>
        PurchaseMixedOrderBindingV1.Bind(new(f.Parent, [f.Service], selections ?? [Selection(f.Service)]), 2, Now);
    private static IReadOnlyList<PurchaseServiceOrderState> Approve(MixedFixture f, string actor = Checker) =>
        f.Parent.Order.ApproveWithServiceOrders(3, f.Parent.CompanyAccountId, [f.Service], actor, Now, f.Service.Money.CurrencyId,
            new Dictionary<Guid, PurchaseOrderLineTheoreticalKilograms>());
    private sealed record MixedFixture(StoredPurchaseOrder Parent, PurchaseServiceOrderState Service);
    private static MixedFixture Fixture(bool subcontract = false)
    {
        var company = Guid.NewGuid(); var supplier = Guid.NewGuid(); var account = Guid.NewGuid(); var currency = Guid.NewGuid();
        var money = PurchaseOrderMoney.Of(currency, "TRY", Guid.NewGuid(), 1, 2, 4);
        var parent = PurchaseOrder.Create(Guid.NewGuid(), company, supplier, money, Now, ParentMaker);
        parent.AddLine(1, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Quantity.Of(4m, QuantityUnit.Kilogram), Now);
        PurchaseServiceLine Line() => new(Guid.NewGuid(), Guid.NewGuid(), 1, "SENTETIK service", Guid.NewGuid(), "kg", Guid.NewGuid(), 1, 3, 4m, 2m, 0m,
            subcontract ? new(true, 20m, null, false, null, null, 1) : null);
        var service = PurchaseServiceOrder.Create(new(company, Guid.NewGuid(), 1, subcontract ? PurchaseServiceOrderKind.OwnMaterialSubcontract : PurchaseServiceOrderKind.ServicePurchase,
            PurchaseServiceOrderStatus.Draft, supplier, account, "1", "1", new(2026, 11, 28), ServiceMaker, null, Now, Now,
            new(currency, "TRY", money.ProfileId, 1, 2, 4), [Line(), Line()],
            subcontract ? [new(Guid.NewGuid(), "1", Guid.NewGuid(), "1", 10m)] : [], subcontract ? [new(Guid.NewGuid(), "1", 9m)] : [], [], "SENTETIK-SERVICE-1"));
        return new(new(parent, account, service.BusinessDate, new Dictionary<Guid, string>()), service);
    }
}
