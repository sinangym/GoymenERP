using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
using Kit = GoymenERP.Accounting.UnitTests.AccountingWorkInboxTestKit;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the journal reversal proposals as Work's follow-up cycle reads them,
/// on SYNTHETIC rows: the same items as the screen list (the proposer, the KLN-D17 cancellation actor and the Finance people
/// alike), only under the resolved company, and the manager cycle's decision from the proposal and its General Manager step.
/// </summary>
public sealed partial class AccountingJournalReversalDecisionWorkSourceTests
{
    [Fact]
    public async Task The_follow_up_list_equals_the_screen_list_with_the_same_maker_cancellation_actor_and_finance_people()
    {
        await using var kit = new Kit();
        var linked = PendingRow(Detail(false));
        var cancelled = PendingRow(Detail(false)); cancelled.Id = Guid.NewGuid(); cancelled.SourceJournalId = Guid.NewGuid();
        cancelled.ProposedAtUtc = linked.ProposedAtUtc.AddMinutes(1);
        var voucher = PendingVoucher(cancelled.SourceJournalId, Kit.Caller);
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.JournalReversalProposals.AddRange(linked, cancelled);
            db.FinanceRejectionReversals.Add(FinanceRow(linked.Id, linked.ProposedByUserId));
            db.SourceDocumentVoucherDrafts.Add(voucher);
            db.SourceInvoiceCancellations.Add(PendingCancellation(voucher, Kit.Company));
        });
        var fence = kit.Fence();
        var source = new AccountingJournalReversalWorkInboxSourceV1(kit.Db, fence);

        var screen = await source.ListPendingAsync(Kit.Context(), 10, default);
        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);

        AccountingWorkInboxFollowUpAssert.SameAsScreen(screen, followUp);
        Assert.Equal(FinanceTexts, followUp.Items!.Single(item => item.ItemId == linked.Id).ExcludedDeciders);
        Assert.Equal([Kit.CallerText], followUp.Items!.Single(item => item.ItemId == cancelled.Id).ExcludedDeciders);
        Assert.False(kit.Db.ChangeTracker.HasChanges());
        var page = await source.ListPendingForFollowUpAsync(Kit.Company, 1, default);
        Assert.Equal(linked.Id, Assert.Single(page.Items!).ItemId);
        Assert.True(page.HasMore);
    }

    [Fact]
    public async Task The_follow_up_list_of_another_company_is_denied_and_an_owner_failure_is_unavailable()
    {
        await using var kit = new Kit();
        var row = PendingRow(Detail(false));
        await kit.SeedAsync(Kit.Company, db => db.JournalReversalProposals.Add(row));
        var fence = kit.Fence();
        var source = new AccountingJournalReversalWorkInboxSourceV1(kit.Db, fence);

        Assert.Equal(NativeApprovalQueueOutcomeV1.Denied, (await source.ListPendingForFollowUpAsync(Kit.OtherCompany, 10, default)).Outcome);
        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(),
            await source.ReadDecisionAsync(Kit.OtherCompany, row.Id, row.ProposedAtUtc, default));
        await kit.Db.DisposeAsync();
        Assert.Equal(NativeApprovalQueueOutcomeV1.Unavailable, (await source.ListPendingForFollowUpAsync(Kit.Company, 10, default)).Outcome);
        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(), await source.ReadDecisionAsync(Kit.Company, row.Id, row.ProposedAtUtc, default));
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("approved")]
    [InlineData("rejected")]
    [InlineData("awaiting-general-manager")]
    [InlineData("general-manager-rejected")]
    [InlineData("awaiting-without-step")]
    [InlineData("another-cycle")]
    [InlineData("not-found")]
    public async Task The_decision_is_the_proposals_own_recorded_answer_for_the_managers_cycle(string scenario)
    {
        await using var kit = new Kit();
        var row = PendingRow(Detail(false));
        var since = row.ProposedAtUtc.ToUniversalTime();
        var decidedAt = since.AddMinutes(25);
        var managerAt = since.AddMinutes(12);
        AccountingJournalReversalGeneralManagerStepRow? step = null;
        switch (scenario)
        {
            case "approved":
                (row.Status, row.DecidedByUserId, row.DecidedAtUtc, row.ReversalJournalId, row.Version) = (2, Kit.Caller, decidedAt, Guid.NewGuid(), 2);
                break;
            case "rejected":
                (row.Status, row.DecidedByUserId, row.DecidedAtUtc, row.DecisionReason, row.Version) = (3, Kit.Caller, decidedAt, Kit.SyntheticReason, 2);
                break;
            case "awaiting-general-manager" or "general-manager-rejected" or "awaiting-without-step":
                (row.Status, row.Version) = (4, 2);
                if (scenario == "general-manager-rejected")
                    (row.Status, row.DecidedByUserId, row.DecidedAtUtc, row.DecisionReason, row.Version) = (3, Kit.Caller, decidedAt, Kit.SyntheticReason, 3);
                if (scenario != "awaiting-without-step") step = Step(row.Id, managerAt);
                break;
        }

        await kit.SeedAsync(Kit.Company, db =>
        {
            if (scenario != "not-found") db.JournalReversalProposals.Add(row);
            if (step is not null) db.JournalReversalGeneralManagerSteps.Add(step);
        });
        var fence = kit.Fence();
        var source = new AccountingJournalReversalWorkInboxSourceV1(kit.Db, fence);

        var answer = await source.ReadDecisionAsync(Kit.Company, row.Id, scenario == "another-cycle" ? since.AddDays(-1) : since, default);

        var expected = scenario switch
        {
            "pending" => WorkInboxDecisionAnswerV1.StillPending(),
            "approved" => WorkInboxDecisionAnswerV1.Decided(decidedAt, WorkInboxDecisionsV1.Approved),
            "rejected" => WorkInboxDecisionAnswerV1.Decided(decidedAt, WorkInboxDecisionsV1.Rejected),
            // The manager approved at the step's recorded time; what the General Manager decides later is another step.
            "awaiting-general-manager" or "general-manager-rejected" => WorkInboxDecisionAnswerV1.Decided(managerAt, WorkInboxDecisionsV1.Approved),
            "another-cycle" => WorkInboxDecisionAnswerV1.NoDecisionRecorded(),
            _ => WorkInboxDecisionAnswerV1.Unavailable(),
        };
        Assert.Equal(expected, answer);
        Assert.True(WorkInboxDecisionsV1.IsValid(answer, scenario == "another-cycle" ? since.AddDays(-1) : since));
        Assert.False(kit.Db.ChangeTracker.HasChanges());
    }

    private static AccountingJournalReversalGeneralManagerStepRow Step(Guid proposal, DateTimeOffset managerAt) => new()
    {
        CompanyId = Kit.Company, ProposalId = proposal, ManagerApprovedBy = Kit.Caller, ManagerApprovedAtUtc = managerAt,
        LimitTl = 1000m, LimitVersion = 1, JournalIsTurkishLira = true, TotalDebit = 5000m,
        Status = (int)AccountingGeneralManagerStepStatusV1.Awaiting,
    };
}
