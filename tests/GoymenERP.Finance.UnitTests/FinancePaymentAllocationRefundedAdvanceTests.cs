using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Finance.UnitTests;

/// <summary>FNS-D262: a manual allocation of an advance uses at most its unallocated part less its refund share.</summary>
public sealed class FinancePaymentAllocationRefundedAdvanceTests
{
    [Theory]
    [InlineData("1000.00", "400.00", "600.00", true)]
    [InlineData("1000.00", "400.00", "600.01", false)]
    [InlineData("1000.00", "1000.00", "0.01", false)]
    [InlineData("300.00", "400.00", "0.01", false)]
    [InlineData("1000.00", "0", "1000.00", true)]
    public void An_advance_allocation_takes_at_most_its_unallocated_part_less_its_refund(string unallocated, string refund,
        string amount, bool passes)
    {
        Assert.True(FinanceExactDecimalText.TryParseNonNegative(refund, out var share));
        if (passes)
        {
            FinancePaymentAllocationService.RequireNotRefunded(unallocated, share, amount);
            return;
        }
        var refused = Assert.Throws<FinanceAllocationPolicyException>(
            () => FinancePaymentAllocationService.RequireNotRefunded(unallocated, share, amount));
        Assert.Equal(FinanceSupplierAdvanceCodesV1.RefundPending, refused.Code);
    }
}
