using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Logging.Abstractions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SAT-D344 (AG-058-19): the sales weighing-difference rate on real SQL Server, through the owner's service (no HTTP route yet).</summary>
public sealed partial class SettingsCompanyPolicySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Weighing_difference_rate_is_absent_until_published_then_versioned_replayed_audited_and_company_bound_on_real_sql()
    {
        await using var run = await HostRun.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddWeighingDifferencePolicies().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        Assert.Null(await ReadAsync(CompanyA));
        Assert.Equal("PendingApproval", await WeighAsync(CompanyA, 1000.001m));
        var first = new PublishWeighingDifferencePolicyRequestV1("0", "0.5", "SENTETIK first");
        Assert.Equal(204, (await PublishAsync(first, "rate-1")).Answer.StatusCode);
        var replay = await PublishAsync(first, "rate-1");
        Assert.Equal((204, true), (replay.Answer.StatusCode, replay.IsReplay));
        Assert.Equal(WeighingDifferencePolicyCodesV1.IdempotencyConflict, (await PublishAsync(first with { ExcessApprovalRatePercent = "1" }, "rate-1")).Answer.Code);
        Assert.Equal(WeighingDifferencePolicyCodesV1.VersionConflict, (await PublishAsync(first, "rate-stale")).Answer.Code);
        Assert.Equal(WeighingDifferencePolicyCodesV1.RequestInvalid,
            (await PublishAsync(new("1", "0", "SENTETIK zero"), "rate-zero")).Answer.Code);
        Assert.Equal("Recorded", await WeighAsync(CompanyA, 1004.999m));
        Assert.Equal("PendingApproval", await WeighAsync(CompanyA, 1005m));
        Assert.Equal("PendingApproval", await WeighAsync(CompanyB, 1000.001m));
        Assert.Equal(204, (await PublishAsync(new("1", "0.75", "SENTETIK second"), "rate-2")).Answer.StatusCode);

        var current = await ReadAsync(CompanyA);
        Assert.Equal((CompanyA, 2L, 0.75m), (current!.CompanyId, current.Version, current.ExcessApprovalRatePercent));
        Assert.Null(await ReadAsync(CompanyB));
        await using (var port = run.Numbers(CompanyA))
        {
            Assert.Equal(WeighingDifferencePolicyCodesV1.AccessDenied,
                (await Assert.ThrowsAsync<SettingsPrerequisiteException>(() => Service(port.Database, CompanyA).GetAsync(CompanyB))).Code);
            var history = await Service(port.Database, CompanyA).ReadAsync();
            Assert.Equal(("2", "0.5"), (history.Version, history.Versions[1].ExcessApprovalRatePercent));
        }

        Assert.Equal(2, await run.CountAsync("SELECT COUNT(*) FROM [settings].[WeighingDifferencePolicies]"));
        Assert.Equal(2, await run.CountAsync("SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityType] = N'Settings.WeighingDifferencePolicy'"));
        Assert.Equal(52660, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(2, await run.CountAsync("SELECT COUNT(*) FROM [settings].[WeighingDifferencePolicies]"));

        async Task<SettingsWeighingDifferencePolicyV1?> ReadAsync(Guid company)
        {
            await using var port = run.Numbers(company);
            return await Service(port.Database, company).GetAsync(company);
        }

        // The real Logistics rule over the stored rate: the 1,000 kg note, no free stock to cover the excess.
        async Task<string> WeighAsync(Guid company, decimal scaleKg)
        {
            await using var port = run.Numbers(company);
            return (await WeighingRateHarness.RecordAsync(company, Service(port.Database, company), scaleKg)).Status;
        }

        async Task<CompanyPolicyCommandResultV1> PublishAsync(PublishWeighingDifferencePolicyRequestV1 request, string key)
        {
            await using var port = run.Numbers(CompanyA);
            var context = new CompanyContext(); context.Set(CompanyA);
            var authority = new InvoiceAuthority();
            return await new SettingsWeighingDifferencePolicy(port.Database, context, new FixedActor(CompanyA), authority, authority,
                port.Audit, port.AuditWriter, TimeProvider.System, NullLogger<SettingsWeighingDifferencePolicy>.Instance)
                .PublishAsync(request, NumberMetadata(key));
        }

        static SettingsWeighingDifferencePolicy Service(SettingsDbContext database, Guid company)
        {
            var context = new CompanyContext(); context.Set(company);
            var authority = new InvoiceAuthority(); var audit = new InvoiceAuditSpy();
            return new(database, context, new FixedActor(company), authority, authority, audit, audit, TimeProvider.System,
                NullLogger<SettingsWeighingDifferencePolicy>.Instance);
        }
    }
}
