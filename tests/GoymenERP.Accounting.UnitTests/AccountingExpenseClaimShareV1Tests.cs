using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>AG-078: a claim settled in parts reaches the expense accounts once in total.</summary>
public sealed class AccountingExpenseClaimShareV1Tests
{
    [Theory]
    [InlineData(4200, 4200, 0)]      // A: advance 5,000, claim 4,200, refund 800 (the refund is not an expense)
    [InlineData(5500, 5000, 500)]    // B: advance 5,000, claim 5,500, 500 paid on top
    [InlineData(5000, 4200, 800)]    // C: claim 5,000 = 4,200 offset + 800 cash, never 10,000
    public void The_claim_total_is_booked_once_over_its_offset_and_payment(int claim, int offset, int paid)
    {
        decimal[] lines = [claim - 1234.56m, 1000.01m, 234.55m];

        var parts = AccountingExpenseClaimShareV1.Split(lines, offset);
        var rest = paid == 0 ? [0m, 0m, 0m] : AccountingExpenseClaimShareV1.Split(lines, paid);

        Assert.Equal((offset, paid, claim), (parts.Sum(), rest.Sum(), parts.Sum() + rest.Sum()));
        Assert.All(parts.Concat(rest), amount => Assert.True(amount >= 0m && decimal.Round(amount, 2) == amount));
        Assert.All(lines.Zip(parts.Zip(rest)), line => Assert.True(Math.Abs(line.First - line.Second.First - line.Second.Second) <= 0.02m));
    }

    [Fact]
    public void A_part_above_the_claim_or_below_one_kurus_is_refused()
    {
        Assert.Equal([0.33m, 0.34m, 0.33m], AccountingExpenseClaimShareV1.Split([1m, 1m, 1m], 1m));
        Assert.Throws<ArgumentException>(() => AccountingExpenseClaimShareV1.Split([100m], 100.01m));
        Assert.Throws<ArgumentException>(() => AccountingExpenseClaimShareV1.Split([100m], 0m));
        Assert.Throws<ArgumentException>(() => AccountingExpenseClaimShareV1.Split([100m], 10.001m));
        Assert.Throws<ArgumentException>(() => AccountingExpenseClaimShareV1.Split([], 1m));
    }
}
