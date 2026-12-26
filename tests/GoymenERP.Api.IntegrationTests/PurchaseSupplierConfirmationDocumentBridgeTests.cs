using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using GoymenERP.Api.Ai.Answers;
using GoymenERP.Api.Ai.DocumentDrafts;
using GoymenERP.Api.DocumentsRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.Documents.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;
public sealed class PurchaseSupplierConfirmationDocumentBridgeTests
{
    private static readonly Guid Company = TestCompanyIds.CompanyA, Order = Guid.NewGuid(), Document = Guid.NewGuid();
    private const string Actor = "SENTETIK-confirmation-human";
    private const string Sha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    [Fact]
    public async Task A_manual_confirmation_uses_actual_order_document_identity_without_an_AI_receipt_or_enabled_AI_provider()
    {
        var h = new Harness(); var proof = await h.Bridge().ReadAsync(Company, Actor, Order, new(Document, 3, Sha), null, _ => Task.CompletedTask, default);
        Assert.Equal(new PurchaseSupplierConfirmationProofV1(Company, Order, Document, 3, Sha, null, null), proof);
        Assert.Equal(0, h.Receipts.Reads); Assert.True(h.Authority.Calls > 0);
    }
    [Fact]
    public async Task A_document_linked_to_the_order_is_valid_even_when_history_uses_another_readable_owner()
    {
        var h = new Harness(); h.HistoryView = h.View with { OwnerKind = DocumentOwnerLinkKindsV1.CounterpartyParty, OwnerId = Guid.NewGuid() };
        var proof = await h.Bridge().ReadAsync(Company,Actor,Order,new(Document,3,Sha),null,_ => Task.CompletedTask,default);
        Assert.NotNull(proof); Assert.Equal(Order,proof.OrderId);
        h.View = h.View with { VersionNo = 4 }; // a changed current owner version never passes the older history proof
        Assert.Null(await h.Bridge().ReadAsync(Company,Actor,Order,new(Document,3,Sha),null,_ => Task.CompletedTask,default));
    }
    [Theory]
    [InlineData("company")] [InlineData("owner")] [InlineData("version")] [InlineData("sha")] [InlineData("unclean")] [InlineData("kind")]
    public async Task Wrong_or_changed_vault_proof_never_becomes_a_confirmation_source(string defect)
    {
        var h = new Harness(); h.View = defect switch { "company" => h.View with { CompanyId = TestCompanyIds.CompanyB },
            "owner" => h.View with { OwnerId = Guid.NewGuid() }, "version" => h.View with { VersionNo = 4 },
            "sha" => h.View with { Sha256 = new string('b',64) }, "unclean" => h.View with { Downloadable = false },
            _ => h.View with { ContentType = "text/csv" } };
        Assert.Null(await h.Bridge().ReadAsync(Company, Actor, Order, new(Document,3,Sha), null, _ => Task.CompletedTask, default));
    }
    [Theory]
    [InlineData("grant")] [InlineData("actor")] [InlineData("company")] [InlineData("unsupported")]
    public async Task Late_context_or_native_permission_loss_after_vault_await_withholds_the_proof(string defect)
    {
        var h = new Harness(); h.AfterRead = () => { if (defect == "actor") h.User.Id = "another";
            else if (defect == "company") h.Company.Set(TestCompanyIds.CompanyB); else h.Authority.Fault = defect; };
        var error = await Assert.ThrowsAsync<PurchasingServiceException>(() => h.Bridge().ReadAsync(Company, Actor, Order, new(Document,3,Sha), null, _ => Task.CompletedTask, default));
        Assert.Equal(defect == "unsupported" ? 503 : 403, error.Status);
    }
    [Theory]
    [InlineData("valid")] [InlineData("altered")] [InlineData("foreign")] [InlineData("expired")]
    public async Task AI_provenance_is_accepted_only_for_the_retained_own_exact_frozen_draft(string variant)
    {
        var h = new Harness(); var draft = Draft(); var id = Guid.NewGuid();
        var hash = AiAnswerReceiptWriterV1.DocumentDraftHash(Company,"7",draft)!;
        var retainedAt = DateTimeOffset.UtcNow.AddDays(-1);
        h.Receipts.Value = new(Company,id,hash,new string('b',64),"Document",null,"7",retainedAt,retainedAt.AddDays(90));
        draft = draft with { AnswerId = id };
        if (variant == "altered") draft = draft with { DocumentNumber = draft.DocumentNumber with { Value = "different" } };
        if (variant == "foreign") h.Receipts.Value = h.Receipts.Value! with { CompanyId = TestCompanyIds.CompanyB };
        if (variant == "expired") h.Receipts.Value = h.Receipts.Value! with { CreatedAtUtc = DateTimeOffset.UnixEpoch, RetainUntilUtc = DateTimeOffset.UnixEpoch.AddDays(90) };
        var source = new PurchaseSupplierConfirmationDraftV1(id,JsonSerializer.Serialize(draft,new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        if (variant == "valid") Assert.Equal(hash,(await h.Bridge().ReadAsync(Company,Actor,Order,new(Document,3,Sha),source,_ => Task.CompletedTask,default))!.AnswerSha256);
        else Assert.Equal(409,(await Assert.ThrowsAsync<PurchasingServiceException>(() => h.Bridge().ReadAsync(Company,Actor,Order,new(Document,3,Sha),source,_ => Task.CompletedTask,default))).Status);
    }
    [Fact]
    public async Task Retained_source_upload_reads_server_bytes_and_preserves_the_original_native_owner_receipt_after_late_authority_loss()
    {
        var h = new Harness(); var bytes = Encoding.ASCII.GetBytes("%PDF-1.7 SENTETIK retained original"); h.Store.Bytes = bytes;
        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes)); var answerId = Guid.NewGuid();
        var input = Draft(); input = input with { AnswerId = answerId, Source = input.Source with { Sha256 = sha, ByteLength = bytes.Length } };
        var at = DateTimeOffset.UtcNow; h.Receipts.Value = new(Company,answerId,AiAnswerReceiptWriterV1.DocumentDraftHash(Company,"7",input)!,new string('b',64),"Document",null,"7",at,at.AddDays(90));
        var draft = new PurchaseSupplierConfirmationDraftV1(answerId,JsonSerializer.Serialize(input,new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var metadata = new DocumentCommandMetadata("SENTETIK-original-key","SENTETIK-original-correlation",null);
        var writes = 0; var calls = 0;
        h.Upload = (request, sent) => {
            Assert.Equal(DocumentOwnerLinkKindsV1.PurchasingPurchaseOrder,request.OwnerKind); Assert.Equal(Order,request.OwnerId);
            Assert.Equal(bytes,request.Content); Assert.Equal(metadata,sent); calls++;
            var replay = writes > 0; if (!replay) writes++;
            if (!replay) h.Authority.Fault = "grant";
            return Task.FromResult(new DocumentUploadResponse(h.View with { Sha256 = sha,SizeBytes = bytes.Length },[],replay,metadata.CorrelationId));
        };
        Assert.Equal(403,(await Assert.ThrowsAsync<PurchasingServiceException>(() => h.Bridge().AdmitAsync(Order,draft,metadata,default))).Status);
        Assert.Equal(1,writes); h.Authority.Fault = null;
        var replayed = await h.Bridge().AdmitAsync(Order,draft,metadata,default);
        Assert.True(replayed.IsReplay); Assert.Equal(metadata.CorrelationId,replayed.OriginalCorrelationId); Assert.Equal((2,1),(calls,writes));
        Assert.Equal(DocumentObjectKeys.For(Company,sha),h.Store.Key);
        h.Store.Bytes = Encoding.ASCII.GetBytes("different content");
        Assert.Equal(503,(await Assert.ThrowsAsync<PurchasingServiceException>(() => h.Bridge().AdmitAsync(Order,draft,metadata,default))).Status);
        Assert.Equal(2,calls); // caller data or an object with a different digest cannot reach the native vault writer
    }
    /// <summary>ROL-D60: whoever does not see the order gets its 404 before the draft is read; no bytes are read and nothing reaches the vault.</summary>
    [Fact]
    public async Task A_draft_for_an_order_its_reader_does_not_see_is_not_found_before_the_draft_is_read_and_uploads_nothing()
    {
        var h = new Harness { Upload = (_, _) => throw new InvalidOperationException("Nothing is uploaded to a hidden order.") };
        var gate = new HiddenOrder();
        var error = await Assert.ThrowsAsync<PurchasingServiceException>(() => h.Bridge(gate).AdmitAsync(Order,
            new(Guid.NewGuid(),"{}"),new("SENTETIK-hidden","SENTETIK-hidden",null),default));
        Assert.Equal(404,error.Status);
        Assert.Equal((PurchasingRecordKindV1.Order,Company,Order),gate.Asked);
        Assert.Equal((0,null),(h.Receipts.Reads,h.Store.Key));
    }
    private sealed class HiddenOrder : IPurchasingRecordGateV1
    {
        public (PurchasingRecordKindV1,Guid,Guid) Asked;
        public Task<RecordVisibilityV1> MeasureAsync(Guid companyId,string actorId,CancellationToken cancellationToken = default) => Task.FromResult(RecordVisibilityV1.Own(actorId));
        public Task<IReadOnlySet<Guid>> VisibleAsync(RecordVisibilityV1 visibility,PurchasingRecordKindV1 kind,Guid companyId,IReadOnlyCollection<Guid> recordIds,CancellationToken cancellationToken = default)
        { Asked = (kind,companyId,Assert.Single(recordIds)); return Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>()); }
    }
    private static AiDocumentDraftResponseV1 Draft()
    {
        static AiDraftFieldV1 F(string code) => new(code,null,AiDraftFieldStatusesV1.Unverified,"missing",AiDocumentReadingTiersV1.PdfText);
        var at = DateTimeOffset.UtcNow;
        return new(AiDocumentDraftKindsV1.SupplierConfirmation,AiDocumentReadingTiersV1.PdfText,new(Sha,"application/pdf",16,AiDraftRetentionV1.Decision,at,at.AddDays(90)),[],
            F(AiDraftFieldCodesV1.DocumentNumber),F(AiDraftFieldCodesV1.DocumentDate),F(AiDraftFieldCodesV1.Currency),
            new(F(AiDraftFieldCodesV1.CounterpartyTaxId),F(AiDraftFieldCodesV1.CounterpartyName),null),[],F(AiDraftFieldCodesV1.PayableAmount),AiDocumentDraftService.OpenIn(AiDocumentDraftKindsV1.SupplierConfirmation),false);
    }
    private sealed class Harness
    {
        public readonly MutableCompany Company = new(); public readonly User User = new(); public readonly Authority Authority = new(); public readonly ReceiptOwner Receipts = new();
        public DocumentView View = new(Document,PurchaseSupplierConfirmationDocumentBridgeTests.Company,DocumentOwnerLinkKindsV1.PurchasingPurchaseOrder,Order,3,"SENTETIK.pdf","application/pdf",16,Sha,"Clean",true,Actor,DateTimeOffset.UnixEpoch);
        public Action? AfterRead; public DocumentView? HistoryView;
        public readonly MemoryStore Store = new();
        public Func<UploadDocumentRequest,DocumentCommandMetadata,Task<DocumentUploadResponse>>? Upload;
        public Harness() { Company.Set(PurchaseSupplierConfirmationDocumentBridgeTests.Company); }
        public PurchaseSupplierConfirmationDocumentBridge Bridge(IPurchasingRecordGateV1? gate = null) => new(new Vault(_ => { AfterRead?.Invoke(); return new(Document,[HistoryView ?? View],null); },Upload, (kind, id) => new([View],false,new(1000,[".pdf"],["application/pdf"]),false)),Store,Receipts,User,Company,Authority,TimeProvider.System,gate);
    }
    // Test-only drift at an awaited owner boundary; production CompanyContext remains write-once.
    private sealed class MutableCompany : ICompanyContext
    {
        public bool IsResolved => CompanyId != Guid.Empty;
        public Guid CompanyId { get; private set; }
        public void Set(Guid id) => CompanyId = id;
    }
    private sealed class User : ICurrentUser
    {
        public string Id = Actor; public bool IsAuthenticated => true; public string? UserId => Id;
        public IReadOnlySet<Guid> AllowedCompanyIds => new HashSet<Guid> { Company }; public bool CanAccessCompany(Guid id) => id == Company;
    }
    private sealed class Authority : IErpAuthorityRevalidationService
    {
        public int Calls; public string? Fault;
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string p,Guid c,CancellationToken t = default) => throw new InvalidOperationException("Sequential authority is not a coherent proof.");
        public Task<AuthorityRevalidationBatch?> RevalidatePermissionScopesAsync(IReadOnlyCollection<string> ps,Guid c,CancellationToken t = default)
        {
            Calls++; t.ThrowIfCancellationRequested();
            if (Fault == "unsupported") return Task.FromResult<AuthorityRevalidationBatch?>(null);
            var scopes = ps.ToDictionary(p => p, _ => new PermissionScope(Fault != "grant",true,new HashSet<string>(),new HashSet<Guid>(),new HashSet<Guid>(),new HashSet<Guid>()));
            return Task.FromResult<AuthorityRevalidationBatch?>(new(c,Actor,new AuthorizationSnapshot("SENTETIK-native",new HashSet<Guid>{Company},scopes)));
        }
    }
    private sealed class ReceiptOwner : IAiAnswerReceiptPersistenceV1
    {
        public int Reads; public AiAnswerReceiptV1? Value;
        public Task<bool> TryAddAsync(AiAnswerReceiptV1 r,AiAnswerReceiptIdentityV1 i,Func<CancellationToken,Task> f,CancellationToken t = default) => throw new NotSupportedException();
        public async Task<AiAnswerReceiptV1?> GetOwnAsync(Guid c,Guid id,string actor,Func<CancellationToken,Task> f,CancellationToken t = default)
        { Reads++; await f(t); return c == Company && actor == Actor && Value?.AnswerId == id ? Value : null; }
    }
    private sealed class MemoryStore : IDocumentObjectStoreV1
    {
        public byte[]? Bytes; public string? Key;
        public Task<byte[]?> ReadAsync(string key,CancellationToken token = default) { Key = key; return Task.FromResult(Bytes); }
        public Task PutAsync(string key,ReadOnlyMemory<byte> bytes,string sha,CancellationToken token = default) => throw new NotSupportedException();
    }
    private sealed class Vault(Func<Guid, DocumentVersionHistoryResponse> history, Func<UploadDocumentRequest,DocumentCommandMetadata,Task<DocumentUploadResponse>>? upload = null, Func<string?,Guid,DocumentListResponse>? list = null) : IDocumentService
    {
        public (Guid, int?, string?)? Asked { get; private set; }

