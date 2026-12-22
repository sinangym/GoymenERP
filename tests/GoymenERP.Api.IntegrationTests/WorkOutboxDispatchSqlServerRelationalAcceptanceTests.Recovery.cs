using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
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
    /// When the attempts run out the queue moves on, and nobody but an authorized requeue brings the event back: neither a healed
    /// consumer nor a restart.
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

    [SqlServerFact]
    public async Task Recovery_an_authorized_requeue_produces_the_missing_effect_once_and_records_who_and_why_in_real_SQL()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var world = await PoisonedFirstEventAsync(connectionString);
            world.Fails = null;

            var item = Assert.Single((await world.RequeueServices(A).ListAsync(0, 50)).Items);
            Assert.Equal((WorkOutboxDeliveryStatesV1.Poisoned, "3"), (item.State, item.Version));
            Assert.Equal(0, (await world.RequeueServices(B).ListAsync(0, 50)).Total);
            var request = new RequeueWorkOutboxDeliveryRequestV1(item.ConsumerName, item.MessageId, item.Version, "SENTETIK gerekçe");
            Assert.Equal(404, (await Assert.ThrowsAsync<WorkOutboxRequeueException>(() =>
                world.RequeueServices(B).RequeueAsync(request, new("other-company", "corr-b", null)))).Status);

            // Two people ask at the same moment: one requeue, one audit event, the other is refused.
            var both = await Task.WhenAll(Enumerable.Range(1, 2).Select(async number =>
            {
                try { return (await world.RequeueServices(A, number).RequeueAsync(request, new("key-" + number, "corr-" + number, null))).Delivery.State; }
                catch (WorkOutboxRequeueException refusal) when (refusal.Status == 409) { return "refused"; }
            }));
            Assert.Equal(new[] { WorkOutboxDeliveryStatesV1.Requeued, "refused" }, both.Order(StringComparer.Ordinal).ToArray());
            Assert.Equal("1", await ScalarAsync(connectionString,
                $"SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [CompanyId] = '{A}' AND [EventType] = 'work.outbox-delivery.requeued.v1' AND [Reason] = N'SENTETIK gerekçe'"));

            var run = await world.Dispatcher().RunOnceAsync(CancellationToken.None);
            Assert.Equal((1, 0, 0), (run.Delivered, run.Retrying, run.Poisoned));
            Assert.Equal(new[] { 1, 2 }, await world.EffectsAsync(A));
            Assert.Equal(new[] { 1, 1, 1, 2, 1 }, world.Handled(A));
            Assert.Equal("2", await world.CursorAsync(A));
            Assert.Equal(0, (await world.Dispatcher().RunOnceAsync(CancellationToken.None)).Delivered);
            Assert.Equal(0, (await world.RequeueServices(A).ListAsync(0, 50)).Total);
        });
    }

    /// <summary>
    /// A delivery poisoned before the migration has no recorded position. Its event stands beyond the first page of the source and is
    /// still found and delivered once.
    /// </summary>
    [SqlServerFact]
    public async Task Recovery_a_delivery_poisoned_before_positions_were_recorded_is_found_and_delivered_once_in_real_SQL()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            const int last = RecoveryWorld.BatchSize * 2 + 3;
            var world = await RecoveryWorld.StartAsync(connectionString);
            world.Add(A, [.. Enumerable.Range(1, last)]);
            world.Fails = (_, number) => number == last;
            for (var run = 0; run < RecoveryWorld.MaxAttempts + 3; run++)
            {
                await world.Dispatcher().RunOnceAsync(CancellationToken.None);
                world.Clock.Advance(TimeSpan.FromSeconds(5));
            }

            await ExecAsync(connectionString, "UPDATE [work].[OutboxDeliveries] SET [PreviousPosition] = NULL");
            world.Fails = null;
            var item = Assert.Single((await world.RequeueServices(A).ListAsync(0, 50)).Items);
            Assert.Equal(WorkOutboxDeliveryStatesV1.Poisoned, item.State);
            await world.RequeueServices(A).RequeueAsync(new(item.ConsumerName, item.MessageId, item.Version, "SENTETIK eski kayıt"), new("old", "corr-old", null));

            Assert.Equal(1, (await world.Dispatcher().RunOnceAsync(CancellationToken.None)).Delivered);
            Assert.Equal(0, (await world.Dispatcher().RunOnceAsync(CancellationToken.None)).Delivered);
            Assert.Equal(Enumerable.Range(1, last), await world.EffectsAsync(A));
            Assert.Equal(last.ToString(), await world.CursorAsync(A));
            Assert.Equal(0, (await world.RequeueServices(A).ListAsync(0, 50)).Total);
        });
    }

    [SqlServerFact]
    public async Task Recovery_a_retry_needs_the_permission_and_a_reason_keeps_every_attempt_in_the_history_and_repeats_nothing_in_real_SQL()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var world = await PoisonedFirstEventAsync(connectionString);
            var item = Assert.Single((await world.RequeueServices(A).ListAsync(0, 50)).Items);
            var request = new RequeueWorkOutboxDeliveryRequestV1(item.ConsumerName, item.MessageId, item.Version, "SENTETIK ilk gerekçe");
            async Task<(int, string)> Refused(WorkOutboxRequeueServiceV1 service, RequeueWorkOutboxDeliveryRequestV1 asked, string key)
            {
                var refusal = await Assert.ThrowsAsync<WorkOutboxRequeueException>(() => service.RequeueAsync(asked, new(key, "corr-" + key, null)));
                return (refusal.Status, refusal.Code);
            }

            // Permission, then reason: neither refusal changes the delivery or writes history.
            Assert.Equal(403, (await Refused(world.RequeueServices(A, granted: false), request, "none")).Item1);
            Assert.Equal((422, WorkOutboxRequeueProblemCodesV1.ValidationFailed), await Refused(world.RequeueServices(A), request with { Reason = " " }, "blank"));
            Assert.Equal((WorkOutboxDeliveryStatesV1.Poisoned, "3"), State(Assert.Single((await world.RequeueServices(A).ListAsync(0, 50)).Items)));
            Assert.Empty(await HistoryAsync(connectionString));

            // The same key answers again without a second requeue; another key is refused while the first one waits.
            Assert.False((await world.RequeueServices(A).RequeueAsync(request, new("first", "corr-first", null))).Replayed);
            Assert.True((await world.RequeueServices(A).RequeueAsync(request, new("first", "corr-again", null))).Replayed);
            Assert.Equal((409, WorkOutboxRequeueProblemCodesV1.NotPoisoned), await Refused(world.RequeueServices(A), request, "second"));

            // The consumer still fails: poisoned again with a new version, and the old version no longer counts.
            Assert.Equal(1, (await world.Dispatcher().RunOnceAsync(CancellationToken.None)).Poisoned);
            Assert.Equal((409, WorkOutboxRequeueProblemCodesV1.VersionConflict), await Refused(world.RequeueServices(A), request, "stale"));
            world.Fails = null;
            var later = request with { ExpectedVersion = "4", Reason = "SENTETIK ikinci gerekçe" };
            await world.RequeueServices(A, person: 2).RequeueAsync(later, new("third", "corr-third", null));
            Assert.Equal(1, (await world.Dispatcher().RunOnceAsync(CancellationToken.None)).Delivered);
            Assert.Equal((409, WorkOutboxRequeueProblemCodesV1.NotPoisoned), await Refused(world.RequeueServices(A), later with { ExpectedVersion = "5" }, "done"));
            Assert.Equal(0, (await world.Dispatcher().RunOnceAsync(CancellationToken.None)).Delivered);

            Assert.Equal(new[] { 1, 2 }, await world.EffectsAsync(A));
            Assert.Equal(
                new[]
                {
                    ("a1000000-0000-4000-8000-000000000001", "SENTETIK ilk gerekçe", "3", "consumer_exception"),
                    ("a1000000-0000-4000-8000-000000000002", "SENTETIK ikinci gerekçe", "4", "consumer_exception"),
                },
                await HistoryAsync(connectionString));
            Assert.Equal("5", await ScalarAsync(connectionString,
                $"SELECT CONVERT(nvarchar(10), [AttemptCount]) FROM [work].[OutboxDeliveries] WHERE [CompanyId] = '{A}' AND [MessageId] = '{item.MessageId}' AND [Status] = 1"));
        });

        static (string, string) State(WorkOutboxStuckDeliveryV1 item) => (item.State, item.Version);
    }

    [SqlServerFact]
    public async Task Recovery_an_event_without_a_consumer_waits_counted_and_is_processed_once_when_its_consumer_is_connected_in_real_SQL()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var world = await RecoveryWorld.StartAsync(connectionString);
            world.Add(A, 1, 2);
            world.Connected = false;

            // The background service that the host runs: enabled, but it does not start and moves nothing.
            using (var blocked = world.HostedService())
            {
                await blocked.StartAsync(CancellationToken.None);
                await blocked.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(30));
                await blocked.StopAsync(CancellationToken.None);
            }

            Assert.Null(await world.CursorAsync(A));
            Assert.Equal([new WorkOutboxWaitingEventV1(Source, Event, 1, 2, false, new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero))],
                (await world.RequeueServices(A).ListAsync(0, 50)).UnsubscribedEvents);
            Assert.Equal(0, Assert.Single((await world.RequeueServices(B).ListAsync(0, 50)).UnsubscribedEvents).WaitingCount);

            world.Connected = true;
            Assert.Empty((await world.RequeueServices(A).ListAsync(0, 50)).UnsubscribedEvents);
            Assert.Equal(2, (await world.Dispatcher().RunOnceAsync(CancellationToken.None)).Delivered);
            Assert.Equal(0, (await world.Dispatcher().RunOnceAsync(CancellationToken.None)).Delivered);
            Assert.Equal(new[] { 1, 2 }, world.Handled(A));
            Assert.Equal(new[] { 1, 2 }, await world.EffectsAsync(A));
        });
    }

    /// <summary>
    /// A type the source holds although nobody declared it. The dispatcher runs, delivers what comes before it, stops there and shows it;
    /// the other company goes on. After a restart with its consumer it and what waited behind it are processed exactly once.
    /// </summary>
    [SqlServerFact]
    public async Task Recovery_an_undeclared_event_stops_its_source_is_listed_and_is_processed_once_when_its_consumer_is_connected_in_real_SQL()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            const string unknown = "finance.sentetik-unknown.recorded.v1";
            var world = await RecoveryWorld.StartAsync(connectionString);
            world.Add(A, 1);
            world.Republish(A, 2, 2, eventType: unknown);
            world.Add(A, 3);
            world.Add(B, 4);

            for (var run = 0; run < 3; run++)
            {
                var result = await world.Dispatcher().RunOnceAsync(CancellationToken.None);
                Assert.Equal((run == 0 ? 2 : 0, 1, 0), (result.Delivered, result.WaitingForConsumer, result.Unrouted));
            }

            Assert.Equal(("1", "4"), (await world.CursorAsync(A), await world.CursorAsync(B)));
            Assert.Equal(new[] { 1 }, await world.EffectsAsync(A));
            var page = await world.RequeueServices(A).ListAsync(0, 50);
            Assert.Equal([new WorkOutboxWaitingEventV1(Source, unknown, 1, 1, false, new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero))], page.UnsubscribedEvents);
            Assert.Equal(WorkOutboxDispatcherStatesV1.BlockedMissingConsumer, page.DispatcherState);
            var other = await world.RequeueServices(B).ListAsync(0, 50);
            Assert.Empty(other.UnsubscribedEvents);
            Assert.Equal(WorkOutboxDispatcherStatesV1.On, other.DispatcherState);
            Assert.Equal(403, (await Assert.ThrowsAsync<WorkOutboxRequeueException>(() => world.RequeueServices(A, granted: false).ListAsync(0, 50))).Status);

            world.AlsoConsumes = unknown;
            Assert.Equal(2, (await world.Dispatcher().RunOnceAsync(CancellationToken.None)).Delivered);
            Assert.Equal(0, (await world.Dispatcher().RunOnceAsync(CancellationToken.None)).Delivered);
            Assert.Equal(new[] { 1, 2, 3 }, world.Handled(A));
            Assert.Equal(new[] { 1, 2, 3 }, await world.EffectsAsync(A));
            page = await world.RequeueServices(A).ListAsync(0, 50);
            Assert.Empty(page.UnsubscribedEvents);
            Assert.Equal(WorkOutboxDispatcherStatesV1.On, page.DispatcherState);
        });
    }

    /// <summary>
    /// The limit, on purpose: an event on the written list passes and stays passed. There is no delivery record to requeue and a consumer
    /// connected later does not see it.
    /// </summary>
    [SqlServerFact]
    public async Task Recovery_an_event_the_written_list_let_pass_has_no_way_back_in_real_SQL()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var world = await RecoveryWorld.StartAsync(connectionString);
            world.Add(A, 1);
            world.Connected = false;
            world.Allowed = true;
            Assert.Equal(1, (await world.Dispatcher().RunOnceAsync(CancellationToken.None)).Unrouted);
            Assert.Equal("1", await world.CursorAsync(A));
            Assert.Empty((await world.RequeueServices(A).ListAsync(0, 50)).UnsubscribedEvents);

            world.Connected = true;
            world.Allowed = false;
            world.Add(A, 2);
            Assert.Equal(1, (await world.Dispatcher().RunOnceAsync(CancellationToken.None)).Delivered);
            Assert.Equal(new[] { 2 }, await world.EffectsAsync(A));
            Assert.Equal(404, (await Assert.ThrowsAsync<WorkOutboxRequeueException>(() => world.RequeueServices(A).RequeueAsync(
                new("finance", Guid.Parse("00000000-0000-0000-0000-000000000001"), "1", "SENTETIK"), new("passed", "corr-passed", null)))).Status);
        });
    }

    /// <summary>Who requeued, why, from which version and after which error, oldest first.</summary>
    private static async Task<(string Actor, string Reason, string Version, string Error)[]> HistoryAsync(string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand("""
            SELECT [ActorId], [Reason], JSON_VALUE([BeforeJson], '$.attemptCount'), JSON_VALUE([BeforeJson], '$.lastErrorCode')
            FROM [audit].[AuditEvents] WHERE [EventType] = 'work.outbox-delivery.requeued.v1'
            ORDER BY CONVERT(int, JSON_VALUE([BeforeJson], '$.attemptCount'))
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<(string, string, string, string)>();
        while (await reader.ReadAsync()) rows.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
        return [.. rows];
    }

    [SqlServerFact]
    public async Task Recovery_the_requeue_columns_refuse_a_bad_state_and_their_migration_Down_refuses_while_they_are_used_in_real_SQL()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(
                new GoymenERP.Modules.Work.Infrastructure.Persistence.Migrations.AddWorkOutboxRequeue().DownOperations[0]).Sql;
            await ExecAsync(connectionString, guard);
            await PoisonedFirstEventAsync(connectionString);

            // Event 1 has no earlier position; event 2 carries event 1's.
            Assert.Equal("1", await ScalarAsync(connectionString,
                $"SELECT STRING_AGG(ISNULL([PreviousPosition], ''), '') FROM [work].[OutboxDeliveries] WHERE [CompanyId] = '{A}'"));
            Assert.Equal(52640, Sql(await Assert.ThrowsAnyAsync<Exception>(() => ExecAsync(connectionString, guard))).Number);
            Assert.Equal(547, Sql(await Assert.ThrowsAnyAsync<Exception>(() => ExecAsync(connectionString,
                "UPDATE [work].[OutboxDeliveries] SET [RequeuedAtUtc] = SYSUTCDATETIME() WHERE [Status] = 3"))).Number);
        });
    }

    /// <summary>Company A's events 1 and 2; the consumer ran out of attempts on event 1 and took event 2.</summary>
    private static async Task<RecoveryWorld> PoisonedFirstEventAsync(string connectionString)
    {
        var world = await RecoveryWorld.StartAsync(connectionString);
        world.Add(A, 1, 2);
        world.Fails = (_, number) => number == 1;
        for (var attempt = 1; attempt <= RecoveryWorld.MaxAttempts; attempt++)
        {
            await world.Dispatcher().RunOnceAsync(CancellationToken.None);
            world.Clock.Advance(TimeSpan.FromSeconds(5));
        }

        return world;
    }

    private sealed class RecoveryWorld
    {
        public const int MaxAttempts = 3;
        public const int BatchSize = 10;
        private readonly string connectionString;
        private readonly Dictionary<Guid, List<OutboxMessageEnvelopeV1>> messages = [];
        private readonly List<(Guid Company, int Number)> handled = [];

        private RecoveryWorld(string connectionString) => this.connectionString = connectionString;

        public ManualClock Clock { get; } = new();
        public Func<Guid, int, bool>? Fails { get; set; }

        /// <summary>False: the source declares the event, but no consumer is registered for it.</summary>
        public bool Connected { get; set; } = true;

        /// <summary>True: the event is on the written list of events without a consumer.</summary>
        public bool Allowed { get; set; }

        /// <summary>A second event type the consumer asks for.</summary>
        public string? AlsoConsumes { get; set; }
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
        public void Republish(Guid company, int number, int position, Guid? claimedCompany = null, string eventType = Event)
        {
            if (!messages.TryGetValue(company, out var list)) messages[company] = list = [];
            list.Add(new OutboxMessageEnvelopeV1(Source, Guid.Parse($"00000000-0000-0000-0000-{number:D12}"), claimedCompany ?? company, eventType, 1,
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

        /// <summary>The requeue service of one person in one company, over a context of its own with the real audit writer.</summary>
        public WorkOutboxRequeueServiceV1 RequeueServices(Guid company, int person = 1, bool granted = true)
        {
            var context = new CompanyContext();
            context.Set(company);
            var audit = new AuditEventCollector();
            var keeper = new Keeper($"a1000000-0000-4000-8000-{person:D12}", granted);
            var db = new WorkDbContext(new DbContextOptionsBuilder<WorkDbContext>()
                .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", WorkDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(audit, context)).Options, context);
            var services = new ServiceCollection();
            services.AddSingleton<ICompanyContext>(context);
            services.AddSingleton(Registry());
            services.AddSingleton<IWorkOutboxDispatcherStateV1>(new WorkOutboxDispatcherStateV1(Registry(), Options.Create(new WorkOutboxDispatcherOptions { Enabled = true })));
            services.AddSingleton<IOutboxSourceV1>(new RecoverySource(this, context));
            return new WorkOutboxRequeueServiceV1(db, context, keeper, keeper, audit, new CorrelationContext(), Clock, services.BuildServiceProvider(),
                NullLogger<WorkOutboxRequeueServiceV1>.Instance);
        }

        private WorkOutboxRegistry Registry()
        {
            var registry = new WorkOutboxRegistry();
            registry.AddSource(Source, typeof(RecoverySource), [new WorkOutboxEventTypeV1(Event, 1), .. AlsoConsumes is { } type ? new[] { new WorkOutboxEventTypeV1(type, 1) } : []]);
            if (Connected) registry.AddConsumer("finance", typeof(RecoveryConsumer), [.. Asked().Select(type => new WorkInboxSubscriptionV1(Source, type, 1))]);
            if (Allowed) registry.AllowWithoutConsumer(Source, new WorkOutboxEventTypeV1(Event, 1), "SENTETIK");
            return registry;
        }

        private string[] Asked() => AlsoConsumes is null ? [Event] : [Event, AlsoConsumes];

        public WorkOutboxDispatcherHostedService HostedService() =>
            new(Dispatcher(), Registry(), Clock, NullLogger<WorkOutboxDispatcherHostedService>.Instance);

        private sealed class Keeper(string id, bool granted) : ICurrentUser, IErpAuthorityRevalidationService
        {
            public bool IsAuthenticated => true;
            public string? UserId => id;
            public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid>([A, B]);
            public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);

            public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
                Task.FromResult(granted
                    ? new PermissionScope(true, true, new HashSet<string>(["SENTETIK_ROLE"]), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                    : PermissionScope.Denied);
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
            services.AddSingleton(Registry());
            if (Connected) services.AddScoped<IOutboxConsumerV1>(_ => new RecoveryConsumer(this));
            services.AddSingleton<IOutboxCompanyDirectoryV1, RecoveryDirectory>();
            return new WorkOutboxDispatcher(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
                Options.Create(new WorkOutboxDispatcherOptions
                {
                    Enabled = true, BatchSize = BatchSize, MaxAttempts = MaxAttempts, InitialBackoff = TimeSpan.FromSeconds(1),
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
            public IReadOnlyCollection<OutboxSubscriptionV1> Subscriptions { get; } = [.. world.Asked().Select(type => new OutboxSubscriptionV1(Source, type, 1))];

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
