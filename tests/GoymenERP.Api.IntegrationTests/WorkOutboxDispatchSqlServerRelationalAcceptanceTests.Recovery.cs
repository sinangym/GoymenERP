using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Organization.Infrastructure.Persistence;
using GoymenERP.Modules.Work.Infrastructure.Outbox;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-064: interruption, repetition, consumer failure, company separation and order on REAL SQL. The host dispatcher stays
/// disabled; each test runs its own dispatcher, and a "restart" is a new dispatcher over the same database. The consumer writes
/// its effect into a table of its own, once per message, as the delivery contract (at least once) asks of every consumer.
/// SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class WorkOutboxDispatchSqlServerRelationalAcceptanceTests
{
    private static readonly Guid A = TestCompanyIds.CompanyA;
    private static readonly Guid B = TestCompanyIds.CompanyB;

    [SqlServerFact]
    public async Task Recovery_an_interruption_after_the_effect_redelivers_the_event_and_leaves_one_effect_in_real_SQL()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var world = await RecoveryWorld.StartAsync(connectionString);
            world.Add(A, 1, 2);
            using var stop = new CancellationTokenSource();
            world.AfterEffect = (_, number) =>
            {
                if (number == 1) stop.Cancel();
                stop.Token.ThrowIfCancellationRequested();
            };

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => world.Dispatcher().RunOnceAsync(stop.Token));
            Assert.Equal(new[] { 1 }, await world.EffectsAsync(A));
            Assert.Equal(0, await CountAsync(connectionString, "OutboxDeliveries", A));
            Assert.Equal(0, await CountAsync(connectionString, "OutboxSourceCursors", A));

            world.AfterEffect = null;
            var restarted = await world.Dispatcher().RunOnceAsync(CancellationToken.None);

            Assert.Equal((2, 0, 0), (restarted.Delivered, restarted.Retrying, restarted.Poisoned));
            Assert.Equal(new[] { 1, 1, 2 }, world.Handled(A));
            Assert.Equal(new[] { 1, 2 }, await world.EffectsAsync(A));
        });
    }

    [SqlServerFact]
    public async Task Recovery_the_same_event_published_twice_reaches_the_consumer_once_even_after_a_restart_in_real_SQL()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var world = await RecoveryWorld.StartAsync(connectionString);
            world.Add(A, 1);
            Assert.Equal(1, (await world.Dispatcher().RunOnceAsync(CancellationToken.None)).Delivered);

            world.Republish(A, number: 1, position: 2);
            var second = await world.Dispatcher().RunOnceAsync(CancellationToken.None);

            Assert.Equal((0, 1), (second.Delivered, second.Duplicates));
            Assert.Equal(new[] { 1 }, world.Handled(A));
            Assert.Equal(new[] { 1 }, await world.EffectsAsync(A));
            Assert.Equal("2", await world.CursorAsync(A));
        });
    }

    [SqlServerFact]
    public async Task Recovery_a_failing_consumer_is_retried_after_the_wait_and_holds_the_later_events_in_order_in_real_SQL()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var world = await RecoveryWorld.StartAsync(connectionString);
            world.Add(A, 1, 2, 3);
            world.Fails = (_, number) => number == 2;

            var failed = await world.Dispatcher().RunOnceAsync(CancellationToken.None);
            Assert.Equal((1, 1), (failed.Delivered, failed.Retrying));
            Assert.Equal(new[] { 1, 2 }, world.Handled(A));
            Assert.Equal("1", await world.CursorAsync(A));

            // Before the wait ends nothing is asked again, also by a restarted dispatcher; event 3 does not overtake event 2.
            world.Fails = null;
            Assert.Equal(1, (await world.Dispatcher().RunOnceAsync(CancellationToken.None)).Retrying);
            Assert.Equal(new[] { 1, 2 }, world.Handled(A));
            Assert.Equal(new[] { 1 }, await world.EffectsAsync(A));

            world.Clock.Advance(TimeSpan.FromSeconds(5));
            Assert.Equal(2, (await world.Dispatcher().RunOnceAsync(CancellationToken.None)).Delivered);
            Assert.Equal(new[] { 1, 2, 2, 3 }, world.Handled(A));
            Assert.Equal(new[] { 1, 2, 3 }, await world.EffectsAsync(A));
            Assert.Equal("3", await world.CursorAsync(A));
        });
    }

    [SqlServerFact]
    public async Task Recovery_one_companys_failure_does_not_stop_another_and_a_foreign_event_is_never_delivered_in_real_SQL()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var world = await RecoveryWorld.StartAsync(connectionString);
            world.Add(A, 1);
            world.Add(B, 1, 2);
            world.Republish(B, number: 9, position: 3, claimedCompany: A);
            world.Fails = (company, _) => company == A;

            var summary = await world.Dispatcher().RunOnceAsync(CancellationToken.None);

            Assert.Equal((2, 1, 1), (summary.Delivered, summary.Retrying, summary.InvalidEnvelopes));
            Assert.Empty(await world.EffectsAsync(A));
            Assert.Equal(new[] { 1, 2 }, await world.EffectsAsync(B));
            Assert.Equal(new[] { 1 }, world.Handled(A));
            Assert.Equal((1, 2), (await CountAsync(connectionString, "OutboxDeliveries", A), await CountAsync(connectionString, "OutboxDeliveries", B)));
            Assert.Null(await world.CursorAsync(A));
        });
    }

    /// <summary>
    /// The gap AG-064 reports, pinned as today's behaviour: when the attempts run out the queue moves on, and the effect of the
    /// poisoned event is not produced afterwards, neither by a healed consumer nor by a restart. When an authorized requeue
    /// is added, the last part of this test changes with it.
    /// </summary>
    [SqlServerFact]
    public async Task Recovery_a_poisoned_event_releases_the_queue_and_its_effect_stays_missing_after_the_consumer_heals_in_real_SQL()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var world = await RecoveryWorld.StartAsync(connectionString);
            world.Add(A, 1, 2);
            world.Fails = (_, number) => number == 1;

            for (var attempt = 1; attempt < RecoveryWorld.MaxAttempts; attempt++)
            {
                Assert.Equal((0, 1, 0), Counts(await world.Dispatcher().RunOnceAsync(CancellationToken.None)));
                Assert.Empty(await world.EffectsAsync(A));
                world.Clock.Advance(TimeSpan.FromSeconds(5));
            }

            Assert.Equal((1, 0, 1), Counts(await world.Dispatcher().RunOnceAsync(CancellationToken.None)));
            Assert.Equal(new[] { 1, 1, 1, 2 }, world.Handled(A));

            world.Fails = null;
            world.Clock.Advance(TimeSpan.FromDays(1));
            Assert.Equal((0, 0, 0), Counts(await world.Dispatcher().RunOnceAsync(CancellationToken.None)));

            Assert.Equal(new[] { 2 }, await world.EffectsAsync(A));
            Assert.Equal("2", await world.CursorAsync(A));
            Assert.Equal("1", await ScalarAsync(connectionString,
                $"SELECT COUNT(*) FROM [work].[OutboxDeliveries] WHERE [CompanyId] = '{A}' AND [Status] = {(int)WorkOutboxDeliveryStatus.Poisoned} AND [AttemptCount] = {RecoveryWorld.MaxAttempts}"));
        });

        static (int, int, int) Counts(WorkOutboxDispatchSummary summary) => (summary.Delivered, summary.Retrying, summary.Poisoned);
    }

    private sealed class RecoveryWorld
    {
        public const int MaxAttempts = 3;
        private readonly string connectionString;
        private readonly Dictionary<Guid, List<OutboxMessageEnvelopeV1>> messages = [];
        private readonly List<(Guid Company, int Number)> handled = [];

        private RecoveryWorld(string connectionString) => this.connectionString = connectionString;

        public ManualClock Clock { get; } = new();
        public Func<Guid, int, bool>? Fails { get; set; }
        public Action<Guid, int>? AfterEffect { get; set; }

        public static async Task<RecoveryWorld> StartAsync(string connectionString)
        {
            await ExecAsync(connectionString,
                "CREATE TABLE [dbo].[SentetikEffects] ([CompanyId] uniqueidentifier NOT NULL, [MessageId] uniqueidentifier NOT NULL, [Number] int NOT NULL, PRIMARY KEY ([CompanyId],[MessageId]))");
            return new RecoveryWorld(connectionString);
        }

        public void Add(Guid company, params int[] numbers)
        {
            foreach (var number in numbers) Republish(company, number, number);
        }

        /// <summary>The event <paramref name="number"/> (its number is its message id) at a position of the company's source.</summary>
        public void Republish(Guid company, int number, int position, Guid? claimedCompany = null)
        {
            if (!messages.TryGetValue(company, out var list)) messages[company] = list = [];
            list.Add(new OutboxMessageEnvelopeV1(Source, Guid.Parse($"00000000-0000-0000-0000-{number:D12}"), claimedCompany ?? company, Event, 1,
                "{\"n\":" + number + "}", new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero), "corr-" + number, null, position.ToString()));
        }

        public int[] Handled(Guid company) => [.. handled.Where(item => item.Company == company).Select(item => item.Number)];

        public async Task<string?> CursorAsync(Guid company)
        {
            await using var db = Db(connectionString, company);
            return (await db.OutboxSourceCursors.SingleOrDefaultAsync())?.Position;
        }

        public async Task<int[]> EffectsAsync(Guid company)
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand("SELECT [Number] FROM [dbo].[SentetikEffects] WHERE [CompanyId] = @c ORDER BY [Number]", connection);
            command.Parameters.AddWithValue("@c", company);
            await using var reader = await command.ExecuteReaderAsync();
            var numbers = new List<int>();
            while (await reader.ReadAsync()) numbers.Add(reader.GetInt32(0));
            return [.. numbers];
        }

        /// <summary>A new dispatcher (a restarted process) over the same database, messages and clock.</summary>
        public WorkOutboxDispatcher Dispatcher()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddScoped<ICompanyContext, CompanyContext>();
            services.AddDbContext<WorkDbContext>(o => o.UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", WorkDbContext.Schema)));
            services.AddDbContext<OrganizationDbContext>(o => o.UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "organization")));
            services.AddScoped<OrganizationBootstrapWriteScope>();
            services.AddScoped<ICompanyLifecycleReadPortV1, OrganizationCompanyLifecycleReader>();
            services.AddScoped<IOutboxSourceV1>(provider => new RecoverySource(this, provider.GetRequiredService<ICompanyContext>()));
            services.AddScoped<IOutboxConsumerV1>(_ => new RecoveryConsumer(this));
            services.AddSingleton<IOutboxCompanyDirectoryV1, RecoveryDirectory>();
            return new WorkOutboxDispatcher(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
                Options.Create(new WorkOutboxDispatcherOptions
                {
                    Enabled = true, BatchSize = 10, MaxAttempts = MaxAttempts, InitialBackoff = TimeSpan.FromSeconds(1),
                    MaxBackoff = TimeSpan.FromSeconds(4), PollInterval = TimeSpan.FromSeconds(1),
                }), Clock, NullLogger<WorkOutboxDispatcher>.Instance);
        }

        public sealed class ManualClock : TimeProvider
        {
            private DateTimeOffset now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
            public override DateTimeOffset GetUtcNow() => now;
            public void Advance(TimeSpan by) => now += by;
        }

        private sealed class RecoverySource(RecoveryWorld world, ICompanyContext company) : IOutboxSourceV1
        {
            public string SourceName => Source;

            public Task<IReadOnlyList<OutboxMessageEnvelopeV1>> ReadAfterAsync(string? afterPosition, int maxCount, CancellationToken cancellationToken)
            {
                var after = afterPosition is null ? 0 : int.Parse(afterPosition);
                return Task.FromResult<IReadOnlyList<OutboxMessageEnvelopeV1>>([.. world.messages.GetValueOrDefault(company.CompanyId, [])
                    .Where(message => int.Parse(message.Position) > after).OrderBy(message => int.Parse(message.Position)).Take(maxCount)]);
            }
        }

        private sealed class RecoveryConsumer(RecoveryWorld world) : IOutboxConsumerV1
        {
            public string ConsumerName => "finance";
            public IReadOnlyCollection<OutboxSubscriptionV1> Subscriptions { get; } = [new OutboxSubscriptionV1(Source, Event, 1)];

            public async Task HandleAsync(OutboxMessageEnvelopeV1 message, CancellationToken cancellationToken)
            {
                var number = int.Parse(message.MessageId.ToString("N")[20..]);
                world.handled.Add((message.CompanyId, number));
                if (world.Fails?.Invoke(message.CompanyId, number) == true) throw new InvalidOperationException("SENTETIK consumer failure");
                await ExecAsync(world.connectionString, $"""
                    INSERT INTO [dbo].[SentetikEffects] ([CompanyId],[MessageId],[Number])
                    SELECT '{message.CompanyId}','{message.MessageId}',{number}
                    WHERE NOT EXISTS (SELECT 1 FROM [dbo].[SentetikEffects] WHERE [CompanyId] = '{message.CompanyId}' AND [MessageId] = '{message.MessageId}')
                    """);
                world.AfterEffect?.Invoke(message.CompanyId, number);
            }
        }

        private sealed class RecoveryDirectory : IOutboxCompanyDirectoryV1
        {
            public Task<IReadOnlyList<Guid>> ListCompanyIdsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Guid>>([A, B]);
        }
    }
}
