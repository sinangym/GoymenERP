using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>
/// KLN-D130 (Sinan #1189 7698644929): the approver rejects a Draft order with a required reason and it returns to its preparer with
/// a rejection mark (the last rejection only); a marked order is not approvable. Any change clears the mark, and so does the preparer's
/// unchanged resubmission. The rejecter is never the preparer (the approve rule).
/// </summary>
public sealed class PurchaseOrderRejectionTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 9, 0, 0, TimeSpan.FromHours(3));
    private static readonly DateOnly D1 = new(2026, 12, 20);
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Supplier = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid KgUnit = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid Functional = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid Dollar = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly Guid Profile = Guid.Parse("88888888-8888-4888-8888-888888888888");
    private const string Preparer = "SENTETIK-hazirlayan";
    private const string Approver = "SENTETIK-onaylayan";
    private const string Reason = "SENTETIK fiyat teyidi eksik";

    private static Quantity Kg(decimal value) => Quantity.Of(value, QuantityUnit.Kilogram);

    private static string CodeOf(Action action) => Assert.Throws<PurchasingRuleException>(action).Code;

    private static PurchaseOrder DraftWithLine(string? preparedBy = Preparer, PurchaseOrderMoney? money = null)
    {
        var order = PurchaseOrder.Create(Guid.NewGuid(), Company, Supplier, money, T0, preparedBy);
        order.AddLine(1, Guid.NewGuid(), Guid.NewGuid(), KgUnit, Kg(100m), T0);
        return order;
    }

    private static PurchaseOrder Rejected(PurchaseOrderMoney? money = null)
    {
        var order = DraftWithLine(Preparer, money);
        order.Reject(2, Approver, Reason, T0.AddHours(1));
        return order;
    }

    [Fact]
    public void An_approver_rejects_a_draft_with_a_reason_and_the_order_stays_a_draft_with_the_mark_and_one_version_step()
    {
        var order = DraftWithLine();

        order.Reject(2, Approver, Reason, T0.AddHours(1));

        Assert.Equal((PurchaseOrderStatus.Draft, 3L), (order.Status, order.Version));
        Assert.Equal(new PurchaseOrderRejection(Approver, T0.AddHours(1).ToUniversalTime(), Reason), order.Rejection);
        Assert.Equal(TimeSpan.Zero, order.Rejection!.RejectedAtUtc.Offset);
        Assert.Null(order.Approval);
        var step = Assert.Single(order.ApprovalReturns);
        Assert.Equal(new PurchaseOrderApprovalReturn(3, PurchaseOrderApprovalReturnKind.Rejected, Approver, T0.AddHours(1).ToUniversalTime(), Reason), step);
        // No share moves: a rejection has no stock, posting or accounting effect.
        var line = Assert.Single(order.Lines);
        Assert.Equal((100m, 0m, 0m, 0m), (line.Quantity.Value, line.AcceptedQuantity.Value, line.CancelledQuantity.Value, line.ClosedQuantity.Value));
    }

    [Fact]
    public void A_marked_order_is_not_approved_and_not_rejected_again()
    {
        var order = Rejected();

        Assert.Equal(PurchasingRuleCodes.OrderRejected, CodeOf(() => order.Approve(3, Approver, T0.AddHours(2))));
        Assert.Equal(PurchasingRuleCodes.OrderRejected, CodeOf(() => order.Approve(3, Approver, T0.AddHours(2), Functional)));
        Assert.Equal(PurchasingRuleCodes.OrderRejected, CodeOf(() => order.Approve(3, Approver, T0.AddHours(2), Functional,
            new Dictionary<Guid, PurchaseOrderLineTheoreticalKilograms>())));
        Assert.Equal(PurchasingRuleCodes.OrderRejected, CodeOf(() => order.Reject(3, Approver, "ikinci ret", T0.AddHours(2))));
        Assert.Equal((PurchaseOrderStatus.Draft, 3L), (order.Status, order.Version));
        Assert.Equal(Reason, order.Rejection!.Reason);
    }

    [Fact]
    public void The_preparer_resubmits_unchanged_the_mark_is_cleared_and_the_order_is_approvable_again()
    {
        var order = Rejected();

        order.Resubmit(3, Preparer, T0.AddHours(2));

        Assert.Equal((PurchaseOrderStatus.Draft, 4L), (order.Status, order.Version));
        Assert.Null(order.Rejection);
        Assert.Equal([PurchaseOrderApprovalReturnKind.Rejected, PurchaseOrderApprovalReturnKind.Resubmitted],
            order.ApprovalReturns.Select(step => step.Kind));
        Assert.Null(order.ApprovalReturns[^1].Reason);
        order.Approve(4, Approver, T0.AddHours(3));
        Assert.Equal(PurchaseOrderStatus.Approved, order.Status);
    }

    [Fact]
    public void Only_the_recorded_preparer_resubmits_and_only_while_the_mark_is_on()
    {
        var order = Rejected();
        Assert.Equal(PurchasingRuleCodes.OrderNotPreparer, CodeOf(() => order.Resubmit(3, Approver, T0)));
        // Ordinal, as the database's binary collation: a case variant is another actor.
        Assert.Equal(PurchasingRuleCodes.OrderNotPreparer, CodeOf(() => order.Resubmit(3, Preparer.ToUpperInvariant(), T0)));
        Assert.Equal(3L, order.Version);
        Assert.NotNull(order.Rejection);

        var unmarked = DraftWithLine();
        Assert.Equal(PurchasingRuleCodes.OrderNotRejected, CodeOf(() => unmarked.Resubmit(2, Preparer, T0)));
        Assert.Equal(2L, unmarked.Version);
    }

    [Fact]
    public void The_preparer_cannot_reject_their_own_order_and_an_unknown_preparer_is_refused()
    {
        var order = DraftWithLine();
        Assert.Equal(PurchasingRuleCodes.OrderSameActor, CodeOf(() => order.Reject(2, Preparer, Reason, T0)));
        Assert.Equal((2L, (PurchaseOrderRejection?)null), (order.Version, order.Rejection));

        var unknown = DraftWithLine(preparedBy: null);
        Assert.Equal(PurchasingRuleCodes.OrderMakerUnknown, CodeOf(() => unknown.Reject(2, Approver, Reason, T0)));
        Assert.Equal(2L, unknown.Version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_rejection_needs_a_reason(string? reason)
    {
        var order = DraftWithLine();

        Assert.Equal(PurchasingRuleCodes.OrderRejectionReasonRequired, CodeOf(() => order.Reject(2, Approver, reason, T0)));
        Assert.Equal((2L, (PurchaseOrderRejection?)null), (order.Version, order.Rejection));
    }

    [Fact]
    public void A_reason_longer_than_the_bound_is_refused_and_not_cut()
    {
        var order = DraftWithLine();

        Assert.Equal(PurchasingRuleCodes.OrderRejectionReasonTooLong,
            CodeOf(() => order.Reject(2, Approver, new string('x', PurchaseOrder.MaximumReasonLength + 1), T0)));
        order.Reject(2, Approver, new string('x', PurchaseOrder.MaximumReasonLength), T0);
        Assert.Equal(PurchaseOrder.MaximumReasonLength, order.Rejection!.Reason.Length);
    }

    [Fact]
    public void Only_a_draft_is_rejected_or_resubmitted_and_a_stale_version_is_a_conflict()
    {
        var approved = DraftWithLine();
        approved.Approve(2, Approver, T0);

        Assert.Equal(PurchasingRuleCodes.OrderNotDraft, CodeOf(() => approved.Reject(3, Approver, Reason, T0)));
        Assert.Equal(PurchasingRuleCodes.OrderNotDraft, CodeOf(() => approved.Resubmit(3, Preparer, T0)));
        Assert.Throws<PurchasingVersionConflictException>(() => DraftWithLine().Reject(1, Approver, Reason, T0));
        Assert.Throws<PurchasingVersionConflictException>(() => Rejected().Resubmit(2, Preparer, T0));
    }

    [Fact]
    public void Changing_the_exchange_rate_of_a_marked_order_clears_the_mark()
    {
        var order = Rejected(PurchaseOrderMoney.Of(Dollar, "USD", Profile, 1, 2));

        order.SetExchangeRate(3, new PurchaseOrderExchangeRate(35m, Functional, PurchaseOrderExchangeRateKind.TcmbForexSelling,
            D1, PurchaseOrderExchangeRateSource.Manual, null), Preparer, null, T0.AddHours(2));

        Assert.Equal(4L, order.Version);
        Assert.Null(order.Rejection);
        Assert.Single(order.ApprovalReturns);
    }

    [Fact]
    public void A_new_delivery_schedule_on_a_marked_order_clears_the_mark()
    {
        var order = Rejected();
        var line = Assert.Single(order.Lines);

        order.SetLineDeliverySchedule(3, line.Id, [new PurchaseOrderDeliverySliceInput(Guid.NewGuid(), Kg(100m), D1)], Preparer, T0.AddHours(2));

        Assert.Equal(4L, order.Version);
        Assert.Null(order.Rejection);
    }

    [Fact]
    public void Adding_or_breaking_down_a_line_on_a_marked_order_clears_the_mark()
    {
        var added = Rejected();
        added.AddLine(3, Guid.NewGuid(), Guid.NewGuid(), KgUnit, Kg(5m), T0.AddHours(2));
        Assert.Equal((4L, (PurchaseOrderRejection?)null), (added.Version, added.Rejection));

        var broken = Rejected();
        broken.BreakDown(3, Assert.Single(broken.Lines).Id, Guid.NewGuid(), Guid.NewGuid(), Kg(25m), T0.AddHours(2));
        Assert.Equal((4L, (PurchaseOrderRejection?)null), (broken.Version, broken.Rejection));
        broken.Approve(4, Approver, T0.AddHours(3));
        Assert.Equal(PurchaseOrderStatus.Approved, broken.Status);
    }

    [Fact]
    public void A_cleared_order_can_be_rejected_again_and_the_mark_is_the_last_rejection_only()
    {
        var order = Rejected();
        order.Resubmit(3, Preparer, T0.AddHours(2));

        order.Reject(4, "SENTETIK-ikinci-onaylayan", "ikinci gerekce", T0.AddHours(3));

        Assert.Equal(new PurchaseOrderRejection("SENTETIK-ikinci-onaylayan", T0.AddHours(3).ToUniversalTime(), "ikinci gerekce"), order.Rejection);
        Assert.Equal([3L, 4L, 5L], order.ApprovalReturns.Select(step => step.OrderVersionAfter));
    }
}
