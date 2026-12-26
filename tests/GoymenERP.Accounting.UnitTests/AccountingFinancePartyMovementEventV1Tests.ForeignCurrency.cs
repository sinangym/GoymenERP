using System.Text.Json.Nodes;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>FNS-D259: "NotApplicable" is a TL movement's own amount; a foreign amount saying so waits and is never booked as TL.</summary>
public sealed class AccountingFinancePartyMovementEventV1ForeignCurrencyTests
{
    private static readonly Guid Usd = SettingsCurrencyIdentitiesV1.UnitedStatesDollar;

    [Theory]
    [InlineData("finance.party-receipt.reversed.v1", "Reversal")]
    [InlineData("finance.customer-instrument.moved.v1", "Cheque")]
    public void A_foreign_movement_saying_NotApplicable_has_no_TL_amount_and_its_plan_waits_with_no_lines(string type, string sample)
    {
        var node = JsonNode.Parse(AccountingFinancePartyMovementEventV1Tests.Sample(sample))!;
        node["money"]!["currencyId"] = Usd.ToString("D");

        var movement = AccountingFinancePartyMovementEventV1Tests.ReadSample(type, node.ToJsonString());
        var plan = AccountingFinanceMovementVoucherPlanV1.From(movement)!;

        Assert.Equal("NotApplicable", movement.TlEquivalent!.State);
        Assert.Null(movement.PostableTlAmount);
        Assert.Equal((AccountingFinanceMovementVoucherPlanV1.TlPending, 0), (plan.WaitingReason, plan.Lines.Count));
    }

    [Fact]
    public void A_TL_movement_saying_NotApplicable_keeps_its_amount_and_an_explicit_functional_currency_decides()
    {
        var movement = AccountingFinancePartyMovementEventV1Tests.ReadSample("finance.customer-instrument.moved.v1",
            AccountingFinancePartyMovementEventV1Tests.Sample("Cheque"));

        Assert.Equal("10000.00", movement.PostableTlAmount);
        Assert.Equal("10000.00", movement.PostableTlAmountIn(SettingsCurrencyIdentitiesV1.TurkishLira));
        Assert.Null(movement.PostableTlAmountIn(Usd));
        Assert.Null(movement.PostableTlAmountIn(Guid.Empty));
        Assert.Null(AccountingFinanceMovementVoucherPlanV1.From(movement)!.WaitingReason);
    }

    [Theory]
    [InlineData("TRY", null, true)]
    [InlineData("TRY", "38.5", true)]
    [InlineData("USD", "38.5", true)]
    [InlineData("USD", null, false)]
    [InlineData("USD", " ", false)]
    [InlineData("EMPTY", null, false)]
    public void Source_voucher_approval_posts_a_foreign_draft_only_with_its_recorded_rate(string currency, string? rate, bool posts)
    {
        var draft = currency switch { "TRY" => SettingsCurrencyIdentitiesV1.TurkishLira, "USD" => Usd, _ => Guid.Empty };

        Assert.Equal(posts, AccountingSourceVoucherRulesV1.HasTlEquivalent(draft, SettingsCurrencyIdentitiesV1.TurkishLira, rate));
        Assert.False(AccountingSourceVoucherRulesV1.HasTlEquivalent(SettingsCurrencyIdentitiesV1.TurkishLira, Guid.Empty, rate));
    }

    /// <summary>A Finance movement states its rate on its lines (FNS-D267): all of them, in the draft's own currency.</summary>
    [Fact]
    public void A_foreign_draft_posts_when_every_line_states_its_rate_in_the_drafts_currency()
    {
        var foreign = Guid.NewGuid();
        var stated = new AccountingForeignAmountV1(foreign, 100m, 42m, new(2026, 11, 7), "SENTETIK", "settings-rate");

        Assert.True(Posts(stated, stated));
        Assert.False(Posts(stated, null));
        Assert.False(Posts(stated, stated with { CurrencyId = Guid.NewGuid() }));
        Assert.False(Posts());

        bool Posts(params AccountingForeignAmountV1?[] lines) =>
            AccountingSourceVoucherRulesV1.HasTlEquivalent(foreign, SettingsCurrencyIdentitiesV1.TurkishLira, null, lines);
    }
}
