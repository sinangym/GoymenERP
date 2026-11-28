using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;

namespace GoymenERP.Accounting.UnitTests;

public sealed class AccountingFiscalQuantityTextTests
{
    [Theory]
    [InlineData("0.000000001")]
    [InlineData("0.0000000000000000000000000001")]
    [InlineData("1.0000000000000000000000000001")]
    [InlineData("79228162514264337593543950335")]
    public void Exact_quantities_fit_the_actual_decimal_transport_without_a_money_scale_limit(string raw)
    {
        Assert.True(AccountingFiscalQuantityTextV1.TryRead(raw, out var quantity));
        Assert.True(quantity > 0);
        var proof = new AccountingSourceDocumentQuantityProofV1(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), quantity,
            Guid.NewGuid(), 1, UnitProfileInputLimitsV1.MaximumScale);
        Assert.True(proof.IsValid());
        Assert.False((proof with { QuantityScale = UnitProfileInputLimitsV1.MaximumScale + 1 }).IsValid());
    }
    [Fact]
    public void Quantity_shares_follow_the_frozen_profile_scale_and_remain_exact_without_changing_money_rules()
    {
        Assert.True(AccountingFiscalQuantityTextV1.TryRead("0.0000000000000000000000000001", out var tiny));
        var source = new AccountingFiscalClassificationSourceV1(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "1",
            Guid.NewGuid(), Guid.NewGuid(), 1, UnitProfileInputLimitsV1.MaximumScale, 1m, new DateOnly(2026, 11, 28), "goods", "production-input");
        AccountingFiscalPurposeQuantityV1[] shares = [new("production-input", tiny), new("resale", 1m - tiny)];
        Assert.True(AccountingFiscalClassificationSharesStoreV1.ValidShares(source, shares));
        Assert.False(AccountingFiscalClassificationSharesStoreV1.ValidShares(source with { QuantityScale = 3 }, shares));
        var amounts = AccountingFiscalQuantityAllocationV1.Allocate(1m, Guid.NewGuid(), 2, 1m, shares.Select(x => x.Quantity).ToArray());
        Assert.Equal(new[] { 0m, 1m }, amounts);
    }

    [Theory]
    [InlineData("1.00000000000000000000000000001")]
    [InlineData("79228162514264337593543950335.1")]
    [InlineData("0.00000000000000000000000000001")]
    [InlineData("1e-9")] [InlineData("-1")] [InlineData("01")] [InlineData("1.")] [InlineData("0")]
    public void Rounded_overflow_or_noncanonical_quantity_text_never_becomes_a_different_value(string raw) =>
        Assert.False(AccountingFiscalQuantityTextV1.TryRead(raw, out _));
}
