using GoymenERP.Modules.Sales.Infrastructure.Persistence;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// SAT-D549: the payment hold's shortfall is shown at the money scale and rounded UP — a sub-kuruş shortfall is never
/// shown as zero; the gate's decision itself uses the exact value (the boundary facts on real SQL).
/// </summary>
public sealed class SalesShipmentShortfallTextTests
{
    [Theory]
    [InlineData("0.01", 2, "0.01")]
    [InlineData("1", 2, "1.00")]
    [InlineData("0.001", 2, "0.01")]
    [InlineData("10.004", 2, "10.01")]
    [InlineData("10.000", 2, "10.00")]
    [InlineData("0.4", 0, "1")]
    public void The_shortfall_is_written_at_the_money_scale_rounded_up(string shortfall, int scale, string expected) =>
        Assert.Equal(expected, SalesShipmentPaymentParticipant.ShortfallText(
            decimal.Parse(shortfall, System.Globalization.CultureInfo.InvariantCulture), scale));
}
