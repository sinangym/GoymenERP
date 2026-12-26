using GoymenERP.Modules.Settings.Application;

namespace GoymenERP.Settings.UnitTests;

public sealed class WeighingDifferencePolicyRulesV1Tests
{
    [Theory]
    [InlineData("0.5000", "0.5")]
    [InlineData("0.0001", "0.0001")]
    [InlineData("100", "100")]
    public void A_rate_keeps_its_exact_value(string text, string canonical)
    {
        Assert.True(WeighingDifferencePolicyRulesV1.TryPercent(text, out var rate));
        Assert.Equal(canonical, WeighingDifferencePolicyRulesV1.Text(rate));
    }

    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("0")] [InlineData("0.0000")] [InlineData("-1")] [InlineData("0,5")]
    [InlineData("0.00001")] [InlineData("100.0001")]
    public void A_missing_zero_or_unusable_rate_is_refused(string? text) =>
        Assert.False(WeighingDifferencePolicyRulesV1.TryPercent(text, out _));
}
