using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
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

public sealed partial class ManufacturingCostDifferenceSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// AG-064: the Accounting consumer wrote its proposal but every attempt ended in an error, so the delivery is poisoned while
    /// the voucher is prepared and posted. The authorized requeue hands the same event over again: no second proposal or journal.
    /// The consumer, stores and dispatcher are the real ones; the host dispatcher setting is not touched.
    /// </summary>
    [SqlServerFact]
    public async Task A_requeued_event_that_was_already_posted_leaves_one_proposal_and_one_journal_in_real_SQL()
    {
        using var fnsD265GeneralManager = GoymenERP.Modules.Accounting.Infrastructure.Persistence.AccountingCostCorrectionGeneralManagerHoldV1.SyntheticGeneralManagerDecisionForTests();
        await using var run = await Run.StartAsync();
        var period = await run.OpenPeriod();
        var source = Source();
        var proposalId = source.CostDifferenceEventId!.Value;
        var clock = new RequeueClock();
        var consumer = new InterruptedAccountingConsumer(run) { Interrupted = true };
        await using (var migrate = Work(run, new AuditEventCollector(), Own())) await migrate.Database.MigrateAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ICompanyContext, CompanyContext>();
        services.AddDbContext<WorkDbContext>(o => o.UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", WorkDbContext.Schema)));
        services.AddDbContext<OrganizationDbContext>(o => o.UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "organization")));
        services.AddScoped<OrganizationBootstrapWriteScope>();
        services.AddScoped<ICompanyLifecycleReadPortV1, OrganizationCompanyLifecycleReader>();
        services.AddSingleton<IOutboxSourceV1>(new OneEventSource(Envelope(source)));
        services.AddSingleton<IOutboxConsumerV1>(consumer);
        services.AddSingleton<IOutboxCompanyDirectoryV1, OneCompany>();
        await using var provider = services.BuildServiceProvider();
        var dispatcher = new WorkOutboxDispatcher(provider.GetRequiredService<IServiceScopeFactory>(), Options.Create(new WorkOutboxDispatcherOptions
        {
            Enabled = true, BatchSize = 10, MaxAttempts = 2, InitialBackoff = TimeSpan.FromSeconds(1), MaxBackoff = TimeSpan.FromSeconds(2),
            PollInterval = TimeSpan.FromSeconds(1),
        }), clock, NullLogger<WorkOutboxDispatcher>.Instance);

        await dispatcher.RunOnceAsync(CancellationToken.None);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, (await dispatcher.RunOnceAsync(CancellationToken.None)).Poisoned);
        await using (var scope = run.Scope())
        {
            Assert.Equal(AccountingApiStatus.Ok, (await scope.Service(Maker).PrepareAsync(Preparation(proposalId, period), "requeue-prepare")).Status);
            Assert.Equal(AccountingApiStatus.Ok, (await scope.Service(Checker).ApproveAsync(proposalId, 2, "requeue-approve")).Status);
        }

        Assert.Equal(1, await run.Count("accounting.Journals"));
        consumer.Interrupted = false;
        var audit = new AuditEventCollector();
        var context = Own();
        await using (var work = Work(run, audit, context))
        {
            var requeue = new WorkOutboxRequeueServiceV1(work, context, new User(Maker), new Authority(), audit, new Correlation(), clock, provider,
                NullLogger<WorkOutboxRequeueServiceV1>.Instance);
            var item = Assert.Single((await requeue.ListAsync(0, 50)).Items);
            await requeue.RequeueAsync(new(item.ConsumerName, item.MessageId, item.Version, "SENTETIK gerekçe"), new("requeue-key", "corr-requeue", null));
        }

        Assert.Equal(1, (await dispatcher.RunOnceAsync(CancellationToken.None)).Delivered);
        Assert.Equal(3, consumer.Handled);
        Assert.Equal(1, await run.Count("accounting.ManufacturingCostDifferences"));
        Assert.Equal(1, await run.Count("accounting.Journals"));
        Assert.Equal(2, await run.Count("accounting.JournalLines"));
        Assert.Equal(1, await run.Count("accounting.Deliveries"));
        Assert.Equal(600m, await run.Scalar<decimal>("SELECT SUM(Debit) FROM accounting.JournalLines"));
        await using (var scope = run.Scope()) Assert.Equal("Posted", (await scope.Store.FindAsync(proposalId))!.Status);
    }

    private static CompanyContext Own()
    {
        var context = new CompanyContext();
        context.Set(Company);
        return context;
    }

    private static WorkDbContext Work(Run run, AuditEventCollector audit, CompanyContext context) => new(new DbContextOptionsBuilder<WorkDbContext>()
        .UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", WorkDbContext.Schema))
        .AddInterceptors(new AuditSaveChangesInterceptor(audit, context)).Options, context);

    private sealed class RequeueClock : TimeProvider
    {
        private DateTimeOffset now = At;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan by) => now += by;
    }

    private sealed class OneCompany : IOutboxCompanyDirectoryV1
    {
        public Task<IReadOnlyList<Guid>> ListCompanyIdsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Guid>>([Company]);
    }

    private sealed class OneEventSource(WorkInboxEventV1 item) : IOutboxSourceV1
    {
        public string SourceName => ManufacturingCostDifferenceInboxV1.SourceName;

        public Task<IReadOnlyList<OutboxMessageEnvelopeV1>> ReadAfterAsync(string? afterPosition, int maxCount, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<OutboxMessageEnvelopeV1>>(afterPosition is null
                ? [new(SourceName, item.EventId, item.CompanyId, item.EventType, item.Version, item.PayloadJson, item.OccurredAtUtc, item.CorrelationId, item.CausationId, "1")]
                : []);
    }

    /// <summary>The real Accounting consumer; while interrupted, the error comes after its effect is committed.</summary>
    private sealed class InterruptedAccountingConsumer(Run run) : IOutboxConsumerV1
    {
        public bool Interrupted { get; set; }
        public int Handled { get; private set; }
        public string ConsumerName => ManufacturingCostDifferenceInboxV1.ConsumerName;
        public IReadOnlyCollection<OutboxSubscriptionV1> Subscriptions { get; } =
            [new(ManufacturingCostDifferenceInboxV1.SourceName, ManufacturingCostDifferenceInboxV1.EventType, 1)];

        public async Task HandleAsync(OutboxMessageEnvelopeV1 message, CancellationToken cancellationToken)
        {
            Handled++;
            await using var scope = run.Scope(message.CompanyId);
            await new ManufacturingCostDifferenceInboxConsumerV1(scope.Store, scope.Company).HandleAsync(new(message.SourceName, message.MessageId, message.CompanyId,
                message.EventType, message.SchemaVersion, message.PayloadJson, message.OccurredAtUtc, message.CorrelationId, message.CausationId), cancellationToken);
            if (Interrupted) throw new InvalidOperationException("SENTETIK interruption after the effect");
        }
    }
}
