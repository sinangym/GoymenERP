using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;

namespace GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;

/// <summary>
/// AG-177 (ALS-D114, R18 decision 5): how one receipt was judged when it was entered — what was expected, how much was above it, how
/// much of that is above the order line itself, the outcome, the explicit slice link and, on a kilogram line, the Ayarlar thresholds
/// in force. It is stored as a snapshot beside the receipt and never recomputed with later thresholds. The quantities are in the
/// line's unit.
/// </summary>
public sealed record GoodsReceiptOverdeliveryJudgement(GoodsReceiptOverdeliveryOutcome Outcome, decimal ExpectedQuantity,
    decimal ExcessQuantity, decimal LineExcessQuantity, GoodsReceiptSliceLink? SliceLink, GoodsReceiptOverdeliveryPolicy? Policy)
{
    public GoodsReceiptExpectationBasis Basis => SliceLink is null ? GoodsReceiptExpectationBasis.OrderLine : GoodsReceiptExpectationBasis.DeliverySlice;

    /// <summary>True when the receipt waits for the separate overdelivery approval (ALS-D116).</summary>
    public bool ApprovalRequired => Outcome == GoodsReceiptOverdeliveryOutcome.ApprovalRequired;

    /// <summary>
    /// Judges a whole receipt (every label together) against the order as it is now. A closed line is not overdelivered: it takes no
    /// receipt until it is reopened, as before.
    /// </summary>
    public static GoodsReceiptOverdeliveryJudgement Judge(PurchaseOrder order, Guid lineId, Quantity received,
        GoodsReceiptSliceLink? link, GoodsReceiptOverdeliveryPolicy? policy)
    {
        var expectation = Expect(order, lineId, link);
        var outcome = GoodsReceiptOverdelivery.Evaluate(expectation, received, policy);
        return new(outcome, expectation.Expected.Value, expectation.ExcessOf(received).Value, expectation.LineExcessOf(received).Value, link,
            received.Unit == QuantityUnit.Kilogram ? policy : null);
    }

    /// <summary>
    /// True when the receipt still fits what was judged: against the order as it is now, neither excess is larger than the recorded
    /// one. Another receipt may have come in while this one waited; what an approver never saw is not approved.
    /// </summary>
    public bool StillCovers(PurchaseOrder order, Guid lineId, Quantity received)
    {
        var expectation = Expect(order, lineId, SliceLink);
        return expectation.ExcessOf(received).Value <= ExcessQuantity && expectation.LineExcessOf(received).Value <= LineExcessQuantity;
    }

    private static GoodsReceiptExpectation Expect(PurchaseOrder order, Guid lineId, GoodsReceiptSliceLink? link)
    {
        ArgumentNullException.ThrowIfNull(order);
        var line = order.Lines.Single(candidate => candidate.Id == lineId);
        var general = line.ParentLineId is { } parentId ? order.Lines.Single(candidate => candidate.Id == parentId) : line;
        if (line.IsClosed || general.IsClosed)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.AcceptanceExceedsRemaining, "Kapalı satır kabul almaz; önce yeniden açılmalıdır.");
        }

        return GoodsReceiptExpectation.Resolve(line.RemainingQuantity, link, link is null ? null : order.GoodsReceiptScheduleOf(lineId));
    }
}
