using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Work.Domain;
using GoymenERP.Modules.Work.Infrastructure.Outbox;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using GoymenERP.Modules.Work.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace GoymenERP.Work.UnitTests;

/// <summary>
/// AG-064: listing and requeuing a poisoned delivery, and the one attempt the dispatcher gives it. The proposed permission name is
/// bound to a catalogued one. SENTETIK.
/// </summary>
public sealed partial class WorkOutboxDispatcherTests
{
    private const string RequeueGrant = ErpPermissions.WorkOutboxRequeue;
    private static readonly Guid Keeper = Guid.Parse("a1000000-0000-4000-8000-000000000001");

    [Fact]
    public async Task A_requeued_delivery_gets_one_attempt_alone_and_the_cursor_and_the_other_consumers_stay_untouched()
    {
        var world = await PoisonedAsync(numbers: 3, poisoned: 2);
        var item = Assert.Single((await world.Service().ListAsync(0, 50)).Items);
        Assert.Equal(("finance", Id(2), WorkOutboxDeliveryStatesV1.Poisoned, "3", WorkOutboxDispatcher.ConsumerExceptionCode),
            (item.ConsumerName, item.MessageId, item.State, item.Version, item.LastErrorCode));

        var answer = await world.Service().RequeueAsync(Request(item), Meta("k1"));
        Assert.Equal((WorkOutboxDeliveryStatesV1.Requeued, "3", false), (answer.Delivery.State, answer.Delivery.Version, answer.Replayed));
        // A consumer added later must not see the old events: nothing is read again but the one event, for the one consumer.
        var later = world.Harness.AddConsumer("later");
        world.Finance.FailOn.Clear();
        var run = await world.Harness.RunAsync();

        Assert.Equal((1, 0, 0), (run.Delivered, run.Retrying, run.Poisoned));
        Assert.Equal([1, 3, 2], world.Finance.Handled.Select(Number));
        Assert.Equal(3, world.Audit.Handled.Count);
        Assert.Empty(later.Handled);
        await using var db = world.Harness.Db(CompanyA);
        Assert.Equal("3", (await db.OutboxSourceCursors.SingleAsync()).Position);
        var row = await db.OutboxDeliveries.SingleAsync(x => x.ConsumerName == "finance" && x.MessageId == Id(2));
        Assert.Equal(((int)WorkOutboxDeliveryStatus.Delivered, 4, "1", null, null),
            (row.Status, row.AttemptCount, row.PreviousPosition, row.RequeuedAtUtc, row.LastErrorCode));
        Assert.Equal(0, (await world.Service().ListAsync(0, 50)).Total);
        Assert.Equal((0, 0), ((await world.Harness.RunAsync()).Delivered, later.Handled.Count));
    }

    [Fact]
    public async Task A_requeued_attempt_that_fails_is_poisoned_again_at_once_and_can_be_requeued_with_its_new_version()
    {
        var world = await PoisonedAsync(numbers: 1, poisoned: 1);
        await world.Service().RequeueAsync(new("finance", Id(1), "3", "SENTETIK"), Meta("k1"));
        var failed = await world.Harness.RunAsync();
        Assert.Equal((0, 0, 1), (failed.Delivered, failed.Retrying, failed.Poisoned));
        Assert.Equal((0, 0, 0), Counts(await world.Harness.RunAsync()));

        world.Finance.FailOn.Clear();
        var stale = await RefusedAsync(world.Service(), new("finance", Id(1), "3", "SENTETIK"), "k2");
        Assert.Equal((409, WorkOutboxRequeueProblemCodesV1.VersionConflict), (stale.Status, stale.Code));
        await world.Service().RequeueAsync(new("finance", Id(1), "4", "SENTETIK"), Meta("k3"));
        Assert.Equal((1, 0, 0), Counts(await world.Harness.RunAsync()));

        static (int, int, int) Counts(WorkOutboxDispatchSummary run) => (run.Delivered, run.Retrying, run.Poisoned);
    }

