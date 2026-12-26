using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// S26b / FNS-D238 over the real <see cref="AccountingStore"/> and lifecycle (in-memory provider, not race proof): the
/// Accounting Manager's approval of a Finance-rejection reversal asks the FNS-D136 rule (S26.1 no limit, S26.2 strictly
/// greater, S26.3 non-TRY) and waits for the General Manager instead of posting; the General Manager approves (one
/// reversal) or rejects (no journal, the Finance rejection becomes ReversalRejected and may be proposed again).
/// The source journal's total debit is 100 (one 100 debit line).
/// </summary>
public sealed partial class AccountingJournalReversalStoreFollowUpV1Tests
{
    private static readonly Guid GeneralManager = Guid.Parse("e1000000-0000-4000-8000-0000000000b1");

    [Fact]
    public async Task Without_a_recorded_limit_the_manager_approval_of_a_finance_rejection_reversal_waits_for_the_general_manager_and_posts_nothing()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = null;
        var (source, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-gm-no-limit");

        var waiting = await book.ApproveAsync(Checker, proposalId, 1, "gm-no-limit-manager");

        Assert.Equal((AccountingApiStatus.Ok, "AwaitingGeneralManager", 2), (waiting.Status, waiting.Resource!.Status, waiting.Resource.Version));
        Assert.Null(waiting.Resource.DecidedBy);
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
        await book.AssertSourceAccountsNetAsync(100m);
        var step = await book.GeneralManagerStepAsync(proposalId);
        Assert.Equal((Checker, (decimal?)null, 0L, true, 100m, (int)AccountingGeneralManagerStepStatusV1.Awaiting, (Guid?)null),
            (step.ManagerApprovedBy, step.LimitTl, step.LimitVersion, step.JournalIsTurkishLira, step.TotalDebit, step.Status, step.DecidedBy));
        Assert.Equal(0, await book.DeliveryCountAsync(proposalId));

        // A second Accounting Manager approval is refused; only the General Manager decides now.
        var again = await book.ApproveAsync(SecondChecker, proposalId, 2, "gm-no-limit-manager-again");
        Assert.Equal((AccountingApiStatus.Conflict, AccountingJournalReversalStoreCodesV1.AwaitingGeneralManager), (again.Status, again.Code));
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
    }

    [Theory]
    [InlineData("100.00", false)]
    [InlineData("100", false)]
    [InlineData("99.99", true)]
    [InlineData("0", true)]
    public async Task A_recorded_limit_equal_to_the_total_debit_lets_the_manager_post_alone_and_one_kurus_below_needs_the_general_manager(
        string limit, bool generalManagerRequired)
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = decimal.Parse(limit, System.Globalization.CultureInfo.InvariantCulture);
        book.GeneralManagerLimits.Version = 3;
        var (source, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-gm-limit-" + limit);

        var answer = await book.ApproveAsync(Checker, proposalId, 1, "gm-limit-" + limit);

        Assert.Equal(AccountingApiStatus.Ok, answer.Status);
        if (generalManagerRequired)
        {
            Assert.Equal("AwaitingGeneralManager", answer.Resource!.Status);
            Assert.Empty(await book.ReversalsOfAsync(source.Id));
            var step = await book.GeneralManagerStepAsync(proposalId);
            Assert.Equal((book.GeneralManagerLimits.Limit, 3L, 100m), (step.LimitTl, step.LimitVersion, step.TotalDebit));
        }
        else
        {
            Assert.Equal(("Approved", Checker), (answer.Resource!.Status, answer.Resource.DecidedBy!.Value));
            Assert.Single(await book.ReversalsOfAsync(source.Id));
            await book.AssertSourceAccountsNetAsync(0m);
            Assert.Equal(0, await book.GeneralManagerStepCountAsync());
        }
    }

    [Fact]
    public async Task A_journal_not_in_turkish_lira_needs_the_general_manager_whatever_the_limit()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = 99_999_999_999m;
        book.GeneralManagerLimits.Version = 1;
        book.GeneralManagerCurrencies.LiraCurrency = Guid.NewGuid();
        var (source, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-gm-foreign");

        var answer = await book.ApproveAsync(Checker, proposalId, 1, "gm-foreign");

        Assert.Equal("AwaitingGeneralManager", answer.Resource!.Status);
        Assert.False((await book.GeneralManagerStepAsync(proposalId)).JournalIsTurkishLira);
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
    }

