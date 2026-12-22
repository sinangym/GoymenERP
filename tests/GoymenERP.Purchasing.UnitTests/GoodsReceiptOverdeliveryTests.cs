using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>AG-177 (ALS-D114, R18 decision 5): the overdelivery rule and the quantity a receipt is measured against.</summary>
public sealed class GoodsReceiptOverdeliveryTests
{
    private const long ScheduleVersion = 4;
    private static readonly Guid SliceA = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
    private static readonly Guid SliceB = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
    private static readonly GoodsReceiptOverdeliveryPolicy OneAndTwo = new(1m, 2m, 7);

    private static Quantity Kg(decimal value) => Quantity.Of(value, QuantityUnit.Kilogram);

    private static string CodeOf(Action action) => Assert.Throws<PurchasingRuleException>(action).Code;

    private static GoodsReceiptSchedule Schedule(decimal receivedOnA = 0m) => new(ScheduleVersion,
        [new(SliceA, 1, Kg(4_000m), new DateOnly(2026, 12, 28)), new(SliceB, 2, Kg(6_000m), new DateOnly(2027, 1, 11))],
        receivedOnA == 0m ? new Dictionary<Guid, Quantity>() : new Dictionary<Guid, Quantity> { [SliceA] = Kg(receivedOnA) });

    private static GoodsReceiptExpectation Unlinked(decimal remaining) => GoodsReceiptExpectation.Resolve(Kg(remaining), null, Schedule());

    [Theory]
    [InlineData(10_000, GoodsReceiptOverdeliveryOutcome.None)]
    [InlineData(10_050, GoodsReceiptOverdeliveryOutcome.Silent)]
    [InlineData(10_099.999, GoodsReceiptOverdeliveryOutcome.Silent)]
    [InlineData(10_100, GoodsReceiptOverdeliveryOutcome.Silent)]
    [InlineData(10_100.001, GoodsReceiptOverdeliveryOutcome.Warning)]
    [InlineData(10_150, GoodsReceiptOverdeliveryOutcome.Warning)]
    [InlineData(10_199.999, GoodsReceiptOverdeliveryOutcome.Warning)]
    [InlineData(10_200, GoodsReceiptOverdeliveryOutcome.Warning)]
    [InlineData(10_200.001, GoodsReceiptOverdeliveryOutcome.ApprovalRequired)]
    [InlineData(10_250, GoodsReceiptOverdeliveryOutcome.ApprovalRequired)]
    public void Kilogram_excess_follows_the_two_thresholds_inclusive(double received, GoodsReceiptOverdeliveryOutcome expected) =>
        Assert.Equal(expected, GoodsReceiptOverdelivery.Evaluate(Unlinked(10_000m), Kg((decimal)received), OneAndTwo));

    [Fact]
    public void Thresholds_come_from_the_policy_and_are_not_fixed()
    {
        Assert.Equal(GoodsReceiptOverdeliveryOutcome.ApprovalRequired,
            GoodsReceiptOverdelivery.Evaluate(Unlinked(10_000m), Kg(10_150m), new(0.5m, 1m, 8)));
        Assert.Equal(GoodsReceiptOverdeliveryOutcome.Silent,
            GoodsReceiptOverdelivery.Evaluate(Unlinked(10_000m), Kg(10_250m), new(3m, 5m, 9)));
    }

    [Theory]
    [InlineData(4_000)]
    [InlineData(10_000)]
    [InlineData(10_001)]
    public void A_kilogram_delivery_without_usable_thresholds_is_refused_even_when_nothing_is_in_excess(double received)
    {
        string Refusal(GoodsReceiptOverdeliveryPolicy? policy) =>
            CodeOf(() => GoodsReceiptOverdelivery.Evaluate(Unlinked(10_000m), Kg((decimal)received), policy));
        Assert.Equal(GoodsReceiptOverdeliveryRuleCodes.PolicyMissing, Refusal(null));
        foreach (var policy in new GoodsReceiptOverdeliveryPolicy[] { new(2m, 1m, 1), new(-1m, 2m, 1), new(1m, 101m, 1), new(1m, 2m, 0) })
        {
            Assert.Equal(GoodsReceiptOverdeliveryRuleCodes.PolicyInvalid, Refusal(policy));
        }
    }

    [Fact]
    public void A_piece_delivery_does_not_need_the_thresholds()
    {
        var expectation = GoodsReceiptExpectation.Resolve(Quantity.Of(1_000m, QuantityUnit.Piece), null, null);
        Assert.Equal(GoodsReceiptOverdeliveryOutcome.None, GoodsReceiptOverdelivery.Evaluate(expectation, Quantity.Of(1_000m, QuantityUnit.Piece), null));
        Assert.Equal(GoodsReceiptOverdeliveryOutcome.ApprovalRequired,
            GoodsReceiptOverdelivery.Evaluate(expectation, Quantity.Of(1_001m, QuantityUnit.Piece), null));
    }

