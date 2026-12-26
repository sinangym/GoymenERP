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

    [Theory]
    [InlineData("4200.50", "4200.50")]
    [InlineData(null, "")]
    [InlineData("0", "")]
    [InlineData("4.200,50", "")]
    public async Task A_held_foreign_movement_is_offered_with_Finances_TL_amount_once_there_is_one(string? known, string offered)
    {
        var held = Request(1) with
        {
            DocumentKind = AccountingSourceDocumentKindsV1.PartyPayment, Lines = [], DocumentTotals = new("100", "0", "0", "100"),
            FunctionalTotals = new("", "", "", ""), Finance = new("bank", Actor, null, null, null, null, null),
        };
        var rig = new Rig(true, held, Request(2)) { TlAmount = known };

        await rig.Service.RetryAsync(held.SourceDocumentId);
        await rig.Service.RetryAsync(Request(2).SourceDocumentId);

        Assert.Equal((offered, held.IdempotencyKey, held.DocumentTotals), (rig.Offers[0].FunctionalTotals.Payable, rig.Offers[0].IdempotencyKey, rig.Offers[0].DocumentTotals));
        Assert.Equal((held.DocumentKind, held.InvoiceId, 4L), Assert.Single(rig.TlReads));
    }

    [Fact]
    public async Task A_held_foreign_movement_is_offered_with_the_rate_that_came_with_its_TL_amount()
    {
        var held = Request(1) with
        {
            DocumentKind = AccountingSourceDocumentKindsV1.PartyPayment, Lines = [], FunctionalTotals = new("", "", "", ""),
            Finance = new("bank", Actor, null, null, null, null, null),
        };
        var rate = new AccountingFinanceRateV1("42.005", new(2026, 11, 6), "tcmb-forex-selling", AccountingFinanceRateV1.SettingsRate);
        var rig = new Rig(true, held) { TlAmount = "4200.50", Rate = rate };

        await rig.Service.RetryAsync(held.SourceDocumentId);

        Assert.Equal(("4200.50", rate), (Assert.Single(rig.Offers).FunctionalTotals.Payable, rig.Offers[0].Finance!.Rate));
        Assert.Single(rig.TlReads);
    }

    [Fact]
    public async Task Without_the_Finance_reader_a_held_foreign_movement_is_offered_unchanged_so_it_keeps_waiting_visibly()
    {
        var held = Request(1) with
        {
            DocumentKind = AccountingSourceDocumentKindsV1.PartyPayment, Lines = [], FunctionalTotals = new("", "", "", ""),
            Finance = new("bank", Actor, null, null, null, null, null),
        };
        var rig = new Rig(true, held) { StillWaiting = held.SourceDocumentId, Unwired = true, TlAmount = "4200" };

        var answer = await rig.Vouchers.RetryWaitingAsync(held.SourceDocumentId, "SENTETIK-1");

        Assert.Equal("waiting", answer.Resource!.Outcome);
        Assert.Equal("", Assert.Single(rig.Offers).FunctionalTotals.Payable);
        Assert.Empty(rig.TlReads);
    }

    /// <summary>A bank receipt's event does not state its POS commission, so a total alone must not turn it into a voucher.</summary>
    [Fact]
    public async Task A_held_bank_receipt_is_never_completed_with_a_total_alone()
    {
        var held = Request(1) with
        {
            DocumentKind = AccountingSourceDocumentKindsV1.PartyBankReceipt, Lines = [], FunctionalTotals = new("", "", "", ""),
            Finance = new("bank", Actor, null, null, null, null, null),
        };
        var rig = new Rig(true, held) { TlAmount = "4200" };

        await rig.Service.RetryAsync(held.SourceDocumentId);

        Assert.Equal("", Assert.Single(rig.Offers).FunctionalTotals.Payable);
        Assert.Empty(rig.TlReads);
    }

    private static AccountingSourceDocumentAdmissionRequestV1 Request(int number)
    {
        var id = Guid.Parse($"b0000000-0000-4000-8000-{number:D12}");
        var totals = new AccountingSourceDocumentTotalsV1("100", "20", "0", "120");
        return new(Company, "inbox.SENTETIK", "SENTETIK-original", null, $"SENTETIK-key-{number}",
            AccountingSourceDocumentKindsV1.SalesInvoice, id, id, 4, Actor, Actor, Actor, null, new DateOnly(2026, 12, 31), null,
            totals, totals, [new(1, "Steel", null, null, "20", "100", "20", "0")], "SENTETIK-INV");
    }

    [Fact]
    public async Task A_persons_retry_answers_the_draft_once_and_the_same_key_offers_nothing_again()
    {
        var rig = new Rig(true, Request(1), Request(2));
        var id = Request(1).SourceDocumentId;

        var first = await rig.Vouchers.RetryWaitingAsync(id, "SENTETIK-1");
        var again = await rig.Vouchers.RetryWaitingAsync(id, "SENTETIK-1");
        var other = await rig.Vouchers.RetryWaitingAsync(Request(2).SourceDocumentId, "SENTETIK-1");

        Assert.Equal((AccountingApiStatus.Ok, "drafted", false), (first.Status, first.Resource!.Outcome, first.IsReplay));
        Assert.True(again.IsReplay);
        Assert.Equal(first.Resource, again.Resource);
        Assert.Equal((AccountingApiStatus.Conflict, AccountingApiCodes.IdempotencyConflict), (other.Status, other.Code));
        Assert.Single(rig.Offers);
        // The person is named before the offer, once per offer: neither the replay nor the refused key asked for one.
        Assert.Equal((id, Actor.ToString("D"), NormalJournalPermissionNamesV1.DraftCreate, 0), Assert.Single(rig.Requested));
    }

    [Fact]
    public async Task A_persons_retry_says_why_the_document_still_waits_and_records_nothing_when_it_is_not_offered()
    {
        var rig = new Rig(true, Request(1), Request(2)) { StillWaiting = Request(1).SourceDocumentId, Closed = Request(2).SourceDocumentId };

        var waiting = (await rig.Vouchers.RetryWaitingAsync(Request(1).SourceDocumentId, "SENTETIK-1")).Resource!;
        Assert.Equal(("waiting", AccountingSourceDocumentAdmissionReasonsV1.MappingPending, (Guid?)null),
            (waiting.Outcome, waiting.ReasonCode, waiting.VoucherDraftId));
        Assert.Equal(AccountingApiStatus.Unavailable, (await rig.Vouchers.RetryWaitingAsync(Request(2).SourceDocumentId, "SENTETIK-2")).Status);
        Assert.Equal(AccountingApiStatus.NotFound, (await rig.Vouchers.RetryWaitingAsync(Guid.NewGuid(), "SENTETIK-3")).Status);
        Assert.Equal(AccountingApiStatus.Invalid, (await rig.Vouchers.RetryWaitingAsync(Request(1).SourceDocumentId, " ")).Status);
        Assert.Equal(AccountingApiStatus.Denied, (await new Rig(false, Request(1)).Vouchers.RetryWaitingAsync(Request(1).SourceDocumentId, "SENTETIK-4")).Status);
        Assert.Single(rig.Recorded);
        Assert.Equal([Request(1).SourceDocumentId, Request(2).SourceDocumentId], rig.Requested.Select(request => request.Document));
    }

    [Theory]
    [InlineData(true, "cost-proposed", AccountingWaitingInventoryCostV1.Proposed)]
    [InlineData(false, "waiting", AccountingWaitingInventoryCostV1.CostUnavailable)]
    public async Task A_persons_retry_of_a_held_sales_cost_goes_to_the_cost_queue_and_never_answers_a_voucher_draft(bool proposed, string outcome, string reason)
    {
        var rig = new Rig(true, Request(1)) { Cost = (Guid.NewGuid(), new(proposed, reason)) };

        var first = await rig.Vouchers.RetryWaitingAsync(rig.Cost.Id, "SENTETIK-1");
        var again = await rig.Vouchers.RetryWaitingAsync(rig.Cost.Id, "SENTETIK-1");

        Assert.Equal((outcome, reason, (Guid?)null), (first.Resource!.Outcome, first.Resource.ReasonCode, first.Resource.VoucherDraftId));
        Assert.True(again.IsReplay);
        Assert.Equal(first.Resource, again.Resource);
        Assert.Equal("drafted", (await rig.Vouchers.RetryWaitingAsync(Request(1).SourceDocumentId, "SENTETIK-2")).Resource!.Outcome);
        Assert.Single(rig.Offers);
    }

    private sealed class Rig : IAccountingWaitingSourceDocumentReadV1, IAccountingSourceDocumentAdmissionPortV1,
        IErpAuthorityRevalidationService, ICurrentUser, IAccountingWaitingSourceDocumentLogV1, IAccountingCommandLog,
        IAccountingWaitingInventoryCostStoreV1, IAccountingWaitingRetryAuditV1, IAccountingFinanceMovementTlReadV1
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
            service = new(() => new(this, this, this, company, this, correlation, this, Unwired ? null : this));
            vouchers = new(() => new(null!, this, this, company, this, correlation, Service, this, this));
        }

        private readonly Lazy<AccountingWaitingSourceDocumentRetryServiceV1> service;
        private readonly Lazy<AccountingSourceVoucherServiceV1> vouchers;

        /// <summary>A host that never connected Finance's TL amount.</summary>
        public bool Unwired { get; init; }

        public AccountingWaitingSourceDocumentRetryServiceV1 Service => service.Value;

        public AccountingSourceVoucherServiceV1 Vouchers => vouchers.Value;

        public (Guid Id, AccountingWaitingInventoryCostAnswerV1? Answer) Cost { get; init; }

        public List<(Guid Document, string Person, string Permission, int OffersBefore)> Requested { get; } = [];

        public Task<bool> RecordRequestAsync(Guid sourceDocumentId, AccountingCommandMetadata person, CancellationToken cancellationToken = default)
        {
            if (sourceDocumentId != Cost.Id && !stored.ContainsKey(sourceDocumentId)) return Task.FromResult(false);
            Requested.Add((sourceDocumentId, person.ActorId, person.PermissionCode, Offers.Count));
            return Task.FromResult(true);
        }

        public Task<AccountingWaitingInventoryCostAnswerV1?> OfferAsync(Guid sourceDocumentId, CancellationToken cancellationToken = default) =>
            Task.FromResult(sourceDocumentId == Cost.Id ? Cost.Answer : null);

        public List<AccountingCommandRecord> Recorded { get; } = [];

        public string? TlAmount { get; init; }

        public List<(string Kind, Guid Source, long Version)> TlReads { get; } = [];

        public AccountingFinanceRateV1? Rate { get; init; }

        async Task<AccountingFinanceKnownTlV1> IAccountingFinanceMovementTlReadV1.ReadKnownTlAsync(Guid companyId, string documentKind, Guid sourceId,
            long sourceVersion, CancellationToken cancellationToken) =>
            new(await ReadTlAmountAsync(companyId, documentKind, sourceId, sourceVersion, cancellationToken), Rate);

        public Task<string?> ReadTlAmountAsync(Guid companyId, string documentKind, Guid sourceId, long sourceVersion,
            CancellationToken cancellationToken = default)
        {
            TlReads.Add((documentKind, sourceId, sourceVersion));
            return Task.FromResult(TlAmount);
        }

        public Guid Closed { get; init; }

        public Task<AccountingCommandRecord?> FindCommandAsync(string commandName, string keyHash, CancellationToken cancellationToken = default) =>
            Task.FromResult(Recorded.SingleOrDefault(record => record.CommandName == commandName && record.IdempotencyKeyHash == keyHash));

        public Task RecordCommandAsync(AccountingCommandRecord record, CancellationToken cancellationToken = default)
        {
            Recorded.Add(record);
            return Task.CompletedTask;
        }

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
            if (request.SourceDocumentId == Closed) return Task.FromResult(AccountingSourceDocumentAdmissionAnswerV1.Unavailable);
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
