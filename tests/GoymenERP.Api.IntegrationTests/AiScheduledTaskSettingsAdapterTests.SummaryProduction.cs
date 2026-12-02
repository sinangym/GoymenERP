using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Gateway;
using GoymenERP.Api.Ai.ScheduledTasks;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.Work.Domain;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiScheduledTaskSettingsAdapterTests
{
    [Fact]
    public async Task System_summary_uses_native_gateway_reservation_settlement_and_actual_owner_grounding_without_impersonation()
    {
        var f = new Fixture(); var source = new SummaryGrounding();
        var budget = SummaryBudget();
        var adapter = new AiScheduledTaskSummaryComposerV1(f.Company, f.User, Options.Create(f.Runtime), Options.Create(f.Options),
            source, backgroundGateway: Background(budget));
        var request = SummaryRequest(f);
        var result = await adapter.ComposeAsync(request, _ => Task.CompletedTask);
        Assert.NotNull(result);
        Assert.Equal(source.Value.DigestId, result.Citation.TargetId);
        Assert.Equal(result.SourceSha256, result.Citation.SourceVersion);
        Assert.Equal(2, source.Reads);
        var reservation = Assert.Single(budget.Reservations);
        Assert.Equal(AiFeatureV1.Scheduled, reservation.Feature);
        Assert.Equal(AiTaskKindV1.Summarize, reservation.TaskKind);
        Assert.Equal(AiScheduledTaskSystemExecutionV1.ActorId, reservation.ActorId);
        Assert.NotEqual(request.OwnerActorId, reservation.ActorId);
        Assert.NotNull(Assert.Single(budget.Entries).Value.Used);
        Assert.True(await adapter.ValidateAsync(request, result, _ => Task.CompletedTask));
        Assert.Single(budget.Reservations); // Reading retained evidence never dispatches again.
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("foreign")]
    [InlineData("budget")]
    [InlineData("drift")]
    [InlineData("flag")]
    public async Task Missing_foreign_changed_or_unfunded_grounding_never_produces_a_successful_summary(string fault)
    {
        var f = new Fixture(); var source = new SummaryGrounding(); var budget = SummaryBudget();
        if (fault == "missing") source.Missing = true;
        if (fault == "foreign") source.Value = source.Value with { CompanyId = TestCompanyIds.CompanyB };
        if (fault == "budget") budget.Policy = budget.Policy with { MonthlyUsageCeiling = 0 };
        if (fault == "drift") source.AfterRead = () => source.Value = source.Value with { Counts = [new("task-assigned", 2)] };
        if (fault == "flag") f.Runtime.Enabled = false;
        var adapter = new AiScheduledTaskSummaryComposerV1(f.Company, f.User, Options.Create(f.Runtime), Options.Create(f.Options),
            source, backgroundGateway: Background(budget));
        if (fault is "foreign" or "flag")
            Assert.Equal(503, (await Assert.ThrowsAsync<AiScheduledTaskException>(() => adapter.ComposeAsync(SummaryRequest(f), _ => Task.CompletedTask))).Status);
        else Assert.Null(await adapter.ComposeAsync(SummaryRequest(f), _ => Task.CompletedTask));
        if (fault is "missing" or "foreign" or "flag") Assert.Empty(budget.Reservations);
    }

    private static AiScheduledTaskBackgroundGatewayV1 Background(InMemoryAiGatewayStore budget) =>
        new(Options.Create(AiGatewayTests.ReadyOptions()), new BackgroundEnvironment(), new FakeAiModelProvider(),
            [new FakeAiAnswerComposer(AiModelPlacementV1.OnPremises)], new ScheduledAutomationDouble(budget, budget));

    private sealed class BackgroundEnvironment : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "GoymenERP.Api.IntegrationTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; }
            = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
    private static InMemoryAiGatewayStore SummaryBudget()
    {
        var store = new InMemoryAiGatewayStore(Company);
        store.Policy = store.Policy with { Routes = [new(AiTaskKindV1.Summarize, AiDataClassV1.Internal,
            AiModelPlacementV1.OnPremises, InMemoryAiGatewayStore.LocalDeployment)] };
        return store;
    }
    private static AiScheduledTaskSummaryRequestV1 SummaryRequest(Fixture fixture) =>
        new(Company, Guid.Parse("62ba7319-1111-4111-8111-000000000001"), fixture.User.Actor,
            AiScheduledTaskSystemExecutionV1.ActorId, new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero), "work-schedule-1", new("summary", "summary"));
    private sealed class SummaryGrounding : IWorkScheduledMorningGroundingReadV1
    {
        internal WorkMorningSummaryV1 Value = new(Company, Guid.Parse("62ba7319-1111-4111-8111-000000000002"),
            new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero), "work-schedule-1", [new("task-assigned", 1)]);
        internal int Reads; internal bool Missing; internal Action? AfterRead;
        public Task<WorkMorningSummaryV1?> ReadGroundingAsync(WorkScheduledMorningReadRequestV1 request, CancellationToken token = default)
        {
            Reads++; var result = Value; AfterRead?.Invoke();
            return Task.FromResult<WorkMorningSummaryV1?>(Missing ? null : result);
        }
    }
}
