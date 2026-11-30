using System.Text.Json;
using GoymenERP.Api.Ai.Answers;
using GoymenERP.Api.Ai.DocumentDrafts;
using GoymenERP.Api.PurchasingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

public sealed class PurchaseInvoiceImportDraftProofTests
{
    private static readonly Guid CompanyId = Guid.Parse("71110000-0000-0000-0000-000000000001");
    private static readonly Guid DocumentId = Guid.Parse("71110000-0000-0000-0000-000000000002");
    private static readonly Guid AnswerId = Guid.Parse("71110000-0000-0000-0000-000000000003");
    private const string Actor = "SENTETIK-invoice-owner";
    private static readonly string Sha = new('a', 64);

    [Fact]
    public async Task Own_frozen_incoming_draft_binds_to_the_existing_native_document_without_upload_or_AI_execution()
    {
        var world = new World(); var fences = 0;
        var result = await world.Adapter.ReadAsync(CompanyId, Actor, world.Preview, world.Input,
            _ => { fences++; return Task.CompletedTask; });
        Assert.Equal((CompanyId, Actor, AnswerId, DocumentId, 2L, Sha),
            (result.CompanyId, result.ActorId, result.AnswerId, result.DocumentId, result.DocumentVersion, result.SourceSha256));
        Assert.Equal(world.Receipt!.AnswerSha256, result.AnswerSha256); Assert.True(fences > 0);
        Assert.Equal((CompanyId, AnswerId, Actor), world.ReadIdentity!.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task Missing_native_document_hash_is_rejected_before_answer_receipt_read(string? sourceHash)
    {
        var world = new World();
        // The native port is an untrusted boundary even when its DTO property is nonnullable.
        world.Preview = world.Preview with { DocumentSha256 = sourceHash! };
        Assert.Equal(400, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Adapter.ReadAsync(CompanyId, Actor,
            world.Preview, world.Input, _ => Task.CompletedTask))).Status);
        Assert.Null(world.ReadIdentity);
    }