    /// <summary>The first attempt was refused for good, so attempts were left: a requeue is still one attempt, not a new series.</summary>
    [Fact]
    public async Task A_requeued_attempt_with_attempts_left_is_still_the_only_one_and_a_temporary_failure_poisons_it_again()
    {
        var world = new RequeueWorld(new Harness(Defaults));
        world.Harness.Source.Add(CompanyA, Message(CompanyA, 1));
        (world.Finance.Permanent, _) = (true, world.Finance.FailOn.Add(Id(1)));
        Assert.Equal(1, (await world.Harness.RunAsync()).Poisoned);
        await world.Service().RequeueAsync(new("finance", Id(1), "1", "SENTETIK"), Meta("k1"));
        world.Finance.Permanent = false;

        var failed = await world.Harness.RunAsync();

        Assert.True(Defaults.MaxAttempts > 2);
        Assert.Equal((0, 0, 1), (failed.Delivered, failed.Retrying, failed.Poisoned));
        var item = Assert.Single((await world.Service().ListAsync(0, 50)).Items);
        Assert.Equal((WorkOutboxDeliveryStatesV1.Poisoned, "2", WorkOutboxDispatcher.ConsumerExceptionCode), (item.State, item.Version, item.LastErrorCode));
    }

    [Fact]
    public async Task A_source_that_does_not_advance_ends_the_search_and_is_named_as_the_reason()
    {
        var world = await PoisonedAsync(numbers: 2, poisoned: 1);
        await world.Service().RequeueAsync(new("finance", Id(1), "3", "SENTETIK"), Meta("k1"));
        world.Harness.Source.Replace(CompanyA, Message(CompanyA, 1) with { MessageId = Id(77) }, Id(1));
        world.Harness.Source.RawPositions[CompanyA] = "0";
        await world.Harness.RunAsync();
        Assert.Equal(WorkOutboxDispatcher.RequeueSourceFailedCode, Assert.Single((await world.Service().ListAsync(0, 50)).Items).LastErrorCode);
    }

    [Theory]
    [InlineData("changed", WorkOutboxDispatcher.PayloadMismatchCode)]
    [InlineData("missing", WorkOutboxDispatcher.RequeueEventMissingCode)]
    [InlineData("foreign", WorkOutboxDispatcher.RequeueEventMissingCode)]
    [InlineData("unreadable", WorkOutboxDispatcher.RequeueSourceFailedCode)]
    [InlineData("unsubscribed", WorkOutboxDispatcher.RequeueUnregisteredCode)]
    public async Task A_requeued_event_that_is_not_the_recorded_one_never_reaches_the_consumer_and_stays_poisoned(string change, string code)
    {
        var world = await PoisonedAsync(numbers: 2, poisoned: 1);
        await world.Service().RequeueAsync(new("finance", Id(1), "3", "SENTETIK"), Meta("k1"));
        world.Finance.FailOn.Clear();
        var calls = world.Finance.Calls;
        var original = Message(CompanyA, 1);
        switch (change)
        {
            case "changed": world.Harness.Source.Replace(CompanyA, original with { PayloadJson = "{\"n\":99}" }); break;
            case "missing": world.Harness.Source.Replace(CompanyA, original with { MessageId = Id(77) }, original.MessageId); break;
            case "foreign": world.Harness.Source.Replace(CompanyA, original with { CompanyId = CompanyB }); break;
            case "unreadable": world.Harness.Source.Unreadable = true; break;
            default: world.Finance.Unsubscribed = true; break;
        }

        await world.Harness.RunAsync();

        Assert.Equal(calls, world.Finance.Calls);
        await using var db = world.Harness.Db(CompanyA);
        var row = await db.OutboxDeliveries.SingleAsync(x => x.ConsumerName == "finance" && x.MessageId == Id(1));
        Assert.Equal(((int)WorkOutboxDeliveryStatus.Poisoned, 4, code, null), (row.Status, row.AttemptCount, row.LastErrorCode, row.RequeuedAtUtc));
        Assert.Equal("2", (await db.OutboxSourceCursors.SingleAsync()).Position);
    }

