using System.Net;
using System.Net.Http.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-15 3b-1 on real SQL: the employee advance policy
/// starts missing, records insert-only versions under its own permission and refuses an incomplete version. Values, the
/// grant and the user are SENTETIK test inputs (no role is seeded or granted in the product).
/// </summary>
public sealed partial class SettingsCompanyPolicySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Employee_advance_policy_starts_missing_records_versions_and_refuses_an_incomplete_one_on_real_sql()
    {
        await using var run = await HostRun.StartAsync();
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, SettingsEmployeeAdvancePolicyPermissionsV1.Manage);
        using var editor = run.Client(subject, CompanyA);
        using var foreign = run.Client(subject, CompanyB);
        const string root = "/api/v1/settings/company-policies/employee-advance";
        var guard = Assert.IsType<SqlOperation>(new AddEmployeeAdvancePolicy().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var currency = SettingsCurrencyIdentitiesV1.TurkishLira;

        var initial = await editor.GetFromJsonAsync<EmployeeAdvancePolicyViewV1>(root);
        Assert.Equal((CompanyA, null, null, null, "0"), (initial!.CompanyId, initial.CurrencyId, initial.Limit, initial.OpenDays, initial.Version));
        Assert.Empty(initial.History);
        Assert.Contains(initial.Currencies, item => item.CurrencyId == currency && item.Code == "TRY");
        await using (var port = run.Port(CompanyA))
            Assert.Equal(SettingsEmployeeAdvancePolicyOutcomeV1.Missing,
                (await ((ISettingsEmployeeAdvancePolicyProviderV1)port.Value).GetEmployeeAdvancePolicyAsync(CompanyA)).Outcome);
        using (var denied = await foreign.GetAsync(root)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        foreach (var (key, body) in new (string, RecordEmployeeAdvancePolicyRequestV1)[]
        {
            ("adv-no-currency", new("0", null, "10000", 30, "SENTETIK eksik para birimi")),
            ("adv-unknown-currency", new("0", Guid.NewGuid(), "10000", 30, "SENTETIK bilinmeyen para birimi")),
            ("adv-no-limit", new("0", currency, null, 30, "SENTETIK eksik limit")),
            ("adv-zero-limit", new("0", currency, "0", 30, "SENTETIK sıfır limit")),
            ("adv-no-days", new("0", currency, "10000", null, "SENTETIK eksik gün")),
            ("adv-long-days", new("0", currency, "10000", SettingsEmployeeAdvancePolicyLimitsV1.MaximumOpenDays + 1, "SENTETIK uzun gün")),
        })
        {
            using var refused = await editor.SendAsync(Json(root + "/versions", key, body));
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }
        Assert.Equal(0, await run.CountAsync("SELECT COUNT(*) FROM [settings].[CompanyPolicyVersions] WHERE [PolicyKey] = N'finance.employee-advance-policy'"));

        var first = new RecordEmployeeAdvancePolicyRequestV1("0", currency, "10000", 30, "SENTETIK avans ayarı");
        await run.CommandAsync(editor, root + "/versions", "adv-first", first);
        await run.CommandAsync(editor, root + "/versions", "adv-first", first, replay: true);
        using (var conflict = await editor.SendAsync(Json(root + "/versions", "adv-first", first with { OpenDays = 45 })))
            await ProblemAsync(conflict, HttpStatusCode.Conflict, CompanyPolicyProblemCodesV1.IdempotencyConflict);
        using (var stale = await editor.SendAsync(Json(root + "/versions", "adv-stale", first with { OpenDays = 45 })))
            await ProblemAsync(stale, HttpStatusCode.Conflict, CompanyPolicyProblemCodesV1.VersionConflict);
        await run.CommandAsync(editor, root + "/versions", "adv-second", first with { ExpectedVersion = "1", Limit = "12500.50" });

        var current = await editor.GetFromJsonAsync<EmployeeAdvancePolicyViewV1>(root);
        Assert.Equal((currency, "12500.5", 30, "2", 2), (current!.CurrencyId, current.Limit, current.OpenDays, current.Version, current.History.Count));
        await using (var port = run.Port(CompanyA))
        {
            var read = await ((ISettingsEmployeeAdvancePolicyProviderV1)port.Value).GetEmployeeAdvancePolicyAsync(CompanyA);
            Assert.Equal((SettingsEmployeeAdvancePolicyOutcomeV1.Available, currency, "12500.5", 30, 2L),
                (read.Outcome, read.CurrencyId, read.Limit, read.OpenDays, read.Version));
        }
        await using (var port = run.Port(CompanyB))
            Assert.Equal(SettingsEmployeeAdvancePolicyOutcomeV1.Missing,
                (await ((ISettingsEmployeeAdvancePolicyProviderV1)port.Value).GetEmployeeAdvancePolicyAsync(CompanyB)).Outcome);

        Assert.Equal(2, await run.CountAsync("SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityType] = N'Settings.EmployeeAdvancePolicy'"));
        // A row the advance CHECK does not allow is refused by the database itself.
        var check = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE [settings].[CompanyPolicyVersions] SET [CurrencyId] = NULL WHERE [PolicyKey] = N'finance.employee-advance-policy'"));
        Assert.Equal(547, check.Number);
        var downRefused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52616, downRefused.Number);
        Assert.Equal(2, await run.CountAsync("SELECT COUNT(*) FROM [settings].[CompanyPolicyVersions] WHERE [PolicyKey] = N'finance.employee-advance-policy'"));
    }

    [SqlServerFact]
    public async Task The_advance_policy_and_the_journal_GM_limit_live_together_each_refuses_a_foreign_shape_and_both_downs_refuse()
    {
        // #1441 (AddAccountingJournalGmApprovalLimit) runs first and the advance policy migration second: the second one keeps
        // both keys in CK_..._Key and the GM limit's AmountValue arm in CK_..._Value. SENTETIK values only.
        await using var run = await HostRun.StartAsync();
        var currency = SettingsCurrencyIdentitiesV1.TurkishLira;
        string Insert(string key, int version, string values) => $"""
            INSERT INTO [settings].[CompanyPolicyVersions]
                ([CompanyId], [PolicyKey], [Version], [WholeNumberValue], [AmountValue], [CurrencyId], [AmountText], [RecordedAtUtc], [RecordedBy], [Reason])
            VALUES ('{CompanyA:D}', '{key}', {version}, {values}, SYSUTCDATETIME(), N'SENTETIK', N'SENTETIK iki anahtar')
            """;
        await run.ExecuteAsync(Insert("accounting.journal-gm-approval-limit", 1, "NULL, 2500.00, NULL, NULL"));
        await run.ExecuteAsync(Insert("finance.employee-advance-policy", 1, $"30, NULL, '{currency:D}', '10000'"));
        Assert.Equal(2, await run.CountAsync("SELECT COUNT(*) FROM [settings].[CompanyPolicyVersions] WHERE [PolicyKey] IN "
            + "(N'accounting.journal-gm-approval-limit', N'finance.employee-advance-policy')"));

        foreach (var (key, values) in new[]
        {
            ("accounting.journal-gm-approval-limit", "NULL, NULL, NULL, NULL"),               // the GM limit without an amount
            ("accounting.journal-gm-approval-limit", "NULL, -1, NULL, NULL"),                 // a negative GM limit
            ("accounting.journal-gm-approval-limit", $"NULL, 2500.00, '{currency:D}', '1'"),  // an advance shape on the GM key
            ("finance.employee-advance-policy", $"30, 2500.00, '{currency:D}', '10000'"),     // a GM amount on the advance key
            ("finance.employee-advance-policy", $"0, NULL, '{currency:D}', '10000'"),         // zero open days
            ("finance.employee-advance-policy", "30, NULL, NULL, '10000'"),                   // an advance without a currency
        })
        {
            var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(Insert(key, 2, values)));
            Assert.Equal(547, refused.Number);
        }

        var advanceDown = Assert.IsType<SqlOperation>(new AddEmployeeAdvancePolicy().DownOperations[0]).Sql;
        var gmDown = Assert.IsType<SqlOperation>(new AddAccountingJournalGmApprovalLimit().DownOperations[0]).Sql;
        Assert.Equal(52616, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(advanceDown))).Number);
        Assert.Equal(52619, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(gmDown))).Number);
        Assert.Equal(2, await run.CountAsync("SELECT COUNT(*) FROM [settings].[CompanyPolicyVersions] WHERE [PolicyKey] IN "
            + "(N'accounting.journal-gm-approval-limit', N'finance.employee-advance-policy')"));
    }

    [Fact]
    public void Employee_advance_policy_permission_is_registered_once_with_no_seeded_role_or_critical_assignment()
    {
        const string name = SettingsEmployeeAdvancePolicyPermissionsV1.Manage;
        Assert.Single(ErpPermissions.All, item => item == name);
        Assert.True(ErpPermissions.RequiresCompanyWideScope(name));
        Assert.False(ErpPermissions.IsCritical(name));
    }
}
