using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Accounting.UnitTests;
public sealed class AccountingFiscalCorrectionRulesTests
{
    private static readonly Guid Currency = Guid.Parse("11111111-1111-4111-8111-111111111111");
    [Fact]
    public void Partial_corrections_use_cumulative_original_source_value_and_native_money_rounding()
    {
        var first = AccountingFiscalCorrectionRulesV1.NextValue(10m, Currency, 2, 3m, 0m, 0m, 1m);
        var second = AccountingFiscalCorrectionRulesV1.NextValue(10m, Currency, 2, 3m, 1m, first, 1m);
        var third = AccountingFiscalCorrectionRulesV1.NextValue(10m, Currency, 2, 3m, 2m, first + second, 1m);
        Assert.Equal(3.33m, first); Assert.Equal(3.34m, second); Assert.Equal(3.33m, third); Assert.Equal(10m, first + second + third);
    }
    [Theory]
    [InlineData("1", "9", "1")]
    [InlineData("3", "10", "1")]
    [InlineData("-1", "0", "1")]
    public void Prior_value_or_quantity_cannot_exceed_or_rewrite_the_original_source(string quantity, string value, string selected)
    {
        static decimal D(string s) => decimal.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Throws<ArgumentException>(() => AccountingFiscalCorrectionRulesV1.NextValue(10m, Currency, 2, 3m, D(quantity), D(value), D(selected)));
    }
    [Fact]
    public void Approved_origin_quantity_is_not_replaced_with_current_average_or_invented_kg()
    {
        Assert.Equal(20m, AccountingFiscalCorrectionRulesV1.NextValue(100m, Currency, 2, 10m, 0, 0, 2));
        Assert.False(AccountingFiscalCorrectionRulesV1.Valid(new(Guid.NewGuid(), Guid.NewGuid(), "01", 2, "resale")));
        Assert.False(AccountingFiscalCorrectionRulesV1.Valid(new(Guid.NewGuid(), Guid.NewGuid(), "1", 2, "invented-purpose")));
        Assert.Equal("ExternalProofPending", AccountingFiscalCorrectionRulesV1.ExternalPending);
    }
    [Fact]
    public void Typed_origin_is_optional_for_legacy_hashes_and_requires_canonical_revision_purpose_and_digest()
    {
        var legacy = new AccountingFiscalCorrectionSelectionV1(Guid.NewGuid(), Guid.NewGuid(), "1", 1m, "resale");
        var json = System.Text.Json.JsonSerializer.Serialize(legacy, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.DoesNotContain("origin", json);
        var bound = legacy with { Origin = new("2", "production-input", new string('a', 64)) };
        Assert.True(AccountingFiscalCorrectionRulesV1.Valid(bound));
        Assert.False(AccountingFiscalCorrectionRulesV1.Valid(bound with { Origin = bound.Origin! with { ClassificationVersion = "02" } }));
        Assert.False(AccountingFiscalCorrectionRulesV1.Valid(bound with { Origin = bound.Origin! with { Purpose = "resale" } }));
        Assert.False(AccountingFiscalCorrectionRulesV1.Valid(bound with { Origin = bound.Origin! with { ProofDigest = new string('A', 64) } }));
    }
    [Fact]
    public void Original_split_rounding_and_zero_money_buckets_do_not_invent_value_or_expand_with_incoming_corrections()
    {
        var split = AccountingFiscalQuantityAllocationV1.Allocate(10m, Currency, 2, 3m, [1m, 2m]);
        Assert.Equal(new[] { 3.33m, 6.67m }, split);
        var first = AccountingFiscalCorrectionRulesV1.NextValue(split[1], Currency, 2, 2m, 0m, 0m, 1m);
        var last = AccountingFiscalCorrectionRulesV1.NextValue(split[1], Currency, 2, 2m, 1m, first, 1m);
        Assert.Equal(6.67m, first + last);
        Assert.Throws<ArgumentException>(() => AccountingFiscalCorrectionRulesV1.NextValue(split[1], Currency, 2, 2m, 1m, first, 2m));
        Assert.Equal(new[] { 0m, 0.01m }, AccountingFiscalQuantityAllocationV1.Allocate(0.01m, Currency, 2, 3m, [1m, 2m]));
    }
}
