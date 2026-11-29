using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Work.Domain;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class WorkOutboxDispatchSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Closed_task_and_owner_deleted_memory_require_actual_actors_in_SQL_and_keep_native_receipts_and_history()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            foreach (var status in new[] { 2, 3 })
            {
                var assigned = await CollaborationService(connectionString, WorkPermissionManifestV1.TasksAssign).CreateTaskAsync(
                    new("SENTETIK closed actor", null, CollaborationWriter, DateTimeOffset.Parse("2100-01-01T08:00:00Z"), null, null),
                    new("closed-actor-assign-" + status, "closed-actor-correlation", null));
                string before;
                await using (var read = Db(connectionString, TestCompanyIds.CompanyA))
                    before = JsonSerializer.Serialize(await read.Tasks.AsNoTracking().SingleAsync(row => row.Id == assigned.Task.Id));
                var attempts = await CountAsync(connectionString, "CollaborationAttempts", TestCompanyIds.CompanyA);
                var reason = status == 3 ? "N'SENTETIK cancellation'" : "NULL";
                var refusal = Sql(await Assert.ThrowsAnyAsync<Exception>(() => ExecAsync(connectionString,
                    $"UPDATE [work].[Tasks] SET [Status]={status}, [Version]=2, [ClosedAtUtc]=SYSUTCDATETIME(), "
                    + $"[ClosedByUserId]=NULL, [CancelReason]={reason} WHERE [Id]='{assigned.Task.Id}';")));
                Assert.Equal(547, refusal.Number);
                Assert.Contains("CK_WorkTasks_State", refusal.Message, StringComparison.Ordinal);
                await using (var read = Db(connectionString, TestCompanyIds.CompanyA))
                    Assert.Equal(before, JsonSerializer.Serialize(await read.Tasks.AsNoTracking().SingleAsync(row => row.Id == assigned.Task.Id)));
                Assert.Equal(attempts, await CountAsync(connectionString, "CollaborationAttempts", TestCompanyIds.CompanyA));
                var permission = status == 2 ? WorkPermissionManifestV1.TasksComplete : WorkPermissionManifestV1.TasksAssign;
                var service = CollaborationService(connectionString, permission);
                var metadata = new WorkCommandMetadataV1("closed-actor-native-" + status, "closed-actor-native-correlation", null);
                var closed = status == 2 ? await service.CompleteTaskAsync(assigned.Task.Id, new("1"), metadata)
                    : await service.CancelTaskAsync(assigned.Task.Id, new("1", "SENTETIK native cancellation"), metadata);
                var replay = status == 2 ? await service.CompleteTaskAsync(assigned.Task.Id, new("1"), metadata)
                    : await service.CancelTaskAsync(assigned.Task.Id, new("1", "SENTETIK native cancellation"), metadata);
                Assert.True(replay.IsReplay); Assert.Equal(closed.Task, replay.Task);
                await using var retained = Db(connectionString, TestCompanyIds.CompanyA);
                var task = await retained.Tasks.AsNoTracking().SingleAsync(row => row.Id == assigned.Task.Id);
                Assert.Equal(status, task.Status); Assert.Equal(2L, task.Version); Assert.Equal(CollaborationWriter, task.ClosedByUserId);
            }

            var created = await MemoryService(connectionString, MemoryOwner, ErpPermissions.AiPanelUse).CreateEntryAsync(
                new("preference", "SENTETIK memory actor"), new("closed-memory-create", "closed-memory-correlation", null));
            string memoryBefore;
            await using (var read = Db(connectionString, TestCompanyIds.CompanyA))
                memoryBefore = JsonSerializer.Serialize(await read.AssistantMemoryEntries.AsNoTracking().SingleAsync(row => row.Id == created.Entry.Id));
            var attemptsBefore = await CountAsync(connectionString, "CollaborationAttempts", TestCompanyIds.CompanyA);
            var missingActor = Sql(await Assert.ThrowsAnyAsync<Exception>(() => ExecAsync(connectionString,
                $"UPDATE [work].[AssistantMemoryEntries] SET [State]=2, [Version]=2, [EndedAtUtc]=SYSUTCDATETIME(), "
                + $"[EndedByUserId]=NULL, [CloseReason]=NULL WHERE [Id]='{created.Entry.Id}';")));
            Assert.Equal(547, missingActor.Number);
            Assert.Contains("CK_WorkAssistantMemoryEntries_State", missingActor.Message, StringComparison.Ordinal);
            await using (var read = Db(connectionString, TestCompanyIds.CompanyA))
                Assert.Equal(memoryBefore, JsonSerializer.Serialize(await read.AssistantMemoryEntries.AsNoTracking().SingleAsync(row => row.Id == created.Entry.Id)));
            Assert.Equal(attemptsBefore, await CountAsync(connectionString, "CollaborationAttempts", TestCompanyIds.CompanyA));
            var deletionMetadata = new WorkCommandMetadataV1("closed-memory-delete", "closed-memory-delete-correlation", null);
            var deleted = await MemoryService(connectionString, MemoryOwner).DeleteEntryAsync(created.Entry.Id, new("1"), deletionMetadata);
            var deletedReplay = await MemoryService(connectionString, MemoryOwner).DeleteEntryAsync(created.Entry.Id, new("1"), deletionMetadata);
            Assert.True(deletedReplay.IsReplay); Assert.Equal(deleted.Deletion, deletedReplay.Deletion);
            await using var memoryRetained = Db(connectionString, TestCompanyIds.CompanyA);
            var memory = await memoryRetained.AssistantMemoryEntries.AsNoTracking().SingleAsync(row => row.Id == created.Entry.Id);
            Assert.Equal((int)WorkAssistantMemoryStateV1.DeletedByOwner, memory.State);
            Assert.Equal(MemoryOwner, memory.EndedByUserId); Assert.Equal(2L, memory.Version);
        });
    }
}
