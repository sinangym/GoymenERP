using System.Collections.Concurrent;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Organization.Infrastructure.Persistence;
using GoymenERP.Modules.Work.Infrastructure.Outbox;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-064: the background service as the host runs it, over a module test's own database and with that module's real consumer. Every
/// "host" is a new registry, container, dispatcher and background service; only the database lives on. SENTETIK / NOT_ENV.
/// </summary>
internal static class OutboxRestartProof
{
    public static async Task StopConnectAndRestartTwiceAsync(string connectionString, WorkInboxEventV1[] events, string consumerName,
        Func<WorkInboxEventV1, CancellationToken, Task> handle, Func<Task<int>> countResults)
    {
        var handled = new ConcurrentQueue<Guid>();
        async Task Recorded(WorkInboxEventV1 item, CancellationToken token)
        {
            await handle(item, token);
            handled.Enqueue(item.EventId);
        }

        // 1. No consumer: the service ends by itself, nothing is read, and the authorized list says so.
        await using (var stopped = new Host(connectionString, events, consumerName, null))
        {
            await stopped.Service.StartAsync(CancellationToken.None);
            await stopped.Service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(30));
            var seen = await stopped.ListAsync();
            Assert.Equal(WorkOutboxDispatcherStatesV1.BlockedMissingConsumer, seen.DispatcherState);
            Assert.Equal((events.Length, false), (Assert.Single(seen.UnsubscribedEvents).WaitingCount, seen.UnsubscribedEvents[0].IsPartial));
            Assert.Equal((0, 0, 0), (await stopped.CursorsAsync(), handled.Count, await countResults()));
        }

        // 2. The consumer is connected and the host restarts: every waiting event is handled, in order.
        await using (var connected = new Host(connectionString, events, consumerName, Recorded))
        {
            await connected.RunTwoCyclesAsync();
            Assert.Equal(events.Select(item => item.EventId), handled);
            Assert.Equal((1, events.Length), (await connected.CursorsAsync(), await countResults()));
            var seen = await connected.ListAsync();
            Assert.Equal((WorkOutboxDispatcherStatesV1.On, 0, 0), (seen.DispatcherState, seen.UnsubscribedEvents.Count, seen.Total));
        }

