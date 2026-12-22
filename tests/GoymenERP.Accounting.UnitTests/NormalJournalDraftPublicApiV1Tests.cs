using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;

namespace GoymenERP.Accounting.UnitTests;

public sealed class NormalJournalDraftPublicApiV1Tests
{
    private static readonly Guid Company = Guid.Parse("f1000000-0000-4000-8000-000000000001");
    private static readonly Guid Actor = Guid.Parse("f1000000-0000-4000-8000-000000000002");
    private static readonly Guid Draft = Guid.Parse("f1000000-0000-4000-8000-000000000003");
    private static readonly Guid Source = Guid.Parse("f1000000-0000-4000-8000-000000000004");
    private static readonly Guid Debit = Guid.Parse("f1000000-0000-4000-8000-000000000005");
    private static readonly Guid Credit = Guid.Parse("f1000000-0000-4000-8000-000000000006");
    private static readonly Guid Currency = Guid.Parse("f1000000-0000-4000-8000-000000000007");

    [Fact]
    public async Task Missing_real_server_source_fails_closed_without_calling_the_lifecycle()
    {
        var lifecycle = new CapturingLifecycle();
        var service = Service(lifecycle, new UnavailableNormalJournalDraftServerSourceProviderV1());

        var result = await service.CreateAsync(Request(ServerSource()), "source-missing");

        Assert.Equal(AccountingApiStatus.Unavailable, result.Status);
        Assert.Null(lifecycle.Created);
    }

    [Fact]
    public async Task Public_fields_are_bound_to_the_exact_server_rule_without_accepting_mapping_metadata()
    {
        var lifecycle = new CapturingLifecycle();
        var source = ServerSource();
        var service = Service(lifecycle, new FixedSource(source));

        var result = await service.CreateAsync(Request(source), "create-1");

        Assert.Equal(AccountingApiStatus.Created, result.Status);
        var created = Assert.IsType<NormalJournalDraftV1>(lifecycle.Created);
        Assert.Equal(Company, created.CompanyId);
        Assert.Equal(Actor, created.PreparedByUserId);
        Assert.Equal(1, created.Version);
        Assert.Same(source.Rule, created.Rule);
        Assert.Equal(Currency, created.Request.CurrencyId);
        Assert.Equal("approved-purpose", created.Request.Source.PostingPurpose);
        Assert.Equal("approved-rule-v1", created.Request.PostingRuleVersion);
        Assert.Collection(created.Request.Lines,
            line => Assert.Equal(("approved-debit", PostingSide.Debit, 10.25m),
                (line.MappingKey, line.Side, line.Amount)),
            line => Assert.Equal(("approved-credit", PostingSide.Credit, 10.25m),
                (line.MappingKey, line.Side, line.Amount)));
    }