    [Theory]
    [InlineData("wrong-kind")]
    [InlineData("changed-fields")]
    [InlineData("source-hash")]
    [InlineData("foreign-receipt")]
    [InlineData("missing-receipt")]
    [InlineData("receipt-expired")]
    [InlineData("source-passivated")]
    public async Task Caller_data_cannot_replace_the_immutable_same_actor_company_receipt(string defect)
    {
        var world = new World();
        if (defect == "wrong-kind") world.Draft = world.Draft with { DraftKind = AiDocumentDraftKindsV1.SalesOrder };
        if (defect == "changed-fields") world.Draft = world.Draft with { Currency = world.Draft.Currency with { Value = "USD" } };
        if (defect == "source-hash") world.Preview = world.Preview with { DocumentSha256 = new string('b', 64) };
        if (defect == "foreign-receipt") world.Receipt = world.Receipt! with { CompanyId = Guid.NewGuid() };
        if (defect == "missing-receipt") world.Receipt = null;
        if (defect == "receipt-expired") world.Receipt = world.Receipt! with { CreatedAtUtc = DateTimeOffset.UtcNow.AddDays(-91), RetainUntilUtc = DateTimeOffset.UtcNow.AddDays(-1) };
        if (defect == "source-passivated") world.Draft = world.Draft with { Source = world.Draft.Source with { PassivateAfterUtc = DateTimeOffset.UtcNow.AddSeconds(-1) } };
        Assert.Equal(409, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Adapter.ReadAsync(CompanyId, Actor,
            world.Preview, world.Input, _ => Task.CompletedTask))).Status);
    }

    [Theory]
    [InlineData("company", 403)]
    [InlineData("actor", 403)]
    [InlineData("grant", 403)]
    [InlineData("unsupported", 503)]
    public async Task Fresh_authority_loss_after_receipt_read_never_releases_provenance(string fault, int expected)
    {
        var world = new World(); world.AfterRead = () =>
        {
            if (fault == "company") world.Company.Set(Guid.NewGuid());
            if (fault == "actor") world.User.Id = "other-actor";
            world.Fault = fault;
        };
        Assert.Equal(expected, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Adapter.ReadAsync(CompanyId, Actor,
            world.Preview, world.Input, _ => Task.CompletedTask))).Status);
    }

    private sealed class World : IAiAnswerReceiptPersistenceV1, IErpAuthorityRevalidationService
    {
        public readonly MutableCompany Company = new(); public readonly User User = new();
        public AiDocumentDraftResponseV1 Draft; public AiAnswerReceiptV1? Receipt; public Action? AfterRead; public string? Fault;
        public (Guid, Guid, string)? ReadIdentity;
        public PurchaseInvoiceImportPreviewV1 Preview = new(Guid.NewGuid(), CompanyId, "1", DocumentId, 2, Sha, null, []);
        public PurchaseInvoiceImportDraftV1 Input => new(AnswerId, JsonSerializer.Serialize(Draft, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        public PurchaseInvoiceImportDraftProof Adapter => new(this, User, Company, this, TimeProvider.System);
        public World()
        {
            Company.Set(CompanyId); var at = DateTimeOffset.UtcNow;
            static AiDraftFieldV1 F(string code) => new(code, null, AiDraftFieldStatusesV1.Unverified, "missing", AiDocumentReadingTiersV1.StructuredFile);
            Draft = new(AiDocumentDraftKindsV1.IncomingInvoice, AiDocumentReadingTiersV1.StructuredFile,
                new(Sha, AiDocumentMediaTypesV1.Xml, 16, AiDraftRetentionV1.Decision, at, at.AddDays(90)), [],
                F(AiDraftFieldCodesV1.DocumentNumber), F(AiDraftFieldCodesV1.DocumentDate), F(AiDraftFieldCodesV1.Currency),
                new(F(AiDraftFieldCodesV1.CounterpartyTaxId), F(AiDraftFieldCodesV1.CounterpartyName), null), [],
                F(AiDraftFieldCodesV1.PayableAmount), AiDocumentDraftService.OpenIn(AiDocumentDraftKindsV1.IncomingInvoice), false) { AnswerId = AnswerId };
            Receipt = new(CompanyId, AnswerId, AiAnswerReceiptWriterV1.DocumentDraftHash(CompanyId, "7", Draft)!,
                new string('b', 64), "Document", null, "7", at, at.AddDays(90));
        }
        public Task<bool> TryAddAsync(AiAnswerReceiptV1 value, AiAnswerReceiptIdentityV1 identity, Func<CancellationToken, Task> fence, CancellationToken token = default) => throw new NotSupportedException();
        public async Task<AiAnswerReceiptV1?> GetOwnAsync(Guid company, Guid answer, string actor, Func<CancellationToken, Task> fence, CancellationToken token = default)
        {
            ReadIdentity = (company, answer, actor); await fence(token); AfterRead?.Invoke();
            return company == CompanyId && answer == AnswerId && actor == Actor ? Receipt : null;
        }
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid company, CancellationToken token = default) => throw new InvalidOperationException("Coherent batch required.");
        public Task<AuthorityRevalidationBatch?> RevalidatePermissionScopesAsync(IReadOnlyCollection<string> permissions, Guid company, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            if (Fault == "unsupported") return Task.FromResult<AuthorityRevalidationBatch?>(null);
            var scopes = permissions.ToDictionary(p => p, _ => new PermissionScope(Fault != "grant", true,
                new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
            return Task.FromResult<AuthorityRevalidationBatch?>(new(company, Actor,
                new AuthorizationSnapshot("SENTETIK-native", new HashSet<Guid> { CompanyId }, scopes)));
        }
    }
    private sealed class MutableCompany : ICompanyContext
    {
        public bool IsResolved => CompanyId != Guid.Empty; public Guid CompanyId { get; private set; }
        public void Set(Guid id) => CompanyId = id;
    }
    private sealed class User : ICurrentUser
    {
        public string Id = Actor; public bool IsAuthenticated => true; public string? UserId => Id;
        public IReadOnlySet<Guid> AllowedCompanyIds => new HashSet<Guid> { CompanyId };
        public bool CanAccessCompany(Guid id) => id == CompanyId;
    }
}
