using GoymenERP.Modules.Work.Domain;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Work.UnitTests;

public sealed partial class WorkCollaborationServiceTests
{
    [Fact]
    public async Task Ai_native_preview_is_read_only_and_missing_attempt_remains_unknown()
    {
        var h = new Harness();
        var service = h.Service(Writer, WorkPermissionManifestV1.TasksAssign);
        var input = new WorkAiCreateTaskV1(new("SENTETIK task", null, Reader, Now.AddHours(2), "sales-order-draft", Draft));
        var preview = await service.ReadCommandTargetAsync(input);
        Assert.Equal((Company, Writer, Reader, "work.task-assignment"), (preview.CompanyId, preview.ActorUserId, preview.TargetId, preview.TargetKind));
        Assert.StartsWith("new:", preview.TargetVersion);
        Assert.Null(await service.FindCommandResultAsync(input, Meta("ai-native-preview")));
        await using var db = h.Database();
        Assert.Empty(await db.Tasks.ToListAsync()); Assert.Empty(await db.CollaborationAttempts.ToListAsync()); Assert.Empty(h.Audit.Events);
    }
    [Fact]
    public async Task Ai_create_receipt_survives_service_restart_and_keeps_original_version_after_completion()
    {
        var h = new Harness();
        var input = new WorkAiCreateTaskV1(new("SENTETIK task", "SENTETIK detail", Reader, Now.AddHours(2), null, null));
        var meta = Meta("ai-native-create");
        var written = await h.Service(Writer, WorkPermissionManifestV1.TasksAssign).ExecuteCommandAsync(input, meta);
        Assert.Equal(("Applied", "1"), (written.Outcome, written.ResultVersion));
        var recreated = h.Service(Writer, WorkPermissionManifestV1.TasksAssign);
        Assert.Equal(written, await recreated.FindCommandResultAsync(input, meta));
        await h.Service(Reader, WorkPermissionManifestV1.TasksComplete).CompleteTaskAsync(written.TargetId, new("1"), Meta("other-complete"));
        Assert.Equal("1", (await recreated.FindCommandResultAsync(input, meta))!.ResultVersion);
        var changed = input with { Request = input.Request with { Title = "SENTETIK changed" } };
        Assert.Equal(409, (await Assert.ThrowsAsync<WorkCollaborationException>(() => recreated.FindCommandResultAsync(changed, meta))).Status);
        await using var db = h.Database(); Assert.Single(await db.Tasks.ToListAsync());
    }
    [Fact]
    public async Task Ai_note_uses_native_record_access_and_durable_exact_key_correlation_without_mentions()
    {
        var h = new Harness(); var input = new WorkAiAddNoteV1("sales-order-draft", Draft, "SENTETIK note"); var meta = Meta("ai-note");
        var service = h.Service(Writer, WorkPermissionManifestV1.NotesWrite);
        var written = await service.ExecuteCommandAsync(input, meta);
        Assert.Equal("Applied", written.Outcome);
        Assert.Equal(written, await h.Service(Writer, WorkPermissionManifestV1.NotesWrite).FindCommandResultAsync(input, meta));
        Assert.Equal(409, (await Assert.ThrowsAsync<WorkCollaborationException>(() => service.FindCommandResultAsync(input, meta with { CorrelationId = "other" }))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkCollaborationException>(() => h.Service(Writer, WorkPermissionManifestV1.NotesWrite, OtherCompany).FindCommandResultAsync(input, meta))).Status);
        await using var db = h.Database(); Assert.Single(await db.RecordNotes.ToListAsync()); Assert.Empty(await db.RecordNoteMentions.ToListAsync());
    }
    [Fact]
    public async Task Ai_complete_is_only_the_actual_assignees_open_task_and_native_version_is_not_an_approval()
    {
        var h = new Harness();
        var task = (await h.Service(Writer, WorkPermissionManifestV1.TasksAssign).CreateTaskAsync(new("SENTETIK task", null, Reader, Now.AddHours(2), null, null), Meta("task-source"))).Task;
        var input = new WorkAiCompleteTaskV1(task.Id, task.Version);
        Assert.Equal(404, (await Assert.ThrowsAsync<WorkCollaborationException>(() => h.Service(Writer, WorkPermissionManifestV1.TasksComplete).ReadCommandTargetAsync(input))).Status);
        var owner = h.Service(Reader, WorkPermissionManifestV1.TasksComplete);
        Assert.Equal(task.Version, (await owner.ReadCommandTargetAsync(input)).TargetVersion);
        var completed = await owner.ExecuteCommandAsync(input, Meta("ai-complete"));
        Assert.Equal(("Applied", "2"), (completed.Outcome, completed.ResultVersion));
        Assert.Equal(completed, await h.Service(Reader, WorkPermissionManifestV1.TasksComplete).FindCommandResultAsync(input, Meta("ai-complete")));
        Assert.Equal(409, (await Assert.ThrowsAsync<WorkCollaborationException>(() => owner.ReadCommandTargetAsync(input))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkCollaborationException>(() => h.Service(Reader).FindCommandResultAsync(input, Meta("ai-complete")))).Status);
        Assert.DoesNotContain(h.Audit.Events, item => item.EventType.Contains("approv", StringComparison.OrdinalIgnoreCase));
    }
    [Fact]
    public async Task Ai_record_owner_unavailable_never_becomes_a_readable_note_target()
    {
        var h = new Harness(); h.Records.Unavailable = true;
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkCollaborationException>(() => h.Service(Writer, WorkPermissionManifestV1.NotesWrite)
            .ReadCommandTargetAsync(new WorkAiAddNoteV1("sales-order-draft", Draft, "SENTETIK")))).Status);
        await using var db = h.Database(); Assert.Empty(await db.RecordNotes.ToListAsync());
    }
}
