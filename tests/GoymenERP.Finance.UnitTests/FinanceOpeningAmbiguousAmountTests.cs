using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// YOL-D268 (ASSUMPTION-YOLD268-1) for the three Finance opening files: an amount column of the shape "12.500" is refused
/// with the module's own code, never read; "1.250.000" stays refused (now as ambiguous); 12500, 12.5 and 12.50 are read;
/// a rate column is not an amount and never passes this rule (45.125 is a rate). A scale limit is measured on the value
/// (1250.500 at 2 decimals is 1250.50). SENTETIK.
/// </summary>
public sealed class FinanceOpeningAmbiguousAmountTests
{
    [Theory]
    [InlineData("12.500", FinanceOpenItemOpeningBatchCodesV1.AmountAmbiguous)]
    [InlineData("1.250.000", FinanceOpenItemOpeningBatchCodesV1.AmountAmbiguous)]
    [InlineData("12,5", FinanceOpenItemOpeningBatchCodesV1.AmountInvalid)]
    [InlineData("12500", null)]
    [InlineData("12.5", null)]
    [InlineData("12.50", null)]
    [InlineData("843.9960", null)]
    public void An_open_item_amount_column_refuses_the_ambiguous_shape(string text, string? code) =>
        Assert.Equal(code, FinanceOpenItemOpeningBatchService.AmountRefusal(text));

    [Theory]
    [InlineData("12.500", FinanceInstrumentOpeningBatchCodesV1.AmountAmbiguous)]
    [InlineData("1.250.000", FinanceInstrumentOpeningBatchCodesV1.AmountAmbiguous)]
    [InlineData("12,5", FinanceInstrumentOpeningBatchCodesV1.AmountInvalid)]
    [InlineData("12500", null)]
    [InlineData("12.5", null)]
    [InlineData("12.50", null)]
    public void An_instrument_amount_column_refuses_the_ambiguous_shape(string text, string? code) =>
        Assert.Equal(code, FinanceInstrumentOpeningBatchService.AmountRefusal(text));

    [Theory]
    [InlineData("1250.500", 2, "1250.50")]
    [InlineData("1250.50", 2, "1250.50")]
    [InlineData("1250.5", 2, "1250.5")]
    [InlineData("1250.505", 2, null)]
    [InlineData("843.9960", 3, "843.996")]
    public void An_instrument_face_value_scale_is_the_values(string text, int scale, string? expected) =>
        Assert.Equal(expected, FinanceInstrumentOpeningBatchService.AmountAtScale(text, scale));

    [Theory]
    [InlineData("12.500", "12.500", false, FinanceCreditLimitOpeningBatchCodesV1.AmountAmbiguous)]
    [InlineData("1.250.000", "1.250.000", false, FinanceCreditLimitOpeningBatchCodesV1.AmountAmbiguous)]
    [InlineData("0.000", "0.000", false, FinanceCreditLimitOpeningBatchCodesV1.AmountAmbiguous)]
    [InlineData("12500", "12500", false, null)]
    [InlineData("12.5", "12.5", false, null)]
    [InlineData("12.50", "12.50", false, null)]
    [InlineData("1250.500", "1250.50", false, null)]
    [InlineData("1250.505", "1250.505", false, FinanceCreditLimitOpeningBatchCodesV1.AmountInvalid)]
    [InlineData("0.0000", "0.00", true, null)]
    [InlineData("0", "0", true, null)]
    public void A_credit_limit_refuses_the_ambiguous_shape_and_measures_its_scale_on_the_value(string text,
        string amount, bool zero, string? code) =>
        Assert.Equal((amount, zero, code), FinanceCreditLimitOpeningBatchService.LimitAmount(text));

    [Fact]
    public void A_rate_text_is_not_an_amount_and_45_125_stays_a_valid_rate()
    {
        // faturaKuru / kur go through the rate rule, never through the amount rule (YOL-D268 leaves them as they were).
        Assert.True(CashTransferValidator.IsRateText("45.125"));
        Assert.Equal(FinanceOpenItemOpeningBatchCodesV1.AmountAmbiguous, FinanceOpenItemOpeningBatchService.AmountRefusal("45.125"));
    }
}
