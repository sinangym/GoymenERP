using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Ai.Gateway;
using GoymenERP.Api.Ai.DocumentDrafts;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.Modules.AiKnowledge.Domain;

namespace GoymenERP.Api.Ai.Answers;

public interface IAiAnswerReceiptWriterV1
{
    Task<Guid?> RecordAsync(Guid companyId, string actorId, string correlationId, AiGatewayAnswerV1 answer,
        Func<CancellationToken, Task> freshConsumerFence, CancellationToken cancellationToken = default);
    Task<Guid?> RecordGeneralChatAsync(Guid companyId, string actorId, string correlationId, AiGatewayAnswerV1 answer,
        Func<CancellationToken, Task> freshConsumerFence, CancellationToken cancellationToken = default) => Task.FromResult<Guid?>(null);
    Task<Guid?> RecordDocumentDraftAsync(Guid companyId, string actorId, string correlationId, AiDocumentDraftResponseV1 draft,
        string policyVersion, Func<CancellationToken, Task> freshConsumerFence, CancellationToken cancellationToken = default) => Task.FromResult<Guid?>(null);

}

/// <summary>Final visible Panel and typed Document answers share the same content-free evidence owner.</summary>
public sealed class AiAnswerReceiptWriterV1(IAiAnswerReceiptPersistenceV1? persistence, TimeProvider clock) : IAiAnswerReceiptWriterV1
{
    public Task<Guid?> RecordAsync(Guid companyId, string actorId, string correlationId, AiGatewayAnswerV1 answer,
        Func<CancellationToken, Task> freshConsumerFence, CancellationToken cancellationToken = default) =>
        RecordCoreAsync(companyId, actorId, correlationId, answer, false, freshConsumerFence, cancellationToken);

    public Task<Guid?> RecordGeneralChatAsync(Guid companyId, string actorId, string correlationId, AiGatewayAnswerV1 answer,
        Func<CancellationToken, Task> freshConsumerFence, CancellationToken cancellationToken = default) =>
        RecordCoreAsync(companyId, actorId, correlationId, answer, true, freshConsumerFence, cancellationToken);