        // 3. One more restart adds nothing.
        await using (var again = new Host(connectionString, events, consumerName, Recorded))
        {
            await again.RunTwoCyclesAsync();
            Assert.Equal((events.Length, events.Length), (handled.Count, await countResults()));
        }
    }

    private sealed class Host : IAsyncDisposable
    {
        private readonly string connectionString;
        private readonly ServiceProvider provider;
        private readonly Guid company;
        private readonly Events source;

        public Host(string connectionString, WorkInboxEventV1[] events, string consumerName, Func<WorkInboxEventV1, CancellationToken, Task>? handle)
        {
            this.connectionString = connectionString;
            company = events[0].CompanyId;
            source = new Events(events);
            var options = Options.Create(new WorkOutboxDispatcherOptions
            {
                Enabled = true, BatchSize = 2, MaxAttempts = 2, InitialBackoff = TimeSpan.FromSeconds(1), MaxBackoff = TimeSpan.FromSeconds(2),
                PollInterval = TimeSpan.FromMilliseconds(100),
            });
            var registry = new WorkOutboxRegistry();
            registry.AddSource(source.SourceName, typeof(Events), [new WorkOutboxEventTypeV1(events[0].EventType, events[0].Version)]);
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddScoped<ICompanyContext, CompanyContext>();
            services.AddDbContext<WorkDbContext>(o => o.UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", WorkDbContext.Schema)));
            services.AddDbContext<OrganizationDbContext>(o => o.UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "organization")));
            services.AddScoped<OrganizationBootstrapWriteScope>();
            services.AddScoped<ICompanyLifecycleReadPortV1, OrganizationCompanyLifecycleReader>();
            services.AddSingleton<IOutboxSourceV1>(source);
            services.AddSingleton<IOutboxCompanyDirectoryV1>(new OutboxRequeueProof.OneCompany(company));
            services.AddSingleton(registry);
            services.AddSingleton<IWorkOutboxDispatcherStateV1>(new WorkOutboxDispatcherStateV1(registry, options));
            if (handle is not null)
            {
                registry.AddConsumer(consumerName, typeof(Consumer), [new WorkInboxSubscriptionV1(source.SourceName, events[0].EventType, events[0].Version)]);
                services.AddSingleton<IOutboxConsumerV1>(new Consumer(events[0], consumerName, handle));
            }

            provider = services.BuildServiceProvider();
            Service = new WorkOutboxDispatcherHostedService(new WorkOutboxDispatcher(provider.GetRequiredService<IServiceScopeFactory>(), options,
                TimeProvider.System, NullLogger<WorkOutboxDispatcher>.Instance), registry, TimeProvider.System, NullLogger<WorkOutboxDispatcherHostedService>.Instance);
        }

        public WorkOutboxDispatcherHostedService Service { get; }

        /// <summary>Until the source was found empty twice after the cursor: everything before it was handled and recorded.</summary>
        public async Task RunTwoCyclesAsync()
        {
            await Service.StartAsync(CancellationToken.None);
            await source.EmptyTwice.WaitAsync(TimeSpan.FromSeconds(60));
            await Service.StopAsync(CancellationToken.None);
        }

        public async Task<int> CursorsAsync()
        {
            await using var work = Work(out _);
            return await work.OutboxSourceCursors.CountAsync();
        }

        public async Task<WorkOutboxStuckDeliveryPageV1> ListAsync()
        {
            await using var work = Work(out var context);
            var keeper = new OutboxRequeueProof.Keeper(company);
            return await new WorkOutboxRequeueServiceV1(work, context, keeper, keeper, new AuditEventCollector(), new CorrelationContext(),
                TimeProvider.System, provider, NullLogger<WorkOutboxRequeueServiceV1>.Instance).ListAsync(0, 50);
        }

        public async ValueTask DisposeAsync()
        {
            Service.Dispose();
            await provider.DisposeAsync();
        }

        private WorkDbContext Work(out CompanyContext context)
        {
            context = new CompanyContext();
            context.Set(company);
            return new WorkDbContext(new DbContextOptionsBuilder<WorkDbContext>()
                .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", WorkDbContext.Schema)).Options, context);
        }
    }

    private sealed class Events(WorkInboxEventV1[] events) : IOutboxSourceV1
    {
        private readonly TaskCompletionSource emptyTwice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int empty;

        public string SourceName => events[0].SourceName;
        public Task EmptyTwice => emptyTwice.Task;

        public Task<IReadOnlyList<OutboxMessageEnvelopeV1>> ReadAfterAsync(string? afterPosition, int maxCount, CancellationToken cancellationToken)
        {
            var after = afterPosition is null ? 0 : int.Parse(afterPosition);
            OutboxMessageEnvelopeV1[] page = [.. events.Select((item, index) => new OutboxMessageEnvelopeV1(item.SourceName, item.EventId, item.CompanyId,
                item.EventType, item.Version, item.PayloadJson, item.OccurredAtUtc, item.CorrelationId, item.CausationId, (index + 1).ToString()))
                .Skip(after).Take(maxCount)];
            if (page.Length == 0 && Interlocked.Increment(ref empty) == 2) emptyTwice.TrySetResult();
            return Task.FromResult<IReadOnlyList<OutboxMessageEnvelopeV1>>(page);
        }
    }

    private sealed class Consumer(WorkInboxEventV1 first, string consumerName, Func<WorkInboxEventV1, CancellationToken, Task> handle) : IOutboxConsumerV1
    {
        public string ConsumerName => consumerName;
        public IReadOnlyCollection<OutboxSubscriptionV1> Subscriptions { get; } = [new(first.SourceName, first.EventType, first.Version)];

        public Task HandleAsync(OutboxMessageEnvelopeV1 message, CancellationToken cancellationToken) =>
            handle(new(message.SourceName, message.MessageId, message.CompanyId, message.EventType, message.SchemaVersion, message.PayloadJson,
                message.OccurredAtUtc, message.CorrelationId, message.CausationId), cancellationToken);
    }
}
