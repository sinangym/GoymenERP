using System.Text.Json.Serialization;

namespace GoymenERP.Modules.AiKnowledge.Domain;

// AI-D33 separates effects; this increment dispatches only the existing morning-summary read.
public enum AiScheduledTaskEffectV1 { Read = 1, ProduceSummaryDraftOrNotification = 2, ChangeBusinessRecord = 3, ExternalSend = 4 }
public enum AiScheduledTaskStateV1 { Active = 1, Paused = 2, Closed = 3, StoppedForAuthority = 4 }
public enum AiScheduledTaskActionV1 { ManageOwn = 1, ReadOwn = 2, Oversee = 3, ExecuteCurrent = 4 }
public enum AiScheduledTaskAuthorityOutcomeV1 { Unavailable = 0, Allowed = 1, Denied = 2 }
public static class AiScheduledTaskPurposesV1 { public const string MorningSummary = "work.morning-summary.v1"; }

public sealed record AiScheduledTaskViewV1(Guid CompanyId, Guid TaskId, string OwnerActorId, string Purpose,
    AiScheduledTaskEffectV1 Effect, AiScheduledTaskStateV1 State, long Version, string ScheduleVersion,
    DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc);
public sealed record AiScheduledTaskPageV1(IReadOnlyList<AiScheduledTaskViewV1> Items, bool HasMore);
public sealed record AiScheduledTaskDefinitionV1(string Purpose, AiScheduledTaskEffectV1 Effect, string ScheduleVersion);
public sealed record AiScheduledTaskMetadataV1(string IdempotencyKey, string CorrelationId, string? CausationId = null);
public sealed record AiScheduledTaskRunRequestV1(long ExpectedVersion, DateTimeOffset SlotUtc, string ScheduleVersion);
// Content-free evidence: no questions, ERP facts, summary counts, money, recipient lists or model output.
public sealed record AiScheduledTaskRunReceiptV1(Guid CompanyId, Guid TaskId, string OwnerActorId, long TaskVersion,
    DateTimeOffset SlotUtc, string ScheduleVersion, string Outcome, Guid? SourceReceiptId, DateTimeOffset RecordedAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AiScheduledTaskSummaryV1? Summary = null);
public sealed record AiScheduledTaskResponseV1(int Status, string? Code, AiScheduledTaskViewV1? Task,
    AiScheduledTaskRunReceiptV1? Run, bool IsReplay, string OriginalCorrelationId);
public sealed record AiScheduledTaskAuthorityV1(AiScheduledTaskAuthorityOutcomeV1 Outcome, string? PermissionCode);
// The root Settings adapter supplies real values. Null never means unlimited or free.
public sealed record AiScheduledTaskSettingsV1(Guid CompanyId, string ScheduleVersion, DateTimeOffset SlotUtc,
    int? MaximumActiveTasks, bool? ExecutionBudgetAvailable);
public enum AiScheduledTaskMorningReadOutcomeV1 { Unavailable = 0, Available = 1, Denied = 2 }
public sealed record AiScheduledTaskMorningReadV1(Guid CompanyId, string ScheduleVersion, DateTimeOffset SlotUtc, Guid? SourceReceiptId,
    AiScheduledTaskMorningReadOutcomeV1 Outcome);

public interface IAiScheduledTaskAuthorityV1
{
    Task<AiScheduledTaskAuthorityV1> CheckAsync(Guid companyId, string actualActorId, string ownerActorId,
        AiScheduledTaskActionV1 action, CancellationToken cancellationToken = default);
}
public interface IAiScheduledTaskSettingsV1
{
    Task<AiScheduledTaskSettingsV1?> ReadAsync(Guid companyId, string ownerActorId, CancellationToken cancellationToken = default);
}
/// <summary>API-owned adapter calls the existing public Work read under the actual current user. Never impersonates an owner.</summary>
public interface IAiScheduledTaskMorningReadV1
{
    Task<AiScheduledTaskMorningReadV1?> ReadCurrentAsync(CancellationToken cancellationToken = default);
}
public sealed record AiScheduledTaskCommandV1(Guid CompanyId, Guid TaskId, string ActorId, string OwnerActorId,
    string Command, string KeyHash, string PayloadHash, AiScheduledTaskMetadataV1 Metadata, DateTimeOffset RecordedAtUtc,
    DateTimeOffset? RunSlotUtc = null, bool IsSystemExecution = false);