    [Fact]
    public async Task The_command_is_recorded_once_with_its_reason_and_answers_the_same_key_with_its_first_answer()
    {
        var world = await PoisonedAsync(numbers: 1, poisoned: 1);
        var request = new RequeueWorkOutboxDeliveryRequestV1("finance", Id(1), "3", " SENTETIK: hesap eşlemesi düzeltildi ");
        await world.Service().RequeueAsync(request, Meta("k1"));
        var replay = await world.Service().RequeueAsync(request, Meta("k1", "corr-other"));
        Assert.Equal((true, "corr-k1"), (replay.Replayed, replay.CorrelationId));

        var audit = Assert.Single(world.Events.Events);
        Assert.Equal(("work.outbox-delivery.requeued.v1", "SENTETIK: hesap eşlemesi düzeltildi", Keeper.ToString("D"), RequeueGrant, "k1"),
            (audit.EventType, audit.Reason, audit.ActorId, audit.PermissionCode, audit.IdempotencyKey));
        Assert.DoesNotContain("\"n\":1", audit.AfterJson, StringComparison.Ordinal);

        var waiting = await RefusedAsync(world.Service(), request, "k2");
        var again = await RefusedAsync(world.Service(), request, "k2");
        Assert.Equal((409, WorkOutboxRequeueProblemCodesV1.NotPoisoned, false), (waiting.Status, waiting.Code, waiting.IsReplay));
        Assert.Equal((waiting.Code, true, "corr-k2"), (again.Code, again.IsReplay, again.OriginalCorrelationId));
        var other = await RefusedAsync(world.Service(), request with { Reason = "SENTETIK başka" }, "k1");
        Assert.Equal((409, WorkOutboxRequeueProblemCodesV1.SameKeyPayloadMismatch), (other.Status, other.Code));
        Assert.Single(world.Events.Events);
    }

    [Theory]
    [InlineData("3", "", 422)]
    [InlineData("03", "SENTETIK", 400)]
    [InlineData("0", "SENTETIK", 400)]
    public async Task A_request_without_a_reason_or_a_plain_version_changes_nothing(string version, string reason, int status)
    {
        var world = await PoisonedAsync(numbers: 1, poisoned: 1);
        Assert.Equal(status, (await RefusedAsync(world.Service(), new("finance", Id(1), version, reason), "k1")).Status);
        Assert.Equal(1, (await world.Service().ListAsync(0, 50)).Total);
        Assert.Empty(world.Events.Events);
    }

    [Fact]
    public async Task Only_a_company_wide_holder_of_the_catalogued_permission_lists_or_requeues_and_only_in_their_company()
    {
        var world = await PoisonedAsync(numbers: 1, poisoned: 1);
        var request = new RequeueWorkOutboxDeliveryRequestV1("finance", Id(1), "3", "SENTETIK");
        foreach (var (service, status) in new[]
        {
            (world.Service(anonymous: true), 401), (world.Service(granted: false), 403), (world.Service(companyWide: false), 403),
        })
        {
            Assert.Equal(status, (await Assert.ThrowsAsync<WorkOutboxRequeueException>(() => service.ListAsync(0, 50))).Status);
            Assert.Equal(status, (await RefusedAsync(service, request, "k1")).Status);
        }

        Assert.Equal(0, (await world.Service(company: CompanyB).ListAsync(0, 50)).Total);
        Assert.Equal(404, (await RefusedAsync(world.Service(company: CompanyB), request, "k1")).Status);
        // The grant is lost while the command runs.
        Assert.Equal(403, (await RefusedAsync(world.Service(grantsLeft: 1), request, "k1")).Status);
        Assert.Equal(WorkOutboxDeliveryStatesV1.Poisoned, Assert.Single((await world.Service().ListAsync(0, 50)).Items).State);
    }

