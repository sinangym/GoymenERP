using GoymenERP.BuildingBlocks.Ai;

namespace GoymenERP.Api.Ai.Pilot;

// Human-approved metadata only. No candidate is preapproved by this package.
public sealed record AiExternalReadPilotToolV1(string ToolId, string Version, string DescriptionSha256,
    string FieldPolicyRevision, bool NonSensitiveDataApproved, IReadOnlyList<AiFieldTagV1> OutputFields);
public sealed record AiExternalReadPilotPolicyV1(Guid CompanyId, string ActorId, string PolicyId, int Version,
    bool Approved, IReadOnlyList<AiExternalReadPilotToolV1> Tools);

/// <summary>Future reader of the explicit human-approved pilot/user/data list. Null means closed.
/// No implementation, default approval, Settings writer, account, protocol or activation is supplied here.
/// Approval never upgrades Internal to Public or overrides local-only/knowledge/field classification rules.
/// Approval must also attest the existing provider/KVKK/security/person/budget gates; this DTO cannot grant them.</summary>
public interface IAiExternalReadPilotPolicyV1
{
    Task<AiExternalReadPilotPolicyV1?> ReadApprovedAsync(Guid companyId, string actorId, CancellationToken cancellationToken);
}

// Metadata-only audit request, NOT AiToolCalled and not proof that a tool or external release ran.
public sealed record AiExternalReadPilotAuditV1(Guid CompanyId, string ActorId, string SessionId,
    string CorrelationId, string PolicyId, int PolicyVersion, string PolicyDigest,
    string ToolId, string ToolVersion, bool ReleaseCheck);

/// <summary>Unconfigured adapter to the existing approved audit owner, never a second store.
/// Its owner must record an appropriate approved admission semantic and return true only when actually recorded.
/// No such semantic/implementation is introduced here. Real dispatch retains its own native tool-call audit.</summary>
public interface IAiExternalReadPilotAdmissionAuditV1
{
    bool IsAvailable { get; }
    Task<bool> RecordAdmissionAsync(AiExternalReadPilotAuditV1 metadata, CancellationToken cancellationToken);
    // An old adapter without in-transaction consumer fences cannot establish durable admission.
    Task<bool> RecordAdmissionAsync(AiExternalReadPilotAuditV1 metadata,
        Func<CancellationToken, Task> freshConsumerFence, CancellationToken cancellationToken) => Task.FromResult(false);
}

/// <summary>Detached exact approved metadata, never a grant or an egress activation.</summary>
public sealed record AiExternalReadPilotApprovalV1(string PolicyId, int PolicyVersion, string PolicyDigest,
    AiExternalReadPilotToolV1 Tool);

[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record AiExternalReadPilotRequestV1(string ToolId, string ToolVersion, System.Text.Json.JsonElement Arguments);
public enum AiExternalReadPilotStatusV1 { Read = 1, Disabled = 2, Unavailable = 3, Refused = 4, Invalid = 5, NotFound = 6 }
/// <summary>Only reviewed scalar fields from the deterministic owner. No model answer, titles, names or record links.</summary>
public sealed record AiExternalReadPilotResponseV1(Guid CompanyId, string ToolId, string ToolVersion,
    string PolicyId, int PolicyVersion, string PolicyDigest, string ContentJson, string SourceVersion, DateTimeOffset AsOfUtc);
public sealed record AiExternalReadPilotResultV1(AiExternalReadPilotStatusV1 Status, AiExternalReadPilotResponseV1? Response = null);