public static class AiScheduledTaskSystemExecutionV1
{
    public const string ActorId = "ai.scheduled-task.system";
    public const string Command = "system-run";
}
public sealed record AiScheduledTaskStoredSourceV1(AiScheduledTaskViewV1? Task, int ActiveTaskCount, bool RunSlotAlreadyRecorded);
public sealed record AiScheduledTaskMutationV1(int Status, string? Code, AiScheduledTaskViewV1? Task,
    AiScheduledTaskRunReceiptV1? Run, string EventKind, string PermissionCode);
/// <summary>One owned transaction binds task CAS, exact command/run receipts and the real Audit batch.</summary>
public interface IAiScheduledTaskPersistenceV1
{
    bool IsAvailable { get; }
    bool IsCleanEntry { get; }
    Task<AiScheduledTaskPageV1> ReadSystemActivePageAsync(Guid companyId, int take,
        Func<CancellationToken, Task> freshFence, CancellationToken cancellationToken = default) =>
        throw new AiScheduledTaskException(503, "ai_scheduled_task_unavailable");
    // Frozen cycle cutoff plus native company-scoped TaskId keyset; no company-wide task-count policy.
    Task<AiScheduledTaskPageV1> ReadSystemActivePageAsync(Guid companyId, int take, DateTimeOffset createdThroughUtc,
        Guid? afterTaskId, Func<CancellationToken, Task> freshFence, CancellationToken cancellationToken = default) =>
        throw new AiScheduledTaskException(503, "ai_scheduled_task_unavailable");
    Task<AiScheduledTaskPageV1> ReadOwnPageAsync(Guid companyId, string ownerActorId, int offset, int take,
        Func<CancellationToken, Task> freshFence, CancellationToken cancellationToken = default) =>
        throw new AiScheduledTaskException(503, "ai_scheduled_task_unavailable");
    Task<AiScheduledTaskPageV1> ReadCompanyManagementPageAsync(Guid companyId, int offset, int take,
        Func<CancellationToken, Task> freshFence, CancellationToken cancellationToken = default) =>
        throw new AiScheduledTaskException(503, "ai_scheduled_task_unavailable");
    Task<AiScheduledTaskManagementFactsV1> ReadManagementFactsAsync(Guid companyId, Guid taskId, string ownerActorId,
        Func<CancellationToken, Task> freshFence, CancellationToken cancellationToken = default) =>
        throw new AiScheduledTaskException(503, "ai_scheduled_task_unavailable");
    Task<AiScheduledTaskRunReceiptV1?> ReadLatestOwnRunAsync(Guid companyId, Guid taskId, string ownerActorId,
        Func<CancellationToken, Task> freshFence, CancellationToken cancellationToken = default) =>
        throw new AiScheduledTaskException(503, "ai_scheduled_task_unavailable");
    Task<AiScheduledTaskViewV1?> ReadAsync(Guid companyId, Guid taskId, Func<CancellationToken, Task> freshFence,
        CancellationToken cancellationToken = default);
    Task<AiScheduledTaskResponseV1> ExecuteAsync(AiScheduledTaskCommandV1 command,
        Func<AiScheduledTaskStoredSourceV1, CancellationToken, Task<AiScheduledTaskMutationV1>> decide,
        Func<CancellationToken, Task> freshFence, CancellationToken cancellationToken = default);
}
public interface IAiScheduledTaskServiceV1
{
    Task<AiScheduledTaskManagementPageV1> ReadManagementPageAsync(int offset, int take, AiScheduledTaskMetadataV1 metadata,
        CancellationToken token = default) => throw new AiScheduledTaskException(503, "ai_scheduled_task_unavailable");
    Task<AiScheduledTaskRunReceiptV1?> ReadOwnLatestSummaryAsync(Guid taskId, CancellationToken token = default) =>
        throw new AiScheduledTaskException(503, "ai_scheduled_task_unavailable");
    Task<AiScheduledTaskResponseV1> CreateAsync(Guid taskId, AiScheduledTaskDefinitionV1 definition, AiScheduledTaskMetadataV1 metadata, CancellationToken token = default);
    Task<AiScheduledTaskResponseV1> UpdateAsync(Guid taskId, long expectedVersion, AiScheduledTaskDefinitionV1 definition, bool active, AiScheduledTaskMetadataV1 metadata, CancellationToken token = default);
    Task<AiScheduledTaskResponseV1> PauseAsync(Guid taskId, long expectedVersion, AiScheduledTaskMetadataV1 metadata, CancellationToken token = default);
    Task<AiScheduledTaskResponseV1> CloseAsync(Guid taskId, long expectedVersion, AiScheduledTaskMetadataV1 metadata, CancellationToken token = default);
    Task<AiScheduledTaskPageV1> ReadOwnPageAsync(int offset, int take, CancellationToken token = default) =>
        throw new AiScheduledTaskException(503, "ai_scheduled_task_unavailable");
    Task<AiScheduledTaskViewV1?> ReadOwnAsync(Guid taskId, CancellationToken token = default);
    Task<AiScheduledTaskResponseV1> ViewForManagerAsync(Guid taskId, string ownerActorId, AiScheduledTaskMetadataV1 metadata, CancellationToken token = default);
    Task<AiScheduledTaskResponseV1> CloseForManagerAsync(Guid taskId, string ownerActorId, long expectedVersion, AiScheduledTaskMetadataV1 metadata, CancellationToken token = default);
    Task<AiScheduledTaskResponseV1> RunCurrentAsync(Guid taskId, AiScheduledTaskRunRequestV1 request, AiScheduledTaskMetadataV1 metadata, CancellationToken token = default);
}
public sealed class AiScheduledTaskException(int status, string code, Exception? inner = null) : Exception(code, inner)
{ public int Status { get; } = status; public string Code { get; } = code; }

