using GoymenERP.BuildingBlocks.Quantities;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// YOL-D268 (ASSUMPTION-YOLD268-1): the direct opening balance command refuses an amount of the shape "12.500" with its own
/// code and stores nothing (no row, no command record); the command takes the canonical text, so a decimal comma is refused
/// with a reason of its own (not the screen sentence). The system form of a screen value (843.996 → 843.9960) is stored as
/// sent and read back the same. SENTETIK.
/// </summary>
public sealed partial class FinanceOpeningBalanceTests
{
    [Theory]
    [InlineData("12.500", FinanceOpeningBalanceService.AmountAmbiguous)]
    [InlineData("1.250.000", FinanceOpeningBalanceService.AmountAmbiguous)]
    [InlineData("999.999", FinanceOpeningBalanceService.AmountAmbiguous)]
    [InlineData("12,5", FinanceOpeningBalanceService.AmountDecimalComma)]
    public async Task An_ambiguous_or_comma_amount_is_refused_with_its_own_code_and_nothing_is_stored(string amount,
        string code)
    {
        await using var run = new Run();
        await run.SeedCashAsync();

        var result = await run.ProposeAsync(Specialist, CashRequest() with { Amount = amount });

        AssertIssue(result, CommandOutcome.ValidationFailed, "amount", code);
        Assert.Empty(await run.AllRowsAsync());
        Assert.Empty(await run.CommandsAsync());
        Assert.Equal("opening_amount_ambiguous", FinanceOpeningBalanceService.AmountAmbiguous);
        Assert.Equal("opening_amount_decimal_comma", FinanceOpeningBalanceService.AmountDecimalComma);
    }

    [Theory]
    [InlineData("12500")]
    [InlineData("12.5")]
    [InlineData("12.50")]
    [InlineData("843.9960")]
    public async Task A_canonical_amount_is_stored_as_written_and_read_back_the_same(string amount)
    {
        await using var run = new Run();
        await run.SeedCashAsync();

        var result = await run.ProposeAsync(Specialist, CashRequest() with { Amount = amount });

        Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
        Assert.Equal(amount, result.Resource!.Amount);
        Assert.Equal(amount, (await run.RowAsync(result.Resource.Id)).AmountText);
        Assert.Equal(amount, Assert.Single((await run.ListAsync(Manager)).Resource!.Items).Amount);
    }

    [Fact]
    public async Task The_screen_system_form_of_843_comma_996_is_the_value_the_command_stores()
    {
        // The screen reads "843,996" → 843.996 and sends the system form; the command never sees the ambiguous shape.
        var sent = DecimalEntryText.ToSystemText("843.996");
        Assert.Equal("843.9960", sent);
        await using var run = new Run();
        await run.SeedCashAsync();

        var result = await run.ProposeAsync(Specialist, CashRequest() with { Amount = sent });

        Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
        Assert.True(FinanceExactDecimalText.Equal("843.996", result.Resource!.Amount));
    }
}
