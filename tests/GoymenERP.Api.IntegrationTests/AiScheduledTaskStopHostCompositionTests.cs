using GoymenERP.Api.Ai.ScheduledTasks;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.AiKnowledge.Infrastructure.ScheduledTasks;
using GoymenERP.Modules.Work.Domain;
using GoymenERP.Modules.Work.Infrastructure.Collaboration;
using GoymenERP.Modules.Work.Infrastructure.Outbox;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

// Native Program registrations; no SQL, dispatch activation, principal substitution or model/provider execution.
public sealed class AiScheduledTaskStopHostCompositionTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    [Fact]
    public void Native_host_declares_only_the_committed_stop_event_to_the_existing_Work_dispatcher()
    {
        var registry = factory.Services.GetRequiredService<WorkOutboxRegistry>();
        var source = Assert.Single(registry.Sources, row => row.SourceName == AiScheduledTaskStoppedEventV1.SourceName);
        Assert.Equal(typeof(AiScheduledTaskStoppedOutboxSourceV1), source.ImplementationType);
        var published = Assert.Single(source.Publishes);
        Assert.Equal((AiScheduledTaskStoppedEventV1.EventType, 1), (published.EventType, published.Version));
        var consumer = Assert.Single(registry.Consumers, row => row.ConsumerName == "work.ai-scheduled-task-stopped");
        Assert.Equal(typeof(AiScheduledTaskStoppedNotificationConsumerV1), consumer.ImplementationType);
        var subscribed = Assert.Single(consumer.Subscriptions);
        Assert.Equal((AiScheduledTaskStoppedEventV1.SourceName, AiScheduledTaskStoppedEventV1.EventType, 1),
            (subscribed.SourceName, subscribed.EventType, subscribed.Version));
        Assert.False(factory.Services.GetRequiredService<IOptions<WorkOutboxDispatcherOptions>>().Value.Enabled);
    }

    [Fact]
    public void Native_Work_cycle_and_recipient_read_share_existing_scoped_owner_without_a_second_worker_engine()
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyA);
        Assert.IsType<AiScheduledTaskSystemCycleV1>(scope.ServiceProvider.GetRequiredService<IWorkPostDigestCycleV1>());
        Assert.IsType<AiScheduledTaskSystemAuthorityV1>(scope.ServiceProvider.GetRequiredService<IWorkScheduledReadAuthorityV1>());
        var reader = scope.ServiceProvider.GetRequiredService<IWorkMorningSummaryReadV1>();
        Assert.IsType<WorkMorningSummaryReadV1>(reader);
        Assert.Same(reader, scope.ServiceProvider.GetRequiredService<IWorkScheduledMorningReceiptReadV1>());
    }
}
