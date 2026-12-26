using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Accounting.UnitTests;

public sealed class AccountingInventoryCostRoundingTests
{
    private static readonly Guid Currency = new("24355a72-efb6-46ee-a6f6-3bc797b73047");
    private static readonly Guid Profile = new("24355a72-efb6-46ee-a6f6-3bc797b73048");

    [Fact]
    public void Mixed_component_rounding_excludes_already_posted_money_from_the_new_journal_amount()
    {
        var line = Guid.NewGuid();
        var component = new AccountingInventoryCostComponentV1(AccountingInventoryCostTraceV1.SalesComponent(line),
            Guid.NewGuid(), line, 1, null, new("11693", "200"), "{}", new string('a', 64),
            UnpostedTlAmount: new("201", "8"));
        Assert.True(AccountingInventoryCostRoundingV1Rules.TryResolve(component, Currency, Profile, 1, 2, out var amount, out var proof));
        Assert.Equal(25.13m, amount); Assert.Equal(component.UnpostedTlAmount, proof!.ExactSignedAmount);
        Assert.Equal(new("-1", "200"), proof.ExactSignedResidue);
        Assert.NotEqual(component.SignedTlAmount, proof.ExactSignedAmount);
        Assert.True(AccountingInventoryCostRoundingV1Rules.TryResolve(component with { UnpostedTlAmount = new("0", "1") },
            Currency, Profile, 1, 2, out var zero, out var zeroProof));
        Assert.Equal(0m, zero); Assert.Equal(new("0", "1"), zeroProof!.ExactSignedAmount);
    }

    [Theory] // FNS-D292; every amount is a number of thousandths.
    [InlineData(true, 4, 4, 4)]
    [InlineData(true, -4, -4, -4)]
    [InlineData(true, 4, 1)]
    [InlineData(false, 4)]
    [InlineData(false, 4, 4, -4)]
    [InlineData(false, 4, 10004)] // The second is a posting of its own that keeps its residue.
    public void Amounts_that_are_zero_alone_close_only_when_they_are_zero_together(bool hides, params int[] thousandths)
    {
        var source = Source([.. thousandths.Select(amount => Part(amount))]);
        Assert.Equal(hides, AccountingInventoryCostRoundingV1Rules.ZerosHideMoney(source, Currency, 2));
    }

    [Fact]
    public void Money_that_is_posted_kept_in_stock_or_obsolete_is_not_counted_among_the_zeros()
    {
        AccountingInventoryCostComponentV1[] others = [Part(4) with { UnpostedTlAmount = new("0", "1") },
            Part(0) with { RecordedRounding = new(Currency, Profile, 1, 2, new(new("1", "250"), "0", new("1", "250"), AccountingInventoryCostRoundingV1Rules.Version)) }, Part(4)];
        var source = Source([Part(4), .. others]);
        Assert.True(AccountingInventoryCostRoundingV1Rules.ZerosHideMoney(source, Currency, 2));
        Assert.False(AccountingInventoryCostRoundingV1Rules.ZerosHideMoney(source with { ObsoleteComponents = [new(others[2].ComponentKey, [])] }, Currency, 2));
    }

    private static AccountingInventoryCostComponentV1 Part(int thousandths) => new("SENTETIK-" + Guid.NewGuid(), Guid.NewGuid(), null, null, Guid.NewGuid(),
        AccountingInventoryCostAmountsV1.FromDecimal(thousandths / 1000m), "{}", new string('a', 64));

    private static AccountingInventoryCostSourceV1 Source(AccountingInventoryCostComponentV1[] parts) => new(Guid.NewGuid(), Guid.NewGuid(), AccountingInventoryCostKindV1.PurchaseInvoiceDifference,
        Guid.NewGuid(), 1, Guid.NewGuid(), new(2026, 11, 27), null, null, new string('B', 64), parts);