    public async Task<Guid?> RecordDocumentDraftAsync(Guid companyId, string actorId, string correlationId,
        AiDocumentDraftResponseV1 draft, string policyVersion, Func<CancellationToken, Task> freshConsumerFence,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (persistence is null || freshConsumerFence is null || companyId == Guid.Empty || !AiAnswerReceiptRulesV1.Token(actorId)
            || !AiAnswerReceiptRulesV1.Token(correlationId) || !AiAnswerReceiptRulesV1.Token(policyVersion)
            || draft is null || draft.AnswerId is not null || !ValidDocumentDraft(draft)) return null;
        var visible = FreezeDocumentDraft(draft);
        var now = clock.GetUtcNow();
        if (now == default || now.Offset != TimeSpan.Zero || now > DateTimeOffset.MaxValue.AddDays(-AiAnswerReceiptRulesV1.RetentionDays)) return null;
        var citationsHash = Hash("[]"); // B3 has typed source provenance, not fabricated ERP citations.
        var answerHash = Hash(JsonSerializer.Serialize(new { producer = "document-draft.v1", companyId, policyVersion, draft = visible }, Json));
        var receipt = new AiAnswerReceiptV1(companyId, Guid.NewGuid(), answerHash, citationsHash, AiFeatureV1.Document.ToString(), null,
            policyVersion, now, now.AddDays(AiAnswerReceiptRulesV1.RetentionDays));
        var identity = new AiAnswerReceiptIdentityV1(companyId, receipt.AnswerId, actorId, correlationId);
        await freshConsumerFence(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var stored = await persistence.TryAddAsync(receipt, identity, freshConsumerFence, cancellationToken);
        await freshConsumerFence(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return stored ? receipt.AnswerId : null;
    }

    // One detached final visible snapshot is shared by the service and receipt fingerprint. No raw document is persisted here.
    internal static AiDocumentDraftResponseV1 FreezeDocumentDraft(AiDocumentDraftResponseV1 draft) => draft with
    {
        AnswerId = null,
        Lines = Array.AsReadOnly(draft.Lines.ToArray()),
        QuarantineFindings = Array.AsReadOnly(draft.QuarantineFindings.ToArray()),
    };

    // Shared by native owner handoff: caller-provided structured data is evidence only when
    // its exact frozen fingerprint equals the retained own answer receipt.
    internal static string? DocumentDraftHash(Guid companyId, string policyVersion, AiDocumentDraftResponseV1 draft)
    {
        if (companyId == Guid.Empty || !AiAnswerReceiptRulesV1.Token(policyVersion) || draft is null || !ValidDocumentDraft(draft)) return null;
        return Hash(JsonSerializer.Serialize(new { producer = "document-draft.v1", companyId, policyVersion, draft = FreezeDocumentDraft(draft) }, Json));
    }

    private static bool ValidDocumentDraft(AiDocumentDraftResponseV1 draft) => !draft.CreatesRecord
        && AiDocumentDraftKindsV1.All.Contains(draft.DraftKind, StringComparer.Ordinal) && Tier(draft.ReadingTier)
        && draft.Source is { ByteLength: > 0 } source && AiAnswerReceiptRulesV1.Hash(source.Sha256)
        && !string.IsNullOrWhiteSpace(source.MediaType) && source.StoredAtUtc != default && source.StoredAtUtc.Offset == TimeSpan.Zero
        && source.PassivateAfterUtc.Offset == TimeSpan.Zero && source.PassivateAfterUtc > source.StoredAtUtc
        && source.RetentionDecision == AiDraftRetentionV1.Decision
        && draft.QuarantineFindings is not null && draft.QuarantineFindings.All(x => !string.IsNullOrWhiteSpace(x))
        && Field(draft.DocumentNumber, AiDraftFieldCodesV1.DocumentNumber) && Field(draft.DocumentDate, AiDraftFieldCodesV1.DocumentDate)
        && Field(draft.Currency, AiDraftFieldCodesV1.Currency) && Field(draft.PayableAmount, AiDraftFieldCodesV1.PayableAmount)
        && draft.Counterparty is { } party && party.MatchedPartyId != Guid.Empty
        && Field(party.TaxId, AiDraftFieldCodesV1.CounterpartyTaxId) && Field(party.Name, AiDraftFieldCodesV1.CounterpartyName)
        && draft.OpenIn == AiDocumentDraftService.OpenIn(draft.DraftKind)
        && draft.Lines is not null && draft.Lines.Select((line, index) => line is not null && line.LineNumber == index + 1
            && line.MatchedProductId != Guid.Empty && Field(line.ProductCode, AiDraftFieldCodesV1.ProductCode)
            && Field(line.Description, AiDraftFieldCodesV1.Description) && Field(line.Quantity, AiDraftFieldCodesV1.Quantity)
            && Field(line.Unit, AiDraftFieldCodesV1.Unit) && Field(line.UnitPrice, AiDraftFieldCodesV1.UnitPrice)
            && Field(line.LineAmount, AiDraftFieldCodesV1.LineAmount) && Field(line.Section, AiDraftFieldCodesV1.Section)
            && Field(line.WallThickness, AiDraftFieldCodesV1.WallThickness) && Field(line.Length, AiDraftFieldCodesV1.Length)).All(x => x);
    private static bool Field(AiDraftFieldV1? field, string code) => field is not null && field.Code == code
        && field.Status is AiDraftFieldStatusesV1.Verified or AiDraftFieldStatusesV1.Unverified or AiDraftFieldStatusesV1.Invalid
        && Tier(field.Source);
    private static bool Tier(string? tier) => tier is AiDocumentReadingTiersV1.StructuredFile or AiDocumentReadingTiersV1.PdfText
        or AiDocumentReadingTiersV1.Ocr or AiDocumentReadingTiersV1.PastedText || AiDocumentReadingTiersV1.IsModel(tier);

    private async Task<Guid?> RecordCoreAsync(Guid companyId, string actorId, string correlationId, AiGatewayAnswerV1 answer,
        bool generalChat, Func<CancellationToken, Task> freshConsumerFence, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (persistence is null || string.IsNullOrWhiteSpace(answer.Text)
            || !AiAnswerReceiptRulesV1.Token(answer.ModelDeployment) || !AiAnswerReceiptRulesV1.Token(answer.PolicyVersion)
            || (generalChat ? answer.Grounded || answer.Citations is not { Count: 0 }
                : !answer.Grounded || answer.Citations is not { Count: > 0 }
                    || answer.Citations.Any(x => x is null || x.TargetId == Guid.Empty || string.IsNullOrWhiteSpace(x.ToolId)
                        || string.IsNullOrWhiteSpace(x.ToolVersion) || string.IsNullOrWhiteSpace(x.TargetKind)
                        || string.IsNullOrWhiteSpace(x.Title) || string.IsNullOrWhiteSpace(x.SourceVersion)
                        || x.AsOfUtc == default || x.AsOfUtc.Offset != TimeSpan.Zero))) return null;
        var now = clock.GetUtcNow();
        if (now > DateTimeOffset.MaxValue.AddDays(-AiAnswerReceiptRulesV1.RetentionDays)) return null;
        var citations = answer.Citations.Select(x => AiCanonicalJson.Canonicalize(JsonSerializer.Serialize(x, Json))).ToArray();
        var citationsHash = Hash(JsonSerializer.Serialize(citations, Json));
        // Preserve the original ERP fingerprint exactly. Chat binds its explicit mode and has no fabricated ERP citations.
        var answerHash = generalChat
            ? Hash(JsonSerializer.Serialize(new { mode = AiAskModesV1.GeneralChat, companyId, answer.Text, answer.ModelDeployment, answer.Placement, answer.PolicyVersion, citationsHash }, Json))
            : Hash(JsonSerializer.Serialize(new { companyId, answer.Text, answer.ModelDeployment, answer.Placement, answer.PolicyVersion, citationsHash }, Json));
        var receipt = new AiAnswerReceiptV1(companyId, Guid.NewGuid(), answerHash, citationsHash, "Panel", answer.ModelDeployment,
            answer.PolicyVersion, now, now.AddDays(AiAnswerReceiptRulesV1.RetentionDays));
        var identity = new AiAnswerReceiptIdentityV1(companyId, receipt.AnswerId, actorId, correlationId);
        return await persistence.TryAddAsync(receipt, identity, freshConsumerFence, cancellationToken) ? receipt.AnswerId : null;
    }
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(AiCanonicalJson.Canonicalize(value))));
}
