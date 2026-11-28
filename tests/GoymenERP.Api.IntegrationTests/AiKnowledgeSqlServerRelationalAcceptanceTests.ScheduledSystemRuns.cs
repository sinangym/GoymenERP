using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.AiKnowledge.Domain;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

// Native SQL transaction, replay and audit proof; worker authorization/schedule adapters remain separately tested.
public sealed partial class AiKnowledgeSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task System_scheduled_run_keeps_actual_actor_distinct_survives_restart_and_rejects_another_same_slot()
    {
        await WithDatabaseAsync(async connection =>
        {
            await using var provider = ScheduledServices(connection);
            var id = Guid.NewGuid(); var ownerId = Guid.NewGuid().ToString("D"); var reads = 0;
            var command = SystemRunCommand(id, ownerId);
            await using (var first = new ScheduledScope(provider, connection, new()))
            {
                first.User.Actor = ownerId;
                await first.Service.CreateAsync(id, ScheduledDefinition, ScheduledMeta("system-create"));
                var page = await first.Persistence.ReadSystemActivePageAsync(TestCompanyIds.CompanyA, 100, _ => Task.CompletedTask);
                Assert.Equal(ownerId, Assert.Single(page.Items).OwnerActorId); Assert.False(page.HasMore);
                var result = await first.Persistence.ExecuteAsync(command, (source, _) =>
                {
                    reads++;
                    return Task.FromResult(SystemReadMutation(source.Task!, Guid.NewGuid()));
                }, _ => Task.CompletedTask);
                Assert.Equal(200, result.Status); Assert.False(result.IsReplay);
            }
            await using (var restarted = new ScheduledScope(provider, connection, new()))
            {
                var replay = await restarted.Persistence.ExecuteAsync(command with { Metadata = ScheduledMeta("new-correlation") },
                    (_, _) => throw new InvalidOperationException("Restart must return the native receipt without rereading."), _ => Task.CompletedTask);
                Assert.True(replay.IsReplay); Assert.Equal(command.Metadata.CorrelationId, replay.OriginalCorrelationId);
                Assert.Equal(ownerId, replay.Run!.OwnerActorId);
                var differentKey = command with { KeyHash = new string('c',64), Metadata = ScheduledMeta("system-other-key") };
                var refused = await restarted.Persistence.ExecuteAsync(differentKey, (source, _) =>
                {
                    Assert.True(source.RunSlotAlreadyRecorded);
                    return Task.FromResult(new AiScheduledTaskMutationV1(409, "ai_scheduled_task_slot_already_recorded", source.Task,
                        null, "refused", ErpPermissions.AiPanelUse));
                }, _ => Task.CompletedTask);
                Assert.Equal(409, refused.Status); Assert.Equal(1, reads);
                var run = Assert.Single(await restarted.Database.ScheduledTaskRuns.AsNoTracking().ToArrayAsync());
                Assert.Equal(ScheduledAt, run.SlotUtc);
                Assert.Equal(AiScheduledTaskSystemExecutionV1.ActorId,
                    (await restarted.Database.ScheduledTaskEvents.AsNoTracking().SingleAsync(x => x.Kind == "read")).ActorId);
                Assert.Empty(restarted.Database.ChangeTracker.Entries());
            }
            Assert.Equal("1", await ScalarAsync(connection,
                "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'ai.scheduled-task.read.v1' AND ActorType=N'System' AND ActorId=N'ai.scheduled-task.system' AND SourceChannel=N'System'"));
        });
    }

    [SqlServerFact]
    public async Task Concurrent_system_run_receipts_have_one_persisted_slot_and_clean_restart_replay()
    {
        await WithDatabaseAsync(async connection =>
        {
            await using var provider = ScheduledServices(connection);
            var id = Guid.NewGuid(); var ownerId = Guid.NewGuid().ToString("D");
            await using (var creator = new ScheduledScope(provider, connection, new()))
            { creator.User.Actor = ownerId; await creator.Service.CreateAsync(id, ScheduledDefinition, ScheduledMeta("system-create")); }
            var command = SystemRunCommand(id, ownerId);
            async Task Attempt()
            {
                await using var contender = new ScheduledScope(provider, connection, new());
                try
                {
                    var answer = await contender.Persistence.ExecuteAsync(command,
                        (source, _) => Task.FromResult(SystemReadMutation(source.Task!, Guid.NewGuid())), _ => Task.CompletedTask);
                    Assert.Equal(200, answer.Status);
                }
                catch (AiScheduledTaskException failure) { Assert.Equal(503, failure.Status); }
                Assert.Empty(contender.Database.ChangeTracker.Entries()); Assert.False(contender.Writer.HasPendingDrafts);
            }
            await Task.WhenAll(Attempt(), Attempt());
            await using var restarted = new ScheduledScope(provider, connection, new());
            var replay = await restarted.Persistence.ExecuteAsync(command,
                (_, _) => throw new InvalidOperationException("A committed concurrent winner must replay."), _ => Task.CompletedTask);
            Assert.True(replay.IsReplay);
            Assert.Single(await restarted.Database.ScheduledTaskRuns.AsNoTracking().ToArrayAsync());
            Assert.Single(await restarted.Database.ScheduledTaskCommands.AsNoTracking().Where(x => x.ActorId == AiScheduledTaskSystemExecutionV1.ActorId).ToArrayAsync());
            Assert.Single(await restarted.Database.ScheduledTaskEvents.AsNoTracking().Where(x => x.Kind == "read").ToArrayAsync());
            Assert.Equal("1", await ScalarAsync(connection, "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'ai.scheduled-task.read.v1'"));
        });
    }

    private static AiScheduledTaskCommandV1 SystemRunCommand(Guid id, string owner) => new(TestCompanyIds.CompanyA,
        id, AiScheduledTaskSystemExecutionV1.ActorId, owner, AiScheduledTaskSystemExecutionV1.Command,
        new string('a',64), new string('b',64), ScheduledMeta("system-run"), ScheduledAt, ScheduledAt, true);
    private static AiScheduledTaskMutationV1 SystemReadMutation(AiScheduledTaskViewV1 task, Guid digest) =>
        new(200, null, task, new(task.CompanyId, task.TaskId, task.OwnerActorId, task.Version, ScheduledAt,
            task.ScheduleVersion, "read", digest, ScheduledAt), "read", ErpPermissions.AiPanelUse);
}
