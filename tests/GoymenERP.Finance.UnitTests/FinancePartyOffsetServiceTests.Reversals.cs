using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FX-F3: the reversal (ters kayıt) of an approved party offset — maker-checker, both items restored once in one save, the
/// offset row untouched, each foreign leg's realized difference reversed on the reversal day, no money movement, stated
/// refusals and the as-of read. SENTETIK / NOT_ENV service evidence; the real-SQL index and Down guard are relational.
/// </summary>
public sealed partial class FinancePartyOffsetServiceTests
{
    private static readonly DateOnly ReversalDay = new(2026, 12, 8);

    [Fact]
    public async Task Approved_reversal_restores_both_items_once_keeps_the_offset_row_and_moves_no_money()
    {
        await using var run = new Run();
        var (offset, receivable, payable) = await ApprovedOffsetAsync(run, "1000.00", "400.00", "400.00");
        run.Db.ChangeTracker.Clear();
        var offsetBefore = await run.Db.PartyOffsets.AsNoTracking().SingleAsync();

        var proposed = await run.Proposer.ProposeReversalAsync(run.ProposerContext, new("reverse"), offset,
            ReversalRequest(), default);
        Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome);
        Assert.Equal((FinancePartyOffsetStatusV1.Proposed, offset), (proposed.Reversal!.Status, proposed.Reversal.OffsetId));
        run.Db.ChangeTracker.Clear();
        Assert.Equal("600.00", (await run.Db.OpenItems.SingleAsync(x => x.Id == receivable)).OutstandingAmountText);

        var approved = await run.Approver.ApproveReversalAsync(run.ApproverContext, new("reverse-approve"), offset,
            proposed.Reversal.Id, new("1", null), default);

        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
        Assert.Equal((FinancePartyOffsetStatusV1.Approved, Run.ApproverId, "2"),
            (approved.Reversal!.Status, approved.Reversal.DecidedBy, approved.Reversal.Version));
        run.Db.ChangeTracker.Clear();
        var receivableRow = await run.Db.OpenItems.SingleAsync(x => x.Id == receivable);
        var payableRow = await run.Db.OpenItems.SingleAsync(x => x.Id == payable);
        Assert.Equal(("1000.00", FinanceOpenItemStatuses.Open, 3L),
            (receivableRow.OutstandingAmountText, receivableRow.Status, receivableRow.Version));
        Assert.Equal(("400.00", FinanceOpenItemStatuses.Open, 3L),
            (payableRow.OutstandingAmountText, payableRow.Status, payableRow.Version));
        var offsetAfter = await run.Db.PartyOffsets.AsNoTracking().SingleAsync();
        Assert.Equal((offsetBefore.Status, offsetBefore.Version, offsetBefore.AmountText),
            (offsetAfter.Status, offsetAfter.Version, offsetAfter.AmountText));
        Assert.Empty(await run.Db.MoneyEvents.ToArrayAsync());
        Assert.Empty(await run.Db.OutgoingMoneyEvents.ToArrayAsync());
        Assert.Empty(await run.Db.Allocations.ToArrayAsync());
        Assert.Empty(await run.Db.PaymentAllocations.ToArrayAsync());
        Assert.Equal(["finance.party-offset.reversal-proposed.v1", "finance.party-offset.reversal-approved.v1"],
            run.Audit.Events.Skip(2).Select(x => x.EventType));

        var replay = await run.Approver.ApproveReversalAsync(run.ApproverContext, new("reverse-approve"), offset,
            proposed.Reversal.Id, new("1", null), default);
        Assert.True(replay.Replayed);
        Assert.Equal(approved.Reversal, replay.Reversal);
        run.Db.ChangeTracker.Clear();
        Assert.Equal("1000.00", (await run.Db.OpenItems.SingleAsync(x => x.Id == receivable)).OutstandingAmountText);

