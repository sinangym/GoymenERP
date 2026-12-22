using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Logging.Abstractions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-177 (ALS-D114): the overdelivery thresholds on real SQL Server, through the owner's service (no HTTP route yet).</summary>
public sealed partial class SettingsCompanyPolicySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Overdelivery_policy_is_absent_until_published_then_versioned_replayed_audited_and_company_bound_on_real_sql()
    {
        await using var run = await HostRun.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddGoodsReceiptOverdeliveryPolicies().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        Assert.Null(await ReadAsync(CompanyA));
        var first = new PublishGoodsReceiptOverdeliveryPolicyRequestV1("0", "1", "2", "SENTETIK first");
        Assert.Equal(204, (await PublishAsync(first, "over-1")).Answer.StatusCode);
        var replay = await PublishAsync(first, "over-1");
        Assert.Equal((204, true), (replay.Answer.StatusCode, replay.IsReplay));
        Assert.Equal(GoodsReceiptOverdeliveryPolicyCodesV1.IdempotencyConflict, (await PublishAsync(first with { ApprovalPercent = "3" }, "over-1")).Answer.Code);
        Assert.Equal(GoodsReceiptOverdeliveryPolicyCodesV1.VersionConflict, (await PublishAsync(first, "over-stale")).Answer.Code);
        Assert.Equal(GoodsReceiptOverdeliveryPolicyCodesV1.RequestInvalid,
            (await PublishAsync(new("1", "3", "2", "SENTETIK reversed"), "over-reversed")).Answer.Code);
        Assert.Equal(204, (await PublishAsync(new("1", "0.5", "1.25", "SENTETIK second"), "over-2")).Answer.StatusCode);

        var current = await ReadAsync(CompanyA);
        Assert.Equal((CompanyA, 2L, 0.5m, 1.25m), (current!.CompanyId, current.Version, current.WarningPercent, current.ApprovalPercent));
        Assert.Null(await ReadAsync(CompanyB));
        await using (var port = run.Numbers(CompanyA))
        {
            Assert.Equal(GoodsReceiptOverdeliveryPolicyCodesV1.AccessDenied,
                (await Assert.ThrowsAsync<SettingsPrerequisiteException>(() => Service(port.Database, CompanyA).GetAsync(CompanyB))).Code);
            var history = await Service(port.Database, CompanyA).ReadAsync();
            Assert.Equal(("2", "1", "2"), (history.Version, history.Versions[1].WarningPercent, history.Versions[1].ApprovalPercent));
        }

        Assert.Equal(2, await run.CountAsync("SELECT COUNT(*) FROM [settings].[GoodsReceiptOverdeliveryPolicies]"));
        Assert.Equal(2, await run.CountAsync("SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityType] = N'Settings.GoodsReceiptOverdeliveryPolicy'"));
        Assert.Equal(52627, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(2, await run.CountAsync("SELECT COUNT(*) FROM [settings].[GoodsReceiptOverdeliveryPolicies]"));

        async Task<SettingsGoodsReceiptOverdeliveryPolicyV1?> ReadAsync(Guid company)
        {
            await using var port = run.Numbers(company);
            return await Service(port.Database, company).GetAsync(company);
        }

        async Task<CompanyPolicyCommandResultV1> PublishAsync(PublishGoodsReceiptOverdeliveryPolicyRequestV1 request, string key)
        {
            await using var port = run.Numbers(CompanyA);
            var context = new CompanyContext(); context.Set(CompanyA);
            var authority = new InvoiceAuthority();
            return await new SettingsGoodsReceiptOverdeliveryPolicy(port.Database, context, new FixedActor(CompanyA), authority, authority,
                port.Audit, port.AuditWriter, TimeProvider.System, NullLogger<SettingsGoodsReceiptOverdeliveryPolicy>.Instance)
                .PublishAsync(request, NumberMetadata(key));
        }

        static SettingsGoodsReceiptOverdeliveryPolicy Service(SettingsDbContext database, Guid company)
        {
            var context = new CompanyContext(); context.Set(company);
            var authority = new InvoiceAuthority(); var audit = new InvoiceAuditSpy();
            return new(database, context, new FixedActor(company), authority, authority, audit, audit, TimeProvider.System,
                NullLogger<SettingsGoodsReceiptOverdeliveryPolicy>.Instance);
        }
    }
}
