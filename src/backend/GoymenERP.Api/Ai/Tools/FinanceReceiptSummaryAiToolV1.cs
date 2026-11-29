using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.Ai.Tools;

/// <summary>One current Finance receipt snapshot, through the same authorized owner as its native detail screen.
/// Draft is not a bank transaction; Recorded is not an allocation/bank reconciliation proof. No amounts are projected here.</summary>
public sealed class FinanceReceiptSummaryAiToolV1(IManualReceiptService? receipts, ICompanyContext? company,
    ICurrentUser? user, IErpAuthorityRevalidationService? authority, TimeProvider time) : IAiOwnerReadToolV1
{
    public const string ToolId = "finance.receipt-summary.v1";
    public const string ToolVersion = "1";
    public const string TargetKind = "finance.receipt.summary";
    public const string SourceIdField = "sourceId";
    private static readonly string[] Fields = [SourceIdField];
    private static readonly string[] Permissions = [FinancePermissionNames.DraftRead];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public AiToolDescriptorV1 Descriptor { get; } = new(ToolId, ToolVersion, "Finance", AiToolRiskClassV1.Read,
        AiDataClassV1.Internal, Permissions, Fields, null,
        new("finance.receipt-summary.v1/input@1", "finance.receipt-summary.v1/output@1",
            "finance.receipt-summary.v1/native-identity-stage-only@1", "finance.receipt-summary.v1/exact-record@1",
            "contracts/ai/tool-catalog-v1.json", "ai.panel.use+finance.manual-receipt.draft.read@1",
            "IManualReceiptService.DetailAuthorizedAsync@v1", "finance.receipt-summary.v1/no-amounts-people-or-free-text@1"),
        "Reads exactly one Finance manual receipt by sourceId through the native authorized detail read. Releases only source identity, exact version text, native Draft/Recorded/Reversed stage and actual reversing/reversed source identities. No amounts, balances, currency conversion, allocation totals, bank transaction proof, source/document number, account or party identity, person, IBAN, description or bank reference. A stage never proves payment, allocation completion or bank reconciliation; no inferred blockers, responsible people or deadlines.");

    public async Task<AiReadResultV1> ReadAsync(AiToolInputV1 input, AiServerContextV1 context, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(context);
        if (!AiReadArgumentsV1.TryParse(input.ArgumentsJson, Fields, out var args, out var invalid))
            return new(AiToolOutcomeV1.Invalid, invalidFields: [invalid]);
        if (!args.TryGuid(SourceIdField, out var id) || id is null) return new(AiToolOutcomeV1.Invalid, invalidFields: [SourceIdField]);
        if (receipts is null || company is null || user is null || authority is null) return new(AiToolOutcomeV1.Unavailable);
        if (await Fence() is { } before) return new(before);
        ReadResult<SourceDetail> result;
        try
        {
            result = await receipts.DetailAuthorizedAsync(new(context.CompanyId, context.ActorId, context.CorrelationId, context.CausationId),
                new(id.Value), token);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        { return new(await Fence() ?? AiToolOutcomeV1.Unavailable); }
        if (await Fence() is { } after) return new(after);
        if (result is null) return new(AiToolOutcomeV1.Unavailable);
        if (result.Outcome != ReadOutcome.Found) return new(result.Outcome switch
        { ReadOutcome.Denied => AiToolOutcomeV1.Denied, ReadOutcome.NotFound => AiToolOutcomeV1.NotFound, _ => AiToolOutcomeV1.Unavailable });
        if (result.Resource?.Source is not { } source || source.Id != id || source.CompanyId != context.CompanyId
            || !long.TryParse(source.Version, NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version < 1
            || source.Version != version.ToString(CultureInfo.InvariantCulture) || !Enum.IsDefined(source.Stage)
            || result.Resource.ReversalSourceId == Guid.Empty || result.Resource.ReversesSourceId == Guid.Empty
            || result.Resource.ReversalSourceId == source.Id || result.Resource.ReversesSourceId == source.Id)
            return new(AiToolOutcomeV1.Unavailable);
        // Only scalar native metadata is detached. Even a visible amount or newly added owner field cannot enter the model.
        var content = new FinanceReceiptSummaryAiContentV1(source.Id, source.Version, source.Stage.ToString(),
            result.Resource.ReversalSourceId, result.Resource.ReversesSourceId);
        var json = AiCanonicalJson.Canonicalize(JsonSerializer.Serialize(content, Json));
        if (await Fence() is { } final) return new(final);
        return new(AiToolOutcomeV1.Succeeded, json, new(ToolId, ToolVersion, TargetKind, source.Id,
            "Tahsilat kaydı süreç kanıtı", AiSourceVersionV1.Of([json]), time.GetUtcNow().ToUniversalTime(), AiDataClassV1.Internal));

        bool Current() => context.CompanyId != Guid.Empty && company is { IsResolved: true } && company.CompanyId == context.CompanyId
            && user is { IsAuthenticated: true } && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId);
        async Task<AiToolOutcomeV1?> Fence()
        {
            token.ThrowIfCancellationRequested();
            if (!Current()) return AiToolOutcomeV1.Denied;
            var refusal = await AiOwnerReadFenceV1.RequireCompanyWideAsync(authority, Permissions, context.CompanyId, token);
            token.ThrowIfCancellationRequested();
            return Current() ? refusal : AiToolOutcomeV1.Denied;
        }
    }
}

public sealed record FinanceReceiptSummaryAiContentV1(Guid SourceId, string Version, string Stage, Guid? ReversalSourceId, Guid? ReversesSourceId);
