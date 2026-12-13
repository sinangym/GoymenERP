using GoymenERP.Api.ReportingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Reporting.Domain;

namespace GoymenERP.Api.IntegrationTests;

public sealed class ReportingPartyAgingSourceTests
{
    private static readonly Guid Company = TestCompanyIds.CompanyA;
    private static readonly Guid Currency = Guid.NewGuid();
    private static readonly Guid OriginalParty = Guid.NewGuid();
    private static readonly Guid OriginalAccount = Guid.NewGuid();
    private static readonly Guid Beneficiary = Guid.NewGuid();
    private static readonly Guid BeneficiaryAccount = Guid.NewGuid();
    private static readonly DateOnly AsOf = new(2026,11,30);

    [Fact]
    public void Native_historical_positions_do_not_extend_the_existing_open_item_http_response()
    {
        var item = Item();
        using var json = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(item,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
        Assert.False(json.RootElement.TryGetProperty("historicalPositions", out _));
        Assert.Equal(2, item.HistoricalPositions!.Count);
    }

    [Fact]
    public async Task Dated_report_consumes_two_real_beneficiaries_of_one_source_without_repeating_its_initial_amount()
    {
        var item = Item(); var owner = new PositionsOwner(item);
        var result = await Source(owner).ReadAsOfAsync(Company, AsOf, true);
        Assert.Equal(ReportingSourceOutcomeV1.Found, result.Outcome);
        Assert.Equal(new[] { (OriginalParty, OriginalAccount, "25.25"), (Beneficiary, BeneficiaryAccount, "100.25") },
            result.Items.Select(value => (value.PartyId, value.CompanyAccountId, value.OutstandingAmount)).ToArray());
        Assert.All(result.Items, value => Assert.Equal((Currency, item.DueOn), (value.CurrencyId, value.DueOn)));
        Assert.Equal(1, owner.Calls); Assert.Equal(item.Id, owner.SourceId);
        Assert.False(result.WindowFull);
    }

    [Theory]
    [InlineData(FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable, true)]
    [InlineData(FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable, true)]
    [InlineData(FinanceOpenItemSourceKinds.OpeningReceivableInvoice, false)]
    [InlineData("sales.invoice", false)]
    public async Task Dated_report_flags_both_dishonoured_instrument_receivable_kinds_for_their_own_row(string sourceKind, bool flagged)
    {
        // P2-e3 (YOL-D115; SINAN-CEVAP 7655514554 item 2, YOL-D116): the "Karşılıksız evrak" row of the party aging.
        var item = Item() with { SourceKind = sourceKind };
        var result = await Source(new PositionsOwner(item)).ReadAsOfAsync(Company, AsOf, true);
        Assert.Equal(ReportingSourceOutcomeV1.Found, result.Outcome);
        Assert.All(result.Items, value => Assert.Equal(flagged, value.DishonouredInstrument));
        Assert.Equal(2, result.Items.Count);
    }

    [Theory]
    [InlineData("missing")][InlineData("duplicate")][InlineData("currency")][InlineData("identity")]
    public async Task Malformed_dated_positions_never_fall_back_to_the_source_aggregate(string fault)
    {
        var item = Item();
        item = fault switch
        {
            "missing" => item with { HistoricalPositions = null },
            "duplicate" => item with { HistoricalPositions = [item.HistoricalPositions![0], item.HistoricalPositions[0]] },
            "currency" => item with { HistoricalPositions = [new(OriginalParty, OriginalAccount, new(AmountDisclosure.Visible, new("125.50", Guid.NewGuid()))) ] },
            _ => item with { HistoricalPositions = [new(Guid.Empty, OriginalAccount, Money("125.50"))] },
        };
        var result = await Source(new PositionsOwner(item)).ReadAsOfAsync(Company, AsOf, true);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, result.Outcome); Assert.Empty(result.Items);
    }

    [Theory]
    [InlineData(ReadOutcome.Denied, ReportingSourceOutcomeV1.Denied)]
    [InlineData(ReadOutcome.Unavailable, ReportingSourceOutcomeV1.Unavailable)]
    public async Task Current_owner_authority_or_proof_refusal_releases_no_prior_positions(ReadOutcome outcome, ReportingSourceOutcomeV1 expected)
    {
        var result = await Source(new PositionsOwner(Item()) { Outcome = outcome }).ReadAsOfAsync(Company, AsOf, true);
        Assert.Equal(expected, result.Outcome); Assert.Empty(result.Items);
    }

    [Fact]
    public async Task An_owner_without_the_dated_position_contract_is_unavailable_without_using_today_or_legacy_asof()
    {
        var result = await Source(new UnsupportedOwner()).ReadAsOfAsync(Company, AsOf, true);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, result.Outcome); Assert.Empty(result.Items);
    }

    private static AmountView Money(string value) => new(AmountDisclosure.Visible, new(value, Currency));
    private static FinanceOpenItemViewV1 Item() => new(Guid.NewGuid(), Company, "sales.invoice", Guid.NewGuid(), Guid.NewGuid(),
        "1", OriginalParty, OriginalAccount, Currency, "4", new(2026,11,15), FinanceOpenItemStatusV1.Open,
        DateTimeOffset.UtcNow, Money("125.50"), Money("125.50"), FinanceOpenItemDirectionV1.Receivable,
        [new(OriginalParty, OriginalAccount, Money("25.25")), new(Beneficiary, BeneficiaryAccount, Money("100.25"))]);
    private static ReportingFinancePartyAgingSourceV1 Source(IFinanceOpenItemReadServiceV1 owner)
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(owner, company, new User(), new CorrelationContext());
    }
    private sealed class User : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string UserId => "SENTETIK-reader";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid id) => AllowedCompanyIds.Contains(id);
    }
    private class UnsupportedOwner : IFinanceOpenItemReadServiceV1
    {
        public Task<ReadResult<FinanceOpenItemPageV1>> ListAuthorizedAsync(FinanceContext context, SourceListRequest request, CancellationToken token) => throw new InvalidOperationException("Today's balances must not be queried.");
        public Task<ReadResult<FinanceOpenItemViewV1>> DetailAuthorizedAsync(FinanceContext context, Guid id, CancellationToken token) => throw new NotSupportedException();
        public Task<ReadResult<FinanceOpenItemPageV1>> ListAsOfAuthorizedAsync(FinanceContext context, DateOnly asOf, FinanceOpenItemDirectionV1 direction,
            SourceListRequest request, CancellationToken token) => throw new InvalidOperationException("Legacy single-beneficiary projection must not substitute for real positions.");
    }
    private sealed class PositionsOwner(FinanceOpenItemViewV1 item) : UnsupportedOwner, IFinanceOpenItemReadServiceV1
    {
        public ReadOutcome Outcome { get; init; } = ReadOutcome.Found;
        public int Calls { get; private set; }
        public Guid SourceId => item.Id;
        public Task<ReadResult<FinanceOpenItemPageV1>> ListPositionsAsOfAuthorizedAsync(FinanceContext context, DateOnly asOf,
            FinanceOpenItemDirectionV1 direction, SourceListRequest request, CancellationToken token)
        {
            Assert.Equal((Company, "SENTETIK-reader", AsOf, FinanceOpenItemDirectionV1.Receivable), (context.CompanyId, context.ActorId, asOf, direction));
            Calls++;
            return Task.FromResult(new ReadResult<FinanceOpenItemPageV1>(Outcome, Outcome == ReadOutcome.Found ? new(Company, [item], null) : null));
        }
    }
}
