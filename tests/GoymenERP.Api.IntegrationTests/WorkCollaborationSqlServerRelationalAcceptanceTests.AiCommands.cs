using GoymenERP.Modules.Work.Domain;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

// C2 owner-port evidence only. The existing real-SQL fixture supplies storage/migrations;
// existing SENTETIK record/directory/authority doubles do not prove production composition.
public sealed partial class WorkOutboxDispatchSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Collaboration_AI_note_restart_reads_only_exact_original_receipt_and_rechecks_current_authority()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var input = new WorkAiAddNoteV1("sales-order-draft", CollaborationRecord, "SENTETIK C2 not");
            var metadata = new WorkCommandMetadataV1("c2-note-native-key", "c2-note-original-correlation", null);
            IWorkAiCommandSourceV1 firstOwner = CollaborationService(connectionString, WorkPermissionManifestV1.NotesWrite);
            Assert.Null(await firstOwner.FindCommandResultAsync(input, metadata));
            var target = await firstOwner.ReadCommandTargetAsync(input);
            var original = await firstOwner.ExecuteCommandAsync(input, metadata);
            Assert.Equal("Applied", original.Outcome);
            Assert.Equal("1", original.ResultVersion);
            Assert.Equal(CollaborationRecord, target.TargetId);
            Assert.Equal("append:" + original.RequestHash, target.TargetVersion);

            // A distinct service/DbContext simulates restart; lookup never calls AddNote.
            IWorkAiCommandSourceV1 restarted = CollaborationService(connectionString, WorkPermissionManifestV1.NotesWrite);
            Assert.Equal(original, await restarted.FindCommandResultAsync(input, metadata));
            Assert.Equal(original, await restarted.ExecuteCommandAsync(input, metadata));
            Assert.Equal(metadata.CorrelationId, original.OriginalCorrelationId);
            Assert.StartsWith("work.collaboration-attempt:", original.EvidenceReference);
            var changedBody = await Assert.ThrowsAsync<WorkCollaborationException>(() => restarted.FindCommandResultAsync(input with { Body = "SENTETIK changed" }, metadata));
            Assert.Equal(WorkCollaborationProblemCodesV1.SameKeyPayloadMismatch, changedBody.Code);
            var changedCorrelation = await Assert.ThrowsAsync<WorkCollaborationException>(() => restarted.FindCommandResultAsync(input, metadata with { CorrelationId = "different-correlation" }));
            Assert.Equal(WorkCollaborationProblemCodesV1.SameKeyPayloadMismatch, changedCorrelation.Code);
            IWorkAiCommandSourceV1 revoked = CollaborationService(connectionString, WorkPermissionManifestV1.TasksComplete);
            Assert.Equal(403, (await Assert.ThrowsAsync<WorkCollaborationException>(() => revoked.FindCommandResultAsync(input, metadata))).Status);
            Assert.Equal(403, (await Assert.ThrowsAsync<WorkCollaborationException>(() => revoked.ExecuteCommandAsync(input, metadata))).Status);
            Assert.Equal(1, await CountAsync(connectionString, "RecordNotes", TestCompanyIds.CompanyA));
            Assert.Equal(1, await CountAsync(connectionString, "CollaborationAttempts", TestCompanyIds.CompanyA));
            Assert.Equal(0, await CountAsync(connectionString, "RecordNotes", TestCompanyIds.CompanyB));
            Assert.Equal(0, await CountAsync(connectionString, "InboxNotifications", TestCompanyIds.CompanyA));
        });
    }

    [SqlServerFact]
    public async Task Collaboration_AI_personal_completion_preserves_CAS_and_original_effect_receipts_after_restart()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var create = new WorkAiCreateTaskV1(new("SENTETIK C2 görev", null, CollaborationWriter,
                new DateTimeOffset(2100, 1, 1, 8, 0, 0, TimeSpan.Zero), null, null));
            var createMetadata = new WorkCommandMetadataV1("c2-task-create-key", "c2-task-create-correlation", null);
            IWorkAiCommandSourceV1 assign = CollaborationService(connectionString, WorkPermissionManifestV1.TasksAssign);
            var created = await assign.ExecuteCommandAsync(create, createMetadata);
            var completion = new WorkAiCompleteTaskV1(created.TargetId, "1");
            var metadata = new WorkCommandMetadataV1("c2-task-complete-key", "c2-task-complete-correlation", null);
            IWorkAiCommandSourceV1 completing = CollaborationService(connectionString, WorkPermissionManifestV1.TasksComplete);
            var target = await completing.ReadCommandTargetAsync(completion);
            Assert.Equal("work.personal-task", target.TargetKind);
            Assert.Equal("1", target.TargetVersion);
            var premature = await completing.ExecuteCommandAsync(completion with { ExpectedVersion = "2" },
                new("c2-task-wrong-version-key", "c2-task-wrong-version-correlation", null));
            Assert.Equal("Refused", premature.Outcome);
            Assert.Null(premature.ResultVersion);
            Assert.Equal(premature, await completing.FindCommandResultAsync(completion with { ExpectedVersion = "2" },
                new("c2-task-wrong-version-key", "c2-task-wrong-version-correlation", null)));
            await using (var unchanged = Db(connectionString, TestCompanyIds.CompanyA))
            {
                var open = await unchanged.Tasks.AsNoTracking().SingleAsync(row => row.Id == created.TargetId);
                Assert.Equal(1L, open.Version);
                Assert.Equal((int)WorkTaskStatusV1.Open, open.Status);
                Assert.Null(open.ClosedAtUtc);
            }
            var completed = await completing.ExecuteCommandAsync(completion, metadata);
            Assert.Equal("Applied", completed.Outcome);
            Assert.Equal("2", completed.ResultVersion);

            IWorkAiCommandSourceV1 restarted = CollaborationService(connectionString, WorkPermissionManifestV1.TasksComplete);
            // Current preview correctly refuses a closed task, but the ORIGINAL receipt remains readable.
            Assert.Equal(409, (await Assert.ThrowsAsync<WorkCollaborationException>(() => restarted.ReadCommandTargetAsync(completion))).Status);
            Assert.Equal(completed, await restarted.FindCommandResultAsync(completion, metadata));
            Assert.Equal(completed, await restarted.ExecuteCommandAsync(completion, metadata));
            Assert.Equal(metadata.CorrelationId, completed.OriginalCorrelationId);
            var stale = await restarted.ExecuteCommandAsync(completion, new("c2-task-stale-key", "c2-task-stale-correlation", null));
            Assert.Equal("Refused", stale.Outcome);
            Assert.Null(stale.ResultVersion);
            Assert.NotNull(stale.RefusalCode);
            var altered = await Assert.ThrowsAsync<WorkCollaborationException>(() => restarted.FindCommandResultAsync(completion with { ExpectedVersion = "2" }, metadata));
            Assert.Equal(WorkCollaborationProblemCodesV1.SameKeyPayloadMismatch, altered.Code);
            IWorkAiCommandSourceV1 afterCompletion = CollaborationService(connectionString, WorkPermissionManifestV1.TasksAssign);
            Assert.Equal(created, await afterCompletion.FindCommandResultAsync(create, createMetadata));
            Assert.Equal("1", created.ResultVersion); // immutable creation result is not today's mutable task version
            await using var database = Db(connectionString, TestCompanyIds.CompanyA);
            var task = await database.Tasks.AsNoTracking().SingleAsync(row => row.Id == created.TargetId);
            Assert.Equal(2L, task.Version);
            Assert.Equal((int)WorkTaskStatusV1.Completed, task.Status);
            Assert.Equal(CollaborationWriter, task.ClosedByUserId);
            Assert.Equal(completed.RecordedAtUtc, task.ClosedAtUtc);
            Assert.Equal(1, await CountAsync(connectionString, "Tasks", TestCompanyIds.CompanyA));
            Assert.Equal(4, await CountAsync(connectionString, "CollaborationAttempts", TestCompanyIds.CompanyA));
            Assert.Equal(0, await CountAsync(connectionString, "Tasks", TestCompanyIds.CompanyB));
            Assert.Equal(0, await CountAsync(connectionString, "InboxNotifications", TestCompanyIds.CompanyA));
        });
    }
}
