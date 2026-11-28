using System.Text.Json;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Ai;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.Ai.Tools;

/// <summary>One exact Sales detail and same-version native status evidence, with only closed vocabulary and recorded line quantities.
/// No list scan, prices, actor names, free text, totals or derived quantities are released.</summary>
public sealed class SalesDraftSummaryAiToolV1(ISalesDraftService? sales, ICompanyContext? company,
    ICurrentUser? user, IErpAuthorityRevalidationService? authority, TimeProvider time) : IAiOwnerReadToolV1
{
    public const string ToolId = "sales.draft-summary.v1";
    public const string ToolVersion = "1";
    public const string TargetKind = "sales.order.draft-summary";
    public const string DraftIdField = "draftId";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Permissions = [SalesPermissionManifestV1.DraftsRead];
    private static readonly string[] OwnerAxisStates = ["NoSource", "Unreadable", "Partial", "Completed"];
    private static readonly string[] RealizationStates = ["NoSource", "Unreadable", "PolicyUnavailable", "NotStarted", "Partial",
        "Completed", "OutsideTolerance", "ClosedWithRemainder", "AwaitingApproval", "PendingReapproval"];

    public AiToolDescriptorV1 Descriptor { get; } = new(ToolId, ToolVersion, "Sales", AiToolRiskClassV1.Read,
        AiDataClassV1.Internal, Permissions, [DraftIdField], null,
        new("sales.draft-summary.v1/input@1", "sales.draft-summary.v1/output-native-status-evidence@1",
            "sales.draft-summary.v1/no-price-no-people-no-free-text@1", "sales.draft-summary.v1/one-draft@1",
            "contracts/ai/tool-catalog-v1.json", "ai.panel.use+sales.drafts.read@1",
            "ISalesDraftService.GetDraftDetailAsync+GetDraftStatusAsync@v1", "sales.draft-summary.v1/recorded-quantities-native-status-evidence@1"),
        "Reads one sales draft and its same-version native status by draftId. Returns identity, version, revision, recorded lifecycle and approval states, line identities, units and quantity text, and the owner's closed status axes, invoicing gate and readyToClose flag. Missing owner evidence remains NoSource/Unreadable/PolicyUnavailable. Does not infer a blocker, calculate totals, read credit-risk amounts or disclose prices, notes, rejection text or people.");

    public async Task<AiReadResultV1> ReadAsync(AiToolInputV1 input, AiServerContextV1 context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!AiReadArgumentsV1.TryParse(input.ArgumentsJson, [DraftIdField], out var args, out var invalid))
            return new(AiToolOutcomeV1.Invalid, invalidFields: [invalid]);
        if (!args.TryGuid(DraftIdField, out var id) || id is null)
            return new(AiToolOutcomeV1.Invalid, invalidFields: [DraftIdField]);
        if (sales is null || company is null || user is null || authority is null) return new(AiToolOutcomeV1.Unavailable);
        if (await Fence() is { } refusal) return new(refusal);
        SalesOrderDraftDetailView detail;
        try { detail = await sales.GetDraftDetailAsync(id.Value, cancellationToken); }
        catch (SalesDraftServiceException error)
        {
            if (await Fence() is { } lost) return new(lost);
            return NativeFailure(error);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (await Fence() is { } lost) return new(lost);
            return new(AiToolOutcomeV1.Unavailable);
        }
        cancellationToken.ThrowIfCancellationRequested();
        var lines = detail?.Lines?.ToArray();
        if (await Fence() is { } late) return new(late);
        if (detail?.Draft is not { } draft || draft.Id != id || draft.CompanyId != context.CompanyId
            || string.IsNullOrWhiteSpace(draft.Version) || string.IsNullOrWhiteSpace(draft.Revision)
            || !SalesOrderStatusAiTool.LifecycleStates.Contains(draft.State)
            || !SalesOrderStatusAiTool.ApprovalStates.Contains(draft.ApprovalState)
            || lines is null || lines.Length != draft.LineCount
            || lines.Any(line => line is null || line.LineId == Guid.Empty || line.LineNo < 1
                || line.ProductId == Guid.Empty || line.OrderUnitId == Guid.Empty
                || !AiExactDecimalV1.TryParse(line.Quantity, out var quantity) || quantity <= 0)
            || lines.Select(line => line.LineId).Distinct().Count() != lines.Length
            || lines.Select(line => line.LineNo).Distinct().Count() != lines.Length)
            return new(AiToolOutcomeV1.Unavailable);
        SalesOrderDraftStatusResponse status;
        try { status = await sales.GetDraftStatusAsync(id.Value, cancellationToken); }
        catch (SalesDraftServiceException error)
        {
            if (await Fence() is { } lost) return new(lost);
            return NativeFailure(error);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (await Fence() is { } lost) return new(lost);
            return new(AiToolOutcomeV1.Unavailable);
        }
        if (await Fence() is { } afterStatus) return new(afterStatus);
        if (status is null || status.DraftVersion != draft.Version || status.Revision != draft.Revision
            || status.Lifecycle is null || status.Lifecycle.State is not ("Draft" or "Active" or "Cancelled" or "Closed")
            || status.InternalApproval is null || status.InternalApproval.State != draft.ApprovalState
            || status.CustomerAcceptance is null || status.CustomerAcceptance.State is not ("NotRequired" or "Pending" or "Accepted" or "Rejected")
            || status.Source is null || !OwnerAxisStates.Contains(status.Source.State)
            || status.Realization is null || !RealizationStates.Contains(status.Realization.State)
            || status.Invoicing is null || !OwnerAxisStates.Contains(status.Invoicing.State)
            || status.Invoicing.Gate is not (SalesDraftInvoicingGatesV1.NotApproved or SalesDraftInvoicingGatesV1.Open
                or SalesDraftInvoicingGatesV1.AwaitingReapproval or SalesDraftInvoicingGatesV1.AwaitingCustomerAcceptance)
            || status.FinancialClosure is null || !OwnerAxisStates.Contains(status.FinancialClosure.State)) return new(AiToolOutcomeV1.Unavailable);
        var evidence = new SalesDraftStatusAiEvidenceV1(status.Lifecycle.State, status.InternalApproval.State,
            status.CustomerAcceptance.State, status.Source.State, status.Realization.State, status.Invoicing.State,
            status.Invoicing.Gate, status.FinancialClosure.State, status.ReadyToClose);
        var content = new SalesDraftSummaryAiContentV1(draft.Id, draft.Version, draft.Revision, draft.State, draft.ApprovalState,
            lines.Select(line => new SalesDraftSummaryAiLineV1(line.LineId, line.LineNo, line.ProductId,
                line.OrderUnitId, line.Quantity)).ToArray(), evidence);
        var json = AiCanonicalJson.Canonicalize(JsonSerializer.Serialize(content, Json));
        if (await Fence() is { } final) return new(final);
        return new(AiToolOutcomeV1.Succeeded, json, new(ToolId, ToolVersion, TargetKind, draft.Id, AiToolTextV1.SalesDraftSummary,
            AiSourceVersionV1.Of([json]), time.GetUtcNow().ToUniversalTime(), AiDataClassV1.Internal));

        bool Current() => context.CompanyId != Guid.Empty && company is { IsResolved: true } && company.CompanyId == context.CompanyId
            && user is { IsAuthenticated: true } && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId);
        async Task<AiToolOutcomeV1?> Fence()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Current()) return AiToolOutcomeV1.Denied;
            var denied = authority is null ? AiToolOutcomeV1.Unavailable
                : await AiOwnerReadFenceV1.RequireCompanyWideAsync(authority, Permissions, context.CompanyId, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return !Current() ? AiToolOutcomeV1.Denied : denied;
        }
    }

    private static AiReadResultV1 NativeFailure(SalesDraftServiceException error) => new(error.Status switch
    {
        401 or 403 => AiToolOutcomeV1.Denied, 404 => AiToolOutcomeV1.NotFound,
        409 => AiToolOutcomeV1.Conflict, _ => AiToolOutcomeV1.Unavailable
    });
}

public sealed record SalesDraftSummaryAiContentV1(Guid DraftId, string Version, string Revision, string State,
    string ApprovalState, IReadOnlyList<SalesDraftSummaryAiLineV1> Lines, SalesDraftStatusAiEvidenceV1 StatusEvidence);
public sealed record SalesDraftSummaryAiLineV1(Guid LineId, int LineNo, Guid ProductId, Guid OrderUnitId, string Quantity);
/// <summary>Actual native status vocabulary only. No derived cause, money, tolerance, return figures, people or free text.</summary>
public sealed record SalesDraftStatusAiEvidenceV1(string Lifecycle, string InternalApproval, string CustomerAcceptance,
    string Source, string Realization, string Invoicing, string InvoicingGate, string FinancialClosure, bool ReadyToClose);