public sealed record AiScheduledTaskSummaryCitationV1(string ToolId, string ToolVersion, string TargetKind,
    Guid TargetId, string Title, string SourceVersion, DateTimeOffset AsOfUtc);
public sealed record AiScheduledTaskSummaryV1(string Text, string SourceSha256, AiScheduledTaskSummaryCitationV1 Citation,
    string PolicyVersion)
{
    public bool IsBoundTo(AiScheduledTaskRunReceiptV1 run) => run.Outcome == "summarized"
        && run.SourceReceiptId is { } digest && digest != Guid.Empty && Citation is not null && Citation.TargetId == digest
        && Citation.TargetKind == "work.digest" && Citation.ToolId == "work.scheduled-morning-summary" && Citation.ToolVersion == "v1"
        && Citation.AsOfUtc == run.SlotUtc && Citation.SourceVersion == SourceSha256
        && SourceSha256 is { Length: 64 } && SourceSha256.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f')
        && !string.IsNullOrWhiteSpace(Text) && !string.IsNullOrWhiteSpace(PolicyVersion);
}
public sealed record AiScheduledTaskSummaryRequestV1(Guid CompanyId, Guid TaskId, string OwnerActorId, string ActualActorId,
    DateTimeOffset SlotUtc, string ScheduleVersion, AiScheduledTaskMetadataV1 Metadata);
public interface IAiScheduledTaskSummaryComposerV1
{
    Task<AiScheduledTaskSummaryV1?> ComposeAsync(AiScheduledTaskSummaryRequestV1 request,
        Func<CancellationToken, Task> freshOwnerFence, CancellationToken token = default);
    Task<bool> ValidateAsync(AiScheduledTaskSummaryRequestV1 request, AiScheduledTaskSummaryV1 summary,
        Func<CancellationToken, Task> freshOwnerFence, CancellationToken token = default);
}

// Deliberately contains no generated text, source content, counts, recipients or personal memory.
public sealed record AiScheduledTaskManagementItemV1(AiScheduledTaskViewV1 Task, DateTimeOffset? LastRunSlotUtc, string? StopReason,
    DateTimeOffset? LastRunAtUtc = null);
public sealed record AiScheduledTaskManagementPageV1(IReadOnlyList<AiScheduledTaskManagementItemV1> Items, bool HasMore);
public sealed record AiScheduledTaskManagementFactsV1(long TaskVersion, DateTimeOffset? LastRunSlotUtc, string? StopReason,
    DateTimeOffset? LastRunAtUtc = null);