    [Theory]
    [InlineData("1", "3", 2, "0.33", "1", "300")]
    [InlineData("-1", "3", 2, "-0.33", "-1", "300")]
    [InlineData("1", "8", 2, "0.13", "-1", "200")]
    [InlineData("-1", "8", 2, "-0.13", "1", "200")]
    [InlineData("1", "250", 2, "0", "1", "250")]
    [InlineData("-1", "250", 2, "0", "-1", "250")]
    [InlineData("10001", "100", 2, "100.01", "0", "1")]
    [InlineData("1", "3", 4, "0.3333", "1", "30000")]
    [InlineData("79228162514264337593543950335", "1", 0, "79228162514264337593543950335", "0", "1")]
    public void One_component_is_rounded_once_and_the_signed_exact_residue_conserves_the_original_source(
        string numerator, string denominator, int scale, string expected, string residueN, string residueD)
    {
        var source = new AccountingInventoryCostRatioV1(numerator, denominator);
        Assert.True(AccountingInventoryCostRoundingV1Rules.TryRound(source, Currency, scale, out var amount, out var evidence));
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), amount);
        Assert.Equal(new(residueN, residueD), evidence!.ExactSignedResidue);
        Assert.Equal(source, AccountingInventoryCostAmountsV1.Add(AccountingInventoryCostAmountsV1.FromDecimal(amount), evidence.ExactSignedResidue));
        Assert.Equal(source, evidence.ExactSignedAmount);
        Assert.Equal(expected, evidence.RoundedSignedAmount);
        var json = JsonSerializer.Serialize(evidence, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(evidence, JsonSerializer.Deserialize<AccountingInventoryCostRoundingV1>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    [Theory]
    [InlineData("79228162514264337593543950336", "1", 2)]
    [InlineData("1", "0", 2)]
    [InlineData("01", "1", 2)]
    [InlineData("2", "2", 2)]
    [InlineData("1", "1", 29)]
    public void Unreadable_or_out_of_range_source_is_refused_without_a_fabricated_posting(string n, string d, int scale)
    {
        Assert.False(AccountingInventoryCostRoundingV1Rules.TryRound(new(n, d), Currency, scale, out _, out var evidence));
        Assert.Null(evidence);
    }

    [Fact]
    public void An_owner_rounded_amount_preserves_its_source_proof_under_a_different_representable_journal_profile()
    {
        Assert.True(AccountingInventoryCostRoundingV1Rules.TryRound(new("1", "3"), Currency, 2, out var amount, out var rounding));
        var recorded = new AccountingInventoryCostRecordedRoundingV1(Currency, Profile, 7, 2, rounding!);
        var component = new AccountingInventoryCostComponentV1(AccountingInventoryCostTraceV1.PurchaseFirstComponent(Guid.NewGuid(), Guid.NewGuid()),
            Guid.NewGuid(), null, null, Guid.NewGuid(), AccountingInventoryCostAmountsV1.FromDecimal(amount), "{}", new string('a', 64), RecordedRounding: recorded);
        Assert.True(AccountingInventoryCostRoundingV1Rules.TryResolve(component, Currency, Profile, 7, 2, out var kept, out var keptProof));
        Assert.Equal(amount, kept); Assert.Equal(rounding, keptProof);
        Assert.True(AccountingInventoryCostRoundingV1Rules.TryResolve(component, Currency, Guid.NewGuid(), 8, 2, out var later, out var laterProof));
        Assert.Equal(amount, later); Assert.Equal(rounding, laterProof);
        Assert.True(AccountingInventoryCostRoundingV1Rules.TryResolve(component, Currency, Profile, 7, 3, out var finer, out var finerProof));
        Assert.Equal(amount, finer); Assert.Equal(rounding, finerProof);
        Assert.False(AccountingInventoryCostRoundingV1Rules.TryResolve(component, Currency, Profile, 8, 1, out _, out _));
        Assert.False(AccountingInventoryCostRoundingV1Rules.TryResolve(component, Guid.NewGuid(), Profile, 7, 2, out _, out _));
        Assert.False(AccountingInventoryCostRoundingV1Rules.TryResolve(component, Currency, Guid.Empty, 8, 2, out _, out _));
        Assert.False(AccountingInventoryCostRoundingV1Rules.IsValidRecorded(component.SignedTlAmount,
            recorded with { Rounding = rounding! with { ExactSignedResidue = new("0", "1") } }));
    }
}
