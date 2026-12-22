using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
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
/// AG-064: hands one event to a module's real consumer through the real dispatcher and the real requeue command, on the module test's
/// own database. The consumer's effect is committed but each attempt then fails, so the delivery is poisoned; the authorized requeue
/// hands the same event over again. The caller asserts that the financial result is still one. The host dispatcher is not touched.
/// SENTETIK / NOT_ENV.
/// </summary>
internal static class OutboxRequeueProof
{
    private const int Attempts = 2;

    /// <summary>The number of times the consumer handled the event: every failed attempt and the requeued one.</summary>
    public static async Task<int> PoisonAndRequeueAsync(string connectionString, WorkInboxEventV1 item, string consumerName,
        Func<WorkInboxEventV1, CancellationToken, Task> handle)
    {
        var clock = new ManualClock();
        var consumer = new Interrupted(item, consumerName, handle);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ICompanyContext, CompanyContext>();
        services.AddDbContext<WorkDbContext>(options => options.UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", WorkDbContext.Schema)));
        services.AddDbContext<OrganizationDbContext>(options => options.UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "organization")));
        services.AddScoped<OrganizationBootstrapWriteScope>();
        services.AddScoped<ICompanyLifecycleReadPortV1, OrganizationCompanyLifecycleReader>();
        services.AddSingleton<IOutboxSourceV1>(new OneEvent(item));
        services.AddSingleton<IOutboxConsumerV1>(consumer);
        services.AddSingleton<IOutboxCompanyDirectoryV1>(new OneCompany(item.CompanyId));
        await using var provider = services.BuildServiceProvider();
        var dispatcher = new WorkOutboxDispatcher(provider.GetRequiredService<IServiceScopeFactory>(), Options.Create(new WorkOutboxDispatcherOptions
        {
            Enabled = true, BatchSize = 10, MaxAttempts = Attempts, InitialBackoff = TimeSpan.FromSeconds(1), MaxBackoff = TimeSpan.FromSeconds(2),
            PollInterval = TimeSpan.FromSeconds(1),
        }), clock, NullLogger<WorkOutboxDispatcher>.Instance);

        var company = new CompanyContext();
        company.Set(item.CompanyId);
        var audit = new AuditEventCollector();
        await using var work = new WorkDbContext(new DbContextOptionsBuilder<WorkDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", WorkDbContext.Schema))
            .AddInterceptors(new AuditSaveChangesInterceptor(audit, company)).Options, company);
        await work.Database.MigrateAsync();

        Assert.Equal(1, (await dispatcher.RunOnceAsync(CancellationToken.None)).Retrying);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, (await dispatcher.RunOnceAsync(CancellationToken.None)).Poisoned);

        consumer.Fails = false;
        var keeper = new Keeper(item.CompanyId);
        var requeue = new WorkOutboxRequeueServiceV1(work, company, keeper, keeper, audit, new CorrelationContext(), clock, provider,
            NullLogger<WorkOutboxRequeueServiceV1>.Instance);
        var stuck = Assert.Single((await requeue.ListAsync(0, 50)).Items);
        Assert.Equal((consumerName, item.EventId), (stuck.ConsumerName, stuck.MessageId));
        await requeue.RequeueAsync(new(stuck.ConsumerName, stuck.MessageId, stuck.Version, "SENTETIK gerekçe"), new("requeue-key", "corr-requeue", null));
        Assert.Equal(1, (await dispatcher.RunOnceAsync(CancellationToken.None)).Delivered);
        Assert.Equal(0, (await dispatcher.RunOnceAsync(CancellationToken.None)).Delivered);
        Assert.Equal(0, (await requeue.ListAsync(0, 50)).Total);
        return consumer.Handled;
    }

    internal sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan by) => now += by;
    }

    internal sealed class OneCompany(Guid company) : IOutboxCompanyDirectoryV1
    {
        public Task<IReadOnlyList<Guid>> ListCompanyIdsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Guid>>([company]);
    }

    private sealed class OneEvent(WorkInboxEventV1 item) : IOutboxSourceV1
    {
        public string SourceName => item.SourceName;

        public Task<IReadOnlyList<OutboxMessageEnvelopeV1>> ReadAfterAsync(string? afterPosition, int maxCount, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<OutboxMessageEnvelopeV1>>(afterPosition is null
                ? [new(item.SourceName, item.EventId, item.CompanyId, item.EventType, item.Version, item.PayloadJson, item.OccurredAtUtc, item.CorrelationId, item.CausationId, "1")]
                : []);
    }

    private sealed class Interrupted(WorkInboxEventV1 item, string consumerName, Func<WorkInboxEventV1, CancellationToken, Task> handle) : IOutboxConsumerV1
    {
        public bool Fails { get; set; } = true;
        public int Handled { get; private set; }
        public string ConsumerName => consumerName;
        public IReadOnlyCollection<OutboxSubscriptionV1> Subscriptions { get; } = [new(item.SourceName, item.EventType, item.Version)];

        public async Task HandleAsync(OutboxMessageEnvelopeV1 message, CancellationToken cancellationToken)
        {
            await handle(new(message.SourceName, message.MessageId, message.CompanyId, message.EventType, message.SchemaVersion, message.PayloadJson,
                message.OccurredAtUtc, message.CorrelationId, message.CausationId), cancellationToken);
            Handled++;
            if (Fails) throw new InvalidOperationException("SENTETIK interruption after the effect");
        }
    }

    internal sealed class Keeper(Guid company) : ICurrentUser, IErpAuthorityRevalidationService
    {
        public bool IsAuthenticated => true;
        public string? UserId => "a1000000-0000-4000-8000-000000000001";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid>([company]);
        public bool CanAccessCompany(Guid companyId) => companyId == company;

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PermissionScope(true, true, new HashSet<string>(["SENTETIK_ROLE"]), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
    }
}
