using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
using Kit = GoymenERP.Accounting.UnitTests.AccountingWorkInboxTestKit;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// WRK-03 (KLN-D124, KLN-D129): the journal reversal proposals and normal journal drafts waiting at the General Manager step,
/// as Onaylarım kinds and their follow-up, on SYNTHETIC rows: listed only to the existing <c>accounting.journal.gm-approve</c>,
/// waiting since the stored manager approval, excluding exactly the General Manager decision's people, and decided at the
/// step's stored General Manager time.
/// </summary>
public sealed partial class AccountingJournalReversalDecisionWorkSourceTests
{
    private static readonly Guid GeneralManagerStepManager = Guid.Parse("0e000000-0000-4000-8000-00000000a001");

    [Fact]
    public async Task General_manager_reversals_list_the_same_items_for_follow_up_with_the_gm_decisions_exclusions()
    {
        await using var kit = new Kit();
        var linked = AwaitingRow(PendingRow(Detail(false)));
        var cancelled = AwaitingRow(PendingRow(Detail(false))); cancelled.Id = Guid.NewGuid(); cancelled.SourceJournalId = Guid.NewGuid();
        var pending = PendingRow(Detail(false)); pending.Id = Guid.NewGuid();
        var managerAt = linked.ProposedAtUtc.AddMinutes(10).ToUniversalTime();
        var voucher = PendingVoucher(cancelled.SourceJournalId, Kit.Caller);
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.JournalReversalProposals.AddRange(linked, cancelled, pending);
            // The newer manager approval is listed second whatever the proposal time.
            db.JournalReversalGeneralManagerSteps.AddRange(GmStep(cancelled.Id, managerAt.AddMinutes(1)), GmStep(linked.Id, managerAt));
            db.FinanceRejectionReversals.Add(FinanceRow(linked.Id, linked.ProposedByUserId));
            db.SourceDocumentVoucherDrafts.Add(voucher);
            db.SourceInvoiceCancellations.Add(PendingCancellation(voucher, Kit.Company));
        });
        var authority = new Kit.FixedAuthority(true, true);
        var fence = kit.Fence(authority: authority);
        var source = new AccountingJournalReversalGeneralManagerWorkInboxSourceV1(kit.Db, fence);

        var screen = await source.ListPendingAsync(Kit.Context(), 10, default);
        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);

        Kit.AssertContractShape(screen, AccountingJournalReversalGeneralManagerWorkInboxSourceV1.KindName);
        AccountingWorkInboxFollowUpAssert.SameAsScreen(screen, followUp);
        Assert.All(authority.Asked, asked => Assert.Equal("accounting.journal.gm-approve", asked.Permission));
        Assert.Equal([linked.Id, cancelled.Id], followUp.Items!.Select(item => item.ItemId));
        var first = followUp.Items![0];
        Assert.Equal(managerAt, first.WaitingSinceUtc);
        Assert.Equal(linked.ProposedByUserId.ToString("D"), first.PreparedBy);
        Assert.Equal(FinanceTexts.Append(GeneralManagerStepManager.ToString("D")).Order(StringComparer.Ordinal), first.ExcludedDeciders);
        Assert.Equal("/muhasebe/genel-mudur-ters-kayit-onaylari", first.Link);
        Assert.True(NativeApprovalQueueRulesV1.IsValidLink(first.Link));
        Assert.Equal([GeneralManagerStepManager.ToString("D"), Kit.CallerText], followUp.Items![1].ExcludedDeciders);
        Assert.True(followUp.Items![1].Excludes(Kit.CallerText));
        Assert.False(kit.Db.ChangeTracker.HasChanges());
        var page = await source.ListPendingForFollowUpAsync(Kit.Company, 1, default);
        Assert.Equal(linked.Id, Assert.Single(page.Items!).ItemId);
        Assert.True(page.HasMore);
        await AccountingWorkInboxFollowUpAssert.DeniedAndUnavailable(kit, source, linked.Id, managerAt);
    }

    [Theory]
    [InlineData("orphan")]
    [InlineData("finance-no-longer-proposed")]
    [InlineData("step-without-awaiting-proposal")]
    [InlineData("scoped")]
    [InlineData("not-granted")]
    public async Task General_manager_reversals_fail_closed_or_refuse(string scenario)
    {
        await using var kit = new Kit();
        var row = AwaitingRow(PendingRow(Detail(false)));
        var step = GmStep(row.Id, row.ProposedAtUtc.AddMinutes(10));
        var link = FinanceRow(row.Id, row.ProposedByUserId);
        if (scenario == "finance-no-longer-proposed") link.Status = (int)AccountingFinanceRejectionReversalStatusV1.ReversalRejected;
        if (scenario == "step-without-awaiting-proposal") row.Status = (int)AccountingJournalReversalProposalStatusV1.Pending;
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.JournalReversalProposals.Add(row);
            if (scenario != "orphan") db.JournalReversalGeneralManagerSteps.Add(step);
            db.FinanceRejectionReversals.Add(link);
        });
        var fence = kit.Fence(authority: new Kit.FixedAuthority(scenario != "not-granted", true));
        var source = new AccountingJournalReversalGeneralManagerWorkInboxSourceV1(kit.Db, fence);
        var context = scenario == "scoped"
            ? Kit.Context() with { GrantScope = new(new HashSet<Guid> { Guid.NewGuid() }, new HashSet<Guid>(), new HashSet<Guid>()) }
            : Kit.Context();

        var screen = await source.ListPendingAsync(context, 10, default);

        Assert.Equal(scenario is "scoped" or "not-granted" ? NativeApprovalQueueOutcomeV1.Denied : NativeApprovalQueueOutcomeV1.Unavailable,
            screen.Outcome);
        Assert.Null(screen.Items);
        if (scenario is not ("scoped" or "not-granted"))
            Assert.Equal(NativeApprovalQueueOutcomeV1.Unavailable, (await source.ListPendingForFollowUpAsync(Kit.Company, 10, default)).Outcome);
    }

    [Theory]
    [InlineData("kln-d17-actor")]
    [InlineData("first-approver")]
    [InlineData("general-manager")]
    public async Task A_kln_d17_actor_is_refused_the_general_manager_reversal_while_a_coded_exclusion_reads_the_row(string scenario)
    {
        await using var kit = new Kit();
        var row = AwaitingRow(PendingRow(Detail(false)));
        var voucher = PendingVoucher(row.SourceJournalId, scenario == "kln-d17-actor" ? Kit.Caller : Kit.Maker);
        var step = GmStep(row.Id, row.ProposedAtUtc.AddMinutes(10));
        if (scenario == "first-approver") step.ManagerApprovedBy = Kit.Caller;
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.JournalReversalProposals.Add(row);
            db.JournalReversalGeneralManagerSteps.Add(step);
            db.SourceDocumentVoucherDrafts.Add(voucher);
            db.SourceInvoiceCancellations.Add(PendingCancellation(voucher, Kit.Company));
        });
        var fence = kit.Fence();
        var source = new AccountingJournalReversalGeneralManagerWorkInboxSourceV1(kit.Db, fence);
        var context = Kit.Context();

        if (scenario == "kln-d17-actor")
        {
            // KLN-D17: the source journal's cancellation actor has no fixed code in the General Manager command; refused here.
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => source.ReadDecisionAsync(context, row.Id, default));
            return;
        }
        var snapshot = Assert.IsType<WorkApprovalDecisionSnapshotV1>(await source.ReadDecisionAsync(context, row.Id, default));
        Assert.Equal(scenario == "first-approver", snapshot.Item.Excludes(context.UserId));
        Assert.True(snapshot.Item.Excludes(Kit.Maker.ToString("D")));
        Assert.True(snapshot.Item.Excludes(row.ProposedByUserId.ToString("D")));
        Assert.True(snapshot.Pending);
        Assert.False(kit.Db.ChangeTracker.HasChanges());
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("approved")]
    [InlineData("rejected")]
    [InlineData("correction-closed")]
    [InlineData("approved-without-journal")]
    [InlineData("without-step")]
    [InlineData("another-cycle")]
    [InlineData("not-found")]
    public async Task A_general_manager_reversal_decision_is_the_steps_stored_answer(string scenario)
    {
        await using var kit = new Kit();
        var row = AwaitingRow(PendingRow(Detail(false)));
        var managerAt = row.ProposedAtUtc.AddMinutes(10).ToUniversalTime();
        var decidedAt = managerAt.AddDays(3);
        var step = GmStep(row.Id, managerAt);
        switch (scenario)
        {
            case "approved" or "approved-without-journal":
                (row.Status, row.DecidedByUserId, row.DecidedAtUtc, row.Version) = (2, Kit.Caller, decidedAt, 3);
                if (scenario == "approved") row.ReversalJournalId = Guid.NewGuid();
                (step.Status, step.DecidedBy, step.DecidedAtUtc) = ((int)AccountingGeneralManagerStepStatusV1.Approved, Kit.Caller, decidedAt);
                break;
            case "rejected" or "correction-closed":
                (row.Status, row.DecidedByUserId, row.DecidedAtUtc, row.DecisionReason, row.Version) = (3, Kit.Caller, decidedAt, Kit.SyntheticReason, 3);
                (step.Status, step.DecidedBy, step.DecidedAtUtc, step.DecisionReason) =
                    ((int)AccountingGeneralManagerStepStatusV1.Rejected, Kit.Caller, decidedAt, Kit.SyntheticReason);
                break;
        }

        await kit.SeedAsync(Kit.Company, db =>
        {
            if (scenario != "not-found") db.JournalReversalProposals.Add(row);
            if (scenario is not ("without-step" or "not-found")) db.JournalReversalGeneralManagerSteps.Add(step);
        });
        var fence = kit.Fence();
        var source = new AccountingJournalReversalGeneralManagerWorkInboxSourceV1(kit.Db, fence);
        var asked = scenario == "another-cycle" ? row.ProposedAtUtc.ToUniversalTime() : managerAt;

        var answer = await source.ReadDecisionAsync(Kit.Company, row.Id, asked, default);

        Assert.Equal(scenario switch
        {
            "pending" => WorkInboxDecisionAnswerV1.StillPending(),
            "approved" => WorkInboxDecisionAnswerV1.Decided(decidedAt, WorkInboxDecisionsV1.Approved),
            "rejected" or "correction-closed" => WorkInboxDecisionAnswerV1.Decided(decidedAt, WorkInboxDecisionsV1.Rejected),
            "another-cycle" => WorkInboxDecisionAnswerV1.NoDecisionRecorded(),
            _ => WorkInboxDecisionAnswerV1.Unavailable(),
        }, answer);
        Assert.True(WorkInboxDecisionsV1.IsValid(answer, asked));
        Assert.False(kit.Db.ChangeTracker.HasChanges());
    }

    // ---- Normal journal draft (manual or virman) at the General Manager step ----

    [Fact]
    public async Task General_manager_normal_drafts_list_the_same_items_for_follow_up_with_the_gm_decisions_exclusions()
    {
        await using var kit = new Kit();
        var older = AwaitingDraft(Kit.Start);
        var newer = AwaitingDraft(Kit.Start.AddMinutes(-30));
        var draft = AwaitingDraft(Kit.Start); draft.Status = (int)NormalJournalDraftStatusV1.Draft;
        var managerAt = Kit.Start.AddHours(1).ToUniversalTime();
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.NormalJournalDrafts.AddRange(newer, older, draft);
            db.NormalJournalDraftGeneralManagerSteps.AddRange(DraftGmStep(newer.Id, managerAt.AddMinutes(5)), DraftGmStep(older.Id, managerAt));
        });
        var authority = new Kit.FixedAuthority(true, true);
        var fence = kit.Fence(authority: authority);
        var source = new AccountingNormalJournalDraftGeneralManagerWorkInboxSourceV1(kit.Db, fence);

        var screen = await source.ListPendingAsync(Kit.Context(), 10, default);
        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);

        Kit.AssertContractShape(screen, AccountingNormalJournalDraftGeneralManagerWorkInboxSourceV1.KindName);
        AccountingWorkInboxFollowUpAssert.SameAsScreen(screen, followUp);
        Assert.All(authority.Asked, asked => Assert.Equal("accounting.journal.gm-approve", asked.Permission));
        Assert.Equal([older.Id, newer.Id], followUp.Items!.Select(item => item.ItemId));
        var first = followUp.Items![0];
        Assert.Equal((managerAt, Kit.Maker.ToString("D"), "/muhasebe/normal-fisler/" + older.Id.ToString("D")),
            (first.WaitingSinceUtc, first.PreparedBy, first.Link));
        Assert.Equal([GeneralManagerStepManager.ToString("D")], first.ExcludedDeciders);
        Assert.True(first.Excludes(Kit.Maker.ToString("D")));
        Assert.False(first.Excludes(Kit.CallerText));
        Assert.False(kit.Db.ChangeTracker.HasChanges());
        await AccountingWorkInboxFollowUpAssert.DeniedAndUnavailable(kit, source, older.Id, managerAt);
    }

    [Fact]
    public async Task A_general_manager_normal_draft_without_its_waiting_step_gives_no_page()
    {
        await using var kit = new Kit();
        await kit.SeedAsync(Kit.Company, db => db.NormalJournalDrafts.Add(AwaitingDraft(Kit.Start)));
        var fence = kit.Fence();
        var source = new AccountingNormalJournalDraftGeneralManagerWorkInboxSourceV1(kit.Db, fence);

        Assert.Equal(NativeApprovalQueueOutcomeV1.Unavailable, (await source.ListPendingAsync(Kit.Context(), 10, default)).Outcome);
        Assert.Equal(NativeApprovalQueueOutcomeV1.Unavailable, (await source.ListPendingForFollowUpAsync(Kit.Company, 10, default)).Outcome);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("approved")]
    [InlineData("rejected")]
    [InlineData("approved-step-draft-waiting")]
    [InlineData("without-step")]
    [InlineData("another-cycle")]
    public async Task A_general_manager_normal_draft_decision_is_the_steps_stored_answer(string scenario)
    {
        await using var kit = new Kit();
        var row = AwaitingDraft(Kit.Start);
        var managerAt = Kit.Start.AddHours(1).ToUniversalTime();
        var decidedAt = managerAt.AddDays(2);
        var step = DraftGmStep(row.Id, managerAt);
        if (scenario is "approved" or "approved-step-draft-waiting")
            (step.Status, step.DecidedBy, step.DecidedAtUtc) = ((int)AccountingGeneralManagerStepStatusV1.Approved, Kit.Caller, decidedAt);
        if (scenario == "approved")
            (row.Status, row.ApprovedByUserId, row.ApprovedAtUtc, row.PostedJournalId) = ((int)NormalJournalDraftStatusV1.Approved, Kit.Caller, decidedAt, row.Id);
        if (scenario == "rejected")
        {
            row.Status = (int)NormalJournalDraftStatusV1.Rejected;
            (step.Status, step.DecidedBy, step.DecidedAtUtc, step.DecisionReason) =
                ((int)AccountingGeneralManagerStepStatusV1.Rejected, Kit.Caller, decidedAt, Kit.SyntheticReason);
        }

        await kit.SeedAsync(Kit.Company, db =>
        {
            db.NormalJournalDrafts.Add(row);
            if (scenario != "without-step") db.NormalJournalDraftGeneralManagerSteps.Add(step);
        });
        var fence = kit.Fence();
        var source = new AccountingNormalJournalDraftGeneralManagerWorkInboxSourceV1(kit.Db, fence);
        var asked = scenario == "another-cycle" ? row.PreparedAtUtc : managerAt;

        var answer = await source.ReadDecisionAsync(Kit.Company, row.Id, asked, default);

        Assert.Equal(scenario switch
        {
            "pending" => WorkInboxDecisionAnswerV1.StillPending(),
            "approved" => WorkInboxDecisionAnswerV1.Decided(decidedAt, WorkInboxDecisionsV1.Approved),
            "rejected" => WorkInboxDecisionAnswerV1.Decided(decidedAt, WorkInboxDecisionsV1.Rejected),
            "another-cycle" => WorkInboxDecisionAnswerV1.NoDecisionRecorded(),
            _ => WorkInboxDecisionAnswerV1.Unavailable(),
        }, answer);
        Assert.True(WorkInboxDecisionsV1.IsValid(answer, asked));
    }

    private static AccountingJournalReversalProposalRow AwaitingRow(AccountingJournalReversalProposalRow row)
    {
        (row.Status, row.Version) = ((int)AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager, 2);
        return row;
    }

    private static AccountingJournalReversalGeneralManagerStepRow GmStep(Guid proposal, DateTimeOffset managerAt) => new()
    {
        CompanyId = Kit.Company, ProposalId = proposal, ManagerApprovedBy = GeneralManagerStepManager,
        ManagerApprovedAtUtc = managerAt.ToUniversalTime(), LimitTl = 1000m, LimitVersion = 1, JournalIsTurkishLira = true,
        TotalDebit = 5000m, Status = (int)AccountingGeneralManagerStepStatusV1.Awaiting,
    };

    private static AccountingNormalJournalDraftGeneralManagerStepRow DraftGmStep(Guid draft, DateTimeOffset managerAt) => new()
    {
        CompanyId = Kit.Company, DraftId = draft, ManagerApprovedBy = GeneralManagerStepManager,
        ManagerApprovedAtUtc = managerAt.ToUniversalTime(), PeriodId = Period, LimitTl = 1000m, LimitVersion = 1,
        JournalIsTurkishLira = true, TotalDebit = 5000m, Status = (int)AccountingGeneralManagerStepStatusV1.Awaiting,
    };

    private static NormalJournalDraftRow AwaitingDraft(DateTimeOffset at) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Kit.Company, Status = (int)NormalJournalDraftStatusV1.AwaitingGeneralManager, Version = 2,
        ContentHash = new string('c', 64), PreparedByUserId = Kit.Maker, PreparedAtUtc = at.ToUniversalTime(),
        Consumer = "SENTETIK-consumer", MessageId = "SENTETIK-" + Guid.NewGuid().ToString("N"), SourceId = Guid.NewGuid(),
        PostingPurpose = "SENTETIK-purpose", PostingRuleVersion = "1", CurrencyId = Guid.NewGuid(),
        TransactionDate = new DateOnly(2026, 11, 20), AccountingDate = new DateOnly(2026, 11, 20), RecordedAtUtc = at.ToUniversalTime(),
        AccountPlanSourceVersion = "SENTETIK-plan", AccountPlanSourceSha256 = new string('d', 64), AccountPlanApprovedByUserId = Kit.Maker,
        AccountPlanApprovedAtUtc = at.ToUniversalTime(), PostingRuleApprovedByUserId = Kit.Maker, PostingRuleApprovedAtUtc = at.ToUniversalTime(),
        CreatedAtUtc = at.ToUniversalTime(), UpdatedAtUtc = at.ToUniversalTime(),
    };
}
