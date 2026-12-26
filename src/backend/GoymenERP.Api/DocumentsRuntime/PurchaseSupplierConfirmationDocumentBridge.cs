using System.Security.Cryptography;
using System.Text.Json;
using GoymenERP.Api.Ai.Answers;
using GoymenERP.Api.Ai.DocumentDrafts;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.Documents.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.DocumentsRuntime;

/// <summary>Existing retained B3 bytes enter the existing vault only on a human action. Upload does not confirm the order.</summary>
public sealed class PurchaseSupplierConfirmationDocumentBridge(IDocumentService documents, IDocumentObjectStoreV1 objects,
    IAiAnswerReceiptPersistenceV1 receipts, ICurrentUser user, ICompanyContext company, IErpAuthorityRevalidationService authority,
    TimeProvider clock,
    IPurchasingRecordGateV1? records = null) : IPurchaseSupplierConfirmationProofV1
{
    private static readonly IReadOnlySet<string> Types = new HashSet<string>(["application/pdf", "image/png", "image/jpeg"], StringComparer.Ordinal);

    public async Task<PurchaseSupplierConfirmationProofV1?> ReadAsync(Guid companyId, string actorId, Guid orderId,
        PurchaseSupplierConfirmationDocumentV1 document, PurchaseSupplierConfirmationDraftV1? draft,
        Func<CancellationToken, Task> fence, CancellationToken token)
    {
        await Boundary(companyId, actorId, draft is not null, false, token); await fence(token);
        (AiDocumentDraftResponseV1 Draft, string Hash)? receipt = draft is null ? null : await ReadDraft(companyId, actorId, draft, fence, token);
        var history = await documents.ListVersionsAsync(document.DocumentId, 1, null, token);
        // Version history may be shown through a different readable link. Only the
        // requested owner's native list proves that this exact document is linked here.
        var linked = await documents.ListAsync(DocumentOwnerLinkKindsV1.PurchasingPurchaseOrder, orderId, token);
        await fence(token); await Boundary(companyId, actorId, draft is not null, false, token);
        if (history.DocumentId != document.DocumentId || history.Versions is not { Count: 1 }) return null;
        var owned = linked.Items?.Where(x => x.Id == document.DocumentId).ToArray();
        if (owned is not { Length: 1 }) return null;
        var shown = owned[0];
        var view = history.Versions[0];
        if (shown.CompanyId != companyId || shown.OwnerKind != DocumentOwnerLinkKindsV1.PurchasingPurchaseOrder || shown.OwnerId != orderId
            || shown.VersionNo != document.VersionNo || shown.Sha256 != document.Sha256 || shown.ContentType != view.ContentType
            || shown.ScanState != "Clean" || !shown.Downloadable || view.CompanyId != companyId || view.Id != document.DocumentId || view.VersionNo != document.VersionNo || view.Sha256 != document.Sha256
            || !Types.Contains(view.ContentType) || view.ScanState != "Clean" || !view.Downloadable || receipt is { } retained && retained.Draft.Source.Sha256 != view.Sha256) return null;
        return new(companyId, orderId, view.Id, view.VersionNo, view.Sha256, draft?.AnswerId, receipt?.Hash);
    }
    public async Task<DocumentUploadResponse> AdmitAsync(Guid orderId,
        PurchaseSupplierConfirmationDraftV1 draft, DocumentCommandMetadata metadata, CancellationToken token)
    {
        if (!company.IsResolved || string.IsNullOrWhiteSpace(user.UserId)) throw Fail(403);
        var companyId = company.CompanyId; var actor = user.UserId!;
        Task Fence(CancellationToken ct) => Boundary(companyId, actor, true, true, ct);
        await Fence(token);
        // ROL-D60: the order first; whoever does not see it learns nothing from the draft either.
        await records.RequireVisibleAsync(PurchasingRecordKindV1.Order, companyId, actor, orderId, token);
        var source = await ReadDraft(companyId, actor, draft, Fence, token);
        // No caller bytes or file names are accepted. This is the same content-addressed object written by B3.
        byte[]? bytes;
        try { bytes = await objects.ReadAsync(DocumentObjectKeys.For(companyId, source.Draft.Source.Sha256), token); }
        catch (DocumentObjectStoreUnavailableException) { throw Fail(503); }
        await Fence(token);
        if (bytes is null || bytes.Length != source.Draft.Source.ByteLength
            || Convert.ToHexStringLower(SHA256.HashData(bytes)) != source.Draft.Source.Sha256) throw Fail(503);
        var extension = source.Draft.Source.MediaType switch { "application/pdf" => "pdf", "image/png" => "png", "image/jpeg" => "jpg", _ => throw Fail(422) };
        var answer = await documents.UploadAsync(new(DocumentOwnerLinkKindsV1.PurchasingPurchaseOrder, orderId,
            "supplier-confirmation." + extension, source.Draft.Source.MediaType, bytes), metadata, token);
        await Fence(token); return answer;
    }
    private async Task<(AiDocumentDraftResponseV1 Draft, string Hash)> ReadDraft(Guid companyId, string actorId,
        PurchaseSupplierConfirmationDraftV1 draft, Func<CancellationToken, Task> fence, CancellationToken token)
    {
        if (draft is null || draft.AnswerId == Guid.Empty || string.IsNullOrWhiteSpace(draft.DraftJson) || draft.DraftJson.Length > 1_048_576) throw Fail(400);
        AiDocumentDraftResponseV1 parsed;
        try { parsed = GoymenERP.Api.Endpoints.PurchaseServiceOrderJsonV1.Read<AiDocumentDraftResponseV1>(draft.DraftJson); }
        catch (JsonException) { throw Fail(400); }
        if (parsed.AnswerId != draft.AnswerId || parsed.DraftKind != AiDocumentDraftKindsV1.SupplierConfirmation
            || parsed.Source is null || !Types.Contains(parsed.Source.MediaType)) throw Fail(422);
        var retained = await receipts.GetOwnAsync(companyId, draft.AnswerId, actorId, fence, token);
        await fence(token);
        if (retained is null || !AiAnswerReceiptRulesV1.IsValid(retained) || retained.CompanyId != companyId || retained.AnswerId != draft.AnswerId
            || retained.Feature != "Document" || retained.RetainUntilUtc <= clock.GetUtcNow()) throw Fail(409);
        string? hash;
        try { hash = AiAnswerReceiptWriterV1.DocumentDraftHash(companyId, retained.PolicyVersion, parsed); }
        catch (Exception error) when (error is ArgumentException or NullReferenceException) { throw Fail(400); }
        if (hash is null || hash != retained.AnswerSha256 || parsed.Source.PassivateAfterUtc <= clock.GetUtcNow()) throw Fail(409);
        return (parsed, hash);
    }
    private async Task Boundary(Guid id, string actor, bool ai, bool upload, CancellationToken token)
    {
        bool Current() => user.IsAuthenticated && user.UserId == actor && company.IsResolved && company.CompanyId == id && user.CanAccessCompany(id);
        token.ThrowIfCancellationRequested(); if (!Current()) throw Fail(403);
        var permissions = new List<string> { PurchaseSupplierConfirmationV1.Permission, ErpPermissions.DocumentsFilesRead, ErpPermissions.PurchasingOrdersRead };
        if (ai) permissions.AddRange(AiDocumentDraftService.RequiredPermissions(AiDocumentDraftKindsV1.SupplierConfirmation));
        if (upload) permissions.Add(ErpPermissions.DocumentsFilesUpload);
        var outcome = await AiOwnerReadFenceV1.RequireCompanyWideAsync(authority, permissions.Distinct(StringComparer.Ordinal), id, actor, token);
        token.ThrowIfCancellationRequested(); if (!Current()) throw Fail(403);
        if (outcome is not null) throw Fail(outcome == AiToolOutcomeV1.Denied ? 403 : 503);
    }
    private static PurchasingServiceException Fail(int status) => new(status, status == 400 ? "validation_failed"
        : status == 403 ? "forbidden" : status == 409 ? "version_conflict" : status == 422 ? "supplier_confirmation_source_unsupported" : "service_unavailable");
}
