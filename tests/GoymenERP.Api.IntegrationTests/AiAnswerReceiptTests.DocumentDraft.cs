using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Ai.Answers;
using GoymenERP.Api.Ai.DocumentDrafts;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.Modules.AiKnowledge.Domain;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiAnswerReceiptTests
{
    [Fact]
    public async Task Document_receipt_hashes_full_final_visible_snapshot_without_AnswerId_and_separates_identity()
    {
        var store = new Capture(); var writer = new AiAnswerReceiptWriterV1(store, new Clock()); var draft = Document();
        var id = await writer.RecordDocumentDraftAsync(Company, "SENTETIK-actor", "SENTETIK-correlation", draft, "7", _ => Task.CompletedTask);
        var receipt = Assert.Single(store.Values); var identity = Assert.Single(store.Identities);
        Assert.Equal(id, receipt.AnswerId); Assert.NotEqual(Guid.Empty, receipt.AnswerId);
        Assert.Equal("Document", receipt.Feature); Assert.Null(receipt.ModelDeployment); Assert.Equal("7", receipt.PolicyVersion);
        Assert.Equal((At, At.AddDays(90)), (receipt.CreatedAtUtc, receipt.RetainUntilUtc));
        Assert.Equal(DocumentHash(new { producer = "document-draft.v1", companyId = Company, policyVersion = "7", draft }), receipt.AnswerSha256);
        Assert.Equal(DocumentHash(Array.Empty<object>()), receipt.CitationsSha256);
        Assert.Equal(new AiAnswerReceiptIdentityV1(Company, receipt.AnswerId, "SENTETIK-actor", "SENTETIK-correlation"), identity);
        var json = JsonSerializer.Serialize(receipt);
        Assert.DoesNotContain("SENTETIK-document", json); Assert.DoesNotContain("SENTETIK-actor", json); Assert.DoesNotContain("SENTETIK-correlation", json);
        Assert.DoesNotContain("answerId", JsonSerializer.Serialize(draft, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.True(AiAnswerReceiptRulesV1.IsValid(receipt)); // root-owned Document nullable-model forward schema is required
    }
    [Fact]
    public async Task Every_visible_result_and_provenance_change_changes_hash_even_for_identical_source_bytes()
    {
        var store = new Capture(); var writer = new AiAnswerReceiptWriterV1(store, new Clock()); var draft = Document();
        var variants = new[] { draft, draft, draft with { DocumentNumber = draft.DocumentNumber with { Value = "changed" } },
            draft with { ReadingTier = AiDocumentReadingTiersV1.LocalModel }, draft with { QuarantineFindings = ["model_tool_call_refused"] },
            draft with { Source = draft.Source with { Sha256 = new string('b', 64) } },
            draft with { Lines = [draft.Lines[0] with { Quantity = draft.Lines[0].Quantity with { Value = "3" } }] },
            draft with { Counterparty = draft.Counterparty with { MatchedPartyId = Guid.NewGuid() } } };
        foreach (var value in variants) Assert.NotNull(await writer.RecordDocumentDraftAsync(Company, "actor", "correlation", value, "7", _ => Task.CompletedTask));
        Assert.Equal(store.Values[0].AnswerSha256, store.Values[1].AnswerSha256);
        Assert.All(store.Values.Skip(2), value => Assert.NotEqual(store.Values[0].AnswerSha256, value.AnswerSha256));
        Assert.NotNull(await writer.RecordDocumentDraftAsync(Company, "actor", "correlation", draft, "8", _ => Task.CompletedTask));
        Assert.NotEqual(store.Values[0].AnswerSha256, store.Values[^1].AnswerSha256);
        Assert.Equal(store.Values.Count, store.Values.Select(x => x.AnswerId).Distinct().Count());
        Assert.All(store.Values, value => { Assert.Equal("Document", value.Feature); Assert.Null(value.ModelDeployment); });
    }
    [Theory]
    [InlineData("kind")] [InlineData("tier")] [InlineData("source")] [InlineData("creates-record")]
    [InlineData("empty-id")] [InlineData("existing-id")] [InlineData("line")] [InlineData("field")] [InlineData("open-in")]
    public async Task Malformed_or_already_identified_document_never_reaches_receipt_persistence(string defect)
    {
        var store = new Capture(); var draft = Document();
        draft = defect switch { "kind" => draft with { DraftKind = "Panel" }, "tier" => draft with { ReadingTier = "unknown" },
            "source" => draft with { Source = draft.Source with { Sha256 = "not-a-sha" } },
            "creates-record" => draft with { CreatesRecord = true }, "empty-id" => draft with { AnswerId = Guid.Empty },
            "existing-id" => draft with { AnswerId = Guid.NewGuid() }, "line" => draft with { Lines = [null!] },
            "field" => draft with { PayableAmount = draft.PayableAmount with { Code = "forged" } },
            _ => draft with { OpenIn = new("Sales", "sales.drafts.create") } };
        Assert.Null(await new AiAnswerReceiptWriterV1(store, new Clock()).RecordDocumentDraftAsync(Company, "actor", "correlation", draft, "7", _ => Task.CompletedTask));
        Assert.Empty(store.Values);
    }
    [Fact]
    public async Task Missing_storage_invalid_policy_and_retained_collection_mutation_do_not_invent_receipts()
    {
        var store = new Capture(); var writer = new AiAnswerReceiptWriterV1(store, new Clock()); var calls = 0;
        Assert.Null(await new AiAnswerReceiptWriterV1(null, new Clock()).RecordDocumentDraftAsync(Company, "actor", "correlation", Document(), "7", _ => { calls++; return Task.CompletedTask; }));
        Assert.Equal(0, calls);
        Assert.Null(await writer.RecordDocumentDraftAsync(Company, "actor", "correlation", Document(), " ", _ => Task.CompletedTask)); Assert.Empty(store.Values);
        var draft = Document(); var lines = draft.Lines.ToList(); var findings = new List<string>();
        var original = draft with { Lines = lines, QuarantineFindings = findings };
        var expected = DocumentHash(new { producer = "document-draft.v1", companyId = Company, policyVersion = "7", draft = original });
        Assert.NotNull(await writer.RecordDocumentDraftAsync(Company, "actor", "correlation", original, "7", _ =>
            { lines.Clear(); findings.Add("SENTETIK-late"); return Task.CompletedTask; }));
        Assert.Equal(expected, Assert.Single(store.Values).AnswerSha256); Assert.Empty(lines);
    }
    [Fact]
    public async Task Failed_or_cancelled_postcommit_fence_does_not_return_a_visible_identity_or_claim_rollback()
    {
        var store = new Capture(); var writer = new AiAnswerReceiptWriterV1(store, new Clock()); using var cts = new CancellationTokenSource();
        store.AfterAdd = cts.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writer.RecordDocumentDraftAsync(Company, "actor", "correlation", Document(), "7", _ => Task.CompletedTask, cts.Token));
        Assert.Single(store.Values); // persistence may already have committed; response identity was not released
        var denied = new Capture(); var recorded = false; denied.AfterAdd = () => recorded = true;
        await Assert.ThrowsAsync<AiAnswerReceiptAuthorityLostException>(() => new AiAnswerReceiptWriterV1(denied, new Clock()).RecordDocumentDraftAsync(
            Company, "actor", "correlation", Document(), "7", _ => recorded ? throw new AiAnswerReceiptAuthorityLostException() : Task.CompletedTask));
        Assert.Single(denied.Values);
        var rejected = new Capture { Accepted = false };
        Assert.Null(await new AiAnswerReceiptWriterV1(rejected, new Clock()).RecordDocumentDraftAsync(Company, "actor", "correlation", Document(), "7", _ => Task.CompletedTask));
        var stopped = new Capture(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AiAnswerReceiptWriterV1(stopped, new Clock()).RecordDocumentDraftAsync(
            Company, "actor", "correlation", Document(), "7", _ => Task.CompletedTask, cts.Token)); Assert.Empty(stopped.Values);
    }
    [Fact]
    public async Task Native_owner_handoff_verifies_the_same_frozen_answer_hash_and_cannot_replace_company_policy_or_draft_fields()
    {
        var store = new Capture(); var draft = Document();
        var id = await new AiAnswerReceiptWriterV1(store, new Clock()).RecordDocumentDraftAsync(Company, "actor", "correlation", draft, "7", _ => Task.CompletedTask);
        var retained = Assert.Single(store.Values);
        Assert.Equal(retained.AnswerSha256, AiAnswerReceiptWriterV1.DocumentDraftHash(Company, "7", draft with { AnswerId = id }));
        Assert.NotEqual(retained.AnswerSha256, AiAnswerReceiptWriterV1.DocumentDraftHash(Guid.NewGuid(), "7", draft));
        Assert.NotEqual(retained.AnswerSha256, AiAnswerReceiptWriterV1.DocumentDraftHash(Company, "8", draft));
        Assert.NotEqual(retained.AnswerSha256, AiAnswerReceiptWriterV1.DocumentDraftHash(Company, "7", draft with { Source = draft.Source with { Sha256 = new string('c', 64) } }));
        Assert.Null(AiAnswerReceiptWriterV1.DocumentDraftHash(Company, "7", draft with { CreatesRecord = true }));
    }
    private static string DocumentHash(object value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
        AiCanonicalJson.Canonicalize(JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web))))));
    private static AiDocumentDraftResponseV1 Document()
    {
        static AiDraftFieldV1 F(string code) => new(code, "SENTETIK-document", AiDraftFieldStatusesV1.Unverified, null, AiDocumentReadingTiersV1.StructuredFile);
        var line = new AiDraftLineV1(1, F(AiDraftFieldCodesV1.ProductCode), F(AiDraftFieldCodesV1.Description), F(AiDraftFieldCodesV1.Quantity),
            F(AiDraftFieldCodesV1.Unit), F(AiDraftFieldCodesV1.UnitPrice), F(AiDraftFieldCodesV1.LineAmount), F(AiDraftFieldCodesV1.Section),
            F(AiDraftFieldCodesV1.WallThickness), F(AiDraftFieldCodesV1.Length), null, null);
        return new(AiDocumentDraftKindsV1.IncomingInvoice, AiDocumentReadingTiersV1.StructuredFile,
            new(new string('a', 64), AiDocumentMediaTypesV1.Xml, 10, AiDraftRetentionV1.Decision, At, At.AddDays(90)), [],
            F(AiDraftFieldCodesV1.DocumentNumber), F(AiDraftFieldCodesV1.DocumentDate), F(AiDraftFieldCodesV1.Currency),
            new(F(AiDraftFieldCodesV1.CounterpartyTaxId), F(AiDraftFieldCodesV1.CounterpartyName), null), [line], F(AiDraftFieldCodesV1.PayableAmount),
            AiDocumentDraftService.OpenIn(AiDocumentDraftKindsV1.IncomingInvoice), false);
    }
}

public sealed partial class AiAnswerReceiptTests
{
    [Fact]
    public async Task A_draft_read_by_the_external_model_tier_is_recorded_like_any_other_tier()
    {
        var store = new Capture();
        var writer = new AiAnswerReceiptWriterV1(store, new Clock());
        var draft = Document();
        draft = draft with
        {
            ReadingTier = AiDocumentReadingTiersV1.ExternalModel,
            Currency = draft.Currency with { Source = AiDocumentReadingTiersV1.ExternalModel },
        };

        var id = await writer.RecordDocumentDraftAsync(Company, "SENTETIK-actor", "SENTETIK-correlation", draft, "7", _ => Task.CompletedTask);

        Assert.NotNull(id);
        Assert.NotNull(AiAnswerReceiptWriterV1.DocumentDraftHash(Company, "7", draft));
    }
}
