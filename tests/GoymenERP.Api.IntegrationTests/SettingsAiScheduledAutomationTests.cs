using GoymenERP.Api.Ai.ScheduledTasks;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed class SettingsAiScheduledAutomationTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    [Fact]
    public async Task Native_DI_without_HttpContext_never_opens_the_user_ports_or_ownerless_automation()
    {
        using var scope = factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        Assert.Null(services.GetRequiredService<IHttpContextAccessor>().HttpContext);
        Assert.False(services.GetRequiredService<ICurrentUser>().IsAuthenticated);
        services.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyA);
        Assert.IsType<AiScheduledTaskBackgroundGatewayV1>(services.GetRequiredService<AiScheduledTaskBackgroundGatewayV1>());
        var userPolicy = services.GetRequiredService<ISettingsAiGatewayPolicyProviderV1>();
        var userBudget = services.GetRequiredService<ISettingsAiBudgetLedgerV1>();
        Assert.Equal(CompanyPolicyProblemCodesV1.AccessDenied,
            (await Assert.ThrowsAsync<SettingsPrerequisiteException>(() => userPolicy.GetAiGatewayPolicyAsync(TestCompanyIds.CompanyA))).Code);
        await Assert.ThrowsAsync<SettingsPrerequisiteException>(() => userBudget.GetCurrentMonthUsageAsync(TestCompanyIds.CompanyA));
        var automation = services.GetRequiredService<ISettingsAiScheduledAutomationV1>();
        Assert.Throws<SettingsPrerequisiteException>(() => automation.Bind(TestCompanyIds.CompanyA, Guid.Empty, (_, _, _) => Task.CompletedTask));
        Assert.Throws<SettingsPrerequisiteException>(() => automation.Bind(TestCompanyIds.CompanyA, Guid.NewGuid(), null!));
        var owner = Guid.NewGuid(); var checks = 0;
        var execution = automation.Bind(TestCompanyIds.CompanyA, owner, (company, expected, _) =>
        {
            Assert.Equal(TestCompanyIds.CompanyA, company); Assert.Equal(owner, expected); checks++;
            throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.AccessDenied);
        });
        await Assert.ThrowsAsync<SettingsPrerequisiteException>(() => execution.GetAiGatewayPolicyAsync(TestCompanyIds.CompanyA));
        Assert.Equal(1, checks);
        await Assert.ThrowsAsync<SettingsPrerequisiteException>(() => execution.GetCurrentMonthUsageAsync(TestCompanyIds.CompanyB));
        Assert.Equal(1, checks); // company mismatch is refused before the owner callback or SQL.
        await Assert.ThrowsAsync<SettingsPrerequisiteException>(() => execution.ReserveAsync(new(TestCompanyIds.CompanyA, 1,
            AiFeatureV1.Panel, AiTaskKindV1.Answer, AiModelPlacementV1.OnPremises, "SENTETIK", "actor", "corr")));
        await Assert.ThrowsAsync<SettingsPrerequisiteException>(() => execution.SettleAsync(TestCompanyIds.CompanyA, Guid.NewGuid(), 0));
    }
}
