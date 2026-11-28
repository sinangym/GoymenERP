using System.Text.Json;
using System.Text.Json.Serialization;

namespace GoymenERP.Api.Ai;

/// <summary>
/// <c>POST /api/v1/ai/ask</c> body. Everything here is untrusted input: there is no company id, actor or authority
/// field, and a tool hint is re-checked exactly like model output (ERP-000J §8). Null/absent mode is ERP;
/// general-chat accepts only the question and never carries a tool hint or prior ERP context.
/// </summary>
public sealed record AiAskRequestV1(string? Question, string? ToolId, string? ToolVersion, JsonElement? Arguments,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Mode = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AiOpenRecordContextV1? OpenRecordContext = null);

/// <summary>A record reference, never client-supplied record content or authority. The optional version is
/// the exact owner tool source digest, not a mutable party/instruction row version.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiOpenRecordContextV1(string? TargetKind, Guid TargetId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ExpectedSourceVersion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AiWorkApprovalContextV1? WorkApproval = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiWorkApprovalContextV1(string Kind, string ExpectedOwnerVersion);

public static class AiAskModesV1
{
    public const string Erp = "erp";
    public const string GeneralChat = "general-chat";
}

public static class AiAskOutcomesV1
{
    public const string Answered = "answered";

    /// <summary>
    /// WP-A1: no source supports an answer (no tool result, or the composed text was not backed by the sources). The released
    /// tool results are still listed; no text is given. The panel shows its own "cannot answer" message.
    /// </summary>
    public const string CannotAnswer = "cannot_answer";
}

public static class AiToolResultOutcomesV1
{
    public const string Succeeded = "succeeded";
    public const string NotFound = "not_found";
}

public static class AiAvailabilityValuesV1
{
    public const string Disabled = "disabled";
    public const string Unavailable = "unavailable";
    public const string Ready = "ready";
}

/// <summary>
/// The answer of a READ-only ask: what each owner tool released and where it came from, and (WP-A1) the natural language
/// answer the gateway composed from those results. In ERP mode every number in <see cref="Answer"/> appears in a cited
/// source; the runtime adds no totals or derived values (data class §5a). General chat has no tool results or citations and
/// explicitly marks its answer ungrounded. <see cref="Answer"/> is null when the outcome is
/// <see cref="AiAskOutcomesV1.CannotAnswer"/>.
/// </summary>
public sealed record AiAskResponseV1(string Outcome, IReadOnlyList<AiToolResultV1> ToolResults, AiAnswerV1? Answer,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Mode = null);

/// <summary>WP-A1: the composed text, its cited sources and the model/policy identity that produced it.</summary>
public sealed record AiAnswerV1(string Text, IReadOnlyList<AiAnswerCitationV1> Citations, string ModelDeployment, string PolicyVersion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Grounded = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? AnswerId = null);

public sealed record AiAnswerCitationV1(
    string ToolId,
    string ToolVersion,
    string TargetKind,
    Guid TargetId,
    string Title,
    string SourceVersion,
    DateTimeOffset AsOfUtc);

public sealed record AiToolResultV1(
    string ToolId,
    string ToolVersion,
    string Outcome,
    string? ContentJson,
    AiToolSourceV1? Source);

public sealed record AiToolSourceV1(
    string TargetKind,
    Guid TargetId,
    string Title,
    string SourceVersion,
    DateTimeOffset AsOfUtc,
    string DataClass);

/// <summary><c>GET /api/v1/ai/capabilities</c>: whether the panel may ask in the current company context.</summary>
public sealed record AiCapabilitiesV1(string Availability, bool PanelAvailable, IReadOnlyList<AiToolCapabilityV1> Tools);

public sealed record AiToolCapabilityV1(string ToolId, string Version, string OwnerModule, string DataClass);

public enum AiAskStatusV1
{
    Answered = 1,
    Disabled = 2,
    Unavailable = 3,
    Invalid = 4,
    Refused = 5,
    ToolUnavailable = 6,

    /// <summary>WP-A1: the panel feature switch is off in the company's AI gateway policy (or none is recorded).</summary>
    FeatureDisabled = 7,

    /// <summary>WP-A1: the month's usage ceiling is reached or no budget is recorded.</summary>
    BudgetExhausted = 8,
}

public sealed record AiAskResultV1(AiAskStatusV1 Status, AiAskResponseV1? Response, IReadOnlyList<string> InvalidFields)
{
    public static AiAskResultV1 Of(AiAskStatusV1 status) => new(status, null, []);

    public static AiAskResultV1 InvalidInput(params string[] fields) => new(AiAskStatusV1.Invalid, null, fields);

    public static AiAskResultV1 Answered(AiAskResponseV1 response) => new(AiAskStatusV1.Answered, response, []);
}

/// <summary>Stable field codes for an invalid ask; never echo the rejected value.</summary>
public static class AiInvalidFieldsV1
{
    public const string OpenRecordContext = "openRecordContext";
    public const string Mode = "mode";
    public const string Question = "question";
    public const string Tool = "tool";
    public const string Arguments = "arguments";
}
