using GoymenERP.Api.DocumentsRuntime;
using GoymenERP.Api.FinanceRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Documents.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-15 (review #1500 P1): the real host adapters of the expense claim. The receipt port accepts only a clean, downloadable
/// version of a document whose vault owner is THIS claim in the context company with the exact hash; everything else and every
/// vault refusal fails closed. The owner-link port answers Readable only when the claim service finds the very claim, and it
/// resolves the service on use (no constructor capture, so the vault's owner-port collection is not cyclic). SENTETIK data.
/// </summary>
public sealed class FinanceExpenseClaimHostPortTests
{
    private static readonly Guid Company = TestCompanyIds.CompanyA;
    private static readonly Guid Claim = Guid.Parse("f3860000-0000-4000-8000-000000000001");
    private static readonly Guid Document = Guid.Parse("f3860000-0000-4000-8000-000000000002");
    private const string Actor = "f3860000-0000-4000-8000-000000000003";
    private const string Sha = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";
    private static readonly FinanceContext Context = new(Company, Actor, "SENTETIK-receipt", null);
    private static readonly FinanceExpenseClaimReceiptV1 Receipt = new(Document, 2, Sha);

    private static DocumentView View(string ownerKind = DocumentOwnerLinkKindsV1.FinanceExpenseClaim, Guid? ownerId = null,
        Guid? companyId = null, int versionNo = 2, string sha = Sha, bool downloadable = true, Guid? id = null) =>
        new(id ?? Document, companyId ?? Company, ownerKind, ownerId ?? Claim, versionNo, "fis.pdf", "application/pdf", 10,
            sha.ToLowerInvariant(), "Clean", downloadable, "SENTETIK", DateTimeOffset.UnixEpoch);

    private static Task<ReadOutcome> Check(DocumentView view) =>
        new DocumentsFinanceExpenseClaimReceiptPortV1(new Vault(_ => new DocumentVersionHistoryResponse(Document, [view], null)),
            CompanyOf(Company), new User(Company)).CheckAsync(Context, Claim, Receipt, default);

    [Fact]
    public async Task The_exact_clean_version_of_this_claims_receipt_is_found_and_asked_by_version()
    {
        var vault = new Vault(_ => new DocumentVersionHistoryResponse(Document, [View()], null));
        Assert.Equal(ReadOutcome.Found, await new DocumentsFinanceExpenseClaimReceiptPortV1(vault, CompanyOf(Company), new User(Company))
            .CheckAsync(Context, Claim, Receipt, default));
        Assert.Equal((Document, (int?)1, (string?)"3"), vault.Asked);
    }

    [Fact]
    public async Task Another_claim_another_owner_kind_another_company_another_hash_an_unscanned_or_absent_version_is_never_found()
    {
        Assert.Equal(ReadOutcome.NotFound, await Check(View(ownerId: Guid.NewGuid())));
        Assert.Equal(ReadOutcome.NotFound, await Check(View(ownerKind: DocumentOwnerLinkKindsV1.CounterpartyParty)));
        Assert.Equal(ReadOutcome.NotFound, await Check(View(companyId: TestCompanyIds.CompanyB)));
        Assert.Equal(ReadOutcome.NotFound, await Check(View(sha: new string('F', 64))));
        Assert.Equal(ReadOutcome.NotFound, await Check(View(downloadable: false)));
        Assert.Equal(ReadOutcome.NotFound, await Check(View(versionNo: 1)));
        Assert.Equal(ReadOutcome.NotFound, await Check(View(id: Guid.NewGuid())));
        Assert.Equal(ReadOutcome.NotFound, await new DocumentsFinanceExpenseClaimReceiptPortV1(
            new Vault(_ => new DocumentVersionHistoryResponse(Document, [], null)), CompanyOf(Company), new User(Company))
            .CheckAsync(Context, Claim, Receipt, default));
    }

    [Theory]
    [InlineData(401, ReadOutcome.Denied)]
    [InlineData(403, ReadOutcome.Denied)]
    [InlineData(404, ReadOutcome.NotFound)]
    [InlineData(503, ReadOutcome.Unavailable)]
    public async Task A_vault_refusal_is_mapped_and_never_found(int status, ReadOutcome expected)
    {
        var port = new DocumentsFinanceExpenseClaimReceiptPortV1(new Vault(_ => throw new DocumentServiceException(status, "SENTETIK")),
            CompanyOf(Company), new User(Company));
        Assert.Equal(expected, await port.CheckAsync(Context, Claim, Receipt, default));
    }

    [Fact]
    public async Task Another_request_company_or_actor_is_denied_and_empty_ids_never_ask_the_vault()
    {
        var untouched = new Vault(_ => throw new InvalidOperationException("The vault must not be asked."));
        Assert.Equal(ReadOutcome.Denied, await new DocumentsFinanceExpenseClaimReceiptPortV1(untouched, CompanyOf(TestCompanyIds.CompanyB),
            new User(Company)).CheckAsync(Context, Claim, Receipt, default));
        Assert.Equal(ReadOutcome.Denied, await new DocumentsFinanceExpenseClaimReceiptPortV1(untouched, CompanyOf(Company),
            new User(Company, "f3860000-0000-4000-8000-000000000099")).CheckAsync(Context, Claim, Receipt, default));
        Assert.Equal(ReadOutcome.NotFound, await new DocumentsFinanceExpenseClaimReceiptPortV1(untouched, CompanyOf(Company),
            new User(Company)).CheckAsync(Context, Guid.Empty, Receipt, default));
        Assert.Null(untouched.Asked);
    }

    [Theory]
    [InlineData(ReadOutcome.Found, DocumentOwnerAccessV1.Readable)]
    [InlineData(ReadOutcome.NotFound, DocumentOwnerAccessV1.NotFound)]
    [InlineData(ReadOutcome.Denied, DocumentOwnerAccessV1.Denied)]
    [InlineData(ReadOutcome.Unavailable, DocumentOwnerAccessV1.Unavailable)]
    public async Task The_owner_link_reads_the_claim_through_the_service_resolved_on_use(ReadOutcome outcome, DocumentOwnerAccessV1 expected)
    {
        var claims = new Claims(outcome);
        var services = new ServiceCollection().AddSingleton<IFinanceExpenseClaimServiceV1>(claims).BuildServiceProvider();
        var correlation = new CorrelationContext(); correlation.Set("SENTETIK-owner", null, "Web", null, null);
        var port = new FinanceExpenseClaimDocumentOwnerLinkPort(CompanyOf(Company), new User(Company), correlation, services);
        Assert.Equal(0, claims.Calls); // constructing the port resolves nothing
        Assert.Equal(expected, await port.CheckReadableAsync(Claim));
        Assert.Equal(1, claims.Calls);
        Assert.Equal(DocumentOwnerLinkKindsV1.FinanceExpenseClaim, port.Kind);
    }

    [Theory]
    [InlineData(ReadOutcome.Found, ReadOutcome.Denied, DocumentOwnerAccessV1.Readable, DocumentOwnerAccessV1.Readable, 0)]
    [InlineData(ReadOutcome.Denied, ReadOutcome.Found, DocumentOwnerAccessV1.Readable, DocumentOwnerAccessV1.Denied, 1)]
    [InlineData(ReadOutcome.NotFound, ReadOutcome.Found, DocumentOwnerAccessV1.Readable, DocumentOwnerAccessV1.NotFound, 1)]
    [InlineData(ReadOutcome.Denied, ReadOutcome.NotFound, DocumentOwnerAccessV1.NotFound, DocumentOwnerAccessV1.Denied, 1)]
    [InlineData(ReadOutcome.Denied, ReadOutcome.Unavailable, DocumentOwnerAccessV1.Unavailable, DocumentOwnerAccessV1.Denied, 1)]
    [InlineData(ReadOutcome.Unavailable, ReadOutcome.Found, DocumentOwnerAccessV1.Unavailable, DocumentOwnerAccessV1.Unavailable, 0)]
    public async Task The_approver_view_opens_reading_the_receipts_but_never_adding_to_them(ReadOutcome claim, ReadOutcome decision,
        DocumentOwnerAccessV1 readable, DocumentOwnerAccessV1 writable, int decisionCalls)
    {
        var claims = new Claims(claim, decision);
        var services = new ServiceCollection().AddSingleton<IFinanceExpenseClaimServiceV1>(claims).BuildServiceProvider();
        var correlation = new CorrelationContext(); correlation.Set("SENTETIK-owner", null, "Web", null, null);
        var port = new FinanceExpenseClaimDocumentOwnerLinkPort(CompanyOf(Company), new User(Company), correlation, services);
        Assert.Equal(readable, await port.CheckReadableAsync(Claim));
        Assert.Equal(decisionCalls, claims.DecisionCalls);
        Assert.Equal(writable, await port.CheckWritableAsync(Claim));
        Assert.Equal(decisionCalls, claims.DecisionCalls); // adding documents never asks the decision view
    }

    private static CompanyContext CompanyOf(Guid id) { var company = new CompanyContext(); company.Set(id); return company; }

    private sealed class User(Guid company, string actor = Actor) : ICurrentUser
    {
        public bool IsAuthenticated => true; public string? UserId => actor;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid value) => value == company;
    }

    private sealed class Claims(ReadOutcome outcome, ReadOutcome decision = ReadOutcome.Denied) : IFinanceExpenseClaimServiceV1
    {
        public int Calls { get; private set; }
        public int DecisionCalls { get; private set; }

        public Task<FinanceExpenseClaimReadResultV1<FinanceExpenseClaimDecisionViewV1>> GetForDecisionAsync(FinanceContext context,
            Guid claimId, CancellationToken cancellationToken)
        {
            DecisionCalls++;
            Assert.Equal((Company, Actor, Claim), (context.CompanyId, context.ActorId, claimId));
            return Task.FromResult(new FinanceExpenseClaimReadResultV1<FinanceExpenseClaimDecisionViewV1>(decision,
                decision == ReadOutcome.Found
                    ? new FinanceExpenseClaimDecisionViewV1(new FinanceExpenseClaimViewV1(Claim, Guid.NewGuid(), "SENTETIK-1",
                        "SENTETIK", Guid.NewGuid(), "SENTETIK", FinanceExpenseClaimStatusV1.Submitted, "1", "2", Actor,
                        DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, []), [], [])
                    : null));
        }

        public Task<FinanceExpenseClaimReadResultV1<FinanceExpenseClaimViewV1>> GetAsync(FinanceContext context, Guid claimId,
            CancellationToken cancellationToken)
        {
            Calls++;
            Assert.Equal((Company, Actor, Claim), (context.CompanyId, context.ActorId, claimId));
            return Task.FromResult(new FinanceExpenseClaimReadResultV1<FinanceExpenseClaimViewV1>(outcome, outcome == ReadOutcome.Found
                ? new FinanceExpenseClaimViewV1(Claim, Guid.NewGuid(), "SENTETIK-1", "SENTETIK", Guid.NewGuid(), "SENTETIK",
                    FinanceExpenseClaimStatusV1.Draft, "1", "1", Actor, DateTimeOffset.UnixEpoch, null, [])
                : null));
        }

        public Task<FinanceExpenseClaimReadResultV1<FinanceExpenseClaimListViewV1>> ListAsync(FinanceContext context, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FinanceExpenseClaimReadResultV1<FinanceExpenseClaimChoicesV1>> ChoicesAsync(FinanceContext context, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FinanceExpenseClaimCommandResultV1> SaveDraftAsync(FinanceContext context, CommandMetadata metadata, SaveFinanceExpenseClaimDraftV1 request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FinanceExpenseClaimCommandResultV1> SubmitAsync(FinanceContext context, CommandMetadata metadata, ChangeFinanceExpenseClaimStateV1 request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FinanceExpenseClaimCommandResultV1> WithdrawAsync(FinanceContext context, CommandMetadata metadata, ChangeFinanceExpenseClaimStateV1 request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FinanceExpenseClaimCommandResultV1> ReturnToDraftAsync(FinanceContext context, CommandMetadata metadata, ChangeFinanceExpenseClaimStateV1 request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FinanceExpenseClaimCommandResultV1> DecideAsync(FinanceContext context, CommandMetadata metadata, DecideFinanceExpenseClaimV1 request, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Vault(Func<Guid, DocumentVersionHistoryResponse> history) : IDocumentService
    {
        public (Guid, int?, string?)? Asked { get; private set; }

        public Task<DocumentVersionHistoryResponse> ListVersionsAsync(Guid documentId, int? pageSize, string? cursor,
            CancellationToken cancellationToken = default)
        {
            Asked = (documentId, pageSize, cursor);
            return Task.FromResult(history(documentId));
        }

        public Task<DocumentUploadResponse> UploadAsync(UploadDocumentRequest request, DocumentCommandMetadata metadata,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<DocumentListResponse> ListAsync(string? ownerKind, Guid ownerId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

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
