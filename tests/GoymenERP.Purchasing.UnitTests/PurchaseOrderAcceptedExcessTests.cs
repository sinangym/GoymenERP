using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>AG-177: the accepted excess on the order line — never beyond what was let through, undone first, never new supply.</summary>
public sealed class PurchaseOrderAcceptedExcessTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

    private static Quantity Kg(decimal value) => Quantity.Of(value, QuantityUnit.Kilogram);

    private static (PurchaseOrder Order, PurchaseOrderLine Line) Approved()
    {
        var order = PurchaseOrder.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Now, "maker");
        var line = order.AddLine(order.Version, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Kg(100), Now);
        order.Approve(order.Version, "checker", Now);
        return (order, line);
    }

    [Fact]
    public void An_excess_is_accepted_only_up_to_what_was_let_through()
    {
        var (order, line) = Approved();
        foreach (var permitted in new Quantity?[] { null, Kg(0), Kg(4.999m) })
        {
            Assert.Equal(PurchasingRuleCodes.AcceptanceExceedsRemaining, Assert.Throws<PurchasingRuleException>(() =>
                order.RecordAcceptance(order.Version, Guid.NewGuid(), line.Id, Kg(105), Now, permitted)).Code);
        }

        order.RecordAcceptance(order.Version, Guid.NewGuid(), line.Id, Kg(105), Now, Kg(5));

        Assert.Equal((Kg(105), Kg(5), Kg(0), Kg(100)), (line.AcceptedQuantity, line.AcceptedExcessQuantity, line.RemainingQuantity, line.Quantity));
    }

    [Fact]
    public void Undoing_an_overdelivery_takes_the_excess_back_first_and_opens_only_the_ordered_part()
    {
        var (order, line) = Approved();
        var acceptance = Guid.NewGuid();
        order.RecordAcceptance(order.Version, acceptance, line.Id, Kg(105), Now, Kg(5));

        var first = order.AdjustReceipt(order.Version, Guid.NewGuid(), acceptance, Kg(3), false, false, "operator", "SENTETIK", Now);
        Assert.Equal((Kg(2), Kg(0), Kg(0)), (line.AcceptedExcessQuantity, line.RemainingQuantity, first.NetOpenedQuantity));

        var second = order.AdjustReceipt(order.Version, Guid.NewGuid(), acceptance, Kg(10), false, false, "operator", "SENTETIK", Now);
        Assert.Equal((Kg(0), Kg(8), Kg(8)), (line.AcceptedExcessQuantity, line.RemainingQuantity, second.NetOpenedQuantity));
    }

    [Fact]
    public void A_closed_line_takes_no_excess()
    {
        var (order, line) = Approved();
        order.CloseLine(order.Version, line.Id, "buyer", "SENTETIK", Now);

        Assert.Equal(PurchasingRuleCodes.AcceptanceExceedsRemaining, Assert.Throws<PurchasingRuleException>(() =>
            order.RecordAcceptance(order.Version, Guid.NewGuid(), line.Id, Kg(1), Now, Kg(1))).Code);
        Assert.Equal(PurchasingRuleCodes.AcceptanceExceedsRemaining, Assert.Throws<PurchasingRuleException>(() =>
            GoodsReceiptOverdeliveryJudgement.Judge(order, line.Id, Kg(1), null, new(1m, 2m, 1))).Code);
    }

    [Fact]
    public void A_linked_receipt_fills_and_locks_its_own_slice()
    {
        var (order, line) = Approved();
        var first = new PurchaseOrderDeliverySliceInput(Guid.NewGuid(), Kg(40), new DateOnly(2026, 12, 28));
        var second = new PurchaseOrderDeliverySliceInput(Guid.NewGuid(), Kg(60), new DateOnly(2027, 1, 11));
        order.SetLineDeliverySchedule(order.Version, line.Id, [first, second], "planner", Now);
        var schedule = order.Version;
        order.RecordAcceptance(order.Version, Guid.NewGuid(), line.Id, Kg(60), Now, null, new(second.SliceId, schedule));

        Assert.Equal(Kg(60), order.GoodsReceiptScheduleOf(line.Id).ReceivedBySlice[second.SliceId]);
        Assert.Equal(GoodsReceiptOverdeliveryRuleCodes.SliceConsumed, Assert.Throws<PurchasingRuleException>(() =>
            GoodsReceiptOverdeliveryJudgement.Judge(order, line.Id, Kg(1), new(second.SliceId, schedule), new(1m, 2m, 1))).Code);
        // The received second slice is locked; the first, still open, may move.
        Assert.Equal(PurchasingRuleCodes.ScheduleReceivedPortionLocked, Assert.Throws<PurchasingRuleException>(() =>
            order.SetLineDeliverySchedule(order.Version, line.Id, [first, second with { DeliveryDate = new DateOnly(2027, 1, 12) }], "planner", Now)).Code);
        order.SetLineDeliverySchedule(order.Version, line.Id, [first with { DeliveryDate = new DateOnly(2026, 12, 29) }, second], "planner", Now);
        Assert.Equal(GoodsReceiptOverdeliveryRuleCodes.SliceStale, Assert.Throws<PurchasingRuleException>(() =>
            GoodsReceiptOverdeliveryJudgement.Judge(order, line.Id, Kg(1), new(first.SliceId, schedule), new(1m, 2m, 1))).Code);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_batch_posts_with_the_last_missing_decision_only(bool overdeliveryFirst)
    {
        var batch = new PurchaseGoodsReceiptBatch(Guid.NewGuid(), PurchaseGoodsReceiptBatchStatus.PendingApproval, 1, "maker", true, true);
        var (first, last) = overdeliveryFirst
            ? (PurchaseGoodsReceiptBatchDecisionKind.Overdelivery, PurchaseGoodsReceiptBatchDecisionKind.Variance)
            : (PurchaseGoodsReceiptBatchDecisionKind.Variance, PurchaseGoodsReceiptBatchDecisionKind.Overdelivery);

        batch.Approve(1, "checker", first);
        Assert.Equal(PurchaseGoodsReceiptBatchStatus.PendingApproval, batch.Status);
        Assert.Equal(PurchaseGoodsReceiptBatchRuleCodes.NotPending, Assert.Throws<PurchasingRuleException>(() => batch.Approve(2, "checker", first)).Code);
        batch.Approve(2, "checker", last);
        Assert.Equal((PurchaseGoodsReceiptBatchStatus.Posted, 3L), (batch.Status, batch.Version));
    }
}