    [Fact]
    public async Task A_poisoned_record_is_opened_by_nothing_but_the_command_and_keeps_its_identity()
    {
        var world = await PoisonedAsync(numbers: 1, poisoned: 1);
        await using var db = world.Harness.Db(CompanyA);
        var row = await db.OutboxDeliveries.SingleAsync(x => x.ConsumerName == "finance");
        (row.Status, row.RequeuedAtUtc, row.NextAttemptAtUtc) = ((int)WorkOutboxDeliveryStatus.Failing, world.Harness.Time.GetUtcNow(), world.Harness.Time.GetUtcNow());
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task The_list_pages_from_the_oldest_and_names_declared_events_nobody_asks_for()
    {
        var world = await PoisonedAsync(numbers: 3, poisoned: 0);
        var registrations = new ServiceCollection();
        registrations.AddWorkOutboxEventSourceForTest();
        var page = await world.Service(registrations: registrations.BuildServiceProvider()).ListAsync(1, 1);
        Assert.Equal((3, 1, Id(2)), (page.Total, page.Skip, Assert.Single(page.Items).MessageId));
        // No source is bound here: how many wait is unknown, which is not the same as none.
        Assert.Equal([new WorkOutboxWaitingEventV1("sales", "sales.customer-return.finalized.v1", 1, null, false, null)], page.UnsubscribedEvents);
        Assert.Equal(WorkOutboxDispatcherStatesV1.Off, page.DispatcherState);
        registrations.AddSingleton<IWorkOutboxDispatcherStateV1>(new FixedState());
        Assert.Equal(WorkOutboxDispatcherStatesV1.BlockedMissingConsumer,
            (await world.Service(registrations: registrations.BuildServiceProvider()).ListAsync(0, 1)).DispatcherState);
        foreach (var (skip, size) in new[] { (-1, 1), (0, 0), (0, 201) })
        {
            Assert.Equal(400, (await Assert.ThrowsAsync<WorkOutboxRequeueException>(() => world.Service().ListAsync(skip, size))).Status);
        }
    }

    [Fact]
    public async Task The_list_counts_the_waiting_events_without_a_consumer_from_the_cursor_and_says_when_it_cannot_or_stops_at_its_limit()
    {
        const string returned = "sales.customer-return.finalized.v1";
        var world = await PoisonedAsync(numbers: 2, poisoned: 1);
        Assert.Equal("2", (await world.Harness.Db(CompanyA).OutboxSourceCursors.SingleAsync()).Position);
        var registrations = new ServiceCollection();
        registrations.AddWorkOutboxEventSourceForTest();
        registrations.AddSingleton<IOutboxSourceV1>(world.Harness.Source);
        world.Harness.Source.ActiveCompany = () => CompanyA;
        var provider = registrations.BuildServiceProvider();
        async Task<WorkOutboxWaitingEventV1> Waiting() => Assert.Single((await world.Service(registrations: provider).ListAsync(0, 1)).UnsubscribedEvents,
            item => item is { EventType: returned, SchemaVersion: 1 });

        Assert.Equal((0, false, null), Counted(await Waiting()));
        var since = Message(CompanyA, 4).OccurredAtUtc.AddDays(-3);
        world.Harness.Source.Add(CompanyA, Message(CompanyA, 3), Message(CompanyA, 4) with { EventType = returned, OccurredAtUtc = since },
            Message(CompanyA, 5) with { EventType = returned, OccurredAtUtc = since.AddDays(1) }, Message(CompanyA, 6) with { EventType = returned, SchemaVersion = 2 });
        Assert.Equal((2, false, since), Counted(await Waiting()));
        // A version nobody declared waits too, under its own row.
        Assert.Equal(1, Assert.Single((await world.Service(registrations: provider).ListAsync(0, 1)).UnsubscribedEvents, item => item is { EventType: returned, SchemaVersion: 2 }).WaitingCount);

        world.Harness.Source.Add(CompanyA, [.. Enumerable.Range(7, WorkOutboxRequeueLimitsV1.WaitingReadLimit)
            .Select(number => Message(CompanyA, number) with { EventType = returned, OccurredAtUtc = since.AddDays(2) })]);
        Assert.Equal((WorkOutboxRequeueLimitsV1.WaitingReadLimit - 2, true, since), Counted(await Waiting()));

        world.Harness.Source.Unreadable = true;
        Assert.Equal((null, false, null), Counted(await Waiting()));

        static (int?, bool, DateTimeOffset?) Counted(WorkOutboxWaitingEventV1 item) => (item.WaitingCount, item.IsPartial, item.OldestOccurredAtUtc);
    }

    [Fact]
    public void The_requeue_migration_only_adds_and_its_Down_refuses_before_it_drops_anything()
    {
        using var db = new WorkDbContext(new DbContextOptionsBuilder<WorkDbContext>().UseSqlServer("Server=invalid;Database=NOT_ENV;").Options, new CompanyContext());
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.EndsWith("_AddWorkOutboxRequeue", db.Database.GetMigrations().Last(), StringComparison.Ordinal);
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(WorkOutboxDeliveryRow))!;
        Assert.True(entity.FindProperty(nameof(WorkOutboxDeliveryRow.PreviousPosition))!.IsNullable);
        Assert.True(entity.FindProperty(nameof(WorkOutboxDeliveryRow.RequeuedAtUtc))!.IsNullable);
        Assert.Equal(WorkDbContext.OutboxDeliveryRequeueCheck, entity.GetCheckConstraints().Single(x => x.Name == "CK_WorkOutboxDeliveries_Requeue").Sql);
        var migration = new AddWorkOutboxRequeue();
        Assert.All(migration.UpOperations, operation => Assert.True(operation is AddColumnOperation or AddCheckConstraintOperation));
        Assert.Contains("THROW 52640", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }

    /// <summary>Company A's events 1..n; consumer "finance" ran out of attempts on one of them (0: on all), "audit" took them all.</summary>
    private static async Task<RequeueWorld> PoisonedAsync(int numbers, int poisoned)
    {
        var world = new RequeueWorld(new Harness(Defaults));
        world.Harness.Source.Add(CompanyA, [.. Enumerable.Range(1, numbers).Select(number => Message(CompanyA, number))]);
        foreach (var number in Enumerable.Range(1, numbers).Where(number => poisoned == 0 || number == poisoned)) world.Finance.FailOn.Add(Id(number));
        for (var run = 0; run < Defaults.MaxAttempts!.Value * numbers; run++)
        {
            await world.Harness.RunAsync();
            world.Harness.Time.Advance(TimeSpan.FromMinutes(1));
        }

        return world;
    }

    private sealed class FixedState : IWorkOutboxDispatcherStateV1
    {
        public string State => WorkOutboxDispatcherStatesV1.BlockedMissingConsumer;
    }

    private static Guid Id(int number) => Message(CompanyA, number).MessageId;
    private static int Number(OutboxMessageEnvelopeV1 message) => int.Parse(message.Position);
    private static RequeueWorkOutboxDeliveryRequestV1 Request(WorkOutboxStuckDeliveryV1 item) => new(item.ConsumerName, item.MessageId, item.Version, "SENTETIK");
    private static WorkCommandMetadataV1 Meta(string key, string? correlation = null) => new(key, correlation ?? "corr-" + key, null);
    private static Task<WorkOutboxRequeueException> RefusedAsync(IWorkOutboxRequeueServiceV1 service, RequeueWorkOutboxDeliveryRequestV1 request, string key) =>
        Assert.ThrowsAsync<WorkOutboxRequeueException>(() => service.RequeueAsync(request, Meta(key)));

    private sealed class RequeueWorld(Harness harness)
    {
        public Harness Harness => harness;
        public FakeConsumer Finance { get; } = harness.AddConsumer("finance");
        public FakeConsumer Audit { get; } = harness.AddConsumer("audit");
        public WorkCollaborationServiceTests.CollectingAudit Events { get; } = new();

        public WorkOutboxRequeueServiceV1 Service(Guid? company = null, bool anonymous = false, bool granted = true, bool companyWide = true,
            int grantsLeft = int.MaxValue, IServiceProvider? registrations = null)
        {
            var context = new CompanyContext();
            context.Set(company ?? CompanyA);
            return new WorkOutboxRequeueServiceV1(harness.Db(context.CompanyId), context, new RequeueUser(anonymous ? null : Keeper),
                new RequeueAuthority(granted, companyWide, grantsLeft), Events, new CorrelationContext(), harness.Time,
                registrations ?? new ServiceCollection().BuildServiceProvider(), NullLogger<WorkOutboxRequeueServiceV1>.Instance);
        }
    }

    private sealed class RequeueUser(Guid? actor) : ICurrentUser
    {
        public bool IsAuthenticated => actor is not null;
        public string? UserId => actor?.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid>([CompanyA, CompanyB]);
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }

    private sealed class RequeueAuthority(bool granted, bool companyWide, int grantsLeft) : IErpAuthorityRevalidationService
    {
        private int left = grantsLeft;

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(granted && left-- > 0
                ? new PermissionScope(true, companyWide, new HashSet<string>(["SENTETIK_ROLE"]), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied);
    }
}

file static class RequeueRegistrations
{
    public static void AddWorkOutboxEventSourceForTest(this IServiceCollection services)
    {
        var registry = WorkOutboxRegistry.GetOrAdd(services);
        registry.AddSource("sales", typeof(object), [new("sales.invoice.finalized.v1", 1), new("sales.customer-return.finalized.v1", 1)]);
        registry.AddConsumer("finance", typeof(object), [new("sales", "sales.invoice.finalized.v1", 1)]);
    }
}
