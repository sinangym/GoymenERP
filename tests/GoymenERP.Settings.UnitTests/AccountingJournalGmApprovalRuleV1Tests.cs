using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Settings.UnitTests;

/// <summary>
/// FNS-D136 (S26.1=a, S26.2=a, S26.3=a): the single General Manager approval rule. Every limit here is a synthetic value; the real
/// limit is entered by people in Settings and never appears in code or tests.
/// </summary>
public sealed class AccountingJournalGmApprovalRuleV1Tests
{
    [Theory]
    [InlineData("0")]
    [InlineData("1000")]
    [InlineData("1000.5")]
    [InlineData("1000.55")]
    public void An_undefined_limit_always_requires_the_General_Manager(string totalDebit)
    {
        Assert.True(SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(null, journalIsTurkishLira: true, decimal.Parse(totalDebit,
            System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void A_total_debit_equal_to_the_limit_does_not_require_the_General_Manager()
    {
        Assert.False(SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(1234.56m, true, 1234.56m));
        Assert.False(SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(1234.56m, true, 1234.560m));
    }

    [Fact]
    public void A_total_debit_one_kurus_above_the_limit_requires_the_General_Manager()
    {
        Assert.True(SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(1234.56m, true, 1234.57m));
    }

    [Fact]
    public void A_total_debit_below_the_limit_does_not_require_the_General_Manager()
    {
        Assert.False(SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(1234.56m, true, 1234.55m));
        Assert.False(SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(1234.56m, true, 0m));
    }

    [Fact]
    public void A_zero_limit_requires_the_General_Manager_for_every_positive_debit_but_not_for_a_zero_debit()
    {
        Assert.False(SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(0m, true, 0m));
        Assert.True(SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(0m, true, 0.01m));
    }

    [Fact]
    public void Negative_inputs_are_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(-0.01m, true, 1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(1m, true, -0.01m));
        Assert.Throws<ArgumentOutOfRangeException>(() => SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(null, true, -1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(-0.01m, false, 1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(1m, false, -0.01m));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("0.01")]
    [InlineData("1234.56")]
    public void A_journal_not_in_Turkish_lira_always_requires_the_General_Manager_even_with_a_high_limit(string totalDebit)
    {
        var debit = decimal.Parse(totalDebit, System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(99999999999999999.99m, false, debit));
        Assert.True(SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(1234.56m, false, debit));
        Assert.True(SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(0m, false, debit));
    }

    [Fact]
    public void A_journal_not_in_Turkish_lira_with_an_undefined_limit_requires_the_General_Manager()
    {
        Assert.True(SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(null, false, 0m));
        Assert.True(SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(null, false, 1234.56m));
    }

    [Theory]
    [InlineData("0", "0.00")]
    [InlineData("0.5", "0.50")]
    [InlineData("1234", "1234.00")]
    [InlineData("1234.56", "1234.56")]
    [InlineData("99999999999999999.99", "99999999999999999.99")]
    public void A_limit_text_is_parsed_losslessly_and_formatted_with_two_decimals(string text, string formatted)
    {
        Assert.True(SettingsAccountingJournalGmApprovalRuleV1.TryParseLimit(text, out var limit));
        Assert.Equal(formatted, SettingsAccountingJournalGmApprovalRuleV1.Format(limit));
        Assert.True(SettingsAccountingJournalGmApprovalRuleV1.IsValidLimit(limit));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" 1")]
    [InlineData("1 ")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("01")]
    [InlineData("1.")]
    [InlineData(".5")]
    [InlineData("1.234")]
    [InlineData("1,5")]
    [InlineData("1e3")]
    [InlineData("1_000")]
    [InlineData("100000000000000000")]
    public void A_malformed_negative_or_too_precise_limit_text_is_refused(string? text)
    {
        Assert.False(SettingsAccountingJournalGmApprovalRuleV1.TryParseLimit(text, out _));
    }

    [Fact]
    public void A_stored_limit_must_be_non_negative_with_at_most_two_decimals()
    {
        Assert.False(SettingsAccountingJournalGmApprovalRuleV1.IsValidLimit(-0.01m));
        Assert.False(SettingsAccountingJournalGmApprovalRuleV1.IsValidLimit(1.001m));
        Assert.True(SettingsAccountingJournalGmApprovalRuleV1.IsValidLimit(0m));
    }

    [Fact]
    public void The_key_and_the_manage_name_are_spelled_as_decided()
    {
        Assert.Equal("accounting.journal-gm-approval-limit", CompanyPolicyKeysV1.AccountingJournalGmApprovalLimit);
        Assert.Contains(CompanyPolicyKeysV1.AccountingJournalGmApprovalLimit, CompanyPolicyKeysV1.All);
        Assert.True(CompanyPolicyKeysV1.AccountingJournalGmApprovalLimit.Length <= CompanyPolicyKeysV1.MaximumLength);
        Assert.Equal("settings.accounting-journal-gm-approval-limit.manage", SettingsAccountingJournalGmApprovalLimitPermissionsV1.Manage);
    }
}
