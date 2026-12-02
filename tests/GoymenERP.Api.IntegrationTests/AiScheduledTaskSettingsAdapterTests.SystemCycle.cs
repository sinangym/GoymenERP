using System.Data.SqlTypes;
using GoymenERP.Api.Ai.ScheduledTasks;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.Work.Domain;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

// Reuses the existing native lifecycle MemoryStore and Settings/ledger fixture. Not SQL/restart acceptance.
public sealed partial class AiScheduledTaskSettingsAdapterTests
{
    [Fact]
    public async Task Company_scope_and_legacy_user_policy_ports_cannot_replace_a_missing_background_owner_port()
    {
        var f = new Fixture(); var ports = new SystemPorts(); var store = SystemStore(ports.Owner);
        var cycle = new AiScheduledTaskSystemCycleV1(f.Company, Options.Create(f.Runtime), Options.Create(f.Options),
            new Clock(), ports, store, ports, f.Schedules);
        Assert.Equal(503, (await Assert.ThrowsAsync<AiScheduledTaskException>(() => cycle.RunAsync())).Status);
        Assert.Equal(0, store.Writes); Assert.Equal(0, ports.Reads); Assert.Equal(0, f.Policy.Reads);
    }

    [Fact]
    public async Task Existing_Work_cycle_continuation_records_one_current_owner_digest_with_distinct_system_actor()
    {
        var f = new Fixture(); var ports = new SystemPorts(); var store = SystemStore(ports.Owner);
        var actor = f.User.Actor;
        await SystemCycle(f, store, ports).RunAsync(); await SystemCycle(f, store, ports).RunAsync();
        Assert.Equal(1, ports.Reads); Assert.Equal(1, store.Writes);
        var command = Assert.Single(store.Commands);
        Assert.True(command.IsSystemExecution); Assert.Equal(AiScheduledTaskSystemExecutionV1.ActorId, command.ActorId);
        Assert.Equal(AiScheduledTaskSystemExecutionV1.Command, command.Command);
        Assert.Equal(ports.Owner.ToString("D"), command.OwnerActorId); Assert.NotEqual(command.OwnerActorId, command.ActorId);
        Assert.Equal(new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.Zero), command.RunSlotUtc);
        Assert.Equal(new[] { "read" }, store.Events); Assert.Equal(actor, f.User.Actor);
    }

    [Fact]
    public async Task Revoked_scheduled_owner_is_stopped_with_retained_reason_even_when_budget_source_is_unavailable()
    {
        var f = new Fixture(); f.Ledger.Failure = new InvalidOperationException("SENTETIK budget outage");
        var ports = new SystemPorts { Access = WorkPersonOutcomeV1.Denied }; var store = SystemStore(ports.Owner);
        await SystemCycle(f, store, ports).RunAsync(); await SystemCycle(f, store, ports).RunAsync();
        Assert.Equal(AiScheduledTaskStateV1.StoppedForAuthority, store.StoredTask!.State); Assert.Equal(2, store.StoredTask.Version);
        Assert.Equal(new[] { "stopped-authority" }, store.Events); Assert.Equal(1, store.Writes);
        Assert.Null(Assert.Single(store.Commands).RunSlotUtc); Assert.Equal(0, ports.Reads); Assert.Equal(0, f.Ledger.Reads);
    }

    [Theory]
    [InlineData("truncated")]
    [InlineData("unknown-owner")]
    [InlineData("budget")]
    [InlineData("missing-digest")]
    [InlineData("stale-schedule")]
    [InlineData("dirty-store")]
    public async Task Unknown_or_incomplete_evidence_never_records_a_successful_system_run(string fault)
    {
        var f = new Fixture(); var ports = new SystemPorts(); var store = SystemStore(ports.Owner);
        if (fault == "truncated") store.SystemPageHasMore = true;
        if (fault == "unknown-owner") ports.Access = WorkPersonOutcomeV1.Unavailable;
        if (fault == "budget") f.Ledger.Failure = new InvalidOperationException("SENTETIK");
        if (fault == "missing-digest") ports.Missing = true;
        if (fault == "stale-schedule") store.StoredTask = store.StoredTask! with { ScheduleVersion = "old-schedule" };
        if (fault == "dirty-store") store.Clean = false;
        Assert.Equal(503, (await Assert.ThrowsAsync<AiScheduledTaskException>(() => SystemCycle(f, store, ports).RunAsync())).Status);
        Assert.Equal(0, store.Writes); Assert.Empty(store.Events); Assert.Empty(store.Commands);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task AI_or_task_flag_off_does_not_query_the_task_owner_or_touch_native_Work(bool globalOff)
    {
        var f = new Fixture(); var ports = new SystemPorts(); var store = SystemStore(ports.Owner);
        if (globalOff) f.Runtime.Enabled = false; else f.Options.Enabled = false;
        await SystemCycle(f, store, ports).RunAsync();
        Assert.Equal(0, store.PageReads); Assert.Equal(0, ports.AuthorityReads); Assert.Equal(0, ports.Reads); Assert.Equal(0, store.Writes);
    }

    [Fact]
    public async Task Grant_removed_by_final_digest_callback_stops_instead_of_attesting_a_read()
    {
        var f = new Fixture(); var ports = new SystemPorts(); var store = SystemStore(ports.Owner);
        ports.AfterRead = () => ports.Access = WorkPersonOutcomeV1.Denied;
        await SystemCycle(f, store, ports).RunAsync();
        Assert.Equal(AiScheduledTaskStateV1.StoppedForAuthority, store.StoredTask!.State);
        Assert.Equal(new[] { "stopped-authority" }, store.Events); Assert.Equal(1, ports.Reads);
    }

    [Fact]
    public async Task Native_Work_owner_data_access_denial_stops_task_even_if_AI_permission_remains_granted()
    {
        var f = new Fixture(); var ports = new SystemPorts { ReadFailure = new WorkCollaborationException(403, "forbidden") };
        var store = SystemStore(ports.Owner);
        await SystemCycle(f, store, ports).RunAsync();
        Assert.Equal(WorkPersonOutcomeV1.Found, ports.Access);
        Assert.Equal(AiScheduledTaskStateV1.StoppedForAuthority, store.StoredTask!.State);
        Assert.Equal(new[] { "stopped-authority" }, store.Events);
    }

    [Fact]
    public async Task Grant_removed_after_mutation_rolls_back_read_then_next_cycle_retains_authority_stop()
    {
        var f = new Fixture(); var ports = new SystemPorts(); var store = SystemStore(ports.Owner);
        store.AfterDecision = () => ports.Access = WorkPersonOutcomeV1.Denied;
        await Assert.ThrowsAsync<AiScheduledTaskException>(() => SystemCycle(f, store, ports).RunAsync());
        Assert.Equal(0, store.Writes); Assert.Empty(store.Events);
        store.AfterDecision = null;
        await SystemCycle(f, store, ports).RunAsync();
        Assert.Equal(new[] { "stopped-authority" }, store.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task System_cycle_walks_all_native_keyset_pages_without_starving_owners_after_stops(bool revoked)
    {
        var f = new Fixture();
        var ports = new SystemPorts { Access = revoked ? WorkPersonOutcomeV1.Denied : WorkPersonOutcomeV1.Found, Owners = [] };
        var cohort = new SystemCohort();
        for (var i = 0; i < 201; i++)
        {
            var owner = Guid.NewGuid();
            ports.Owners!.Add(owner);
            cohort.Stores.Add(SystemStore(owner));
        }
        var future = SystemStore(Guid.NewGuid());
        future.StoredTask = future.StoredTask! with { CreatedAtUtc = Now.AddTicks(1) };
        cohort.Stores.Add(future);
        var foreign = SystemStore(Guid.NewGuid());
        foreign.StoredTask = foreign.StoredTask! with { CompanyId = Guid.NewGuid(), TaskId = cohort.Stores[0].StoredTask!.TaskId };
        cohort.Stores.Add(foreign);
        await SystemCycle(f, cohort, ports).RunAsync();
        Assert.Equal(3, cohort.PageReads);
        Assert.Equal(new[] { Now, Now, Now }, cohort.Cutoffs);
        Assert.Equal(201, cohort.Stores.Sum(x => x.Writes));
        Assert.All(cohort.Stores.Take(201), store =>
        {
            Assert.Equal(1, store.Writes);
            Assert.Equal(revoked ? "stopped-authority" : "read", Assert.Single(store.Events));
        });
        Assert.Equal(0, future.Writes);
        Assert.Equal(0, foreign.Writes);
        await SystemCycle(f, cohort, ports).RunAsync();
        Assert.Equal(201, cohort.Stores.Sum(x => x.Writes));
        Assert.Equal(revoked ? 0 : 201, ports.Reads);
    }

    private sealed class SystemCohort : IAiScheduledTaskPersistenceV1
    {
        internal readonly List<AiScheduledTaskServiceTests.MemoryStore> Stores = [];
        internal readonly List<DateTimeOffset> Cutoffs = [];
        internal int PageReads;
        public bool IsAvailable => true;
        public bool IsCleanEntry => true;
        public async Task<AiScheduledTaskPageV1> ReadSystemActivePageAsync(Guid company, int take,
            DateTimeOffset createdThroughUtc, Guid? afterTaskId, Func<CancellationToken, Task> fence, CancellationToken token = default)
        {
            await fence(token);
            PageReads++;
            Cutoffs.Add(createdThroughUtc);
            var rows = Stores.Select(x => x.StoredTask!).Where(x => x.CompanyId == company
                && x.State == AiScheduledTaskStateV1.Active && x.CreatedAtUtc <= createdThroughUtc
                && (afterTaskId is null || new SqlGuid(x.TaskId).CompareTo(new SqlGuid(afterTaskId.Value)) > 0))
                .OrderBy(x => new SqlGuid(x.TaskId)).Take(take + 1).ToArray();
            return new(rows.Take(take).ToArray(), rows.Length > take);
        }
        public Task<AiScheduledTaskViewV1?> ReadAsync(Guid company, Guid taskId, Func<CancellationToken, Task> fence,
            CancellationToken token = default) => Stores.Single(x => x.StoredTask!.CompanyId == company && x.StoredTask!.TaskId == taskId)
                .ReadAsync(company, taskId, fence, token);
        public Task<AiScheduledTaskResponseV1> ExecuteAsync(AiScheduledTaskCommandV1 command,
            Func<AiScheduledTaskStoredSourceV1, CancellationToken, Task<AiScheduledTaskMutationV1>> decide,
            Func<CancellationToken, Task> fence, CancellationToken token = default) =>
            Stores.Single(x => x.StoredTask!.CompanyId == command.CompanyId && x.StoredTask!.TaskId == command.TaskId)
                .ExecuteAsync(command, decide, fence, token);
    }

    private static AiScheduledTaskServiceTests.MemoryStore SystemStore(Guid owner) => new()
    {
        StoredTask = new(Company, Guid.NewGuid(), owner.ToString("D"), AiScheduledTaskPurposesV1.MorningSummary,
            AiScheduledTaskEffectV1.Read, AiScheduledTaskStateV1.Active, 1, "work-schedule-1", Now, Now)
    };
    private static AiScheduledTaskSystemCycleV1 SystemCycle(Fixture f, IAiScheduledTaskPersistenceV1 store, SystemPorts ports) =>
        new(f.Company, Options.Create(f.Runtime), Options.Create(f.Options), new Clock(), ports, store, ports, f.Schedules, new ScheduledAutomationDouble(f.Policy, f.Ledger));
    private sealed class SystemPorts : IWorkScheduledReadAuthorityV1, IWorkScheduledMorningReceiptReadV1
    {
        internal readonly Guid Owner = Guid.Parse("71eed182-bb33-4ecb-9328-3f55c9dd8112");
        internal WorkPersonOutcomeV1 Access = WorkPersonOutcomeV1.Found; internal int Reads, AuthorityReads;
        internal bool Missing; internal Action? AfterRead; internal Exception? ReadFailure;
        internal HashSet<Guid>? Owners;
        private void AssertOwner(Guid owner) { if (Owners is null) Assert.Equal(Owner, owner); else Assert.Contains(owner, Owners); }
        public Task<WorkPersonOutcomeV1> CheckOwnerAsync(Guid companyId, Guid ownerUserId, CancellationToken token = default)
        { Assert.Equal(Company, companyId); AssertOwner(ownerUserId); AuthorityReads++; return Task.FromResult(Access); }
        public Task<WorkRecordAccessOutcomeV1> CheckRecordAsync(Guid companyId, Guid ownerUserId, WorkRecordRefV1 record, CancellationToken token = default) =>
            throw new InvalidOperationException("The cycle must use the native Work owner, not read ERP records itself.");
        public Task<WorkScheduledMorningReceiptV1?> ReadAsync(WorkScheduledMorningReadRequestV1 request, CancellationToken token = default)
        {
            Assert.Equal(Company, request.CompanyId); AssertOwner(request.OwnerUserId); Reads++; AfterRead?.Invoke();
            if (ReadFailure is { } failure) return Task.FromException<WorkScheduledMorningReceiptV1?>(failure);
            return Task.FromResult<WorkScheduledMorningReceiptV1?>(Missing ? null : new(request.CompanyId, request.OwnerUserId,
                Guid.Parse("2df0d906-e967-4c3b-a494-032d6d7a3495"), request.SlotUtc, request.ScheduleVersion));
        }
    }
}
