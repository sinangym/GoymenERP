using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Api.Ai.Tools;

/// <summary>One native invoice's actual lifecycle proof. It does not infer a blocker, total, tolerance,
/// stock receipt, payment or accounting result from a stage name; no document content or person is released.</summary>
public sealed class PurchasingInvoiceStatusAiToolV1(IPurchaseIncomingInvoiceWorkflowV1? invoices, ICompanyContext? company,
    ICurrentUser? user, IErpAuthorityRevalidationService? authority, TimeProvider time) : IAiOwnerReadToolV1
{
    public const string ToolId = "purchasing.invoice-status.v1";
    public const string ToolVersion = "1";
    public const string TargetKind = "purchasing.invoice.status";
    public const string InvoiceIdField = "invoiceId";
    private static readonly string[] Fields = [InvoiceIdField];
    private static readonly string[] Permissions = [PurchaseIncomingInvoicePermissionNamesV1.Read, PurchasingPermissionManifestV1.OrdersPriceRead];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public AiToolDescriptorV1 Descriptor { get; } = new(ToolId, ToolVersion, "Purchasing", AiToolRiskClassV1.Read,
        AiDataClassV1.Confidential, Permissions, Fields, null,
        new("purchasing.invoice-status.v1/input@1", "purchasing.invoice-status.v1/output@1",
            "purchasing.invoice-status.v1/native-state-only-no-amounts-or-free-text@1", "purchasing.invoice-status.v1/exact-record@1",
            "contracts/ai/tool-catalog-v1.json", "ai.panel.use+purchasing.invoices.read+purchasing.orders.price.read@1",
            "IPurchaseIncomingInvoiceWorkflowV1.ReadAsync@v1", "purchasing.invoice-status.v1/confidential-on-premises-only@1"),
        "Reads exactly one incoming purchase invoice by invoiceId through its current authorized owner. Releases only the actual lifecycle status, record/source versions, source document identity, immutable policy reference, variance-approval presence and Finance admission timestamps/identity. No amounts, supplier/person names, official number, IBAN, document or email text, reasons, inferred blockers, readiness, deadlines or responsible people. A missing policy is unknown, never zero tolerance; FinanceAccepted is admission, not payment, stock receipt or bank reconciliation.");

    public async Task<AiReadResultV1> ReadAsync(AiToolInputV1 input, AiServerContextV1 context, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(context);
        if (!AiReadArgumentsV1.TryParse(input.ArgumentsJson, Fields, out var args, out var invalid))
            return new(AiToolOutcomeV1.Invalid, invalidFields: [invalid]);
        if (!args.TryGuid(InvoiceIdField, out var id) || id is null) return new(AiToolOutcomeV1.Invalid, invalidFields: [InvoiceIdField]);
        if (invoices is null || company is null || user is null || authority is null) return new(AiToolOutcomeV1.Unavailable);
        if (await Fence() is { } before) return new(before);
        PurchaseIncomingInvoiceSnapshot snapshot;
        try { snapshot = await invoices.ReadAsync(id.Value, token); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (await Fence() is { } lost) return new(lost);
            return new(error is PurchasingServiceException native ? native.Status switch
            { 401 or 403 => AiToolOutcomeV1.Denied, 404 => AiToolOutcomeV1.NotFound, 409 => AiToolOutcomeV1.Conflict, _ => AiToolOutcomeV1.Unavailable }
                : AiToolOutcomeV1.Unavailable);
        }
        // Fence before inspecting even a malformed owner response: authority loss wins over source diagnostics.
        if (await Fence() is { } after) return new(after);
        if (snapshot is null || snapshot.SchemaVersion != 1 || snapshot.Id != id || snapshot.CompanyId != context.CompanyId || snapshot.Version <= 0
            || !Enum.IsDefined(snapshot.Status) || snapshot.Source is not { } source || source.DocumentId == Guid.Empty || source.DocumentVersion <= 0
            || source.InvoiceDate == default || snapshot.RecordedAtUtc == default || snapshot.RecordedAtUtc.Offset != TimeSpan.Zero
            || snapshot.Policy is { } policy && (policy.Id == Guid.Empty || policy.Version <= 0)
            || snapshot.Status == PurchaseIncomingInvoiceStatus.Recorded && (snapshot.Policy is not null || snapshot.VarianceDecision is not null)
            || snapshot.VarianceDecision is { } decision && (decision.ApprovedAtUtc == default || decision.ApprovedAtUtc.Offset != TimeSpan.Zero)
            || snapshot.AdmissionId == Guid.Empty || snapshot.FinalizedVersion is <= 0 || snapshot.FinalizedVersion > snapshot.Version
            || snapshot.FinalizedAtUtc is { } finalized && (finalized == default || finalized.Offset != TimeSpan.Zero)
            || snapshot.FinanceAcceptedAtUtc is { } accepted && (accepted == default || accepted.Offset != TimeSpan.Zero)
            || (snapshot.Status is PurchaseIncomingInvoiceStatus.Recorded or PurchaseIncomingInvoiceStatus.Matched or PurchaseIncomingInvoiceStatus.Closed
                or PurchaseIncomingInvoiceStatus.AwaitingCorrection
                ? snapshot.AdmissionId is not null || snapshot.FinalizedVersion is not null || snapshot.FinalizedAtUtc is not null || snapshot.FinanceAcceptedAtUtc is not null
                : snapshot.AdmissionId is null || snapshot.FinalizedVersion is null || snapshot.FinalizedAtUtc is null)
            || (snapshot.Status == PurchaseIncomingInvoiceStatus.FinanceAccepted ? snapshot.FinanceAcceptedAtUtc is null : snapshot.FinanceAcceptedAtUtc is not null))
            return new(AiToolOutcomeV1.Unavailable);
        var content = new PurchasingInvoiceStatusAiContentV1(snapshot.Id, Text(snapshot.Version), snapshot.Status.ToString(),
            source.DocumentId, Text(source.DocumentVersion), source.InvoiceDate, snapshot.Policy?.Id,
            snapshot.Policy is { } reference ? Text(reference.Version) : null, snapshot.VarianceDecision is not null,
            snapshot.AdmissionId, snapshot.FinalizedVersion is { } version ? Text(version) : null,
            snapshot.FinalizedAtUtc, snapshot.FinanceAcceptedAtUtc);
        var json = AiCanonicalJson.Canonicalize(JsonSerializer.Serialize(content, Json));
        if (await Fence() is { } final) return new(final);
        return new(AiToolOutcomeV1.Succeeded, json, new(ToolId, ToolVersion, TargetKind, snapshot.Id,
            "Alış faturası kayıtlı süreç kanıtı", AiSourceVersionV1.Of([json]), time.GetUtcNow().ToUniversalTime(), AiDataClassV1.Confidential));

        bool Current() => context.CompanyId != Guid.Empty && company is { IsResolved: true } && company.CompanyId == context.CompanyId
            && user is { IsAuthenticated: true } && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId);
        async Task<AiToolOutcomeV1?> Fence()
        {
            token.ThrowIfCancellationRequested();
            if (!Current()) return AiToolOutcomeV1.Denied;
            var refusal = await AiOwnerReadFenceV1.RequireCompanyWideAsync(authority, Permissions, context.CompanyId, context.ActorId, token);
            token.ThrowIfCancellationRequested();
            return Current() ? refusal : AiToolOutcomeV1.Denied;
        }
    }
    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
}

public sealed record PurchasingInvoiceStatusAiContentV1(Guid InvoiceId, string Version, string Status, Guid SourceDocumentId,
    string SourceDocumentVersion, DateOnly SourceInvoiceDate, Guid? VariancePolicyId, string? VariancePolicyVersion,
    bool VarianceApproved, Guid? FinanceAdmissionId, string? FinalizedVersion, DateTimeOffset? FinalizedAtUtc, DateTimeOffset? FinanceAcceptedAtUtc);
