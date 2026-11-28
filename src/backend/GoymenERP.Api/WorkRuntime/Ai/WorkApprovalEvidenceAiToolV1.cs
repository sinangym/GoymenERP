using System.Text.Json;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Api.WorkRuntime.Ai;

internal sealed record WorkApprovalAiDurationV1(string RuleVersion, string Class, string State, int? Limit,
    DateTimeOffset? DueAtUtc, bool? IsOverdue, string? PolicyVersion, string? HolidayCalendar);
internal sealed record WorkApprovalAiEvidenceV1(WorkApprovalAiOwnerEvidenceV1 Owner, bool DurationAvailable,
    WorkApprovalAiDurationV1? Duration, bool NumericRuleEvidenceIncluded, bool FreeTextIncluded, bool RecommendationEnabled);

/// <summary>One exact approval's native proof codes. No human Preview DTO, command or model arithmetic.</summary>
internal sealed class WorkApprovalEvidenceAiToolV1(WorkDecisionHostV1? owner, WorkInboxReadQueryV1? inbox,
    ICompanyContext? company, ICurrentUser? user, IErpAuthorityRevalidationService? authority, TimeProvider clock) : IAiOwnerReadToolV1
{
    public const string ToolId = "work.approval-evidence.v1";
    public const string ToolVersion = "1";
    public const string TargetKind = "work.approval";
    public const string ItemIdField = "itemId";
    public const string KindField = "kind";
    public const string VersionField = "expectedVersion";
    private static readonly string[] Fields = [KindField, ItemIdField, VersionField];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public AiToolDescriptorV1 Descriptor { get; } = new(ToolId, ToolVersion, "Work", AiToolRiskClassV1.Read,
        AiDataClassV1.Confidential, [], Fields, null,
        new("work.approval-evidence.v1/input@1", "work.approval-evidence.v1/code-only-output@1",
            "work.approval-evidence.v1/no-person-amount-label-link@1", "work.approval-evidence.v1/exact-owner-version@1",
            "contracts/ai/tool-catalog-v1.json", "ai.panel.use+native-kind-decision-authority@1",
            "WorkDecisionHostV1.SnapshotAsync+WorkInboxReadQueryV1@1", "work.approval-evidence.v1/on-premises-only@1"),
        "Reads one exact native Work approval kind, itemId and expectedVersion. Only owner rule codes, reference role codes, waiting permission/time and native duration proof are released. No amount, rule threshold/actual/deviation, person, proposal text, document label/link, IBAN, recommendation, confidence or decision. Missing duration is unavailable, never estimated; code meanings not present in the source must not be inferred.");

    public async Task<AiReadResultV1> ReadAsync(AiToolInputV1 input, AiServerContextV1 context, CancellationToken token = default)
    {
        if (!TryArguments(input, out var kind, out var id, out var version)) return new(AiToolOutcomeV1.Invalid, invalidFields: ["arguments"]);
        if (owner is null || inbox is null) return new(AiToolOutcomeV1.Unavailable);
        if (!await Fresh(context, token)) return new(AiToolOutcomeV1.Denied);
        try
        {
            var first = await owner.ReadAiEvidenceAsync(kind!, id, version!, token);
            if (!await Fresh(context, token)) return new(AiToolOutcomeV1.Denied);
            var page = await inbox.ListAsync(null, kind, WorkInboxReadCallerV1.AiAssistant, token);
            if (!await Fresh(context, token)) return new(AiToolOutcomeV1.Denied);
            WorkApprovalAiDurationV1? duration = null;
            if (page.Outcome == WorkInboxReadOutcomeV1.Found && page.Resource is { } actual && actual.CompanyId == context.CompanyId)
            {
                var matched = actual.Items.SingleOrDefault(item => item.Kind == kind && item.ItemId == id);
                if (matched is not null && matched.Module == first.Module && matched.WaitingSinceUtc == first.WaitingSinceUtc
                    && matched.AwaitingPermission == first.AwaitingPermission && !string.IsNullOrWhiteSpace(matched.RuleVersion)
                    && matched.Explanation.Rules.Select(rule => rule.RuleCode).Distinct(StringComparer.Ordinal)
                        .OrderBy(code => code, StringComparer.Ordinal).SequenceEqual(first.RuleCodes))
                    duration = new(matched.RuleVersion, matched.Duration.Class, matched.Duration.State, matched.Duration.Limit,
                        matched.Duration.DueAtUtc, matched.Duration.IsOverdue, matched.Duration.PolicyVersion, matched.Duration.HolidayCalendar);
            }
            var current = await owner.ReadAiEvidenceAsync(kind!, id, version!, token);
            if (!await Fresh(context, token)) return new(AiToolOutcomeV1.Denied);
            if (current.CompanyId != context.CompanyId || JsonSerializer.Serialize(first, Json) != JsonSerializer.Serialize(current, Json))
                return new(AiToolOutcomeV1.Conflict);
            var content = new WorkApprovalAiEvidenceV1(current, duration is not null, duration, false, false, false);
            var json = AiCanonicalJson.Canonicalize(JsonSerializer.Serialize(content, Json));
            return new(AiToolOutcomeV1.Succeeded, json, new(ToolId, ToolVersion, TargetKind, id,
                WorkApprovalEvidenceAiTextV1.SourceTitle, AiSourceVersionV1.Of([json]), clock.GetUtcNow().ToUniversalTime(), AiDataClassV1.Confidential));
        }
        catch (WorkDecisionException error)
        { return new(error.Status is 401 or 403 ? AiToolOutcomeV1.Denied : error.Status == 404 ? AiToolOutcomeV1.NotFound
            : error.Status == 409 ? AiToolOutcomeV1.Conflict : AiToolOutcomeV1.Unavailable); }
        catch (Exception error) when (error is not OperationCanceledException) { return new(AiToolOutcomeV1.Unavailable); }
    }

    internal async Task<bool> RevalidateAsync(AiToolInputV1 input, AiServerContextV1 context,
        string expectedSourceVersion, CancellationToken token)
    {
        try
        {
            var current = await ReadAsync(input, context, token);
            token.ThrowIfCancellationRequested();
            return current.Outcome == AiToolOutcomeV1.Succeeded && current.Source?.SourceVersion == expectedSourceVersion;
        }
        catch (Exception error) when (error is not OperationCanceledException) { return false; }
    }
    private async Task<bool> Fresh(AiServerContextV1 context, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        bool Current() => company is { IsResolved: true } && company.CompanyId == context.CompanyId
            && user is { IsAuthenticated: true } && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId);
        if (authority is null || !Current()) return false;
        var grant = await authority.RevalidatePermissionScopeAsync(ErpPermissions.AiPanelUse, context.CompanyId, token);
        token.ThrowIfCancellationRequested();
        return Current() && grant is { IsGranted: true, IsCompanyWide: true };
    }
    private static bool TryArguments(AiToolInputV1 input, out string? kind, out Guid id, out string? version)
    {
        kind = version = null; id = Guid.Empty;
        if (!AiReadArgumentsV1.TryParse(input.ArgumentsJson, Fields, out var args, out _)
            || !args.TryText(KindField, 1, 128, out kind) || kind is null || !WorkDecisionHostV1.SupportsAiEvidenceKind(kind)
            || !args.TryGuid(ItemIdField, out var parsed) || parsed is null
            || !args.TryText(VersionField, 1, 256, out version) || !IsOwnerVersion(version)) return false;
        id = parsed.Value; return true;
    }
    internal static bool IsOwnerVersion(string? value) => value is { Length: > 0 and <= 256 }
        && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '/' or ':' or '.');
}
