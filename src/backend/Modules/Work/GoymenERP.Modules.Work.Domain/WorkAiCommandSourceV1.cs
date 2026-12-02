namespace GoymenERP.Modules.Work.Domain;

/// <summary>C2's three bounded native effects. No approval, rejection, payment or policy command is represented.</summary>
public abstract record WorkAiCommandInputV1;
public sealed record WorkAiCreateTaskV1(CreateWorkTaskRequestV1 Request) : WorkAiCommandInputV1;
public sealed record WorkAiAddNoteV1(string RecordType, Guid RecordId, string Body) : WorkAiCommandInputV1;
public sealed record WorkAiCompleteTaskV1(Guid TaskId, string ExpectedVersion) : WorkAiCommandInputV1;
public sealed record WorkAiCommandTargetV1(Guid CompanyId, Guid ActorUserId, string TargetKind, Guid TargetId, string TargetVersion);
/// <summary>Evidence of the original persisted attempt, not the current mutable task version.</summary>
public sealed record WorkAiCommandReceiptV1(Guid CompanyId, Guid ActorUserId, string Command, string RequestHash,
    string Outcome, Guid TargetId, string? ResultVersion, string? RefusalCode, string EvidenceReference,
    string OriginalCorrelationId, DateTimeOffset RecordedAtUtc);
public interface IWorkAiCommandSourceV1
{
    Task<WorkAiCommandTargetV1> ReadCommandTargetAsync(WorkAiCommandInputV1 input, CancellationToken token = default);
    Task<WorkAiCommandReceiptV1> ExecuteCommandAsync(WorkAiCommandInputV1 input, WorkCommandMetadataV1 metadata, CancellationToken token = default);
    /// <summary>Absent/incomplete evidence is unknown. This read never invokes a command or issues a no-effect conclusion.</summary>
    Task<WorkAiCommandReceiptV1?> FindCommandResultAsync(WorkAiCommandInputV1 input, WorkCommandMetadataV1 metadata, CancellationToken token = default);
}
