using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Onaylarım with Accounting's real journal-reversal source over SYNTHETIC in-memory rows: a Finance-linked reversal lists its
/// Finance people as excluded deciders, Work hides the item from them (and keeps it for everyone else), and a Finance link the
/// source cannot establish makes only that source unavailable while the other kinds still list.
/// </summary>
public sealed partial class WorkInboxReadQueryV1Tests
{
    private static readonly Guid ReversalProposal = Guid.Parse("d6000000-0000-4000-8000-000000000001");
    private static readonly Guid ReversalMaker = Guid.Parse("d6000000-0000-4000-8000-000000000002");
    private static readonly Guid ReversalFinancePerson = Guid.Parse("d6000000-0000-4000-8000-000000000003");
    private static readonly Guid ReversalChecker = Guid.Parse("d6000000-0000-4000-8000-000000000004");

    [Fact]
    public async Task A_malformed_finance_reversal_link_makes_only_the_journal_reversal_source_unavailable()
    {
        var reversals = await ReversalSource(ReversalChecker, link => link.ReversesRecordedBy = Guid.Empty);
        var finance = new Source("finance", "finance.manual-bank-payment.v1", "finance.manual-bank-payment.approve")
        {
            Result = ctx => WorkInboxSourceResultV1.Found(ctx.CompanyId,
                [Item("finance", "finance.manual-bank-payment.v1", Second, Late, Maker)], hasMore: false),
        };

        var result = await Fixture([reversals, finance], policy: null, actor: ReversalChecker.ToString("D"))
            .Query.ListAsync(null, null, default);

        Assert.Equal(WorkInboxReadOutcomeV1.Found, result.Outcome);
        Assert.Equal([Second], result.Resource!.Items.Select(item => item.ItemId).ToArray());
        Assert.Equal(
            [("accounting", AccountingJournalReversalWorkInboxSourceV1.KindName, WorkInboxReadQueryV1.SourceUnavailable),
                ("finance", "finance.manual-bank-payment.v1", WorkInboxReadQueryV1.SourceReady)],
            result.Resource.Sources.Select(source => (source.Module, source.Kind, source.State))
                .OrderBy(source => source.Module, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task A_finance_person_of_a_finance_linked_reversal_neither_sees_nor_may_decide_it_while_another_checker_does()
    {
        var asFinance = await ReversalSource(ReversalFinancePerson);
        var excluded = await Fixture([asFinance], policy: null, actor: ReversalFinancePerson.ToString("D"))
            .Query.ListAsync(null, null, default);
        var opened = await Fixture([await ReversalSource(ReversalFinancePerson)], policy: null,
                actor: ReversalFinancePerson.ToString("D"))
            .Query.RecordEventAsync(new(Guid.NewGuid(), AccountingJournalReversalWorkInboxSourceV1.KindName, ReversalProposal,
                ReversalWaitingSince, "Opened"), default);

        var asChecker = await ReversalSource(ReversalChecker);
        var shown = await Fixture([asChecker], policy: null, actor: ReversalChecker.ToString("D")).Query.ListAsync(null, null, default);

        Assert.Equal(WorkInboxReadOutcomeV1.Found, excluded.Outcome);
        Assert.Empty(excluded.Resource!.Items);
        Assert.Equal(WorkInboxReadOutcomeV1.NotFound, opened.Outcome);
        var item = Assert.Single(shown.Resource!.Items);
        Assert.Equal(ReversalProposal, item.ItemId);
        // The owner's item itself: the Finance person is excluded, the maker stays the preparer, the checker may decide.
        var owned = Assert.Single((await (await ReversalSource(ReversalChecker)).ListPendingAsync(
            new(Company, ReversalChecker.ToString("D"), "SENTETIK-correlation", null), 10, default)).Items!);
        Assert.Equal(ReversalMaker.ToString("D"), owned.PreparedBy);
        Assert.Equal([ReversalFinancePerson.ToString("D")], owned.ExcludedDeciders);
        Assert.False(WorkInboxReadQueryV1.MayShow(owned, ReversalFinancePerson.ToString("D"), null));
        Assert.False(WorkInboxReadQueryV1.MayShow(owned, ReversalMaker.ToString("D"), null));
        Assert.True(WorkInboxReadQueryV1.MayShow(owned, ReversalChecker.ToString("D"), null));
    }

    [Fact]
    public void The_journal_reversal_source_is_a_follow_up_source_so_the_follow_up_cycle_reaches_it()
    {
        // WRK-03: the approval follow-up (waiting, reminder, escalation, "sahipsiz onay") follows only
        // IWorkInboxFollowUpSourceV1 sources; Accounting's journal-reversal source now is one, so its excluded deciders shape
        // Onaylarım, the decision and every follow-up step alike.
        Assert.True(typeof(IWorkInboxFollowUpSourceV1).IsAssignableFrom(typeof(AccountingJournalReversalWorkInboxSourceV1)));
    }

    private static readonly DateTimeOffset ReversalWaitingSince = DateTimeOffset.Parse("2026-11-16T08:00:00Z");

    /// <summary>The real source over one pending proposal linked to a party-offset Finance rejection row.</summary>
    private static async Task<AccountingJournalReversalWorkInboxSourceV1> ReversalSource(Guid caller,
        Action<AccountingFinanceRejectionReversalRow>? change = null)
    {
        var name = "work-inbox-reversal-" + Guid.NewGuid().ToString("N");
        var company = new MutableCompanyContext(Company);
        await using (var seed = new AccountingDbContext(Options(name), company))
        {
            seed.JournalReversalProposals.Add(new AccountingJournalReversalProposalRow
            {
                Id = ReversalProposal, CompanyId = Company, SourceJournalId = Guid.NewGuid(), PeriodId = Guid.NewGuid(),
                TransactionDate = new(2026, 11, 16), AccountingDate = new(2026, 11, 16), Reason = "SENTETIK ters kayit",
                ProposedByUserId = ReversalMaker, ProposedAtUtc = ReversalWaitingSince, Status = 1, Version = 1,
            });
            var link = new AccountingFinanceRejectionReversalRow
            {
                CompanyId = Company, EventId = Guid.NewGuid(), SourceKind = "party-offset", SourceId = Guid.NewGuid(),
                RejectedBy = ReversalMaker, RecordedBy = ReversalMaker, RejectedAtUtc = ReversalWaitingSince,
                ReversalOn = new(2026, 11, 16), Reason = "SENTETIK", RequestHash = new string('A', 64), CorrelationId = "SENTETIK",
                ReceivedAtUtc = ReversalWaitingSince, Status = (int)AccountingFinanceRejectionReversalStatusV1.Proposed,
                ProposalId = ReversalProposal, UpdatedAtUtc = ReversalWaitingSince, ReversalSourceId = Guid.NewGuid(),
                ReversalSourceVersion = 1, OriginalSourceVersion = 1, OriginalRecordedBy = ReversalFinancePerson,
                ReversalAmount = 1m, ReversalCurrencyId = Guid.NewGuid(),
            };
            change?.Invoke(link);
            seed.FinanceRejectionReversals.Add(link);
            await seed.SaveChangesAsync();
        }

        var authority = new Authority(caller.ToString("D"));
        return new AccountingJournalReversalWorkInboxSourceV1(new AccountingDbContext(Options(name), company),
            new AccountingWorkInboxFence(company, new MutableUser(caller.ToString("D")), authority));
    }

    private static DbContextOptions<AccountingDbContext> Options(string name) =>
        new DbContextOptionsBuilder<AccountingDbContext>().UseInMemoryDatabase(name).Options;
}
