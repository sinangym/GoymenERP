using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// inceleme (AG-043, ASSUMPTION-AG043-REFUND-1): proposal and approval take one refund off the account's advances by the same
/// spread, in link order, each advance at most its unallocated part — so the total usable is the advances less the refund once.
/// </summary>
public sealed class FinanceSupplierAdvanceRefundShareTests
{
    private static FinanceExactDecimalText D(string text)
    {
        Assert.True(FinanceExactDecimalText.TryParseNonNegative(text, out var value));
        return value;
    }

    [Fact]
    public void One_refund_is_spread_over_two_advances_once_in_link_order()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var shares = FinanceSupplierAdvanceServiceV1.SpreadRefund([(first, D("100000.00")), (second, D("100000.00"))],
            D("100000.00"));
        Assert.Equal(0, shares[first].CompareTo(D("100000.00")));
        Assert.True(shares[second].IsZero);
    }

    [Fact]
    public void A_refund_larger_than_one_advance_spills_into_the_next_and_never_beyond_the_advances()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var shares = FinanceSupplierAdvanceServiceV1.SpreadRefund([(first, D("60000.00")), (second, D("100000.00"))],
            D("250000.00"));
        Assert.Equal(0, shares[first].CompareTo(D("60000.00")));
        Assert.Equal(0, shares[second].CompareTo(D("100000.00")));
    }

    [Fact]
    public void Review_A_example_the_refund_stays_on_the_first_advance_so_the_second_is_usable_in_full()
    {
        // P3-7: A 200,000.00 and B 100,000.00, refund 100,000.00 — A carries the refund, B's 100,000.00 is usable.
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var shares = FinanceSupplierAdvanceServiceV1.SpreadRefund([(a, D("200000.00")), (b, D("100000.00"))], D("100000.00"));
        Assert.Equal(0, shares[a].CompareTo(D("100000.00")));
        Assert.True(shares[b].IsZero);
    }

    [Fact]
    public void No_refund_leaves_every_advance_whole()
    {
        var only = Guid.NewGuid();
        Assert.True(FinanceSupplierAdvanceServiceV1.SpreadRefund([(only, D("1.00"))], D("0.00"))[only].IsZero);
    }
}
