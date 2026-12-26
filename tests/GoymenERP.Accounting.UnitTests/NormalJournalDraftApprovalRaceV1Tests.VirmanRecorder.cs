using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// FNS-D248 over the real store and lifecycle
/// (in-memory provider): the Finance recorder of a cash transfer is refused at the Accounting Manager step and at the General
/// Manager step of its virman journal with the coded 422 (<c>excluded_actor:recorder</c>); another person decides. A recorder
/// that cannot be read is unavailable (nothing saved).
/// </summary>
public sealed partial class NormalJournalDraftApprovalRaceV1Tests
{
    private const string RecorderCode = AccountingJournalReversalDecisionEligibilityV1.ExcludedActorPrefix
        + AccountingJournalReversalDecisionEligibilityV1.Recorder;

    [Fact]
    public async Task FNS_D248_the_virman_recorder_is_refused_at_the_manager_step_with_the_code_and_another_manager_posts_once()
    {
        var book = await Book.CreateAsync();
        var draft = await book.CreateDraftAsync(purpose: FinanceNormalJournalRulePlanV1.CashTransferPurpose);
        await book.SeedVirmanSourceAsync(draft.Request.Source.SourceId, Checker.ToString("D"));

        var refused = await book.ApproveAsync(Checker, draft.Id, "fns-d248-recorder");
        Assert.Equal((AccountingApiStatus.Unprocessable, NormalJournalDraftStoreCodesV1.GeneralManagerMakerChecker, RecorderCode),
            (refused.Status, refused.Code, refused.Field));
        Assert.Null(refused.Resource);
        Assert.Equal(0, await book.JournalCountAsync());
        Assert.Equal((int)NormalJournalDraftStatusV1.Draft, (await book.DraftRowAsync(draft.Id)).Status);

        var approved = await book.ApproveAsync(SecondChecker, draft.Id, "fns-d248-other-manager");
        Assert.Equal((AccountingApiStatus.Ok, "Approved"), (approved.Status, approved.Resource!.Status));
        await book.AssertPostedOnceAsync(draft, SecondChecker);
    }

