using GoymenERP.Modules.Settings.Application;

namespace GoymenERP.Settings.UnitTests;

public sealed class GoodsReceiptOverdeliveryPolicyRulesV1Tests
{
    [Theory]
    [InlineData("0", "0")]
    [InlineData("1.500000", "1.5")]
    [InlineData("0.000001", "0.000001")]
    [InlineData("100", "100")]
    public void A_percent_keeps_its_exact_value(string text, string canonical)
    {
        Assert.True(GoodsReceiptOverdeliveryPolicyRulesV1.TryPercent(text, out var percent));
        Assert.Equal(canonical, GoodsReceiptOverdeliveryPolicyRulesV1.Text(percent));
    }

    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("-1")] [InlineData("1,5")] [InlineData("1.0000001")] [InlineData("100.000001")]
    public void A_missing_or_unusable_percent_is_refused(string? text) =>
        Assert.False(GoodsReceiptOverdeliveryPolicyRulesV1.TryPercent(text, out _));

    [Fact]
    public void The_warning_threshold_never_exceeds_the_approval_threshold()
    {
        Assert.True(GoodsReceiptOverdeliveryPolicyRulesV1.IsPair(1m, 2m));
        Assert.True(GoodsReceiptOverdeliveryPolicyRulesV1.IsPair(2m, 2m));
        Assert.False(GoodsReceiptOverdeliveryPolicyRulesV1.IsPair(2.000001m, 2m));
        Assert.False(GoodsReceiptOverdeliveryPolicyRulesV1.IsPair(-1m, 2m));
        Assert.False(GoodsReceiptOverdeliveryPolicyRulesV1.IsPair(1m, 101m));
    }
}
