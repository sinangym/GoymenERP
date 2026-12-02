using System.Text.Json;
using GoymenERP.Api.Ai.Answers;
using GoymenERP.Api.Ai.DocumentDrafts;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Api.PurchasingRuntime;

/// <summary>Binds the same actor's retained B3 answer to the native import's already verified immutable document.
/// No document upload, AI provider call or cross-module write occurs here.</summary>
public sealed class PurchaseInvoiceImportDraftProof(IAiAnswerReceiptPersistenceV1 receipts, ICurrentUser user,
    ICompanyContext company, IErpAuthorityRevalidationService authority, TimeProvider clock) : IPurchaseInvoiceImportDraftProofV1
{
    public async Task<PurchaseInvoiceDraftEvidence> ReadAsync(Guid companyId, string actorId,
        PurchaseInvoiceImportPreviewV1 source, PurchaseInvoiceImportDraftV1 draft,
        Func<CancellationToken, Task> freshConsumerFence, CancellationToken token = default)
    {
        Task Fence(CancellationToken ct) => RequireStillAuthorizedAsync(companyId, actorId, freshConsumerFence, ct);
        await Fence(token);
        if (source is null || source.CompanyId != companyId || source.ImportId == Guid.Empty || source.DocumentId == Guid.Empty
            || source.DocumentVersion < 1 || string.IsNullOrWhiteSpace(source.DocumentSha256)
            || !AiAnswerReceiptRulesV1.Hash(source.DocumentSha256.ToLowerInvariant()) || draft is null || draft.AnswerId == Guid.Empty
            || string.IsNullOrWhiteSpace(draft.DraftJson) || draft.DraftJson.Length > 1_048_576) throw Fail(400);
        AiDocumentDraftResponseV1 parsed;
        try { parsed = GoymenERP.Api.Endpoints.PurchaseServiceOrderJsonV1.Read<AiDocumentDraftResponseV1>(draft.DraftJson); }
        catch (JsonException) { throw Fail(400); }
        if (parsed.AnswerId != draft.AnswerId || parsed.DraftKind != AiDocumentDraftKindsV1.IncomingInvoice
            || parsed.Source is null || parsed.Source.Sha256 != source.DocumentSha256.ToLowerInvariant()) throw Fail(409);
        AiAnswerReceiptV1? retained;
        try { retained = await receipts.GetOwnAsync(companyId, draft.AnswerId, actorId, Fence, token); }
        catch (AiAnswerReceiptAuthorityLostException) { throw Fail(403); }
        await Fence(token);
        if (retained is null || !AiAnswerReceiptRulesV1.IsValid(retained) || retained.CompanyId != companyId
            || retained.AnswerId != draft.AnswerId || retained.Feature != "Document"
            || retained.RetainUntilUtc <= clock.GetUtcNow() || parsed.Source.PassivateAfterUtc <= clock.GetUtcNow()) throw Fail(409);
        string? hash;
        try { hash = AiAnswerReceiptWriterV1.DocumentDraftHash(companyId, retained.PolicyVersion, parsed); }
        catch (Exception error) when (error is ArgumentException or NullReferenceException) { throw Fail(400); }
        if (hash is null || hash != retained.AnswerSha256) throw Fail(409);
        await Fence(token);
        return new(companyId, actorId, draft.AnswerId, hash, source.DocumentId, source.DocumentVersion, parsed.Source.Sha256);
    }

    public async Task RequireStillAuthorizedAsync(Guid companyId, string actorId,
        Func<CancellationToken, Task> freshConsumerFence, CancellationToken token = default)
    {
        bool Current() => companyId != Guid.Empty && company.IsResolved && company.CompanyId == companyId
            && user.IsAuthenticated && !string.IsNullOrWhiteSpace(actorId) && user.UserId == actorId && user.CanAccessCompany(companyId);
        token.ThrowIfCancellationRequested(); if (!Current()) throw Fail(403);
        await freshConsumerFence(token);
        if (!Current()) throw Fail(403);
        var outcome = await AiOwnerReadFenceV1.RequireCompanyWideAsync(authority,
            AiDocumentDraftService.RequiredPermissions(AiDocumentDraftKindsV1.IncomingInvoice), companyId, actorId, token);
        token.ThrowIfCancellationRequested(); if (!Current()) throw Fail(403);
        if (outcome is not null) throw Fail(outcome == AiToolOutcomeV1.Denied ? 403 : 503);
        await freshConsumerFence(token);
        if (!Current()) throw Fail(403);
    }

    private static PurchasingServiceException Fail(int status) => new(status,
        status == 400 ? "validation_failed" : status == 403 ? "forbidden" : status == 409 ? "version_conflict" : "service_unavailable");
}