    [Theory]
    [InlineData("1e2")]
    [InlineData("+1")]
    [InlineData("1,00")]
    [InlineData("0")]
    public async Task Non_lossless_or_non_positive_amount_text_is_refused_before_source_resolution(string amount)
    {
        var provider = new CountingSource(ServerSource());
        var service = Service(new CapturingLifecycle(), provider);
        var request = Request(ServerSource()) with
        {
            Lines =
            [
                new CreateNormalJournalDraftLineRequestV1(Debit, "Debit", amount),
                new CreateNormalJournalDraftLineRequestV1(Credit, "Credit", "10.25"),
            ],
        };

        var result = await service.CreateAsync(request, "invalid-amount");

        Assert.Equal(AccountingApiStatus.Invalid, result.Status);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task Stale_preparation_is_refused_before_lifecycle_write()
    {
        var lifecycle = new CapturingLifecycle();
        var source = ServerSource();
        var service = Service(lifecycle, new FixedSource(source));
        var request = Request(source) with { ExpectedPreparationVersion = new string('b', 64) };

        var result = await service.CreateAsync(request, "stale-preparation");

        Assert.Equal(AccountingApiStatus.Conflict, result.Status);
        Assert.Equal(NormalJournalDraftPreparationCodesV1.VersionConflict, result.Code);
        Assert.Null(lifecycle.Created);
    }

    [Fact]
    public async Task Stored_v2_replay_returns_before_current_source_resolution()
    {
        var source = ServerSource();
        var lifecycle = new CapturingLifecycle
        {
            Replay = new AccountingApiResult<NormalJournalDraftViewV1>(
                AccountingApiStatus.Created, null, true, null),
        };
        var provider = new CountingSource(source);
        var service = Service(lifecycle, provider);

        var result = await service.CreateAsync(Request(source), "stored-replay");

        Assert.Equal(AccountingApiStatus.Created, result.Status);
        Assert.True(result.IsReplay);
        Assert.Equal(0, provider.Calls);
    }

    [Theory]
    [InlineData("200")]
    [InlineData("99.99")]
    [InlineData("100.01")]
    [InlineData("100.00000000000000000000000000001")]
    public async Task Balanced_draft_cannot_change_the_exact_recorded_expense_or_transfer_amount(string amount)
    {
        var source = ServerSource() with { ExactSourceAmount = "100.00" };
        var lifecycle = new CapturingLifecycle();
        var request = Request(source) with { Lines = [new(Debit, "Debit", amount), new(Credit, "Credit", amount)] };
        var result = await Service(lifecycle, new FixedSource(source)).CreateAsync(request, "exact-source-mismatch");
        Assert.Equal(AccountingApiStatus.Unprocessable, result.Status);
        Assert.Equal("accounting_normal_journal_source_amount_mismatch", result.Code);
        Assert.Null(lifecycle.Created);
    }

    [Fact]
    public async Task Exact_owner_amount_is_accepted_without_conversion_or_rounding()
    {
        var source = ServerSource() with { ExactSourceAmount = "100.00" };
        var lifecycle = new CapturingLifecycle();
        var request = Request(source) with { Lines = [new(Debit, "Debit", "100.00"), new(Credit, "Credit", "100")] };
        var result = await Service(lifecycle, new FixedSource(source)).CreateAsync(request, "exact-source-match");
        Assert.Equal(AccountingApiStatus.Created, result.Status);
        Assert.Equal((100m, 100m), (lifecycle.Created!.TotalDebit, lifecycle.Created.TotalCredit));
        Assert.Equal(Currency, lifecycle.Created.Request.CurrencyId);
    }

    [Theory]
    [InlineData("980", "20", "1000", true)]
    [InlineData("980", "0.01", "980.01", false)]
    [InlineData("880", "20", "900", false)]
    public async Task A_pos_collection_of_1000_accepts_bank_net_plus_commission_only_when_they_total_the_gross(
        string bankNet, string commission, string customer, bool accepted)
    {
        var expense = Guid.NewGuid();
        var at = DateTimeOffset.Parse("2026-09-24T12:00:00Z");
        var mirror = new AccountPlanMirrorV1(Company, "SENTETIK-pos-plan", new string('a', 64), Actor, at,
            [new(new(Company, Debit), "SENTETIK-1", "Bank"), new(new(Company, Credit), "SENTETIK-2", "Customer"),
                new(new(Company, expense), "SENTETIK-3", "Commission")]);
        var rule = new NormalJournalPostingRuleV1(mirror, "SENTETIK-pos-receipt", "1", Actor, at,
            [new("SENTETIK-bank", PostingSide.Debit, new(Company, Debit)),
                new("SENTETIK-commission", PostingSide.Debit, new(Company, expense)),
                new("SENTETIK-customer", PostingSide.Credit, new(Company, Credit))]);
        var source = new NormalJournalDraftServerSourceV1(rule, Currency, "2", "SENTETIK-owner-profile", "1", "1000");
        var lifecycle = new CapturingLifecycle();
        var request = Request(source) with
        {
            Lines = [new(Debit, "Debit", bankNet), new(expense, "Debit", commission), new(Credit, "Credit", customer)],
        };

        var result = await Service(lifecycle, new FixedSource(source)).CreateAsync(request, "pos-gross");

        Assert.Equal(accepted ? AccountingApiStatus.Created : AccountingApiStatus.Unprocessable, result.Status);
        Assert.Equal(accepted ? null : NormalJournalDraftPreparationCodesV1.SourceAmountMismatch, result.Code);
        Assert.Equal(accepted, lifecycle.Created is not null);
    }

    [Theory]
    [InlineData("900", false)]
    [InlineData("1000", true)]
    public async Task A_1000_receipt_refuses_a_balanced_900_voucher(string amount, bool accepted)
    {
        var source = ServerSource() with { ExactSourceAmount = "1000" };
        var lifecycle = new CapturingLifecycle();
        var request = Request(source) with { Lines = [new(Debit, "Debit", amount), new(Credit, "Credit", amount)] };

        var result = await Service(lifecycle, new FixedSource(source)).CreateAsync(request, "receipt-total");

        Assert.Equal(accepted ? AccountingApiStatus.Created : AccountingApiStatus.Unprocessable, result.Status);
        Assert.Equal(accepted, lifecycle.Created is not null);
    }

    [Fact]
    public async Task Re_read_source_amount_change_invalidates_preparation_before_any_write()
    {
        var shown = ServerSource() with { ExactSourceAmount = "100.00" };
        var current = shown with { ExactSourceAmount = "101.00" };
        var lifecycle = new CapturingLifecycle();
        var result = await Service(lifecycle, new FixedSource(current)).CreateAsync(Request(shown), "exact-source-changed");
        Assert.Equal(AccountingApiStatus.Conflict, result.Status);
        Assert.Equal(NormalJournalDraftPreparationCodesV1.VersionConflict, result.Code);
        Assert.Null(lifecycle.Created);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Approved_exchange_cannot_shift_a_balanced_amount_between_carrying_and_gain(bool shift)
    {
        var gain = Guid.NewGuid(); var at = DateTimeOffset.Parse("2026-09-24T12:00:00Z");
        var debit = new AccountRef(Company, Debit); var credit = new AccountRef(Company, Credit); var gainAccount = new AccountRef(Company, gain);
        var mirror = new AccountPlanMirrorV1(Company, "SENTETIK-exchange-plan", new string('a', 64), Actor, at,
            [new(debit, "SENTETIK-1", "Target"), new(credit, "SENTETIK-2", "Source"), new(gainAccount, "SENTETIK-3", "Gain")]);
        var rule = new NormalJournalPostingRuleV1(mirror, "SENTETIK-approved-exchange", "1", Actor, at,
            [new(CashExchangeJournalAmountsV1.TargetReceipt, PostingSide.Debit, debit),
             new(CashExchangeJournalAmountsV1.SourceCarrying, PostingSide.Credit, credit),
             new(CashExchangeJournalAmountsV1.RealizedGain, PostingSide.Credit, gainAccount)]);
        var source = new NormalJournalDraftServerSourceV1(rule, Currency, "2", "SENTETIK-owner-profile", "1", "3300",
            CashExchangeJournalAmountsV1.TryCreate("3100", "3300"));
        var lifecycle = new CapturingLifecycle();
        var request = Request(source) with { Lines = [new(Debit, "Debit", "3300"),
            new(Credit, "Credit", shift ? "3200" : "3100"), new(gain, "Credit", shift ? "100" : "200")] };
        var result = await Service(lifecycle, new FixedSource(source)).CreateAsync(request, "exchange-exact-components");
        Assert.Equal(shift ? AccountingApiStatus.Unprocessable : AccountingApiStatus.Created, result.Status);
        if (shift) { Assert.Equal(NormalJournalDraftPreparationCodesV1.SourceAmountMismatch, result.Code); Assert.Null(lifecycle.Created); }
        else { Assert.NotNull(lifecycle.Created); Assert.Equal(3300m, lifecycle.Created.TotalDebit); }
        var changed = source with { ExactSourceLines = CashExchangeJournalAmountsV1.TryCreate("3200", "3300") };
        var stale = await Service(new CapturingLifecycle(), new FixedSource(changed)).CreateAsync(request, "exchange-changed-source");
        Assert.Equal(AccountingApiStatus.Conflict, stale.Status);
    }

    private static NormalJournalDraftPublicServiceV1 Service(
        INormalJournalDraftLifecycleV1 lifecycle,
        INormalJournalDraftServerSourceProviderV1 provider)
    {
        var company = new CompanyContext();
        company.Set(Company);
        return new NormalJournalDraftPublicServiceV1(
            lifecycle,
            provider,
            new NormalJournalPermissionBindingV1(),
            new GrantedAuthority(),
            company,
            new FixedUser(),
            new FixedTimeProvider());
    }

    private static CreateNormalJournalDraftRequestV1 Request(NormalJournalDraftServerSourceV1 source) => new(
        Draft,
        Source,
        new DateOnly(2026, 9, 24),
        new DateOnly(2026, 9, 24),
        null,
        NormalJournalDraftSourcePreparationV1.TryCreate(Company, Source, source)!.PreparationVersion,
        [
            new CreateNormalJournalDraftLineRequestV1(Debit, "Debit", "10.25"),
            new CreateNormalJournalDraftLineRequestV1(Credit, "Credit", "10.25"),
        ]);

    private static NormalJournalDraftServerSourceV1 ServerSource()
    {
        var at = DateTimeOffset.Parse("2026-09-24T12:00:00Z");
        var debit = new AccountRef(Company, Debit);
        var credit = new AccountRef(Company, Credit);
        var mirror = new AccountPlanMirrorV1(Company, "mikro-approved-v1", new string('a', 64), Actor, at,
        [
            new AccountPlanMirrorRowV1(debit, "SYNTHETIC-001", "Synthetic debit"),
            new AccountPlanMirrorRowV1(credit, "SYNTHETIC-002", "Synthetic credit"),
        ]);
        var rule = new NormalJournalPostingRuleV1(mirror, "approved-purpose", "approved-rule-v1", Actor, at,
        [
            new NormalJournalMappingV1("approved-debit", PostingSide.Debit, debit),
            new NormalJournalMappingV1("approved-credit", PostingSide.Credit, credit),
        ]);
        return new NormalJournalDraftServerSourceV1(rule, Currency, "2", "finance-profile", "7");
    }

    private sealed class FixedSource(NormalJournalDraftServerSourceV1 source)
        : INormalJournalDraftServerSourceProviderV1
    {
        public Task<NormalJournalDraftServerSourceV1?> ResolveAsync(
            Guid companyId, Guid sourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<NormalJournalDraftServerSourceV1?>(source);
    }

    private sealed class CountingSource(NormalJournalDraftServerSourceV1 source)
        : INormalJournalDraftServerSourceProviderV1
    {
        public int Calls { get; private set; }
        public Task<NormalJournalDraftServerSourceV1?> ResolveAsync(
            Guid companyId, Guid sourceId, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult<NormalJournalDraftServerSourceV1?>(source);
        }
    }

    private sealed class CapturingLifecycle : INormalJournalDraftLifecycleV1
    {
        public NormalJournalDraftV1? Created { get; private set; }
        public AccountingApiResult<NormalJournalDraftViewV1>? Replay { get; init; }

        public Task<AccountingApiResult<NormalJournalDraftViewV1>> CreateAsync(
            NormalJournalDraftV1? draft, string idempotencyKey, CancellationToken cancellationToken = default)
        {
            Created = draft;
            return Task.FromResult(new AccountingApiResult<NormalJournalDraftViewV1>(
                AccountingApiStatus.Created, null, false, null));
        }

        public Task<AccountingApiResult<NormalJournalDraftViewV1>?> TryReplayPreparedCreateAsync(
            NormalJournalPreparedCreateCommandV2 command,
            string idempotencyKey,
            CancellationToken cancellationToken = default) => Task.FromResult(Replay);

        public Task<AccountingApiResult<NormalJournalDraftViewV1>> CreatePreparedAsync(
            NormalJournalDraftV1? draft,
            NormalJournalPreparedCreateCommandV2 command,
            string idempotencyKey,
            CancellationToken cancellationToken = default) => CreateAsync(draft, idempotencyKey, cancellationToken);

        public Task<AccountingApiResult<NormalJournalDraftViewV1>> ReadAsync(
            Guid draftId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<AccountingApiResult<NormalJournalDraftViewV1>> ApproveAsync(
            Guid draftId, long expectedVersion, Guid periodId, string idempotencyKey,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class GrantedAuthority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(
            string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PermissionScope(true, true, new HashSet<string>(["ACC-V1"]),
                new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
    }

    private sealed class FixedUser : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string UserId => Actor.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid>([Company]);
        public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.Parse("2026-09-24T13:00:00Z");
    }
}
