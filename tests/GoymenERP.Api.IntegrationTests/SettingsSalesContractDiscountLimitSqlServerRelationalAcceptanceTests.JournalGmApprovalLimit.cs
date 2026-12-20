using System.Net;
using System.Net.Http.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D136 (S26a): the accounting journal General Manager approval limit on real SQL Server. Every amount is synthetic; no
/// real company limit appears in code or tests.
/// </summary>
public sealed partial class SettingsSalesContractDiscountLimitSqlServerRelationalAcceptanceTests
{
    private const string JournalGmRoot = SettingsCompanyPolicyEndpoints.CompanyPolicyPath + "/accounting-journal-gm-approval-limit";
    private const string JournalGmManage = SettingsAccountingJournalGmApprovalLimitPermissionsV1.Manage;

    [SqlServerFact]
    public async Task The_journal_GM_approval_limit_reads_back_refuses_foreign_shapes_and_its_Down_refuses_while_a_limit_exists_on_real_sql()
    {
        await using var run = await HostRun.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddAccountingJournalGmApprovalLimit().DownOperations[0]).Sql;
        // An empty store rolls back freely.
        await run.ExecuteAsync(guard);

        using var editor = run.Client(await run.GrantAsync(TestUsers.CompanyA, CompanyA, JournalGmManage), CompanyA);
        using var viewer = run.Client(await run.GrantAsync(TestUsers.CompanyAViewer, CompanyA, Manage), CompanyA);
        using (var denied = await viewer.GetAsync(JournalGmRoot)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var missing = await ReadJournalGmAsync(editor);
        Assert.Null(missing.LimitTl); Assert.Equal("0", missing.Version); Assert.Empty(missing.Versions);

        var context = new CompanyContext(); context.Set(CompanyA);
        await using var database = new SettingsDbContext(new DbContextOptionsBuilder<SettingsDbContext>().UseSqlServer(run.Connection).Options, context);
        var provider = new SettingsCompanyPolicyProviderV1(database, context, new FixedActor(CompanyA));
        var none = await provider.GetJournalGmApprovalLimitAsync(CompanyA);
        Assert.Equal((CompanyA, (decimal?)null, 0L), (none.CompanyId, none.LimitTl, none.Version));
        Assert.True(SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(none.LimitTl, true, 0.01m));

        var create = new RecordAccountingJournalGmApprovalLimitRequestV1("0", "1234.50", "Synthetic journal GM limit");
        using (var invalid = await editor.SendAsync(Json(JournalGmRoot + "/versions", "gm-invalid", create with { LimitTl = "1.234" })))
            await ProblemAsync(invalid, HttpStatusCode.BadRequest, CompanyPolicyProblemCodesV1.RequestInvalid);
        using (var negative = await editor.SendAsync(Json(JournalGmRoot + "/versions", "gm-negative", create with { LimitTl = "-1" })))
            await ProblemAsync(negative, HttpStatusCode.BadRequest, CompanyPolicyProblemCodesV1.RequestInvalid);
        await run.CommandAsync(editor, JournalGmRoot + "/versions", "gm-create", create);
        await run.CommandAsync(editor, JournalGmRoot + "/versions", "gm-create", create, replay: true);

        var recorded = await ReadJournalGmAsync(editor);
        Assert.Equal(("1", "1234.50"), (recorded.Version, recorded.LimitTl));
        Assert.Equal("1234.50", Assert.Single(recorded.Versions).LimitTl);
        var limit = await provider.GetJournalGmApprovalLimitAsync(CompanyA);
        Assert.Equal((1234.50m, 1L), (limit.LimitTl, limit.Version));
        Assert.False(SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(limit.LimitTl, true, 1234.50m));
        Assert.True(SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(limit.LimitTl, true, 1234.51m));
        Assert.Equal(1, await run.CountAsync(
            "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityType] = N'Settings.AccountingJournalGmApprovalLimit'"));

        // The check constraint refuses a negative amount and an amount on any other key.
        var negativeAmount = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE [settings].[CompanyPolicyVersions] SET [AmountValue] = -1 WHERE [PolicyKey] = 'accounting.journal-gm-approval-limit'"));
        Assert.Equal(547, negativeAmount.Number);
        var foreignKey = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync($"""
            INSERT INTO [settings].[CompanyPolicyVersions]
                ([CompanyId], [PolicyKey], [Version], [BooleanValue], [AmountValue], [RecordedAtUtc], [RecordedBy], [Reason])
            VALUES ('{CompanyA:D}', 'finance.opening-period', 1, 1, 1, SYSUTCDATETIME(), N'SENTETIK', N'Synthetic foreign amount')
            """));
        Assert.Equal(547, foreignKey.Number);

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52611, refused.Number);
        Assert.Equal(1, await run.CountAsync(
            "SELECT COUNT(*) FROM [settings].[CompanyPolicyVersions] WHERE [PolicyKey] = 'accounting.journal-gm-approval-limit'"));
    }

    private static async Task<AccountingJournalGmApprovalLimitViewV1> ReadJournalGmAsync(HttpClient client)
    {
        using var response = await client.GetAsync(JournalGmRoot);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AccountingJournalGmApprovalLimitViewV1>())!;
    }
}