        public Task<DocumentVersionHistoryResponse> ListVersionsAsync(Guid documentId, int? pageSize, string? cursor,
            CancellationToken cancellationToken = default)
        {
            Asked = (documentId, pageSize, cursor);
            return Task.FromResult(history(documentId));
        }

        public Task<DocumentUploadResponse> UploadAsync(UploadDocumentRequest request, DocumentCommandMetadata metadata,
            CancellationToken cancellationToken = default) => upload?.Invoke(request,metadata) ?? throw new NotSupportedException();

        public Task<DocumentListResponse> ListAsync(string? ownerKind, Guid ownerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(list?.Invoke(ownerKind,ownerId) ?? throw new NotSupportedException());

        public Task<DocumentContentV1> GetContentAsync(Guid documentId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<DocumentVersionWriteResponse> AppendVersionAsync(Guid documentId, AppendDocumentVersionRequest request,
            DocumentCommandMetadata metadata, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<DocumentContentV1> GetVersionContentAsync(Guid documentId, int versionNo, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<DocumentLinkWriteResponse> LinkAsync(Guid documentId, LinkDocumentRequest request, DocumentCommandMetadata metadata,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<DocumentLinkCandidatesResponse> ListLinkCandidatesAsync(string? ownerKind, Guid ownerId, string? sha256,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
