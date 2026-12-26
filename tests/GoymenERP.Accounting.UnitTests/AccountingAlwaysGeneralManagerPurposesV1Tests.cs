using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>FNS-D260 extension point: posting purposes that always need the General Manager; the shared set names the opening journal only.</summary>
public sealed class AccountingAlwaysGeneralManagerPurposesV1Tests
{
    private static readonly Guid Company = Guid.Parse("e2600000-0000-4000-8000-000000000001");
    private const string TestPurpose = "SENTETIK-always-general-manager";

    [Fact]
    public void The_shared_set_names_only_the_opening_journal_and_the_amount_rule_is_unchanged_for_every_other_purpose()
    {
        Assert.Equal(["accounting.opening-balance"], AccountingAlwaysGeneralManagerPurposesV1.Purposes);
        var limit = new SettingsAccountingJournalGmApprovalLimitV1(Company, 100m, 1);
        Assert.Equal(new AccountingGeneralManagerRequirementV1(100m, 1, true, 0.01m, true,
            AlwaysReason: AccountingAlwaysGeneralManagerReasonV1.PostingPurpose),
            AccountingGeneralManagerApprovalPolicyV1.Evaluate(Company, limit, true, 0.01m, AccountingOpeningJournalV1.PostingPurpose,
                AccountingAlwaysGeneralManagerPurposesV1.Purposes));
        var below = AccountingGeneralManagerApprovalPolicyV1.Evaluate(Company, limit, true, 50m, TestPurpose,
            AccountingAlwaysGeneralManagerPurposesV1.Purposes);
        Assert.Equal(new AccountingGeneralManagerRequirementV1(100m, 1, true, 50m, false), below);
        Assert.Equal(below, AccountingGeneralManagerApprovalPolicyV1.Evaluate(Company, limit, true, 50m));
        Assert.True(AccountingGeneralManagerApprovalPolicyV1.Evaluate(Company, limit, true, 100.01m, TestPurpose,
            AccountingAlwaysGeneralManagerPurposesV1.Purposes).Required);
    }

    [Fact]
    public void A_purpose_in_the_set_needs_the_General_Manager_below_the_limit_and_says_why_and_other_purposes_keep_the_amount_rule()
    {
        var limit = new SettingsAccountingJournalGmApprovalLimitV1(Company, 100m, 1);
        var set = new HashSet<string>(StringComparer.Ordinal) { TestPurpose };

        Assert.Equal(new AccountingGeneralManagerRequirementV1(100m, 1, true, 0.01m, true,
            AlwaysReason: AccountingAlwaysGeneralManagerReasonV1.PostingPurpose),
            AccountingGeneralManagerApprovalPolicyV1.Evaluate(Company, limit, true, 0.01m, TestPurpose, set));
        Assert.Equal(new AccountingGeneralManagerRequirementV1(100m, 1, true, 0.01m, false),
            AccountingGeneralManagerApprovalPolicyV1.Evaluate(Company, limit, true, 0.01m, "SENTETIK-other", set));
        Assert.Equal(new AccountingGeneralManagerRequirementV1(100m, 1, true, 0.01m, false),
            AccountingGeneralManagerApprovalPolicyV1.Evaluate(Company, limit, true, 0.01m, null, set));
        // The rule itself stays fail-closed: a broken limit is unavailable even for an always purpose.
        Assert.Throws<AccountingGeneralManagerRuleUnavailableException>(() => AccountingGeneralManagerApprovalPolicyV1.Evaluate(Company,
            new SettingsAccountingJournalGmApprovalLimitV1(Guid.NewGuid(), 100m, 1), true, 0.01m, TestPurpose, set));
    }

    [Fact]
    public async Task The_reader_threads_the_posting_purpose_and_the_test_set_through_its_internal_constructor()
    {
        var company = new CompanyContext();
        company.Set(Company);
        await using var db = new AccountingDbContext(new DbContextOptionsBuilder<AccountingDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options, company);
        var limits = SyntheticGeneralManagerSettings.Limits(100m);
        var currencies = SyntheticGeneralManagerSettings.Currencies();
        var lira = SyntheticGeneralManagerSettings.Lira;

        var withSet = new AccountingGeneralManagerRequirementReaderV1(db, limits, currencies,
            new HashSet<string>(StringComparer.Ordinal) { TestPurpose });
        var forced = await withSet.EvaluateAsync(Company, lira, 1m, TestPurpose);
        Assert.Equal((true, true), (forced.Required, forced.RequiredByPostingPurpose));
        Assert.False((await withSet.EvaluateAsync(Company, lira, 1m, "SENTETIK-other")).Required);

        var shared = new AccountingGeneralManagerRequirementReaderV1(db, limits, currencies);
        Assert.False((await shared.EvaluateAsync(Company, lira, 1m, TestPurpose)).Required);
        Assert.False((await shared.EvaluateAsync(Company, lira, 100m)).Required);
        Assert.True((await shared.EvaluateAsync(Company, lira, 100.01m)).Required);
    }
}
