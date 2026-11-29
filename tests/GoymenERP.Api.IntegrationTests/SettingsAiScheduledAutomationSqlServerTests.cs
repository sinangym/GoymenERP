using System.Data.Common;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Gateway;
using GoymenERP.Api.Ai.ScheduledTasks;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class SettingsCompanyPolicySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Native_scheduled_background_has_no_HttpUser_and_reuses_policy_reservation_settlement_in_one_ledger()
    {
        await using var run = await HostRun.StartAsync();
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, SettingsAiGatewayPermissionsV1.Manage);
        using var editor = run.Client(subject, CompanyA);
        await run.CommandAsync(editor, AiGatewayRoot + "/versions", "scheduled-native",
            new RecordAiGatewayPolicyRequestV1("0", 10000, 500, ["Scheduled"],
                [new("Summarize", "Internal", "OnPremises", "SENTETIK-native")], "SENTETIK background", 1));
        await using var scope = run.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<ICompanyContext>().Set(CompanyA);
        Assert.Null(services.GetRequiredService<IHttpContextAccessor>().HttpContext);
        Assert.False(services.GetRequiredService<ICurrentUser>().IsAuthenticated);
        await Assert.ThrowsAsync<SettingsPrerequisiteException>(() =>
            services.GetRequiredService<ISettingsAiGatewayPolicyProviderV1>().GetAiGatewayPolicyAsync(CompanyA));
        var automation = services.GetRequiredService<ISettingsAiScheduledAutomationV1>();
        var owner = Guid.NewGuid(); var checks = 0; var allowed = true;
        Task Fence(Guid company, Guid actor, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); Assert.Equal(CompanyA, company); Assert.Equal(owner, actor); checks++;
            if (!allowed) throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.AccessDenied);
            return Task.CompletedTask;
        }
        var execution = automation.Bind(CompanyA, owner, Fence);
        Assert.Equal(1, (await execution.GetAiGatewayPolicyAsync(CompanyA)).MaximumActiveMorningTasks);
        Assert.Equal(0, (await execution.GetCurrentMonthUsageAsync(CompanyA)).EntryCount);
        var gateway = new AiScheduledTaskBackgroundGatewayV1(Options.Create(AiGatewayTests.ReadyOptions()),
            new ScheduledEnvironment(), new FakeAiModelProvider(), [new FakeAiAnswerComposer(AiModelPlacementV1.OnPremises)], automation);
        var source = new AiSourceV1("work.scheduled-morning-summary", "v1", "work.digest", Guid.NewGuid(),
            "SENTETIK", "sentetik-source", DateTimeOffset.UtcNow, AiDataClassV1.Internal);
        var result = await gateway.ComposeAsync(new(AiFeatureV1.Scheduled, AiTaskKindV1.Summarize, "SENTETIK summarize", AiDataClassV1.Internal,
            [new(source.ToolId, source.ToolVersion, "{\"count\":1}", source)],
            new(CompanyA, "ai.scheduled-task.system", "scheduled-corr", "scheduled-cause")), owner,
            ct => Fence(CompanyA, owner, ct), CancellationToken.None);
        Assert.Equal(AiGatewayStatusV1.Answered, result.Status);
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [settings].[AiBudgetLedgerEntries] WHERE [State]=2"));
        Assert.Equal(1, (await execution.GetCurrentMonthUsageAsync(CompanyA)).EntryCount);
        Assert.True(checks > 10);
        allowed = false;
        await Assert.ThrowsAsync<SettingsPrerequisiteException>(() => execution.GetAiGatewayPolicyAsync(CompanyA));
        await Assert.ThrowsAsync<SettingsPrerequisiteException>(() => execution.GetCurrentMonthUsageAsync(CompanyA));
    }

    [SqlServerFact]
    public async Task Native_policy_authority_lost_during_SQL_and_unreadable_budget_fail_closed()
    {
        await using var run = await HostRun.StartAsync();
        var company = new CompanyContext(); company.Set(CompanyA);
        var observer = new ScheduledSqlObserver();
        await using var database = new SettingsDbContext(new DbContextOptionsBuilder<SettingsDbContext>()
            .UseSqlServer(run.DatabaseConnectionString).AddInterceptors(observer).Options, company);
        var owner = Guid.NewGuid(); var denied = false;
        var execution = new SettingsAiScheduledAutomationV1(database, company, TimeProvider.System).Bind(CompanyA, owner, (_, _, _) =>
        {
            if (denied) throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.AccessDenied);
            return Task.CompletedTask;
        });
        observer.AfterRead = () => denied = true;
        Assert.Equal(CompanyPolicyProblemCodesV1.AccessDenied,
            (await Assert.ThrowsAsync<SettingsPrerequisiteException>(() => execution.GetAiGatewayPolicyAsync(CompanyA))).Code);
        denied = false; observer.AfterRead = null; observer.Unreadable = true;
        Assert.Equal(CompanyPolicyProblemCodesV1.ProviderUnavailable,
            (await Assert.ThrowsAsync<SettingsPrerequisiteException>(() => execution.GetCurrentMonthUsageAsync(CompanyA))).Code);
        Assert.Equal(0, await run.CountAsync("SELECT COUNT(*) FROM [settings].[AiBudgetLedgerEntries]"));
    }

    private sealed class ScheduledSqlObserver : DbCommandInterceptor
    {
        internal Action? AfterRead; internal bool Unreadable;
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken token = default)
        {
            if (Unreadable) throw new InvalidOperationException("SENTETIK budget unreadable");
            return ValueTask.FromResult(result);
        }
        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken token = default)
        { AfterRead?.Invoke(); return ValueTask.FromResult(result); }
    }
    private sealed class ScheduledEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "GoymenERP.Api.IntegrationTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
