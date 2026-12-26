using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>AG-078: what the approval asks Finance about a draft, and what it compares itself.</summary>
public sealed partial class FinanceNormalJournalRuleResolverV1Tests
{
    [Theory]
    [InlineData(FinanceJournalSourceHoldStateV1.Matches, NormalJournalDraftSourceStateV1.Stands)]
    [InlineData(FinanceJournalSourceHoldStateV1.Changed, NormalJournalDraftSourceStateV1.Changed)]
    [InlineData(FinanceJournalSourceHoldStateV1.Withdrawn, NormalJournalDraftSourceStateV1.Changed)]
    [InlineData(FinanceJournalSourceHoldStateV1.Unreadable, NormalJournalDraftSourceStateV1.Unavailable)]
    public async Task Finances_answer_decides_and_only_a_standing_source_stays_held(FinanceJournalSourceHoldStateV1 answer,
        NormalJournalDraftSourceStateV1 expected)
    {
        var fixture = new Fixture();
        var finance = new FinanceAnswer(answer);
        var draft = await SourcedAsync(fixture, "1000");

        var held = await fixture.Holds(finance).HoldAsync(draft);

        Assert.Equal(expected, held.State);
        Assert.Equal(new FinanceJournalSourceExpectationV1(FinanceJournalSourceHoldKindV1.BankReceipt, Source, Tl, 1000m, 1000m, 0m), finance.Asked);
        Assert.Equal(expected == NormalJournalDraftSourceStateV1.Stands ? 0 : 1, finance.Released);
        await held.DisposeAsync();
        Assert.Equal(1, finance.Released);
    }

    [Fact]
    public async Task A_card_collections_net_and_commission_are_asked_as_the_draft_books_them()
    {
        var fixture = new Fixture { Receipt = Receipt() with { Pos = new(PosCommissionBearer.Company, Visible("20"), Visible("980")) } };
        var finance = new FinanceAnswer(FinanceJournalSourceHoldStateV1.Matches);

        await using var held = await fixture.Holds(finance).HoldAsync(await SourcedAsync(fixture, "1000"));

        Assert.Equal(new FinanceJournalSourceExpectationV1(FinanceJournalSourceHoldKindV1.BankReceipt, Source, Tl, 1000m, 980m, 20m), finance.Asked);
    }

    [Fact]
    public async Task An_unbalanced_draft_another_received_version_and_no_Finance_never_let_the_approval_go_on()
    {
        var fixture = new Fixture();
        var draft = await SourcedAsync(fixture, "1000");
        var finance = new FinanceAnswer(FinanceJournalSourceHoldStateV1.Matches);
        var lines = draft.Request.Lines;
        var unbalanced = draft with { Request = draft.Request with { Lines = [lines[0], lines[1] with { Amount = 999.99m }] } };

        Assert.Equal(NormalJournalDraftSourceStateV1.Changed, (await fixture.Holds(finance).HoldAsync(unbalanced)).State);
        Assert.Null(finance.Asked);
        Assert.Equal(NormalJournalDraftSourceStateV1.Unavailable, (await fixture.Holds(null).HoldAsync(draft)).State);
        Assert.Equal(NormalJournalDraftSourceStateV1.Unavailable, (await fixture.Holds(finance).HoldAsync(draft with { CompanyId = Guid.NewGuid() })).State);

        // Accounting received version 3 of the source; Finance now has version 4.
        await fixture.ReceiveAsync(NormalJournalSourceKindsV1.RecordedManualReceipt);
        Assert.Equal(NormalJournalDraftSourceStateV1.Stands, (await fixture.Holds(finance).HoldAsync(draft)).State);
        Assert.Equal(NormalJournalDraftSourceStateV1.Changed,
            (await fixture.Holds(new FinanceAnswer(FinanceJournalSourceHoldStateV1.Matches, "4")).HoldAsync(draft)).State);
    }

    [Fact]
    public async Task A_packaged_draft_stands_only_while_the_package_names_the_exact_version_and_asks_no_split()
    {
        var fixture = new Fixture("3");
        var draft = await SourcedAsync(fixture, "1000");
        var finance = new FinanceAnswer(FinanceJournalSourceHoldStateV1.Matches);

        Assert.Equal(NormalJournalDraftSourceStateV1.Stands, (await fixture.Holds(finance).HoldAsync(draft)).State);
        Assert.Equal((null, null), (finance.Asked!.BankNet, finance.Asked.Commission));
        Assert.Equal(NormalJournalDraftSourceStateV1.Changed,
            (await fixture.Holds(new FinanceAnswer(FinanceJournalSourceHoldStateV1.Matches, "4")).HoldAsync(draft)).State);
        // The package that gave the rule names the source no longer.
        Assert.Equal(NormalJournalDraftSourceStateV1.Unavailable, (await new Fixture().Holds(finance).HoldAsync(draft)).State);
    }

