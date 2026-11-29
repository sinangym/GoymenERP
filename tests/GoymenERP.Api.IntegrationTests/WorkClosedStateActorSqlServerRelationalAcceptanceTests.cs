using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Work.Domain;
using GoymenERP.Modules.Work.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class WorkOutboxDispatchSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Closed_task_and_owner_deleted_memory_require_actual_actors_in_SQL_and_keep_native_receipts_and_history()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var migration = new RequireWorkClosedStateActors();
            var upGuard = Assert.IsType<SqlOperation>(migration.UpOperations[0]).Sql;
            var downGuard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
            await ExecAsync(connectionString, upGuard);
            await ExecAsync(connectionString, downGuard);
            foreach (var status in new[] { 2, 3 })
            {
                var assigned = await CollaborationService(connectionString, WorkPermissionManifestV1.TasksAssign).CreateTaskAsync(
                    new("SENTETIK closed actor", null, CollaborationWriter, DateTimeOffset.Parse("2100-01-01T08:00:00Z"), null, null),
                    new("closed-actor-assign-" + status, "closed-actor-correlation", null));
                string before;
                await using (var read = Db(connectionString, TestCompanyIds.CompanyA))
                    before = JsonSerializer.Serialize(await read.Tasks.AsNoTracking().SingleAsync(row => row.Id == assigned.Task.Id));
                var attempts = await CountAsync(connectionString, "CollaborationAttempts", TestCompanyIds.CompanyA);
                if (status == 2) await ExecAsync(connectionString, downGuard); // An open task is not protected closed history.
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
                Assert.Equal(52452, Sql(await Assert.ThrowsAnyAsync<Exception>(() => ExecAsync(connectionString, downGuard))).Number);
                Assert.Equal(JsonSerializer.Serialize(task), JsonSerializer.Serialize(
                    await retained.Tasks.AsNoTracking().SingleAsync(row => row.Id == assigned.Task.Id)));

                // Fixture-only legacy invalid history; neither migration guard repairs or rewrites it.
                await ExecAsync(connectionString, $"ALTER TABLE [work].[Tasks] NOCHECK CONSTRAINT [CK_WorkTasks_State]; "
                    + $"UPDATE [work].[Tasks] SET [ClosedByUserId]=NULL WHERE [Id]='{assigned.Task.Id}';");
                var invalid = JsonSerializer.Serialize(await retained.Tasks.AsNoTracking().SingleAsync(row => row.Id == assigned.Task.Id));
                Assert.Equal(52451, Sql(await Assert.ThrowsAnyAsync<Exception>(() => ExecAsync(connectionString, upGuard))).Number);
                Assert.Equal(invalid, JsonSerializer.Serialize(await retained.Tasks.AsNoTracking().SingleAsync(row => row.Id == assigned.Task.Id)));
                Assert.Equal(attempts + 1, await CountAsync(connectionString, "CollaborationAttempts", TestCompanyIds.CompanyA));
                // Restore this synthetic fixture only, so the independent memory guard can be exercised below.
                await ExecAsync(connectionString, $"UPDATE [work].[Tasks] SET [ClosedByUserId]='{CollaborationWriter}' WHERE [Id]='{assigned.Task.Id}'; "
                    + "ALTER TABLE [work].[Tasks] WITH CHECK CHECK CONSTRAINT [CK_WorkTasks_State];");
            }

        });
        await WithDatabaseAsync(async connectionString =>
        {
            var migration = new RequireWorkClosedStateActors();
            var upGuard = Assert.IsType<SqlOperation>(migration.UpOperations[0]).Sql;
            var downGuard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
            await ExecAsync(connectionString, upGuard);
            await ExecAsync(connectionString, downGuard);
            var created = await MemoryService(connectionString, MemoryOwner, ErpPermissions.AiPanelUse).CreateEntryAsync(
                new("preference", "SENTETIK memory actor"), new("closed-memory-create", "closed-memory-correlation", null));
            string memoryBefore;
            await using (var read = Db(connectionString, TestCompanyIds.CompanyA))
                memoryBefore = JsonSerializer.Serialize(await read.AssistantMemoryEntries.AsNoTracking().SingleAsync(row => row.Id == created.Entry.Id));
            await ExecAsync(connectionString, downGuard); // Active memory alone permits downgrade.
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
            Assert.Equal(52452, Sql(await Assert.ThrowsAnyAsync<Exception>(() => ExecAsync(connectionString, downGuard))).Number);
            await ExecAsync(connectionString, $"ALTER TABLE [work].[AssistantMemoryEntries] NOCHECK CONSTRAINT [CK_WorkAssistantMemoryEntries_State]; "
                + $"UPDATE [work].[AssistantMemoryEntries] SET [EndedByUserId]=NULL WHERE [Id]='{created.Entry.Id}';");
            var invalidMemory = JsonSerializer.Serialize(await memoryRetained.AssistantMemoryEntries.AsNoTracking().SingleAsync(row => row.Id == created.Entry.Id));
            Assert.Equal(52451, Sql(await Assert.ThrowsAnyAsync<Exception>(() => ExecAsync(connectionString, upGuard))).Number);
            Assert.Equal(invalidMemory, JsonSerializer.Serialize(await memoryRetained.AssistantMemoryEntries.AsNoTracking().SingleAsync(row => row.Id == created.Entry.Id)));
            Assert.Equal(attemptsBefore + 1, await CountAsync(connectionString, "CollaborationAttempts", TestCompanyIds.CompanyA));
        });
    }
}
