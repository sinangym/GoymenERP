using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
using Kit = GoymenERP.Accounting.UnitTests.AccountingWorkInboxTestKit;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// Onaylarım exclusions for Finance-linked reversals: a pending proposal linked to a Finance rejection row lists that row's
/// people (the roles the decision refuses) as excluded deciders beside the proposer; a link that cannot be established
/// produces no page; the decision read and the receipts bind the same list.
/// </summary>
public sealed partial class AccountingJournalReversalDecisionWorkSourceTests
{
    // Synthetic people. Sorted ordinally: FinanceA < FinanceB < FinanceC < FinanceD.
    private static readonly Guid FinanceA = Guid.Parse("0a000000-0000-4000-8000-00000000f001");
    private static readonly Guid FinanceB = Guid.Parse("0b000000-0000-4000-8000-00000000f002");
    private static readonly Guid FinanceC = Guid.Parse("0c000000-0000-4000-8000-00000000f003");
    private static readonly Guid FinanceD = Guid.Parse("0d000000-0000-4000-8000-00000000f004");

    private static readonly string[] FinanceTexts =
        [FinanceA.ToString("D"), FinanceB.ToString("D"), FinanceC.ToString("D"), FinanceD.ToString("D")];

    [Fact]
    public async Task A_finance_linked_pending_proposal_lists_every_finance_person_sorted_and_distinct_without_the_proposer()
    {
        await using var kit = new Kit();
        var linked = PendingRow(Detail(false));
        var plain = PendingRow(Detail(false)); plain.Id = Guid.NewGuid(); plain.SourceJournalId = Guid.NewGuid();
        plain.ProposedAtUtc = linked.ProposedAtUtc.AddMinutes(1);
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.JournalReversalProposals.AddRange(linked, plain);
            db.FinanceRejectionReversals.Add(FinanceRow(linked.Id, linked.ProposedByUserId));
        });
        var fence = kit.Fence();
        var source = new AccountingJournalReversalWorkInboxSourceV1(kit.Db, fence);

        var result = await source.ListPendingAsync(Kit.Context(), 10, default);

        Assert.Equal(2, result.Items!.Count);
        var item = result.Items.Single(x => x.ItemId == linked.Id);
        Assert.Equal(Kit.Maker.ToString("D"), item.PreparedBy);
        // Rejecter = recorder = proposer (FNS-D237) stays PreparedBy only; the duplicate person is listed once.
        Assert.Equal(FinanceTexts, item.ExcludedDeciders);
        Assert.All(FinanceTexts, person => Assert.True(item.Excludes(person)));
        Assert.True(item.Excludes(Kit.Maker.ToString("D")));
        Assert.False(item.Excludes(Kit.CallerText));
        Assert.Null(result.Items.Single(x => x.ItemId == plain.Id).ExcludedDeciders);
        Assert.False(kit.Db.ChangeTracker.HasChanges());
    }

    [Fact]
    public void Finance_people_and_the_cancellation_actor_are_merged_into_one_sorted_list()
    {
        var row = PendingRow(Detail(false));
        var page = AccountingJournalReversalWorkInboxSourceV1.BuildPendingPage([row], [new(Journal, FinanceC)],
            [FinanceRow(row.Id, Kit.Caller)], 1, Kit.Company);

        var item = Assert.Single(page.Items!);
        // The rejecter/recorder (Caller) is not the proposer here, so they are excluded too.
        Assert.Equal(FinanceTexts.Append(Kit.CallerText).Order(StringComparer.Ordinal), item.ExcludedDeciders);
    }

    [Theory]
    [InlineData("empty-rejecter")] [InlineData("empty-recorder")] [InlineData("empty-original-recorder")]
    [InlineData("empty-original-preparer")] [InlineData("empty-reverses-recorder")] [InlineData("empty-reverses-preparer")]
    [InlineData("empty-reversal-preparer")] [InlineData("duplicate-link")] [InlineData("other-company")]
    [InlineData("status-without-proposal")] [InlineData("unlisted-proposal")]
    public void A_malformed_or_ambiguous_finance_link_produces_no_page(string fault)
    {
        var row = PendingRow(Detail(false)); var link = FinanceRow(row.Id, row.ProposedByUserId);
        IReadOnlyList<AccountingFinanceRejectionReversalRow> links = [link];
        switch (fault)
        {
            case "empty-rejecter": link.RejectedBy = Guid.Empty; break;
            case "empty-recorder": link.RecordedBy = Guid.Empty; break;
            case "empty-original-recorder": link.OriginalRecordedBy = Guid.Empty; break;
            case "empty-original-preparer": link.OriginalPreparedBy = Guid.Empty; break;
            case "empty-reverses-recorder": link.ReversesRecordedBy = Guid.Empty; break;
            case "empty-reverses-preparer": link.ReversesPreparedBy = Guid.Empty; break;
            case "empty-reversal-preparer": link.ReversalPreparedBy = Guid.Empty; break;
            case "duplicate-link": links = [link, FinanceRow(row.Id, row.ProposedByUserId)]; break;
            case "other-company": link.CompanyId = Kit.OtherCompany; break;
            case "status-without-proposal": link.Status = (int)AccountingFinanceRejectionReversalStatusV1.WaitingPeriod; break;
            default: link.ProposalId = Guid.NewGuid(); break;
        }

        var page = AccountingJournalReversalWorkInboxSourceV1.BuildPendingPage([row], [], links, 1, Kit.Company);

        Assert.Null(page.Items); Assert.False(page.HasMore);
    }

    [Fact]
    public async Task A_malformed_finance_link_makes_the_source_unavailable_instead_of_listing_without_its_people()
    {
        await using var kit = new Kit();
        var row = PendingRow(Detail(false)); var link = FinanceRow(row.Id, row.ProposedByUserId); link.OriginalPreparedBy = Guid.Empty;
        await kit.SeedAsync(Kit.Company, db => { db.JournalReversalProposals.Add(row); db.FinanceRejectionReversals.Add(link); });
        var fence = kit.Fence();
        var source = new AccountingJournalReversalWorkInboxSourceV1(kit.Db, fence);

        var result = await source.ListPendingAsync(Kit.Context(), 10, default);

        Assert.Equal(NativeApprovalQueueOutcomeV1.Unavailable, result.Outcome);
        Assert.Null(result.Items);
    }

    [Fact]
    public void More_excluded_people_than_the_per_item_limit_are_refused_never_truncated()
    {
        var many = Enumerable.Range(1, WorkInboxRulesV1.MaxExcludedDecidersPerItem + 1)
            .Select(i => Guid.Parse($"0e000000-0000-4000-8000-{i:D12}")).ToArray();

        Assert.False(AccountingJournalReversalWorkInboxSourceV1.TryExcludedDeciders(Kit.Maker, null, many, out var refused));
        Assert.Null(refused);
        Assert.True(AccountingJournalReversalWorkInboxSourceV1.TryExcludedDeciders(Kit.Maker, null,
            many.Take(WorkInboxRulesV1.MaxExcludedDecidersPerItem).ToArray(), out var exact));
        Assert.Equal(WorkInboxRulesV1.MaxExcludedDecidersPerItem, exact!.Count);
        // With the proposer among them the list fits: the proposer stays PreparedBy.
        Assert.True(AccountingJournalReversalWorkInboxSourceV1.TryExcludedDeciders(many[0], null, many, out var withProposer));
        Assert.Equal(WorkInboxRulesV1.MaxExcludedDecidersPerItem, withProposer!.Count);
        Assert.DoesNotContain(many[0].ToString("D"), withProposer);
    }

    [Fact]
    public async Task The_decision_item_equals_the_list_item_and_both_bindings_hold()
    {
        await using var kit = new Kit();
        var detail = FinanceDetail();
        var row = PendingRow(detail);
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.JournalReversalProposals.Add(row); db.FinanceRejectionReversals.Add(FinanceRow(row.Id, row.ProposedByUserId));
        });
        var fence = kit.Fence();
        var source = new AccountingJournalReversalWorkInboxSourceV1(kit.Db, fence, new Owner { Detail = detail });

        var listed = Assert.Single((await source.ListPendingAsync(Kit.Context(), 10, default)).Items!);
        var decision = Assert.IsType<WorkApprovalDecisionSnapshotV1>(await source.ReadDecisionAsync(Kit.Context(), Proposal, default));

        Assert.Equal(JsonSerializer.Serialize(listed, Json), JsonSerializer.Serialize(decision.Item, Json));
        Assert.Equal(FinanceTexts, decision.Item.ExcludedDeciders);
        Assert.True(AccountingJournalReversalDecisionBindingV1.MatchesDecisionItem(listed, detail));
        Assert.True(AccountingJournalReversalDecisionBindingV1.MatchesDecisionProof(decision.Item, decision.JournalReversalProof));
        // A list without the Finance people does not bind to the owner's detail.
        Assert.False(AccountingJournalReversalDecisionBindingV1.MatchesDecisionItem(listed with { ExcludedDeciders = null }, detail));
        Assert.False(AccountingJournalReversalDecisionBindingV1.MatchesDecisionItem(
            listed with { ExcludedDeciders = FinanceTexts[..3] }, detail));
    }

    [Theory] [InlineData("unsorted")] [InlineData("duplicate")] [InlineData("proposer")] [InlineData("blank")] [InlineData("too-many")]
    public async Task The_scalar_proof_refuses_an_excluded_list_the_source_never_writes(string fault)
    {
        await using var kit = new Kit();
        var fence = kit.Fence();
        var source = new AccountingJournalReversalWorkInboxSourceV1(kit.Db, fence, new Owner { Detail = FinanceDetail() });
        var decision = (await source.ReadDecisionAsync(Kit.Context(), Proposal, default))!;
        IReadOnlyList<string> excluded = fault switch
        {
            "unsorted" => [.. FinanceTexts.Reverse()], "duplicate" => [.. FinanceTexts, FinanceTexts[^1]],
            "proposer" => [.. FinanceTexts.Append(Kit.Maker.ToString("D")).Order(StringComparer.Ordinal)],
            "blank" => [" ", .. FinanceTexts],
            _ => [.. Enumerable.Range(1, WorkInboxRulesV1.MaxExcludedDecidersPerItem + 1)
                .Select(i => Guid.Parse($"0e000000-0000-4000-8000-{i:D12}").ToString("D"))],
        };

        Assert.False(AccountingJournalReversalDecisionBindingV1.MatchesDecisionProof(
            decision.Item with { ExcludedDeciders = excluded }, decision.JournalReversalProof));
    }

    [Fact]
    public async Task The_decision_read_refuses_an_unestablished_finance_link_and_a_finance_person_cannot_open_it()
    {
        await using var kit = new Kit();
        var fence = kit.Fence();
        var unestablished = new AccountingJournalReversalWorkInboxSourceV1(kit.Db, fence,
            new Owner { Detail = FinanceDetail() with { FinanceExcludedPeopleUnestablished = true } });
        await Assert.ThrowsAsync<InvalidOperationException>(() => unestablished.ReadDecisionAsync(Kit.Context(), Proposal, default));

        // The caller is the original movement's preparer: excluded like the KLN-D17 cancellation actor.
        var callerIsFinance = Detail(false);
        callerIsFinance = callerIsFinance with
        {
            FinanceExcludedPeople = AccountingJournalReversalDecisionEligibilityV1.FinancePeople(new(callerIsFinance.Proposal.ProposedBy,
                null, callerIsFinance.Proposal.ProposedBy, callerIsFinance.Proposal.ProposedBy, FinanceA, Kit.Caller, null, null, null)),
        };
        fence = kit.Fence();
        var source = new AccountingJournalReversalWorkInboxSourceV1(kit.Db, fence, new Owner { Detail = callerIsFinance });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => source.ReadDecisionAsync(Kit.Context(), Proposal, default));
    }

    [Fact]
    public async Task The_approval_receipt_carries_the_same_finance_people_and_binds_only_with_them()
    {
        await using var kit = new Kit();
        var pending = FinanceDetail();
        var fence = kit.Fence();
        var source = new AccountingJournalReversalWorkInboxSourceV1(kit.Db, fence, new Owner { Detail = pending });
        var item = (await source.ReadDecisionAsync(Kit.Context(), Proposal, default))!.Item;
        var view = Detail(true).Proposal;
        var answer = new AccountingApiResult<AccountingJournalReversalProposalViewV1>(AccountingApiStatus.Ok, view, false, null);
        var command = new AccountingCommandRecord(AccountingJournalReversalCommandNamesV1.Approve,
            AccountingJournalReversalServiceV1.JournalReversalApprovalKeyHash("key"), Kit.CallerText,
            AccountingJournalReversalServiceV1.JournalReversalApprovalPayloadHash(Proposal, 1), JsonSerializer.Serialize(answer, Json), "original");
        var record = new AccountingJournalReversalProposalV1(view.ProposalId, view.CompanyId, view.SourceJournalId, view.ReversalJournalId,
            view.PeriodId, view.TransactionDate, view.AccountingDate, view.ValueDate, view.Reason, view.ProposedBy, view.ProposedAtUtc,
            AccountingJournalReversalProposalStatusV1.Approved, view.DecidedBy, view.DecidedAtUtc, view.DecisionReason, view.Version);
        var decisionSource = new AccountingJournalReversalDecisionSourceV1(record, true, true, "original", null)
        {
            FinanceDeciders = Deciders(view.ProposedBy),
        };

        var receipt = AccountingJournalReversalServiceV1.BindJournalReversalApprovalReceipt(command, decisionSource, answer, 1, "key", Kit.Caller)!;

        Assert.Equal(new[] { FinanceA, FinanceB, FinanceC, FinanceD, view.ProposedBy }.Order(),
            receipt.FinanceExcludedPeople!.Order());
        Assert.True(AccountingJournalReversalDecisionBindingV1.MatchesDecisionItem(item, view, receipt));
        Assert.False(AccountingJournalReversalDecisionBindingV1.MatchesDecisionItem(item, view, receipt with { FinanceExcludedPeople = null }));
        Assert.False(AccountingJournalReversalDecisionBindingV1.MatchesDecisionItem(item, view,
            receipt with { FinanceExcludedPeopleUnestablished = true }));
    }

    /// <summary>A party bank receipt reversal: rejecter = recorder = <paramref name="reverser"/>; FinanceD repeats as two roles.</summary>
    private static AccountingFinanceRejectionReversalRow FinanceRow(Guid proposal, Guid reverser) => new()
    {
        CompanyId = Kit.Company, EventId = Guid.NewGuid(), SourceKind = "party-bank-receipt", SourceId = Guid.NewGuid(),
        RejectedBy = reverser, RecordedBy = reverser, RejectedAtUtc = Kit.Start.ToUniversalTime(), ReversalOn = new(2026, 11, 20),
        Reason = Kit.SyntheticReason, RequestHash = new string('A', 64), CorrelationId = "SENTETIK",
        ReceivedAtUtc = Kit.Start.ToUniversalTime(), Status = (int)AccountingFinanceRejectionReversalStatusV1.Proposed,
        ProposalId = proposal, UpdatedAtUtc = Kit.Start.ToUniversalTime(), ReversalSourceId = Guid.NewGuid(),
        ReversalSourceVersion = 1, OriginalSourceVersion = 1, OriginalRecordedBy = FinanceA, OriginalPreparedBy = FinanceB,
        ReversesRecordedBy = FinanceC, ReversesPreparedBy = FinanceD, ReversalPreparedBy = FinanceD,
        ReversalAmount = 10m, ReversalCurrencyId = Guid.NewGuid(),
    };

    private static AccountingJournalReversalDecidersV1 Deciders(Guid proposedBy) =>
        new(proposedBy, null, proposedBy, proposedBy, FinanceA, FinanceB, FinanceC, FinanceD, FinanceD);

    private static AccountingJournalReversalDecisionDetailV1 FinanceDetail()
    {
        var detail = Detail(false);
        return detail with
        {
            FinanceExcludedPeople = AccountingJournalReversalDecisionEligibilityV1.FinancePeople(Deciders(detail.Proposal.ProposedBy)),
        };
    }
}
