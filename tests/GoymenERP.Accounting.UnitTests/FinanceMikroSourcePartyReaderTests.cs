using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// İP-17 K1b (#1189 7884027915 item 3): the real Finance source Cari reader of the Mikro export, over SENTETIK doubles of the
/// Finance manual receipt contract and Accounting's kind catalog. Only a recorded manual receipt answers a party; a denial is
/// Denied, a failure Unavailable, a missing or foreign source never a party, and a context change between awaits a denial.
/// </summary>
public sealed class FinanceMikroSourcePartyReaderTests
{
    internal static readonly Guid Company = Guid.Parse("a1720000-0000-4000-8000-00000000000a");
    internal static readonly Guid Actor = Guid.Parse("a1720000-0000-4000-8000-0000000000ac");
    private static readonly Guid Source = Guid.Parse("a1720000-0000-4000-8000-0000000005a1");
    private static readonly Guid Party = Guid.Parse("a1720000-0000-4000-8000-0000000000aa");

    [Fact]
    public async Task A_recorded_manual_receipt_answers_its_party()
    {
        var finance = new Receipts { Answer = _ => Found(Source, Company, Party) };
        var answer = await Reader(finance).ReadAsync(Company, [Source]);
        Assert.Equal(AccountingMikroPartyCodeOutcomeV1.Found, answer.Outcome);
        Assert.Equal(Party, Assert.Single(answer.Items).PartyId);
        Assert.Equal((Company, Actor.ToString("D")), (finance.Context!.CompanyId, finance.Context.ActorId));
    }

    [Fact]
    public async Task A_source_of_another_kind_or_unnamed_is_never_read_from_finance_and_has_no_party()
    {
        var finance = new Receipts { Answer = _ => Found(Source, Company, Party) };
        foreach (var kind in new string?[] { NormalJournalSourceKindsV1.RecordedExpensePayment, NormalJournalSourceKindsV1.RecordedCashTransfer,
            NormalJournalSourceKindsV1.RecordedCreditMovement, null })
        {
            var answer = await Reader(finance, kind).ReadAsync(Company, [Source]);
            Assert.Equal((AccountingMikroPartyCodeOutcomeV1.Found, (Guid?)null), (answer.Outcome, Assert.Single(answer.Items).PartyId));
            // İP-17 K1c (Sinan karar 2): only an unnamed kind says so; a named kind without a party contract is named.
            Assert.Equal(kind is not null, Assert.Single(answer.Items).KindNamed);
        }

        Assert.Equal(0, finance.Calls);
    }

    [Fact]
    public async Task A_missing_receipt_has_no_party()
    {
        var answer = await Reader(new Receipts { Answer = _ => new(ReadOutcome.NotFound, null) }).ReadAsync(Company, [Source]);
        Assert.Equal((AccountingMikroPartyCodeOutcomeV1.Found, (Guid?)null, true),
            (answer.Outcome, Assert.Single(answer.Items).PartyId, answer.Items[0].KindNamed));
    }

    [Fact]
    public async Task A_denied_finance_read_is_denied_and_an_unavailable_or_failing_one_is_unavailable()
    {
        Assert.Equal(AccountingMikroPartyCodeOutcomeV1.Denied,
            (await Reader(new Receipts { Answer = _ => new(ReadOutcome.Denied, null) }).ReadAsync(Company, [Source])).Outcome);
        Assert.Equal(AccountingMikroPartyCodeOutcomeV1.Unavailable,
            (await Reader(new Receipts { Answer = _ => new(ReadOutcome.Unavailable, null) }).ReadAsync(Company, [Source])).Outcome);
        Assert.Equal(AccountingMikroPartyCodeOutcomeV1.Unavailable,
            (await Reader(new Receipts { Answer = _ => throw new InvalidOperationException("SENTETIK") }).ReadAsync(Company, [Source])).Outcome);
    }

    [Fact]
    public async Task A_found_receipt_of_another_company_or_id_or_without_a_party_is_refused_never_used()
    {
        var other = Guid.Parse("a1720000-0000-4000-8000-00000000000b");
        foreach (var detail in new[] { Found(Source, other, Party), Found(Guid.NewGuid(), Company, Party), Found(Source, Company, Guid.Empty) })
        {
            var answer = await Reader(new Receipts { Answer = _ => detail }).ReadAsync(Company, [Source]);
            Assert.Equal(AccountingMikroPartyCodeOutcomeV1.Unavailable, answer.Outcome);
            Assert.Empty(answer.Items);
        }
    }

