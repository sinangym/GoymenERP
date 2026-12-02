using System.Globalization;
using GoymenERP.Modules.Work.Domain;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Work.Infrastructure.Collaboration;

public sealed partial class WorkCollaborationServiceV1
{
    public async Task<WorkAiCommandTargetV1> ReadCommandTargetAsync(WorkAiCommandInputV1 input, CancellationToken token = default)
    {
        var (permission, _, hash) = AiIdentity(input);
        var scope = await RequirePermissionAsync(permission, token);
        Guid target; string kind, version;
        switch (input)
        {
            case WorkAiCreateTaskV1 create:
                var request = create.Request;
                if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > WorkCollaborationLimitsV1.TaskTitleMaximumLength
                    || request.Details is not null && (string.IsNullOrWhiteSpace(request.Details) || request.Details.Length > WorkCollaborationLimitsV1.TaskDetailsMaximumLength)
                    || request.AssigneeUserId == Guid.Empty || request.DueAtUtc <= time.GetUtcNow()) throw AiInvalid();
                if (!await IsMemberAsync(scope.CompanyId, request.AssigneeUserId, token)) throw AiInvalid();
                if (request.RecordType is not null || request.RecordId is not null)
                {
                    if (request.RecordId is not { } recordId) throw AiInvalid();
                    var record = ParseRecord(request.RecordType, recordId);
                    await RequireRecordReadableAsync(scope, record, token);
                    if (request.AssigneeUserId != scope.ActorUserId && await CheckUserAsync(scope.CompanyId, record, request.AssigneeUserId, token) != WorkRecordAccessOutcomeV1.Readable) throw AiInvalid();
                }
                target = request.AssigneeUserId; kind = "work.task-assignment"; version = "new:" + hash;
                break;
            case WorkAiAddNoteV1 note:
                if (string.IsNullOrWhiteSpace(note.Body) || note.Body.Length > WorkCollaborationLimitsV1.NoteBodyMaximumLength) throw AiInvalid();
                await RequireRecordReadableAsync(scope, ParseRecord(note.RecordType, note.RecordId), token);
                target = note.RecordId; kind = "work.record-note"; version = "append:" + hash;
                break;
            case WorkAiCompleteTaskV1 complete:
                var expected = ParseVersion(complete.ExpectedVersion);
                var task = await database.Tasks.AsNoTracking().SingleOrDefaultAsync(row => row.CompanyId == scope.CompanyId && row.Id == complete.TaskId, token);
                if (task is null || task.AssigneeUserId != scope.ActorUserId) throw new WorkCollaborationException(404, "not_found");
                if (task.Status != (int)WorkTaskStatusV1.Open || task.Version != expected) throw new WorkCollaborationException(409, WorkCollaborationProblemCodesV1.VersionConflict);
                if (task.RecordType is { } type && task.RecordId is { } id) await RequireRecordReadableAsync(scope, new((WorkRecordTypeV1)type, id), token);
                target = task.Id; kind = "work.personal-task"; version = complete.ExpectedVersion;
                break;
            default: throw AiInvalid();
        }
        await RequireStillPermissionAsync(scope, token);
        return new(scope.CompanyId, scope.ActorUserId, kind, target, version);
    }

    public async Task<WorkAiCommandReceiptV1> ExecuteCommandAsync(WorkAiCommandInputV1 input, WorkCommandMetadataV1 metadata, CancellationToken token = default)
    {
        try
        {
            switch (input)
            {
                case WorkAiCreateTaskV1 create: await CreateTaskAsync(create.Request, metadata, token); break;
                case WorkAiAddNoteV1 note: await AddNoteAsync(note.RecordType, note.RecordId, new(note.Body, null, null), metadata, token); break;
                case WorkAiCompleteTaskV1 complete: await CompleteTaskAsync(complete.TaskId, new(complete.ExpectedVersion), metadata, token); break;
                default: throw AiInvalid();
            }
        }
        catch (WorkCollaborationException refusal) when (refusal.Status == 409 && refusal.Code != WorkCollaborationProblemCodesV1.SameKeyPayloadMismatch)
        {
            // Only a real recorded attempt below can settle a state refusal. A transient exception is not evidence.
        }
        return await FindCommandResultAsync(input, metadata, token) ?? throw new WorkCollaborationException(503, "service_unavailable");
    }

    public async Task<WorkAiCommandReceiptV1?> FindCommandResultAsync(WorkAiCommandInputV1 input, WorkCommandMetadataV1 metadata, CancellationToken token = default)
    {
        var (permission, command, hash) = AiIdentity(input);
        var scope = await RequirePermissionAsync(permission, token);
        try { await FindReplayAsync(scope, metadata, command, hash, token); }
        catch (WorkCollaborationException refusal) when (refusal.Status == 409 && refusal.Code != WorkCollaborationProblemCodesV1.SameKeyPayloadMismatch) { }
        var key = KeyHash(metadata.IdempotencyKey);
        var attempt = await database.CollaborationAttempts.AsNoTracking().SingleOrDefaultAsync(row => row.CompanyId == scope.CompanyId
            && row.ActorUserId == scope.ActorUserId && row.IdempotencyKeySha256 == key, token);
        await RequireStillPermissionAsync(scope, token);
        if (attempt is null) return null;
        if (attempt.Command != command || attempt.RequestSha256 != hash || attempt.CorrelationId != metadata.CorrelationId)
            throw new WorkCollaborationException(409, WorkCollaborationProblemCodesV1.SameKeyPayloadMismatch);
        string? resultVersion = null;
        if (attempt.Status is 200 or 201)
        {
            switch (input)
            {
                case WorkAiCreateTaskV1 create:
                    var original = create.Request;
                    var created = await database.Tasks.AsNoTracking().SingleOrDefaultAsync(row => row.CompanyId == scope.CompanyId && row.Id == attempt.TargetId, token);
                    if (created is null || created.AssignerUserId != scope.ActorUserId || created.AssigneeUserId != original.AssigneeUserId
                        || created.Title != original.Title || created.Details != original.Details || created.DueAtUtc != original.DueAtUtc.ToUniversalTime()
                        || created.RecordId != original.RecordId || created.RecordType != (original.RecordType is null ? null : (int)ParseRecord(original.RecordType, original.RecordId ?? Guid.Empty).Type)
                        || created.CreatedAtUtc != attempt.RecordedAtUtc || created.Version < 1) return null;
                    if (created.RecordType is { } createType && created.RecordId is { } createId) await RequireRecordReadableAsync(scope, new((WorkRecordTypeV1)createType, createId), token);
                    resultVersion = "1"; // The native immutable creation effect; later task transitions do not rewrite it.
                    break;
                case WorkAiAddNoteV1 note:
                    var record = ParseRecord(note.RecordType, note.RecordId);
                    await RequireRecordReadableAsync(scope, record, token);
                    var added = await database.RecordNotes.AsNoTracking().SingleOrDefaultAsync(row => row.CompanyId == scope.CompanyId && row.Id == attempt.TargetId, token);
                    if (added is null || added.AuthorUserId != scope.ActorUserId || added.RecordType != (int)record.Type || added.RecordId != record.RecordId
                        || added.Body != note.Body || added.CorrectsNoteId is not null || added.CreatedAtUtc != attempt.RecordedAtUtc
                        || await database.RecordNoteMentions.AnyAsync(row => row.CompanyId == scope.CompanyId && row.NoteId == added.Id, token)) return null;
                    resultVersion = "1"; // Native note creation audit uses version 1; passivation does not alter that creation.
                    break;
                case WorkAiCompleteTaskV1 complete:
                    var expected = ParseVersion(complete.ExpectedVersion);
                    var completed = await database.Tasks.AsNoTracking().SingleOrDefaultAsync(row => row.CompanyId == scope.CompanyId && row.Id == attempt.TargetId, token);
                    if (completed is null || completed.Id != complete.TaskId || completed.AssigneeUserId != scope.ActorUserId
                        || completed.Status != (int)WorkTaskStatusV1.Completed || completed.ClosedByUserId != scope.ActorUserId
                        || completed.Version != checked(expected + 1) || completed.ClosedAtUtc != attempt.RecordedAtUtc) return null;
                    if (completed.RecordType is { } completeType && completed.RecordId is { } completeId) await RequireRecordReadableAsync(scope, new((WorkRecordTypeV1)completeType, completeId), token);
                    resultVersion = completed.Version.ToString(CultureInfo.InvariantCulture);
                    break;
            }
        }
        else if (attempt.Status != 409 || string.IsNullOrWhiteSpace(attempt.RefusalCode)) return null;
        await RequireStillPermissionAsync(scope, token);
        return new(scope.CompanyId, scope.ActorUserId, command, hash, resultVersion is null ? "Refused" : "Applied", attempt.TargetId,
            resultVersion, attempt.RefusalCode, "work.collaboration-attempt:" + key, attempt.CorrelationId, attempt.RecordedAtUtc);
    }

    private static (string Permission, string Command, string Hash) AiIdentity(WorkAiCommandInputV1 input) => input switch
    {
        WorkAiCreateTaskV1 { Request: { } request } => (WorkPermissionManifestV1.TasksAssign, WorkCollaborationCommandsV1.CreateTask,
            Hash(WorkCollaborationCommandsV1.CreateTask, request.Title, request.Details, request.AssigneeUserId, request.DueAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture), request.RecordType, request.RecordId)),
        WorkAiAddNoteV1 note => (WorkPermissionManifestV1.NotesWrite, WorkCollaborationCommandsV1.AddNote,
            Hash(WorkCollaborationCommandsV1.AddNote, note.RecordType, note.RecordId, note.Body, Array.Empty<Guid>(), null)),
        WorkAiCompleteTaskV1 complete => (WorkPermissionManifestV1.TasksComplete, WorkCollaborationCommandsV1.CompleteTask,
            Hash(WorkCollaborationCommandsV1.CompleteTask, complete.TaskId, complete.ExpectedVersion)),
        _ => throw AiInvalid(),
    };
    private static WorkCollaborationException AiInvalid() => new(422, WorkCollaborationProblemCodesV1.ValidationFailed);
}