    [Fact]
    public async Task When_settings_cannot_answer_the_rule_the_manager_approval_is_unavailable_and_nothing_changes()
    {
        var book = await Book.CreateAsync();
        var (source, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-gm-unavailable");
        book.GeneralManagerLimits.Refuse = true;

        Assert.Equal(AccountingApiStatus.Unavailable, (await book.ApproveAsync(Checker, proposalId, 1, "gm-unavailable-limit")).Status);
        book.GeneralManagerLimits.Refuse = false;
        book.GeneralManagerCurrencies.TwoLiras = true;
        Assert.Equal(AccountingApiStatus.Unavailable, (await book.ApproveAsync(Checker, proposalId, 1, "gm-unavailable-try")).Status);

        await book.AssertUndecidedAsync(proposalId);
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
        Assert.Equal(0, await book.GeneralManagerStepCountAsync());
    }

    [Fact]
    public async Task The_general_manager_is_none_of_the_rejecter_recorder_proposer_or_first_approver_and_another_person_posts_one_reversal()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = null;
        // The accountant's proposal (closed rejection-day period): the proposer is Maker, not the rejecter.
        var source = await book.PostSourceAsync("SENTETIK-gm-excluded");
        var payment = Guid.NewGuid();
        await book.SeedDraftAsync(payment, postedJournalId: source.Id);
        await book.ClosePeriodAsync(book.September);
        var rejection = Rejection(payment);
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingPeriod, await book.AcceptRejectionAsync(rejection));
        var october = Guid.NewGuid();
        await book.ProposePeriodAsync(october, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31));
        await book.ApprovePeriodAsync(october);
        var proposalId = Guid.NewGuid();
        var day = new DateOnly(2026, 10, 2);
        await book.ProposeRejectionAsync(Maker, rejection.EventId, new(proposalId, october, day, day, null, "SENTETIK GM"));
        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, proposalId, 1, "gm-excluded-manager")).Resource!.Status);

        foreach (var excluded in new[] { Rejecter, Recorder, Maker, Checker })
        {
            var refused = await book.GeneralManagerApproveAsync(excluded, proposalId, 2, $"gm-excluded-{excluded:N}");
            AssertExcludedActor(refused);
            var rejected = await book.GeneralManagerRejectAsync(excluded, proposalId, 2, "SENTETIK red", $"gm-excluded-reject-{excluded:N}");
            Assert.Equal((refused.Code, refused.Field), (rejected.Code, rejected.Field));
        }
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
        Assert.Equal((int)AccountingGeneralManagerStepStatusV1.Awaiting, (await book.GeneralManagerStepAsync(proposalId)).Status);

        var approved = await book.GeneralManagerApproveAsync(GeneralManager, proposalId, 2, "gm-approve");
        Assert.Equal((AccountingApiStatus.Ok, "Approved", GeneralManager, 3),
            (approved.Status, approved.Resource!.Status, approved.Resource.DecidedBy!.Value, approved.Resource.Version));
        var replay = await book.GeneralManagerApproveAsync(GeneralManager, proposalId, 2, "gm-approve");
        Assert.True(replay.IsReplay);
        Assert.Equal(approved.Resource.ReversalJournalId, replay.Resource!.ReversalJournalId);
        var reversal = Assert.Single(await book.ReversalsOfAsync(source.Id));
        Assert.Equal(approved.Resource.ReversalJournalId, reversal);
        Assert.Equal(day, await book.ReversalDateAsync(source.Id));
        await book.AssertSourceAccountsNetAsync(0m);
        var step = await book.GeneralManagerStepAsync(proposalId);
        Assert.Equal(((int)AccountingGeneralManagerStepStatusV1.Approved, GeneralManager, (string?)null),
            (step.Status, step.DecidedBy!.Value, step.DecisionReason));
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.Proposed,
            (AccountingFinanceRejectionReversalStatusV1)(await book.RejectionRowAsync(rejection.EventId)).Status);

        // Decided: a second General Manager decision is a conflict, not a second reversal.
        var late = await book.GeneralManagerApproveAsync(SecondChecker, proposalId, 3, "gm-approve-late");
        Assert.Equal((AccountingApiStatus.Conflict, AccountingJournalReversalPolicyCodesV1.NotAwaitingGeneralManager), (late.Status, late.Code));
        Assert.Single(await book.ReversalsOfAsync(source.Id));
    }

    [Fact]
    public async Task A_general_manager_rejection_writes_no_journal_keeps_the_reason_and_the_finance_rejection_can_be_proposed_again()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = null;
        var (source, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-gm-reject");
        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, proposalId, 1, "gm-reject-manager")).Resource!.Status);
        var eventId = (await book.RejectionByProposalAsync(proposalId)).EventId;

        var stale = await book.GeneralManagerRejectAsync(GeneralManager, proposalId, 1, "SENTETIK tutar yüksek", "gm-reject-stale");
        Assert.Equal((AccountingApiStatus.Conflict, AccountingApiCodes.VersionConflict), (stale.Status, stale.Code));
        var rejected = await book.GeneralManagerRejectAsync(GeneralManager, proposalId, 2, "  SENTETIK tutar yüksek  ", "gm-reject");

        Assert.Equal((AccountingApiStatus.Ok, "Rejected", GeneralManager, "SENTETIK tutar yüksek", 3),
            (rejected.Status, rejected.Resource!.Status, rejected.Resource.DecidedBy!.Value, rejected.Resource.DecisionReason, rejected.Resource.Version));
        Assert.Null(rejected.Resource.ReversalJournalId);
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
        await book.AssertSourceAccountsNetAsync(100m);
        Assert.Equal(0, await book.DeliveryCountAsync(proposalId));
        var step = await book.GeneralManagerStepAsync(proposalId);
        Assert.Equal(((int)AccountingGeneralManagerStepStatusV1.Rejected, "SENTETIK tutar yüksek"), (step.Status, step.DecisionReason));
        var row = await book.RejectionRowAsync(eventId);
        Assert.Equal(((int)AccountingFinanceRejectionReversalStatusV1.ReversalRejected, proposalId), (row.Status, row.ProposalId!.Value));

        // Listed among the unresolved rows, ahead of resolved proposals.
        await using (var scope = book.Open(Maker))
        {
            var listed = Assert.Single(await scope.Store.ListFinanceRejectionsAsync());
            Assert.Equal(("ReversalRejected", proposalId), (listed.Status, listed.ProposalId!.Value));
        }

        // The S9a-2 command opens a new proposal from status 5; the rejected proposal stays as decided.
        var newProposal = Guid.NewGuid();
        var view = await book.ProposeRejectionAsync(Maker, eventId,
            new(newProposal, book.September, RejectionDay, RejectionDay, null, "SENTETIK yeniden öneri"));
        Assert.Equal(("Proposed", newProposal), (view.Status, view.ProposalId!.Value));
        var old = await book.ProposalRowAsync(proposalId);
        Assert.Equal(((int)AccountingJournalReversalProposalStatusV1.Rejected, GeneralManager, "SENTETIK tutar yüksek"),
            (old.Status, old.DecidedByUserId!.Value, old.DecisionReason));
        Assert.Equal(2, await book.ProposalCountAsync());
        AssertExcludedActor((await book.ApproveAsync(Maker, newProposal, 1, "gm-repropose-self")));
        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, newProposal, 1, "gm-repropose-manager")).Resource!.Status);
        Assert.Equal(AccountingApiStatus.Ok, (await book.GeneralManagerApproveAsync(GeneralManager, newProposal, 2, "gm-repropose")).Status);
        Assert.Single(await book.ReversalsOfAsync(source.Id));
        await book.AssertSourceAccountsNetAsync(0m);
    }

    [Fact]
    public async Task A_general_manager_decision_on_a_proposal_that_does_not_wait_for_one_is_a_conflict_and_changes_nothing()
    {
        var book = await Book.CreateAsync();
        var (source, proposalId) = await book.FinanceRejectionProposalAsync("SENTETIK-gm-pending");

        var approve = await book.GeneralManagerApproveAsync(GeneralManager, proposalId, 1, "gm-pending-approve");
        var reject = await book.GeneralManagerRejectAsync(GeneralManager, proposalId, 1, "SENTETIK", "gm-pending-reject");

        Assert.Equal((AccountingApiStatus.Conflict, AccountingJournalReversalPolicyCodesV1.NotAwaitingGeneralManager), (approve.Status, approve.Code));
        Assert.Equal((AccountingApiStatus.Conflict, AccountingJournalReversalPolicyCodesV1.NotAwaitingGeneralManager), (reject.Status, reject.Code));
        await book.AssertUndecidedAsync(proposalId);
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
        Assert.Equal(AccountingApiStatus.NotFound,
            (await book.GeneralManagerApproveAsync(GeneralManager, Guid.NewGuid(), 1, "gm-missing")).Status);
    }

    // S26c (FNS-D136): a general reversal proposal (no Finance rejection names it) asks the same rule at the manager's approval.
    // FNS-D264: a manual one (its source document is not cancelled) always waits, at the limit too; the automatic reversal of
    // a cancelled invoice keeps the amount rule (at the limit the manager posts alone).
    [Theory]
    [InlineData("100.00", false, true)]
    [InlineData("100.00", true, false)]
    [InlineData("99.99", true, true)]
    [InlineData("99.99", true, false)]
    [InlineData(null, true, true)]
    public async Task S26c_a_general_reversal_at_the_limit_posts_with_the_manager_alone_and_above_it_or_without_a_limit_waits(
        string? limit, bool generalManagerRequired, bool cancelledInvoiceSource)
    {
        var book = await Book.CreateAsync();
        book.CancelledInvoiceSources = cancelledInvoiceSource;
        book.GeneralManagerLimits.Limit = limit is null ? null : decimal.Parse(limit, System.Globalization.CultureInfo.InvariantCulture);
        book.GeneralManagerLimits.Version = 2;
        var source = await book.PostSourceAsync("SENTETIK-s26c-general-" + (limit ?? "none"));
        var proposalId = Guid.NewGuid();
        Assert.Equal(AccountingApiStatus.Created,
            (await book.ProposeAsync(Maker, Proposal(proposalId, source.Id, book.September), $"s26c-propose-{proposalId:N}")).Status);

        var answer = await book.ApproveAsync(Checker, proposalId, 1, $"s26c-approve-{proposalId:N}");

        Assert.Equal(AccountingApiStatus.Ok, answer.Status);
        if (!generalManagerRequired)
        {
            Assert.Equal(("Approved", Checker), (answer.Resource!.Status, answer.Resource.DecidedBy!.Value));
            Assert.Single(await book.ReversalsOfAsync(source.Id));
            Assert.Equal(0, await book.GeneralManagerStepCountAsync());
            return;
        }

        Assert.Equal(("AwaitingGeneralManager", 2), (answer.Resource!.Status, answer.Resource.Version));
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
        Assert.Equal(0, await book.DeliveryCountAsync(proposalId));
        var step = await book.GeneralManagerStepAsync(proposalId);
        Assert.Equal((Checker, limit is null ? 0L : 2L, true, 100m, (int)AccountingGeneralManagerStepStatusV1.Awaiting),
            (step.ManagerApprovedBy, step.LimitVersion, step.JournalIsTurkishLira, step.TotalDebit, step.Status));

        // The General Manager list names the general reversal with the S9p fixed codes for the excluded people.
        var listed = Assert.Single((await book.AwaitingGeneralManagerInCompanyAsync(book.Company, GeneralManager)).Items);
        Assert.Equal((AccountingJournalReversalAwaitingGeneralManagerKindsV1.GeneralReversal, proposalId, (Guid?)null, true, (string?)null),
            (listed.Kind, listed.ProposalId, listed.FinanceRejectionEventId, listed.CanDecide, listed.CannotDecideReason));
        Assert.Equal("100", listed.TotalDebit);
        foreach (var (excluded, code) in new[] { (Maker, "excluded_actor:proposer"), (Checker, "excluded_actor:first_approver") })
        {
            var item = Assert.Single((await book.AwaitingGeneralManagerInCompanyAsync(book.Company, excluded)).Items);
            Assert.Equal((false, code), (item.CanDecide, item.CannotDecideReason));
            // The proposer and the first approver never decide as the General Manager: the coded 422.
            AssertExcludedActor(await book.GeneralManagerApproveAsync(excluded, proposalId, 2, $"s26c-gm-excluded-{excluded:N}"), code);
            AssertExcludedActor(await book.GeneralManagerRejectAsync(excluded, proposalId, 2, "SENTETIK", $"s26c-gm-excluded-r-{excluded:N}"), code);
        }

        var approved = await book.GeneralManagerApproveAsync(GeneralManager, proposalId, 2, $"s26c-gm-{proposalId:N}");
        Assert.Equal((AccountingApiStatus.Ok, "Approved", GeneralManager, 3),
            (approved.Status, approved.Resource!.Status, approved.Resource.DecidedBy!.Value, approved.Resource.Version));
        var replay = await book.GeneralManagerApproveAsync(GeneralManager, proposalId, 2, $"s26c-gm-{proposalId:N}");
        Assert.True(replay.IsReplay);
        Assert.Equal(approved.Resource.ReversalJournalId, Assert.Single(await book.ReversalsOfAsync(source.Id)));
        await book.AssertSourceAccountsNetAsync(0m);
        Assert.Equal((int)AccountingGeneralManagerStepStatusV1.Approved, (await book.GeneralManagerStepAsync(proposalId)).Status);
    }

    [Fact]
    public async Task S26c_a_general_manager_rejection_of_a_general_reversal_writes_no_journal_and_keeps_the_reason()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = 50m;
        var source = await book.PostSourceAsync("SENTETIK-s26c-general-reject");
        var proposalId = Guid.NewGuid();
        await book.ProposeAsync(Maker, Proposal(proposalId, source.Id, book.September), "s26c-general-reject-propose");
        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, proposalId, 1, "s26c-general-reject-manager")).Resource!.Status);

        var rejected = await book.GeneralManagerRejectAsync(GeneralManager, proposalId, 2, "SENTETIK gerek yok", "s26c-general-reject");

        Assert.Equal((AccountingApiStatus.Ok, "Rejected", "SENTETIK gerek yok"),
            (rejected.Status, rejected.Resource!.Status, rejected.Resource.DecisionReason));
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
        await book.AssertSourceAccountsNetAsync(100m);
        var step = await book.GeneralManagerStepAsync(proposalId);
        Assert.Equal(((int)AccountingGeneralManagerStepStatusV1.Rejected, GeneralManager, "SENTETIK gerek yok"),
            (step.Status, step.DecidedBy!.Value, step.DecisionReason));
        Assert.Equal((int)AccountingJournalReversalProposalStatusV1.Rejected, (await book.ProposalRowAsync(proposalId)).Status);
    }

    [Fact]
    public async Task S26c_when_settings_cannot_answer_a_general_reversal_approval_is_unavailable_and_nothing_changes()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-s26c-general-unavailable");
        var proposalId = Guid.NewGuid();
        await book.ProposeAsync(Maker, Proposal(proposalId, source.Id, book.September), "s26c-general-unavailable-propose");
        book.GeneralManagerLimits.Refuse = true;

        Assert.Equal(AccountingApiStatus.Unavailable, (await book.ApproveAsync(Checker, proposalId, 1, "s26c-general-unavailable")).Status);
        book.GeneralManagerLimits.Refuse = false;
        book.GeneralManagerCurrencies.TwoLiras = true;
        Assert.Equal(AccountingApiStatus.Unavailable, (await book.ApproveAsync(Checker, proposalId, 1, "s26c-general-two-try")).Status);

        await book.AssertUndecidedAsync(proposalId);
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
        Assert.Equal(0, await book.GeneralManagerStepCountAsync());
    }

    private sealed class SyntheticGeneralManagerLimits(Func<Guid> company) : ISettingsAccountingJournalGmApprovalLimitProviderV1
    {
        public decimal? Limit { get; set; } = 1_000_000m;
        public long Version { get; set; } = 1;
        public bool Refuse { get; set; }

        public Task<SettingsAccountingJournalGmApprovalLimitV1> GetJournalGmApprovalLimitAsync(Guid companyId,
            CancellationToken cancellationToken = default)
        {
            if (Refuse || companyId != company()) throw new SettingsPrerequisiteException("settings_provider_unavailable");
            return Task.FromResult(new SettingsAccountingJournalGmApprovalLimitV1(companyId, Limit, Limit is null ? 0 : Version));
        }
    }

    private sealed class SyntheticGeneralManagerCurrencies(Func<Guid> currency) : ISettingsMoneyCandidateReader
    {
        public Guid? LiraCurrency { get; set; }
        public bool TwoLiras { get; set; }
        public bool Refuse { get; set; }

        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(CancellationToken cancellationToken = default)
        {
            if (Refuse) throw new SettingsPrerequisiteException("settings_provider_unavailable");
            IReadOnlyList<MoneyCurrencyCandidateV1> list = TwoLiras
                ? [new(Guid.NewGuid(), "TRY", "SENTETIK TL 1"), new(Guid.NewGuid(), "TRY", "SENTETIK TL 2")]
                : [new(LiraCurrency ?? currency(), "TRY", "SENTETIK TL"), new(Guid.NewGuid(), "EUR", "SENTETIK EUR")];
            return Task.FromResult(list);
        }
    }

    private sealed partial class Book
    {
        private SyntheticGeneralManagerLimits? generalManagerLimits;
        private SyntheticGeneralManagerCurrencies? generalManagerCurrencies;

        /// <summary>By default a limit (1 000 000 TL) far above the 100 journal, so the S9a flows post on one approval.</summary>
        public SyntheticGeneralManagerLimits GeneralManagerLimits => generalManagerLimits ??= new(() => Company);

        /// <summary>By default the book's journal currency is the company's single TRY candidate.</summary>
        public SyntheticGeneralManagerCurrencies GeneralManagerCurrencies => generalManagerCurrencies ??= new(() => World.Currency);

        /// <summary>A posted source, its Finance draft and a rejection that became the rejection-day proposal (proposer = rejecter).</summary>
        public async Task<(GoymenERP.Modules.Accounting.Domain.Journals.Journal Source, Guid ProposalId)> FinanceRejectionProposalAsync(string messageId)
        {
            var source = await PostSourceAsync(messageId);
            var payment = Guid.NewGuid();
            await SeedDraftAsync(payment, postedJournalId: source.Id);
            var rejection = Rejection(payment);
            Assert.Equal(AccountingFinanceRejectionReversalStatusV1.Proposed, await AcceptRejectionAsync(rejection));
            return (source, (await RejectionRowAsync(rejection.EventId)).ProposalId!.Value);
        }

        public async Task<AccountingApiResult<AccountingJournalReversalProposalViewV1>> GeneralManagerApproveAsync(Guid actor,
            Guid proposalId, int expectedVersion, string key)
        {
            await using var scope = Open(actor);
            return await scope.GeneralManager.ApproveAsGeneralManagerAsync(proposalId,
                new ApproveAccountingJournalReversalRequestV1(expectedVersion), key);
        }

        public async Task<AccountingApiResult<AccountingJournalReversalProposalViewV1>> GeneralManagerRejectAsync(Guid actor,
            Guid proposalId, int expectedVersion, string reason, string key)
        {
            await using var scope = Open(actor);
            return await scope.GeneralManager.RejectAsGeneralManagerAsync(proposalId,
                new RejectAccountingJournalReversalAsGeneralManagerRequestV1(expectedVersion, reason), key);
        }

        internal Task<AccountingJournalReversalGeneralManagerStepRow> GeneralManagerStepAsync(Guid proposalId) =>
            ReadAsync(dbContext => dbContext.JournalReversalGeneralManagerSteps.SingleAsync(row => row.ProposalId == proposalId));

        internal Task<int> GeneralManagerStepCountAsync() => ReadAsync(dbContext => dbContext.JournalReversalGeneralManagerSteps.CountAsync());

        internal Task<AccountingFinanceRejectionReversalRow> RejectionByProposalAsync(Guid proposalId) =>
            ReadAsync(dbContext => dbContext.FinanceRejectionReversals.SingleAsync(row => row.ProposalId == proposalId));
    }
}