    [Fact]
    public void The_smallest_excess_piece_needs_approval()
    {
        var expectation = GoodsReceiptExpectation.Resolve(Quantity.Of(1_000m, QuantityUnit.Piece), null, null);
        Assert.Equal(GoodsReceiptOverdeliveryOutcome.None,
            GoodsReceiptOverdelivery.Evaluate(expectation, Quantity.Of(1_000m, QuantityUnit.Piece), OneAndTwo));
        Assert.Equal(GoodsReceiptOverdeliveryOutcome.ApprovalRequired,
            GoodsReceiptOverdelivery.Evaluate(expectation, Quantity.Of(1_001m, QuantityUnit.Piece), OneAndTwo));
    }

    [Fact]
    public void A_linked_full_slice_has_no_difference_while_an_unlinked_receipt_expects_the_line()
    {
        var linked = GoodsReceiptExpectation.Resolve(Kg(10_000m), new(SliceA, ScheduleVersion), Schedule());
        Assert.Equal((GoodsReceiptExpectationBasis.DeliverySlice, Kg(4_000m), Kg(10_000m)), (linked.Basis, linked.Expected, linked.LineRemaining));
        Assert.Equal(GoodsReceiptOverdeliveryOutcome.None, GoodsReceiptOverdelivery.Evaluate(linked, Kg(4_000m), OneAndTwo));

        var unlinked = Unlinked(10_000m);
        Assert.Equal((GoodsReceiptExpectationBasis.OrderLine, Kg(6_000m)), (unlinked.Basis, unlinked.Expected.Subtract(Kg(4_000m))));
    }

    [Fact]
    public void A_partly_received_slice_expects_only_its_rest()
    {
        var rest = GoodsReceiptExpectation.Resolve(Kg(8_500m), new(SliceA, ScheduleVersion), Schedule(receivedOnA: 1_500m));
        Assert.Equal(Kg(2_500m), rest.Expected);
        Assert.Equal(GoodsReceiptOverdeliveryOutcome.None, GoodsReceiptOverdelivery.Evaluate(rest, Kg(2_500m), OneAndTwo));
        Assert.Equal(GoodsReceiptOverdeliveryOutcome.ApprovalRequired, GoodsReceiptOverdelivery.Evaluate(rest, Kg(2_600m), OneAndTwo));
    }

    [Fact]
    public void An_unknown_stale_or_consumed_link_is_never_read_as_no_link()
    {
        void Resolve(GoodsReceiptSliceLink link, GoodsReceiptSchedule? schedule) => GoodsReceiptExpectation.Resolve(Kg(10_000m), link, schedule);
        Assert.Equal(GoodsReceiptOverdeliveryRuleCodes.SliceUnknown, CodeOf(() => Resolve(new(Guid.NewGuid(), ScheduleVersion), Schedule())));
        Assert.Equal(GoodsReceiptOverdeliveryRuleCodes.SliceUnknown, CodeOf(() => Resolve(new(SliceA, ScheduleVersion), null)));
        Assert.Equal(GoodsReceiptOverdeliveryRuleCodes.SliceStale, CodeOf(() => Resolve(new(SliceA, ScheduleVersion - 1), Schedule())));
        Assert.Equal(GoodsReceiptOverdeliveryRuleCodes.SliceConsumed,
            CodeOf(() => Resolve(new(SliceA, ScheduleVersion), Schedule(receivedOnA: 4_000m))));
    }

    [Fact]
    public void A_slice_link_does_not_hide_an_excess_over_the_order_line()
    {
        // 8.000 kg came without a link: slice A still expects 4.000 kg, the line only 2.000 kg.
        var linked = GoodsReceiptExpectation.Resolve(Kg(2_000m), new(SliceA, ScheduleVersion), Schedule());
        Assert.Equal(GoodsReceiptOverdeliveryOutcome.ApprovalRequired, GoodsReceiptOverdelivery.Evaluate(linked, Kg(4_000m), OneAndTwo));
        // A line with nothing left: every further kilogram waits for approval, so small excesses cannot be repeated silently.
        Assert.Equal(GoodsReceiptOverdeliveryOutcome.ApprovalRequired, GoodsReceiptOverdelivery.Evaluate(Unlinked(0m), Kg(1m), OneAndTwo));
    }
}
