using GoymenERP.Api.PurchasingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Logging.Abstractions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-031 (ALS-D136, ALS-D140): the line approval rule on real SQL Server, through the owner's service (no HTTP route yet).</summary>
public sealed partial class SettingsCompanyPolicySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Line_approval_policy_is_off_until_a_complete_one_is_published_then_versioned_audited_and_company_bound_on_real_sql()
    {
        await using var run = await HostRun.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddPurchaseOrderLineApprovalPolicies().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var manager = Guid.NewGuid(); var second = Guid.NewGuid(); var responsible = Guid.NewGuid();
        var production = new SettingsPurchaseApprovalDepartmentV1(Guid.NewGuid(), "SENTETIK üretim", responsible);
        var complete = new PublishPurchaseOrderLineApprovalPolicyRequestV1("0", true, "1000", "5000.50", second, [production], "SENTETIK açılış");

        Assert.False((await PortAsync(CompanyA)).Enabled);
        // On, but someone would have to guess: nothing is saved.
        foreach (var (request, code) in new[]
                 {
                     (complete with { DepartmentLimit = null }, PurchaseOrderLineApprovalPolicyCodesV1.Incomplete),
                     (complete with { Departments = [production, new(Guid.NewGuid(), "SENTETIK depo", null)] }, PurchaseOrderLineApprovalPolicyCodesV1.Incomplete),
                     (complete with { SecondManagerUserId = manager }, PurchaseOrderLineApprovalPolicyCodesV1.SecondManagerIsGeneralManager),
                     (complete with { Enabled = false, SecondManagerUserId = manager }, PurchaseOrderLineApprovalPolicyCodesV1.SecondManagerIsGeneralManager),
                     (complete with { DepartmentLimit = "-1" }, PurchaseOrderLineApprovalPolicyCodesV1.RequestInvalid),
                 })
            Assert.Equal(code, (await PublishAsync(request, "line-1")).Answer.Code);
        await Assert.ThrowsAsync<SettingsPrerequisiteException>(() => PublishAsync(complete, "line-1", directory: false));
        Assert.Equal(0, await run.CountAsync("SELECT COUNT(*) FROM [settings].[PurchaseOrderLineApprovalPolicies]"));

        // A half-filled rule may be saved while it is off, and does not turn anything on.
        var draft = new PublishPurchaseOrderLineApprovalPolicyRequestV1("0", false, "1000", null, null, [production with { ResponsibleUserId = null }], "SENTETIK taslak");
        Assert.Equal(204, (await PublishAsync(draft, "line-1")).Answer.StatusCode);
        var off = await PortAsync(CompanyA);
        Assert.Equal((false, 1L), (off.Enabled, off.Version));
        Assert.Null(off.Limits);
        Assert.Empty(off.DepartmentResponsibles);

        var first = complete with { ExpectedVersion = "1" };
        Assert.Equal(204, (await PublishAsync(first, "line-2")).Answer.StatusCode);
        var replay = await PublishAsync(first, "line-2");
        Assert.Equal((204, true), (replay.Answer.StatusCode, replay.IsReplay));
        Assert.Equal(PurchaseOrderLineApprovalPolicyCodesV1.IdempotencyConflict,
            (await PublishAsync(first with { Departments = [production with { Name = "SENTETIK başka" }] }, "line-2")).Answer.Code);
        Assert.Equal(PurchaseOrderLineApprovalPolicyCodesV1.VersionConflict, (await PublishAsync(first, "line-stale")).Answer.Code);

        var on = await PortAsync(CompanyA);
        Assert.Equal((CompanyA, 2L, true, second.ToString("D")), (on.CompanyId, on.Version, on.Enabled, on.SecondManagerId));
        Assert.Equal((1000m, 5000.50m), (on.Limits!.DepartmentLimit, on.Limits.InvestmentUpperLimit));
        Assert.Equal(responsible.ToString("D"), Assert.Single(on.DepartmentResponsibles, item => item.Key == production.DepartmentId).Value);
        Assert.Equal("SENTETIK üretim", on.DepartmentNames![production.DepartmentId]);
        Assert.False((await PortAsync(CompanyB)).Enabled);
        await using (var port = run.Numbers(CompanyA))
        {
            Assert.Equal(PurchaseOrderLineApprovalPolicyCodesV1.AccessDenied,
                (await Assert.ThrowsAsync<SettingsPrerequisiteException>(() => Service(port.Database, CompanyA).GetAsync(CompanyB))).Code);
            var history = await Service(port.Database, CompanyA).ReadAsync();
            Assert.Equal(("2", false, "1000"), (history.Version, history.Versions[1].Enabled, history.Versions[1].DepartmentLimit));
        }

        Assert.Equal(2, await run.CountAsync("SELECT COUNT(*) FROM [settings].[PurchaseOrderLineApprovalPolicies]"));
        Assert.Equal(2, await run.CountAsync("SELECT COUNT(*) FROM [settings].[PurchaseOrderLineApprovalDepartments]"));
        Assert.Equal(2, await run.CountAsync("SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityType] = N'Settings.PurchaseOrderLineApprovalPolicy'"));
        // The database itself refuses a rule that is on without its limits.
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE [settings].[PurchaseOrderLineApprovalPolicies] SET [DepartmentLimit] = NULL WHERE [Enabled] = 1"))).Number);
        Assert.Equal(52669, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(2, await run.CountAsync("SELECT COUNT(*) FROM [settings].[PurchaseOrderLineApprovalPolicies]"));

        async Task<Modules.Purchasing.Application.Contracts.PurchaseOrderLineApprovalPolicyV1> PortAsync(Guid company)
        {
            await using var port = run.Numbers(company);
            return await new SettingsPurchaseOrderLineApprovalPolicyPort(Service(port.Database, company), new NoGeneralManager()).ReadAsync(company);
        }

        async Task<CompanyPolicyCommandResultV1> PublishAsync(PublishPurchaseOrderLineApprovalPolicyRequestV1 request, string key, bool directory = true)
        {
            await using var port = run.Numbers(CompanyA);
            var context = new CompanyContext(); context.Set(CompanyA);
            var authority = new InvoiceAuthority();
            return await new SettingsPurchaseOrderLineApprovalPolicy(port.Database, context, new FixedActor(CompanyA), authority, authority,
                port.Audit, port.AuditWriter, TimeProvider.System, NullLogger<SettingsPurchaseOrderLineApprovalPolicy>.Instance,
                directory ? new GeneralManager(manager) : null).PublishAsync(request, NumberMetadata(key));
        }

        static SettingsPurchaseOrderLineApprovalPolicy Service(SettingsDbContext database, Guid company)
        {
            var context = new CompanyContext(); context.Set(company);
            var authority = new InvoiceAuthority(); var audit = new InvoiceAuditSpy();
            return new(database, context, new FixedActor(company), authority, authority, audit, audit, TimeProvider.System,
                NullLogger<SettingsPurchaseOrderLineApprovalPolicy>.Instance);
        }
    }

    private sealed class NoGeneralManager : GoymenERP.Modules.Identity.Application.Contracts.IPermissionHolderListPortV1
    {
        public Task<GoymenERP.Modules.Identity.Application.Contracts.PermissionHolderListAnswerV1> ListAsync(
            GoymenERP.Modules.Identity.Application.Contracts.PermissionHolderListRequestV1 request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GoymenERP.Modules.Identity.Application.Contracts.PermissionHolderListAnswerV1(
                GoymenERP.Modules.Identity.Application.Contracts.UserDirectoryOutcomeV1.Found, []));
    }

    private sealed class GeneralManager(Guid person) : ISettingsGeneralManagerReadPortV1
    {
        public Task<bool> IsGeneralManagerAsync(Guid companyId, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(companyId == CompanyA && userId == person);
    }
}
