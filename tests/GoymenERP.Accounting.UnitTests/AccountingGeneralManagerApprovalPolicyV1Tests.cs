using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>FNS-D136/FNS-D238: the shared Accounting entry of the General Manager rule (S26b, reused by S26c).</summary>
public sealed class AccountingGeneralManagerApprovalPolicyV1Tests
{
    private static readonly Guid Company = Guid.Parse("e1000000-0000-4000-8000-0000000000c1");
    private static readonly Guid Lira = Guid.Parse("e1000000-0000-4000-8000-0000000000c2");

    [Theory]
    [InlineData(null, 0L, true, "100000.00", true)]
    [InlineData("100000", 2L, true, "100000.00", false)]
    [InlineData("100000", 2L, true, "100000.01", true)]
    [InlineData("100000", 2L, true, "99999.99", false)]
    [InlineData("100000", 2L, false, "1", true)]
    [InlineData(null, 0L, false, "0", true)]
    public void The_requirement_is_the_settings_rule_with_its_facts(string? limit, long version, bool lira, string debit, bool required)
    {
        var limitTl = limit is null ? (decimal?)null : decimal.Parse(limit, System.Globalization.CultureInfo.InvariantCulture);
        var totalDebit = decimal.Parse(debit, System.Globalization.CultureInfo.InvariantCulture);

        var answer = AccountingGeneralManagerApprovalPolicyV1.Evaluate(Company,
            new SettingsAccountingJournalGmApprovalLimitV1(Company, limitTl, version), lira, totalDebit);

        Assert.Equal(new AccountingGeneralManagerRequirementV1(limitTl, version, lira, totalDebit, required), answer);
        Assert.Equal(SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(limitTl, lira, totalDebit), answer.Required);
    }

    [Fact]
    public void A_limit_of_another_company_or_an_inconsistent_version_is_unavailable_never_a_default()
    {
        Assert.Throws<AccountingGeneralManagerRuleUnavailableException>(() => AccountingGeneralManagerApprovalPolicyV1.Evaluate(Company,
            new SettingsAccountingJournalGmApprovalLimitV1(Guid.NewGuid(), 1m, 1), true, 1m));
        Assert.Throws<AccountingGeneralManagerRuleUnavailableException>(() => AccountingGeneralManagerApprovalPolicyV1.Evaluate(Company,
            new SettingsAccountingJournalGmApprovalLimitV1(Company, 1m, 0), true, 1m));
        Assert.Throws<AccountingGeneralManagerRuleUnavailableException>(() => AccountingGeneralManagerApprovalPolicyV1.Evaluate(Company,
            new SettingsAccountingJournalGmApprovalLimitV1(Company, null, 4), true, 1m));
        Assert.Throws<AccountingGeneralManagerRuleUnavailableException>(() => AccountingGeneralManagerApprovalPolicyV1.Evaluate(Company,
            new SettingsAccountingJournalGmApprovalLimitV1(Company, 1.001m, 1), true, 1m));
    }

    [Fact]
    public void Turkish_lira_is_the_single_well_formed_TRY_candidate_otherwise_the_rule_is_unavailable()
    {
        IReadOnlyList<MoneyCurrencyCandidateV1> candidates = [new(Lira, "TRY", "SENTETIK TL"), new(Guid.NewGuid(), "EUR", "SENTETIK EUR")];
        Assert.True(AccountingGeneralManagerApprovalPolicyV1.IsTurkishLira(candidates, Lira));
        Assert.False(AccountingGeneralManagerApprovalPolicyV1.IsTurkishLira(candidates, candidates[1].CurrencyId));

        Assert.Throws<AccountingGeneralManagerRuleUnavailableException>(() =>
            AccountingGeneralManagerApprovalPolicyV1.IsTurkishLira([new(Guid.NewGuid(), "EUR", "SENTETIK EUR")], Lira));
        Assert.Throws<AccountingGeneralManagerRuleUnavailableException>(() => AccountingGeneralManagerApprovalPolicyV1.IsTurkishLira(
            [new(Lira, "TRY", "SENTETIK TL"), new(Guid.NewGuid(), "TRY", "SENTETIK TL 2")], Lira));
        Assert.Throws<AccountingGeneralManagerRuleUnavailableException>(() => AccountingGeneralManagerApprovalPolicyV1.IsTurkishLira(
            [new(Lira, "TRY", "SENTETIK TL"), new(Lira, "EUR", "SENTETIK EUR")], Lira));
        Assert.Throws<AccountingGeneralManagerRuleUnavailableException>(() => AccountingGeneralManagerApprovalPolicyV1.IsTurkishLira(null, Lira));
    }

    [Fact]
    public void The_total_debit_is_the_sum_of_the_lines_and_the_general_manager_is_none_of_the_excluded_people()
    {
        Assert.Equal(100000.01m, AccountingGeneralManagerApprovalPolicyV1.TotalDebit([100000m, 0m, 0.01m]));
        Assert.Throws<AccountingGeneralManagerRuleUnavailableException>(() => AccountingGeneralManagerApprovalPolicyV1.TotalDebit([1m, -1m]));

        var excluded = new[] { Guid.NewGuid(), Guid.NewGuid() };
        Assert.False(AccountingGeneralManagerApprovalPolicyV1.MayDecide(excluded[1], excluded));
        Assert.False(AccountingGeneralManagerApprovalPolicyV1.MayDecide(Guid.Empty, excluded));
        Assert.True(AccountingGeneralManagerApprovalPolicyV1.MayDecide(Guid.NewGuid(), excluded));
    }
}
