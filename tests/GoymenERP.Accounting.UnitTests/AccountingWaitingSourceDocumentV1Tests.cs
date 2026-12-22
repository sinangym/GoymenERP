using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>A waiting source document is retried from its frozen content under its original key (SENTETIK facts).</summary>
public sealed class AccountingWaitingSourceDocumentV1Tests
{
    private static readonly Guid Company = Guid.Parse("a0000000-0000-4000-8000-0000000078a1");
    private static readonly Guid Actor = Guid.Parse("a0000000-0000-4000-8000-0000000078a2");

    [Fact]
    public void Frozen_content_round_trips_exactly_and_is_refused_for_another_company_document_or_broken_text()
    {
        var request = Request(1);
        var json = AccountingWaitingSourceDocumentV1.Freeze(request);

        var thawed = AccountingWaitingSourceDocumentV1.Thaw(json, Company, request.SourceDocumentId)!;

        Assert.Equal(json, AccountingWaitingSourceDocumentV1.Freeze(thawed));
        Assert.Equal(new DateOnly(2026, 12, 31), thawed.DocumentDate);
        Assert.Null(AccountingWaitingSourceDocumentV1.Thaw(json, Guid.NewGuid(), request.SourceDocumentId));
        Assert.Null(AccountingWaitingSourceDocumentV1.Thaw(json, Company, Guid.NewGuid()));
        Assert.Null(AccountingWaitingSourceDocumentV1.Thaw("{", Company, request.SourceDocumentId));
    }

    [Fact]
    public async Task A_retry_offers_the_frozen_document_under_its_own_key_and_deliverer()
    {
        var rig = new Rig(true, Request(1));

        var answer = await rig.Service.RetryAsync(Request(1).SourceDocumentId);

        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, answer.Outcome);
        var offered = Assert.Single(rig.Offers);
        Assert.Equal(JsonSerializer.Serialize(Request(1) with { CorrelationId = "retry", CausationId = Request(1).CorrelationId }),
            JsonSerializer.Serialize(offered));
    }

    [Fact]
    public async Task Every_waiting_document_is_tried_once_even_when_an_earlier_one_still_waits()
    {
        var rig = new Rig(true, Request(1), Request(2)) { StillWaiting = Request(1).SourceDocumentId };

        var answers = await rig.Service.RetryAllAsync();

        Assert.Equal([false, true], new[] { Request(1), Request(2) }.Select(request =>
            answers[request.SourceDocumentId].Outcome == AccountingSourceDocumentAdmissionOutcomeV1.Admitted));
        Assert.Equal(2, rig.Offers.Count);
    }

    [Fact]
    public async Task After_an_activation_a_document_that_fails_neither_stops_the_next_one_nor_the_activation()
    {
        var rig = new Rig(false, Request(1), Request(2)) { Failing = Request(1).SourceDocumentId };

        await rig.Service.ResumeAfterActivationAsync();

        Assert.Equal([Request(1).IdempotencyKey, Request(2).IdempotencyKey], rig.Offers.Select(offer => offer.IdempotencyKey));
        Assert.Equal([(Request(1).SourceDocumentId, nameof(InvalidOperationException))], rig.Failures);
    }

    [Fact]
    public async Task Without_the_draft_permission_or_without_a_waiting_document_nothing_is_offered()
    {
        var denied = new Rig(false, Request(1));
        var absent = new Rig(true);

        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.AuthorityDenied,
            (await denied.Service.RetryAsync(Request(1).SourceDocumentId)).Reason);
        Assert.Empty(await denied.Service.RetryAllAsync());
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Unavailable,
            (await absent.Service.RetryAsync(Request(1).SourceDocumentId)).Outcome);
        Assert.Empty(denied.Offers);
        Assert.Empty(absent.Offers);
    }

    private static AccountingSourceDocumentAdmissionRequestV1 Request(int number)
    {
        var id = Guid.Parse($"b0000000-0000-4000-8000-{number:D12}");
        var totals = new AccountingSourceDocumentTotalsV1("100", "20", "0", "120");
        return new(Company, "inbox.SENTETIK", "SENTETIK-original", null, $"SENTETIK-key-{number}",
            AccountingSourceDocumentKindsV1.SalesInvoice, id, id, 4, Actor, Actor, Actor, null, new DateOnly(2026, 12, 31), null,
            totals, totals, [new(1, "Steel", null, null, "20", "100", "20", "0")], "SENTETIK-INV");
    }

    private sealed class Rig : IAccountingWaitingSourceDocumentReadV1, IAccountingSourceDocumentAdmissionPortV1,
        IErpAuthorityRevalidationService, ICurrentUser, IAccountingWaitingSourceDocumentLogV1
    {
        private readonly bool granted;
        private readonly Dictionary<Guid, string> stored;

        public Rig(bool granted, params AccountingSourceDocumentAdmissionRequestV1[] requests)
        {
            this.granted = granted;
            stored = requests.ToDictionary(request => request.SourceDocumentId, AccountingWaitingSourceDocumentV1.Freeze);
            var company = new CompanyContext();
            company.Set(Company);
            var correlation = new CorrelationContext();
            correlation.Set("retry", null, "Web", null, null);
            Service = new(this, this, this, company, this, correlation, this);
        }

        public AccountingWaitingSourceDocumentRetryServiceV1 Service { get; }

        public List<AccountingSourceDocumentAdmissionRequestV1> Offers { get; } = [];

        public List<(Guid?, string)> Failures { get; } = [];

        public void OfferFailed(Guid? sourceDocumentId, string errorType) => Failures.Add((sourceDocumentId, errorType));

        public Guid StillWaiting { get; init; }

        public Guid Failing { get; init; }

        public bool IsAuthenticated => true;

        public string UserId => Actor.ToString("D");

        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };

        public bool CanAccessCompany(Guid companyId) => companyId == Company;

        public Task<string?> ReadHeldRequestAsync(Guid sourceDocumentId, CancellationToken cancellationToken = default) =>
            Task.FromResult(stored.GetValueOrDefault(sourceDocumentId));

        public Task<IReadOnlyList<Guid>> ListAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Guid>>([.. stored.Keys]);

        public Task<AccountingSourceDocumentAdmissionAnswerV1> AdmitAsync(AccountingSourceDocumentAdmissionRequestV1 request,
            CancellationToken cancellationToken = default)
        {
            Offers.Add(request);
            if (request.SourceDocumentId == Failing) throw new InvalidOperationException("SENTETIK store failure");
            return Task.FromResult(request.SourceDocumentId == StillWaiting
                ? AccountingSourceDocumentAdmissionAnswerV1.Refused(AccountingSourceDocumentAdmissionReasonsV1.MappingPending, retryable: true)
                : AccountingSourceDocumentAdmissionAnswerV1.Admitted(Guid.NewGuid(), false));
        }

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(granted && permission == NormalJournalPermissionNamesV1.DraftCreate
                ? new PermissionScope(true, true, new HashSet<string>(["SENTETIK"], StringComparer.Ordinal), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied);
    }
}
