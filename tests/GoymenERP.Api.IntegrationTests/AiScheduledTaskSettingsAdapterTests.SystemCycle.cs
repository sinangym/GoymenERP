using GoymenERP.Api.Ai.ScheduledTasks;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.Work.Domain;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

// Reuses the existing native lifecycle MemoryStore and Settings/ledger fixture. Not SQL/restart acceptance.
public sealed partial class AiScheduledTaskSettingsAdapterTests
{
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

    private static AiScheduledTaskServiceTests.MemoryStore SystemStore(Guid owner) => new()
    {
        StoredTask = new(Company, Guid.NewGuid(), owner.ToString("D"), AiScheduledTaskPurposesV1.MorningSummary,
            AiScheduledTaskEffectV1.Read, AiScheduledTaskStateV1.Active, 1, "work-schedule-1", Now, Now)
    };
    private static AiScheduledTaskSystemCycleV1 SystemCycle(Fixture f, AiScheduledTaskServiceTests.MemoryStore store, SystemPorts ports) =>
        new(f.Company, Options.Create(f.Runtime), Options.Create(f.Options), new Clock(), ports, store, ports, f.Schedules, f.Policy, f.Ledger);
    private sealed class SystemPorts : IWorkScheduledReadAuthorityV1, IWorkScheduledMorningReceiptReadV1
    {
        internal readonly Guid Owner = Guid.Parse("71eed182-bb33-4ecb-9328-3f55c9dd8112");
        internal WorkPersonOutcomeV1 Access = WorkPersonOutcomeV1.Found; internal int Reads, AuthorityReads;
        internal bool Missing; internal Action? AfterRead; internal Exception? ReadFailure;
        public Task<WorkPersonOutcomeV1> CheckOwnerAsync(Guid companyId, Guid ownerUserId, CancellationToken token = default)
        { Assert.Equal(Company, companyId); Assert.Equal(Owner, ownerUserId); AuthorityReads++; return Task.FromResult(Access); }
        public Task<WorkRecordAccessOutcomeV1> CheckRecordAsync(Guid companyId, Guid ownerUserId, WorkRecordRefV1 record, CancellationToken token = default) =>
            throw new InvalidOperationException("The cycle must use the native Work owner, not read ERP records itself.");
        public Task<WorkScheduledMorningReceiptV1?> ReadAsync(WorkScheduledMorningReadRequestV1 request, CancellationToken token = default)
        {
            Assert.Equal(Company, request.CompanyId); Assert.Equal(Owner, request.OwnerUserId); Reads++; AfterRead?.Invoke();
            if (ReadFailure is { } failure) return Task.FromException<WorkScheduledMorningReceiptV1?>(failure);
            return Task.FromResult<WorkScheduledMorningReceiptV1?>(Missing ? null : new(request.CompanyId, request.OwnerUserId,
                Guid.Parse("2df0d906-e967-4c3b-a494-032d6d7a3495"), request.SlotUtc, request.ScheduleVersion));
        }
    }
}