        var read = await run.Approver.GetAuthorizedAsync(run.ApproverContext, offset, default);
        Assert.Equal(FinancePartyOffsetStatusV1.Approved, Assert.Single(read.Reversals!).Status);
    }

    [Fact]
    public async Task The_proposer_cannot_approve_their_own_reversal_and_one_live_reversal_per_offset()
    {
        await using var run = new Run();
        var (offset, receivable, _) = await ApprovedOffsetAsync(run, "100.00", "100.00", "100.00");
        var first = await run.Proposer.ProposeReversalAsync(run.ProposerContext, new("first"), offset, ReversalRequest(), default);

        var self = await run.Proposer.ApproveReversalAsync(run.ProposerContext, new("self"), offset, first.Reversal!.Id,
            new("1", null), default);
        Assert.Equal((CommandOutcome.Denied, FinancePartyOffsetCodesV1.ApproverIsProposer), (self.Outcome, self.Code));
        var second = await run.Proposer.ProposeReversalAsync(run.ProposerContext, new("second"), offset, ReversalRequest(), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.AlreadyReversed), (second.Outcome, second.Code));
        var pending = await run.Approver.PendingReversalsAuthorizedAsync(run.ApproverContext, default);
        Assert.Equal(first.Reversal.Id, Assert.Single(pending.Reversals!).Id);

        var noReason = await run.Approver.RejectReversalAsync(run.ApproverContext, new("reject-bare"), offset, first.Reversal.Id,
            new("1", null), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.RequestInvalid), (noReason.Outcome, noReason.Code));
        var rejected = await run.Approver.RejectReversalAsync(run.ApproverContext, new("reject"), offset, first.Reversal.Id,
            new("1", "SENTETIK mahsup yerinde kalsın"), default);
        Assert.Equal(FinancePartyOffsetStatusV1.Rejected, rejected.Reversal!.Status);
        run.Db.ChangeTracker.Clear();
        var item = await run.Db.OpenItems.SingleAsync(x => x.Id == receivable);
        Assert.Equal(("0.00", FinanceOpenItemStatuses.Closed, 2L), (item.OutstandingAmountText, item.Status, item.Version));

        var again = await run.Proposer.ProposeReversalAsync(run.ProposerContext, new("again"), offset, ReversalRequest(), default);
        Assert.Equal(CommandOutcome.Succeeded, again.Outcome);
        var decidedAgain = await run.Approver.ApproveReversalAsync(run.ApproverContext, new("decide-rejected"), offset,
            first.Reversal.Id, new("2", null), default);
        Assert.Equal((CommandOutcome.VersionConflict, FinancePartyOffsetCodesV1.NotPending), (decidedAgain.Outcome, decidedAgain.Code));
    }

    [Fact]
    public async Task A_reversal_outside_the_rules_is_a_stated_refusal_that_stores_nothing()
    {
        await using var run = new Run();
        var receivable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Receivable, "50.00");
        var payable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Payable, "50.00");
        var pendingOffset = await run.Proposer.ProposeAsync(run.ProposerContext, new("pending"), run.Request(receivable, payable, "10.00"), default);
        var notApproved = await run.Proposer.ProposeReversalAsync(run.ProposerContext, new("not-approved"),
            pendingOffset.Resource!.Id, ReversalRequest() with { OffsetExpectedVersion = "1" }, default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.NotApproved), (notApproved.Outcome, notApproved.Code));
        await run.Approver.ApproveAsync(run.ApproverContext, new("approve"), pendingOffset.Resource.Id, new("1", null), default);

        var early = await run.Proposer.ProposeReversalAsync(run.ProposerContext, new("early"), pendingOffset.Resource.Id,
            ReversalRequest() with { OccurredOn = OffsetDay.AddDays(-1) }, default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.ReversalBeforeOffset), (early.Outcome, early.Code));
        var missing = await run.Proposer.ProposeReversalAsync(run.ProposerContext, new("missing"), Guid.NewGuid(), ReversalRequest(), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.NotFound), (missing.Outcome, missing.Code));
        var invalid = await run.Proposer.ProposeReversalAsync(run.ProposerContext, new("invalid"), pendingOffset.Resource.Id,
            ReversalRequest() with { Reason = " " }, default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.RequestInvalid), (invalid.Outcome, invalid.Code));
        var staleRequest = ReversalRequest() with { OffsetExpectedVersion = "1" };
        var stale = await run.Proposer.ProposeReversalAsync(run.ProposerContext, new("stale"), pendingOffset.Resource.Id,
            staleRequest, default);
        Assert.Equal((CommandOutcome.VersionConflict, FinancePartyOffsetCodesV1.VersionConflict), (stale.Outcome, stale.Code));
        var staleReplay = await run.Proposer.ProposeReversalAsync(run.ProposerContext, new("stale"), pendingOffset.Resource.Id,
            staleRequest, default);
        Assert.True(staleReplay.Replayed);

        run.Db.ChangeTracker.Clear();
        Assert.Empty(await run.Db.PartyOffsetReversals.ToArrayAsync());
    }

    [Fact]
    public async Task A_foreign_offsets_reversal_reverses_each_legs_fact_on_the_reversal_day_and_completion_skips_them()
    {
        // The legs were recorded pending (no rate on the offset day); the reversal reverses the recorded facts, so a later
        // completion of that day finds nothing to complete.
        await using var run = new Run();
        var dollar = Guid.NewGuid();
        var receivable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Receivable, "100.00", dollar, invoiceRate: "34.00", functional: "3400.00");
        var payable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Payable, "100.00", dollar, invoiceRate: "36.00", functional: "3600.00");
        var proposed = await run.Proposer.ProposeAsync(run.ProposerContext, new("fx"), run.Request(receivable, payable, "100.00"), default);
        await run.Approver.ApproveAsync(run.ApproverContext, new("fx-approve"), proposed.Resource!.Id, new("1", null), default);
        var reversal = await run.Proposer.ProposeReversalAsync(run.ProposerContext, new("fx-reverse"), proposed.Resource.Id,
            ReversalRequest(), default);
        var approved = await run.Approver.ApproveReversalAsync(run.ApproverContext, new("fx-reverse-approve"), proposed.Resource.Id,
            reversal.Reversal!.Id, new("1", null), default);
        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);

        run.Db.ChangeTracker.Clear();
        var reversed = await run.Db.RealizedExchangeDifferences
            .Where(x => x.EventKind == FinanceRealizedExchangeDifferenceEvents.Reversed).OrderBy(x => x.SourceKind).ToArrayAsync();
        Assert.Equal(new[] { FinanceRealizedExchangeDifferenceSources.OffsetReceivable, FinanceRealizedExchangeDifferenceSources.OffsetPayable },
            reversed.Select(x => x.SourceKind));
        Assert.All(reversed, fact => Assert.Equal((proposed.Resource.Id, (DateOnly?)ReversalDay),
            (fact.AllocationId, fact.EconomicDate)));
        run.RateSource.Rate = 35m;
        var completion = await run.CompletionAsync(OffsetDay);
        Assert.Equal((CommandOutcome.Succeeded, 0), (completion.Outcome, completion.Completed));
        Assert.Empty(await run.Db.MoneyEvents.ToArrayAsync());
    }

    [Fact]
    public async Task A_reversal_after_completion_reverses_each_legs_completed_fact()
    {
        // Review B (#1317) P3: a leg recorded pending and completed later is reversed through its Completed fact.
        await using var run = new Run();
        var dollar = Guid.NewGuid();
        var receivable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Receivable, "100.00", dollar, invoiceRate: "34.00", functional: "3400.00");
        var payable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Payable, "100.00", dollar, invoiceRate: "36.00", functional: "3600.00");
        var proposed = await run.Proposer.ProposeAsync(run.ProposerContext, new("done"), run.Request(receivable, payable, "100.00"), default);
        await run.Approver.ApproveAsync(run.ApproverContext, new("done-approve"), proposed.Resource!.Id, new("1", null), default);
        run.RateSource.Rate = 35m;
        Assert.Equal(2, (await run.CompletionAsync(OffsetDay)).Completed);

        var reversal = await run.Proposer.ProposeReversalAsync(run.ProposerContext, new("done-reverse"), proposed.Resource.Id,
            ReversalRequest(), default);
        var approved = await run.Approver.ApproveReversalAsync(run.ApproverContext, new("done-reverse-approve"),
            proposed.Resource.Id, reversal.Reversal!.Id, new("1", null), default);
        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);

        run.Db.ChangeTracker.Clear();
        var facts = await run.Db.RealizedExchangeDifferences.AsNoTracking().ToArrayAsync();
        var completed = facts.Where(x => x.EventKind == FinanceRealizedExchangeDifferenceEvents.Completed).ToArray();
        var reversed = facts.Where(x => x.EventKind == FinanceRealizedExchangeDifferenceEvents.Reversed).ToArray();
        Assert.Equal(2, completed.Length);
        Assert.Equal(completed.Select(x => x.Id).OrderBy(x => x), reversed.Select(x => x.ReversesId!.Value).OrderBy(x => x));
        Assert.All(reversed, fact => Assert.Equal(("100.00", (DateOnly?)ReversalDay),
            (fact.DifferenceText, fact.EconomicDate)));
    }

    [Fact]
    public async Task The_as_of_open_item_read_restores_a_reversed_offset_from_the_reversal_day()
    {
        await using var run = new Run();
        var (offset, _, _) = await ApprovedOffsetAsync(run, "100.00", "100.00", "30.00");
        var reversal = await run.Proposer.ProposeReversalAsync(run.ProposerContext, new("dated"), offset, ReversalRequest(), default);
        await run.Approver.ApproveReversalAsync(run.ApproverContext, new("dated-approve"), offset, reversal.Reversal!.Id,
            new("1", null), default);
        run.Db.ChangeTracker.Clear();

        foreach (var (day, expected) in new[] { (OffsetDay.AddDays(-1), "100.00"), (OffsetDay, "70.00"), (ReversalDay, "100.00") })
        {
            var company = new CompanyContext(); company.Set(run.Company);
            var read = await new FinanceOpenItemReadService(run.Db, company, new User(run.Company, Run.ProposerId), new Permissions(null))
                .ListAsOfAuthorizedAsync(run.ProposerContext, day, FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), default);
            Assert.Equal(ReadOutcome.Found, read.Outcome);
            Assert.Equal(expected, Assert.Single(read.Resource!.Items).OutstandingAmount.Money!.Amount);
        }
    }

    [Fact]
    public async Task A_decided_reversal_is_never_decided_again_or_deleted_even_past_the_service()
    {
        await using var run = new Run();
        var (offset, _, _) = await ApprovedOffsetAsync(run, "10.00", "10.00", "10.00");
        var reversal = await run.Proposer.ProposeReversalAsync(run.ProposerContext, new("guard"), offset, ReversalRequest(), default);
        await run.Approver.ApproveReversalAsync(run.ApproverContext, new("guard-approve"), offset, reversal.Reversal!.Id,
            new("1", null), default);
        run.Db.ChangeTracker.Clear();

        var row = await run.Db.PartyOffsetReversals.SingleAsync();
        row.Status = FinancePartyOffsetStatuses.Rejected;
        row.DecisionReason = "SENTETIK ikinci karar";
        row.Version++;
        await Assert.ThrowsAsync<InvalidOperationException>(() => run.Db.SaveChangesAsync());

        run.Db.ChangeTracker.Clear();
        run.Db.PartyOffsetReversals.Remove(await run.Db.PartyOffsetReversals.SingleAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => run.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task Without_the_approve_permission_or_in_another_company_a_reversal_is_neither_decided_nor_read()
    {
        await using var run = new Run();
        var (offset, receivable, _) = await ApprovedOffsetAsync(run, "10.00", "10.00", "10.00");
        var reversal = await run.Proposer.ProposeReversalAsync(run.ProposerContext, new("fence"), offset, ReversalRequest(), default);

        var denied = await run.ApproverWith(FinanceAction.ApprovePartyOffset).ApproveReversalAsync(run.ApproverContext,
            new("fence-approve"), offset, reversal.Reversal!.Id, new("1", null), default);
        Assert.Equal(CommandOutcome.Denied, denied.Outcome);
        var (other, otherContext) = run.InOtherCompany();
        var foreign = await other.ApproveReversalAsync(otherContext, new("foreign"), offset, reversal.Reversal.Id, new("1", null), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.ReversalNotFound), (foreign.Outcome, foreign.Code));
        Assert.Empty((await other.PendingReversalsAuthorizedAsync(otherContext, default)).Reversals!);

        run.Db.ChangeTracker.Clear();
        Assert.Equal(FinancePartyOffsetStatuses.Proposed, (await run.Db.PartyOffsetReversals.SingleAsync()).Status);
        Assert.Equal("0.00", (await run.Db.OpenItems.SingleAsync(x => x.Id == receivable)).OutstandingAmountText);
    }

    private static async Task<(Guid Offset, Guid Receivable, Guid Payable)> ApprovedOffsetAsync(Run run, string receivableAmount,
        string payableAmount, string offsetAmount)
    {
        var receivable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Receivable, receivableAmount);
        var payable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Payable, payableAmount);
        var proposed = await run.Proposer.ProposeAsync(run.ProposerContext, new("offset-" + Guid.NewGuid().ToString("N")),
            run.Request(receivable, payable, offsetAmount), default);
        var approved = await run.Approver.ApproveAsync(run.ApproverContext, new("offset-approve-" + Guid.NewGuid().ToString("N")),
            proposed.Resource!.Id, new("1", null), default);
        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
        return (proposed.Resource.Id, receivable, payable);
    }

    private static ProposeFinancePartyOffsetReversalV1 ReversalRequest() =>
        new(Guid.NewGuid(), "2", ReversalDay, "SENTETIK mahsup ters kaydı");
}