    [Fact]
    public async Task FNS_D248_the_virman_recorder_reads_can_decide_false_and_is_refused_at_the_general_manager_step()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = 9.99m;
        var draft = await book.CreateDraftAsync(purpose: FinanceNormalJournalRulePlanV1.CashTransferPurpose);
        await book.SeedVirmanSourceAsync(draft.Request.Source.SourceId, GeneralManager.ToString("D"));
        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, draft.Id, "fns-d248-manager")).Resource!.Status);

        var waiting = Assert.Single((await book.AwaitingGeneralManagerAsync(GeneralManager)).Items);
        Assert.Equal((false, RecorderCode), (waiting.CanDecide, waiting.CannotDecideReason));
        var other = Assert.Single((await book.AwaitingGeneralManagerAsync(SecondChecker)).Items);
        Assert.Equal((true, (string?)null), (other.CanDecide, other.CannotDecideReason));

        var refused = await book.GeneralManagerApproveAsync(GeneralManager, draft.Id, 2, "fns-d248-gm-recorder");
        Assert.Equal((AccountingApiStatus.Unprocessable, NormalJournalDraftStoreCodesV1.GeneralManagerMakerChecker, RecorderCode),
            (refused.Status, refused.Code, refused.Field));
        var rejected = await book.GeneralManagerRejectAsync(GeneralManager, draft.Id, 2, "SENTETIK", "fns-d248-gm-recorder-reject");
        Assert.Equal((AccountingApiStatus.Unprocessable, RecorderCode), (rejected.Status, rejected.Field));
        Assert.Equal(0, await book.JournalCountAsync());

        var approved = await book.GeneralManagerApproveAsync(SecondChecker, draft.Id, 2, "fns-d248-gm-other");
        Assert.Equal(("Approved", draft.Id), (approved.Resource!.Draft.Status, approved.Resource.Draft.PostedJournalId!.Value));
        Assert.Equal(1, await book.JournalCountAsync());
    }

    [Fact]
    public async Task FNS_D248_a_virman_whose_recorder_cannot_be_read_is_unavailable_and_nothing_is_posted()
    {
        var book = await Book.CreateAsync();
        var draft = await book.CreateDraftAsync(purpose: FinanceNormalJournalRulePlanV1.CashTransferPurpose);
        await book.SeedVirmanSourceAsync(draft.Request.Source.SourceId, "SENTETIK-not-a-person");

        var answer = await book.ApproveAsync(SecondChecker, draft.Id, "fns-d248-unreadable");

        Assert.Equal(AccountingApiStatus.Unavailable, answer.Status);
        Assert.Equal(0, await book.JournalCountAsync());
        Assert.Equal((int)NormalJournalDraftStatusV1.Draft, (await book.DraftRowAsync(draft.Id)).Status);
    }

    [Fact]
    public async Task FNS_D248_a_virman_without_a_received_source_is_unavailable_at_the_manager_step_and_its_decision_read_and_nothing_is_posted()
    {
        var book = await Book.CreateAsync();
        var draft = await book.CreateDraftAsync(purpose: FinanceNormalJournalRulePlanV1.CashTransferPurpose);

        var answer = await book.ApproveAsync(SecondChecker, draft.Id, "fns-d248-no-source");

        Assert.Equal(AccountingApiStatus.Unavailable, answer.Status);
        Assert.Null(answer.Resource);
        Assert.Equal(0, await book.JournalCountAsync());
        Assert.Equal((int)NormalJournalDraftStatusV1.Draft, (await book.DraftRowAsync(draft.Id)).Status);
        // The Onaylarım decision read of the manager item is unavailable as for an unreadable recorder.
        await using (var scope = book.Open(SecondChecker))
            await Assert.ThrowsAsync<InvalidOperationException>(() => scope.Store.ReadNormalDraftDecisionAsync(draft.Id, _ => Task.CompletedTask));
    }

    [Fact]
    public async Task FNS_D248_without_a_received_source_the_Finance_read_recorder_is_excluded_at_both_steps_and_another_person_posts_once()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = 9.99m;
        var draft = await book.CreateDraftAsync(purpose: FinanceNormalJournalRulePlanV1.CashTransferPurpose);
        book.FinanceTransfers = new TransferRead(book.Company, draft.Request.Source.SourceId, GeneralManager.ToString("D"));

        // Manager step: the Finance recorder (here the later General Manager) is not the manager, so the manager approves.
        Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, draft.Id, "p2-1-manager")).Resource!.Status);
        var waiting = Assert.Single((await book.AwaitingGeneralManagerAsync(GeneralManager)).Items);
        Assert.Equal((false, RecorderCode), (waiting.CanDecide, waiting.CannotDecideReason));
        var refused = await book.GeneralManagerApproveAsync(GeneralManager, draft.Id, 2, "p2-1-gm-recorder");
        Assert.Equal((AccountingApiStatus.Unprocessable, RecorderCode), (refused.Status, refused.Field));
        Assert.Equal(0, await book.JournalCountAsync());

        var approved = await book.GeneralManagerApproveAsync(SecondChecker, draft.Id, 2, "p2-1-gm-other");
        Assert.Equal("Approved", approved.Resource!.Draft.Status);
        Assert.Equal(1, await book.JournalCountAsync());
    }

    [Fact]
    public async Task FNS_D248_without_a_received_source_the_Finance_read_recorder_is_refused_at_the_manager_step()
    {
        var book = await Book.CreateAsync();
        var draft = await book.CreateDraftAsync(purpose: FinanceNormalJournalRulePlanV1.CashTransferPurpose);
        book.FinanceTransfers = new TransferRead(book.Company, draft.Request.Source.SourceId, Checker.ToString("D"));

        var refused = await book.ApproveAsync(Checker, draft.Id, "p2-1-recorder");
        Assert.Equal((AccountingApiStatus.Unprocessable, RecorderCode), (refused.Status, refused.Field));
        await using (var scope = book.Open(SecondChecker))
            Assert.Equal(Checker, (await scope.Store.ReadNormalDraftDecisionAsync(draft.Id, _ => Task.CompletedTask))!.TransferRecordedBy);

        var approved = await book.ApproveAsync(SecondChecker, draft.Id, "p2-1-other");
        Assert.Equal(AccountingApiStatus.Ok, approved.Status);
        await book.AssertPostedOnceAsync(draft, SecondChecker);
    }

    [Theory]
    [InlineData(ReadOutcome.Denied)]
    [InlineData(ReadOutcome.NotFound)]
    [InlineData(null)]
    public async Task FNS_D248_without_a_received_source_a_failed_Finance_read_stays_unavailable_and_nothing_is_posted(ReadOutcome? outcome)
    {
        var book = await Book.CreateAsync();
        var draft = await book.CreateDraftAsync(purpose: FinanceNormalJournalRulePlanV1.CashTransferPurpose);
        book.FinanceTransfers = new TransferRead(book.Company, draft.Request.Source.SourceId, Checker.ToString("D"))
            { Outcome = outcome ?? ReadOutcome.Found, Throws = outcome is null };

        var answer = await book.ApproveAsync(SecondChecker, draft.Id, "p2-1-failed-read");

        Assert.Equal(AccountingApiStatus.Unavailable, answer.Status);
        Assert.Equal(0, await book.JournalCountAsync());
        Assert.Equal((int)NormalJournalDraftStatusV1.Draft, (await book.DraftRowAsync(draft.Id)).Status);
    }

    [Fact]
    public async Task FNS_D248_a_received_source_and_a_Finance_read_naming_different_recorders_are_unavailable()
    {
        var book = await Book.CreateAsync();
        var draft = await book.CreateDraftAsync(purpose: FinanceNormalJournalRulePlanV1.CashTransferPurpose);
        await book.SeedVirmanSourceAsync(draft.Request.Source.SourceId, Checker.ToString("D"));
        book.FinanceTransfers = new TransferRead(book.Company, draft.Request.Source.SourceId, GeneralManager.ToString("D"));

        var answer = await book.ApproveAsync(SecondChecker, draft.Id, "p2-1-disagree");

        Assert.Equal(AccountingApiStatus.Unavailable, answer.Status);
        Assert.Equal(0, await book.JournalCountAsync());
    }

    [Fact]
    public void FNS_D248_the_received_recorder_wins_and_must_agree_with_the_Finance_read()
    {
        Guid? a = Guid.NewGuid(), b = Guid.NewGuid();
        Assert.Equal(new AccountingStore.CashTransferRecorderV1(true, a), AccountingStore.CashTransferRecorder(a, (Guid?)null));
        Assert.Equal(new AccountingStore.CashTransferRecorderV1(true, a), AccountingStore.CashTransferRecorder(a, a));
        Assert.Equal(new AccountingStore.CashTransferRecorderV1(true, b), AccountingStore.CashTransferRecorder((Guid?)null, b));
        Assert.False(AccountingStore.CashTransferRecorder(a, b).Available);
        Assert.False(AccountingStore.CashTransferRecorder((Guid?)null, (Guid?)null).Available);
    }

    /// <summary>
    /// inceleme: in the General Manager's own list, one virman whose recorder cannot be read stays listed for nobody to decide
    /// (CanDecide false, no excluded-actor code, <c>no_eligible_approver</c>); the two good rows are decidable and the bad one's
    /// decision is refused as unavailable (503) with nothing posted.
    /// </summary>
    [Fact]
    public async Task FNS_D248_one_unreadable_virman_recorder_leaves_the_general_manager_list_with_two_decidable_rows_and_one_refused_row()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = 9.99m;
        var bad = await book.CreateDraftAsync(purpose: FinanceNormalJournalRulePlanV1.CashTransferPurpose);
        var goodVirman = await book.CreateDraftAsync(purpose: FinanceNormalJournalRulePlanV1.CashTransferPurpose);
        var manual = await book.CreateDraftAsync(purpose: FinanceNormalJournalRulePlanV1.CashTransferPurpose);
        await book.SeedVirmanSourceAsync(manual.Request.Source.SourceId, Guid.NewGuid().ToString("D"));
        await book.SeedVirmanSourceAsync(bad.Request.Source.SourceId, Guid.NewGuid().ToString("D"));
        await book.SeedVirmanSourceAsync(goodVirman.Request.Source.SourceId, Guid.NewGuid().ToString("D"));
        foreach (var draft in new[] { bad, goodVirman, manual })
            Assert.Equal("AwaitingGeneralManager", (await book.ApproveAsync(Checker, draft.Id, $"p3-1-{draft.Id:N}")).Resource!.Status);
        // A second received version naming another recorder: the recorder can no longer be read (FNS-D248, fail closed).
        await using (var scope = book.Open(Preparer))
        {
            scope.Db.FinanceJournalSources.Add(VirmanRecorderSources.Row(book.Company, bad.Request.Source.SourceId, Guid.NewGuid().ToString("D"), "2"));
            await scope.Db.SaveChangesAsync();
        }

        var items = (await book.AwaitingGeneralManagerAsync(GeneralManager)).Items;
        Assert.Equal(3, items.Count);
        var refusedRow = Assert.Single(items, x => x.ProposalId == bad.Id);
        Assert.Equal((false, (string?)null, AccountingJournalReversalDecisionEligibilityV1.NoEligibleApprover),
            (refusedRow.CanDecide, refusedRow.CannotDecideReason, refusedRow.LockoutReason));
        Assert.All(items.Where(x => x.ProposalId != bad.Id), x => Assert.Equal((true, (string?)null), (x.CanDecide, x.CannotDecideReason)));

        var refused = await book.GeneralManagerApproveAsync(GeneralManager, bad.Id, 2, "p3-1-gm-bad");
        Assert.Equal(AccountingApiStatus.Unavailable, refused.Status);
        Assert.Equal(0, await book.JournalCountAsync());
        Assert.Equal("Approved", (await book.GeneralManagerApproveAsync(GeneralManager, goodVirman.Id, 2, "p3-1-gm-good")).Resource!.Draft.Status);
        Assert.Equal(1, await book.JournalCountAsync());
    }

    [Fact]
    public async Task FNS_D248_another_finance_source_draft_is_not_affected_by_a_cash_transfer_recorder()
    {
        var book = await Book.CreateAsync();
        var draft = await book.CreateDraftAsync(purpose: FinanceNormalJournalRulePlanV1.ExpensePaymentPurpose);
        await book.SeedVirmanSourceAsync(draft.Request.Source.SourceId, Checker.ToString("D"));

        var approved = await book.ApproveAsync(Checker, draft.Id, "fns-d248-expense");

        Assert.Equal(AccountingApiStatus.Ok, approved.Status);
        await book.AssertPostedOnceAsync(draft, Checker);
    }

    private sealed partial class Book
    {
        /// <summary>inceleme: Finance's own cash-transfer record (null: no Finance read).</summary>
        public IFinanceJournalSourceHoldPortV1? FinanceTransfers { get; set; }

        public async Task SeedVirmanSourceAsync(Guid transferId, string recordedBy)
        {
            await using var scope = Open(Preparer);
            scope.Db.FinanceJournalSources.Add(VirmanRecorderSources.Row(Company, transferId, recordedBy));
            await scope.Db.SaveChangesAsync();
        }
    }

    /// <summary>Finance's own record of who recorded one confirmed transfer (synthetic).</summary>
    private sealed class TransferRead(Guid company, Guid transferId, string recordedBy) : IFinanceJournalSourceHoldPortV1
    {
        public ReadOutcome Outcome { get; init; } = ReadOutcome.Found;

        public bool Throws { get; init; }

        public Task<Guid?> CashTransferRecorderAsync(Guid companyId, Guid id, CancellationToken cancellationToken = default) =>
            Throws ? throw new InvalidOperationException("SENTETIK Finance read failure")
                : Task.FromResult<Guid?>(Outcome == ReadOutcome.Found && id == transferId && companyId == company ? Guid.Parse(recordedBy) : null);

        public Task<IFinanceJournalSourceHoldV1> HoldAsync(Guid companyId, FinanceJournalSourceExpectationV1 expected,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