    [Fact]
    public async Task A_credit_movement_is_compared_by_its_own_event_and_components()
    {
        var fixture = new Fixture();
        await fixture.ReceiveCreditAsync(Credit("Repayment", "505", ("principal", "500"), ("commission", "5")));
        var rule = await fixture.Resolver.ResolveAsync(Company, Source, NormalJournalSourceKindsV1.RecordedCreditMovement, "3", Profile.ProfileId,
            Profile.Version, Tl);
        Assert.NotNull(rule);
        var finance = new FinanceAnswer(FinanceJournalSourceHoldStateV1.Matches);
        var draft = DraftOf(rule, line => line.Side == PostingSide.Credit ? 505m : line.MappingKey.Contains("commission", StringComparison.Ordinal) ? 5m : 500m);

        Assert.Equal(NormalJournalDraftSourceStateV1.Stands, (await fixture.Holds(finance).HoldAsync(draft)).State);
        Assert.Equal((FinanceJournalSourceHoldKindV1.CreditMovement, (Guid?)Source), (finance.Asked!.Kind, finance.Asked.EventId));
        Assert.Equal(64, finance.Asked.EventSha256!.Length);

        // The same total under other components is not this movement.
        var moved = DraftOf(rule, line => line.Side == PostingSide.Credit ? 505m : line.MappingKey.Contains("commission", StringComparison.Ordinal) ? 4m : 501m);
        Assert.Equal(NormalJournalDraftSourceStateV1.Changed, (await fixture.Holds(finance).HoldAsync(moved)).State);
    }

    private static async Task<NormalJournalDraftRecordV1> SourcedAsync(Fixture fixture, string total)
    {
        var answer = await fixture.Provider.ResolveAsync(Company, Source);
        Assert.NotNull(answer);
        return DraftOf(answer.Rule, mapping => decimal.Parse(answer.ExactSourceLines?.Single(line => line.MappingKey == mapping.MappingKey).Amount ?? total,
            System.Globalization.CultureInfo.InvariantCulture));
    }

    private static NormalJournalDraftRecordV1 DraftOf(NormalJournalPostingRuleV1 rule, Func<NormalJournalMappingV1, decimal> amount)
    {
        var id = Guid.NewGuid();
        var request = new PostingRequest(NormalJournalDraftPublicServiceV1.Consumer, id.ToString("D"), id, new(Company, Source, rule.PostingPurpose), rule.Version,
            Tl, new(Day, Day, null, At), [.. rule.Mappings.Select(mapping => new ProposedLine(mapping.MappingKey, mapping.Account, mapping.Side, amount(mapping)))]);
        return new(id, Company, 1, NormalJournalDraftStatusV1.Draft, Actor, At, null, null, null, null, rule.Mirror.SourceVersion, rule.Mirror.SourceSha256,
            rule.Mirror.ApprovedByUserId, rule.Mirror.ApprovedAtUtc, rule.ApprovedByUserId, rule.ApprovedAtUtc, request);
    }

    private sealed class FinanceAnswer(FinanceJournalSourceHoldStateV1 state, string version = "3") : IFinanceJournalSourceHoldPortV1, IFinanceJournalSourceHoldV1
    {
        public FinanceJournalSourceExpectationV1? Asked { get; private set; }
        public int Released { get; private set; }
        public FinanceJournalSourceHoldStateV1 State => state;
        public string? Version => version;
        public ProfileReference? Profile => FinanceNormalJournalRuleResolverV1Tests.Profile;

        public Task<IFinanceJournalSourceHoldV1> HoldAsync(Guid companyId, FinanceJournalSourceExpectationV1 expected, CancellationToken cancellationToken = default)
        {
            Asked = expected;
            return Task.FromResult<IFinanceJournalSourceHoldV1>(this);
        }

        public Task<Guid?> CashTransferRecorderAsync(Guid companyId, Guid transferId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask DisposeAsync()
        {
            Released++;
            return ValueTask.CompletedTask;
        }
    }
}