    [Fact]
    public async Task A_company_or_actor_change_during_an_await_is_a_denial()
    {
        var company = new CompanyContext();
        company.Set(Company);
        var user = new User();
        var finance = new Receipts
        {
            Answer = _ =>
            {
                user.Id = Guid.NewGuid().ToString("D");
                return Found(Source, Company, Party);
            },
        };
        Assert.Equal(AccountingMikroPartyCodeOutcomeV1.Denied,
            (await Reader(finance, company: company, user: user).ReadAsync(Company, [Source])).Outcome);

        var moving = new MovingCompany { CompanyId = Company };
        var kinds = new Kinds(NormalJournalSourceKindsV1.RecordedManualReceipt) { OnResolve = () => moving.CompanyId = Guid.NewGuid() };
        var untouched = new Receipts { Answer = _ => Found(Source, Company, Party) };
        Assert.Equal(AccountingMikroPartyCodeOutcomeV1.Denied,
            (await Reader(untouched, kinds: kinds, company: moving).ReadAsync(Company, [Source])).Outcome);
        Assert.Equal(0, untouched.Calls);

        // A request for another company than the resolved one is denied before any read.
        Assert.Equal(AccountingMikroPartyCodeOutcomeV1.Denied,
            (await Reader(untouched).ReadAsync(Guid.Parse("a1720000-0000-4000-8000-00000000000b"), [Source])).Outcome);
        Assert.Equal(0, untouched.Calls);
    }

    internal static FinanceMikroSourcePartyReaderV1 Reader(Receipts receipts, string? kind = NormalJournalSourceKindsV1.RecordedManualReceipt,
        Kinds? kinds = null, ICompanyContext? company = null, User? user = null, Guid? companyId = null)
    {
        if (company is null)
        {
            var resolved = new CompanyContext();
            resolved.Set(companyId ?? Company);
            company = resolved;
        }

        var correlation = new CorrelationContext();
        correlation.Set("SENTETIK-ip17b-reader", null, "UnitTest", null, null);
        return new FinanceMikroSourcePartyReaderV1(kinds ?? new Kinds(kind), receipts, company, user ?? new User(), correlation);
    }

    internal static ReadResult<SourceDetail> Found(Guid id, Guid company, Guid party) => new(ReadOutcome.Found, new SourceDetail(
        new SourceSummary(id, company, "SENTETIK-T-1", "1", SourceStage.Recorded, party, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            new(2026, 12, 10), null, new AmountView(AmountDisclosure.Visible, new MoneyText("100", Guid.NewGuid()))),
        new ProfileReference("SENTETIK", "1"), null, null, DateTimeOffset.UtcNow, null, null,
        new UnallocatedView(AllocationKnowledge.Known, new AmountView(AmountDisclosure.Visible, new MoneyText("0", Guid.NewGuid())))));

    internal sealed class Kinds(string? kind) : IApprovedNormalJournalSourceKindCatalogV1
    {
        public Action? OnResolve { get; init; }

        public Task<string?> ResolveKindAsync(Guid companyId, Guid sourceId, CancellationToken cancellationToken = default)
        {
            OnResolve?.Invoke();
            return Task.FromResult(kind);
        }
    }

    internal sealed class Receipts : IManualReceiptService
    {
        public Func<Guid, ReadResult<SourceDetail>> Answer { get; init; } = _ => new(ReadOutcome.NotFound, null);
        public int Calls { get; private set; }
        public FinanceContext? Context { get; private set; }

        public Task<ReadResult<SourceDetail>> DetailAuthorizedAsync(FinanceContext context, SourceDetailRequest request,
            CancellationToken cancellationToken)
        {
            Calls++;
            Context = context;
            return Task.FromResult(Answer(request.SourceId));
        }

        public Task<CommandResult> DraftSaveAsync(FinanceContext context, CommandMetadata metadata, DraftSaveRequest request,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CommandResult> RecordAsync(FinanceContext context, CommandMetadata metadata, RecordRequest request,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CommandResult> ReverseAsync(FinanceContext context, CommandMetadata metadata, ReverseRequest request,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ReadResult<SourcePage>> ListAuthorizedAsync(FinanceContext context, SourceListRequest request,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    // A company context whose company moves under the reader (the production context refuses a second Set).
    internal sealed class MovingCompany : ICompanyContext
    {
        public bool IsResolved => true;
        public Guid CompanyId { get; set; }
        public void Set(Guid companyId) => CompanyId = companyId;
    }

    internal sealed class User(Guid? company = null) : ICurrentUser
    {
        private readonly Guid allowed = company ?? Company;
        public string Id { get; set; } = Actor.ToString("D");
        public bool IsAuthenticated => true;
        public string UserId => Id;
        public IReadOnlySet<Guid> AllowedCompanyIds => new HashSet<Guid> { allowed };
        public bool CanAccessCompany(Guid companyId) => companyId == allowed;
    }
}
