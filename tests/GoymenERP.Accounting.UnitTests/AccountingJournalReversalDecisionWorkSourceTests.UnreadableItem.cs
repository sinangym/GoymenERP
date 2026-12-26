using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
using Kit = GoymenERP.Accounting.UnitTests.AccountingWorkInboxTestKit;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// S26c: one reversal proposal whose excluded people cannot be carried (more than
/// <see cref="WorkInboxRulesV1.MaxExcludedDecidersPerItem"/>) no longer drops the whole Onaylarım page. It stays listed with no
/// excluded people, its decision read is unavailable for everyone (the Work host answers 503), and the valid row beside it is
/// listed and decidable; the follow-up list equals the screen list, so the valid row is still followed (reminders).
/// </summary>
public sealed partial class AccountingJournalReversalDecisionWorkSourceTests
{
    /// <summary>Seventeen synthetic people; the caller is one of them, so the caller should have been excluded.</summary>
    private static Guid[] TooManyExcludedPeople() =>
    [
        Kit.Caller,
        .. Enumerable.Range(1, WorkInboxRulesV1.MaxExcludedDecidersPerItem)
            .Select(i => Guid.Parse($"0f000000-0000-4000-8000-{i:D12}")),
    ];

    [Fact]
    public async Task S26c_a_manager_reversal_with_too_many_excluded_people_stays_listed_undecidable_beside_a_decidable_row()
    {
        await using var kit = new Kit();
        var good = PendingRow(Detail(false));
        var bad = PendingRow(Detail(false));
        (bad.Id, bad.SourceJournalId, bad.ProposedAtUtc) = (Guid.NewGuid(), Guid.NewGuid(), good.ProposedAtUtc.AddMinutes(1));
        var many = TooManyExcludedPeople();
        Assert.False(AccountingJournalReversalWorkInboxSourceV1.TryExcludedDeciders(bad.ProposedByUserId, null, many, out _));
        IReadOnlyList<AccountingJournalReversalProposalRow> rows = [good, bad];
        // The same last step as BuildPendingPage, on the same item builder, for the screen list and the follow-up list (a manager
        // reversal can name at most nine Finance people and one KLN-D17 actor, so the page read alone never reaches the limit).
        (IReadOnlyList<WorkInboxItemV1>? Items, bool HasMore) Build(IReadOnlyList<AccountingJournalReversalProposalRow> page) =>
            AccountingWorkInboxFence.Page(page, 10,
                row => AccountingJournalReversalWorkInboxSourceV1.Item(row, null, row.Id == bad.Id ? many : null));
        var fence = kit.Fence();

        var screen = await fence.ListAsync(Kit.Context(), AccountingJournalReversalPermissionNamesV1.Approve, 10,
            _ => Task.FromResult(rows), Build, default);
        var followUp = await WorkInboxFollowUpKitV1.ListAsync(Kit.Company, 10, fence.SameCompany, _ => Task.FromResult(rows), Build,
            default);

        Kit.AssertContractShape(screen, AccountingJournalReversalWorkInboxSourceV1.KindName);
        AccountingWorkInboxFollowUpAssert.SameAsScreen(screen, followUp);
        Assert.Equal([good.Id, bad.Id], followUp.Items!.Select(item => item.ItemId));
        var listedBad = followUp.Items![1];
        Assert.Null(listedBad.ExcludedDeciders);
        Assert.Equal(Kit.Maker.ToString("D"), listedBad.PreparedBy);
        Assert.Equal(bad.ProposedAtUtc.ToUniversalTime(), listedBad.WaitingSinceUtc);

        // The valid row is decidable; the bad row's decision read refuses the same list for everyone, the caller who should have
        // been excluded included (InvalidOperationException: the Work host answers 503).
        var decidable = new AccountingJournalReversalWorkInboxSourceV1(kit.Db, kit.Fence(), new Owner { Detail = Detail(false) });
        var snapshot = Assert.IsType<WorkApprovalDecisionSnapshotV1>(await decidable.ReadDecisionAsync(Kit.Context(), Proposal, default));
        Assert.True(snapshot.Pending);
        Assert.False(snapshot.Item.Excludes(Kit.CallerText));
        var refused = new AccountingJournalReversalWorkInboxSourceV1(kit.Db, kit.Fence(),
            new Owner { Detail = Detail(false) with { FinanceExcludedPeople = many } });
        await Assert.ThrowsAsync<InvalidOperationException>(() => refused.ReadDecisionAsync(Kit.Context(), Proposal, default));
        Assert.False(kit.Db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task S26c_a_general_manager_reversal_with_too_many_excluded_people_stays_listed_undecidable_beside_a_decidable_row()
    {
        await using var kit = new Kit();
        var good = AwaitingRow(PendingRow(Detail(false)));
        var bad = AwaitingRow(PendingRow(Detail(false)));
        (bad.Id, bad.SourceJournalId) = (Guid.NewGuid(), Guid.NewGuid());
        var managerAt = good.ProposedAtUtc.AddMinutes(10).ToUniversalTime();
        // The first approver plus sixteen KLN-D17 cancellation actors of the bad row's source journal: seventeen people.
        var vouchers = TooManyExcludedPeople().Take(WorkInboxRulesV1.MaxExcludedDecidersPerItem)
            .Select(actor =>
            {
                var voucher = PendingVoucher(bad.SourceJournalId, actor);
                voucher.Id = Guid.NewGuid();
                return voucher;
            }).ToArray();
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.JournalReversalProposals.AddRange(good, bad);
            db.JournalReversalGeneralManagerSteps.AddRange(GmStep(good.Id, managerAt), GmStep(bad.Id, managerAt.AddMinutes(1)));
            db.SourceDocumentVoucherDrafts.AddRange(vouchers);
            db.SourceInvoiceCancellations.AddRange(vouchers.Select(voucher => PendingCancellation(voucher, Kit.Company)));
        });
        var fence = kit.Fence(authority: new Kit.FixedAuthority(true, true));
        var source = new AccountingJournalReversalGeneralManagerWorkInboxSourceV1(kit.Db, fence);

        var screen = await source.ListPendingAsync(Kit.Context(), 10, default);
        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);

        Kit.AssertContractShape(screen, AccountingJournalReversalGeneralManagerWorkInboxSourceV1.KindName);
        AccountingWorkInboxFollowUpAssert.SameAsScreen(screen, followUp);
        Assert.Equal([good.Id, bad.Id], followUp.Items!.Select(item => item.ItemId));
        Assert.Equal([GeneralManagerStepManager.ToString("D")], followUp.Items![0].ExcludedDeciders);
        Assert.Null(followUp.Items[1].ExcludedDeciders);
        Assert.Equal(managerAt.AddMinutes(1), followUp.Items[1].WaitingSinceUtc);

        // The valid row is decidable by the caller; the bad row's decision read is unavailable for everyone, the caller (one of its
        // KLN-D17 actors) included, so the Work host answers 503 and nothing is decided.
        var snapshot = Assert.IsType<WorkApprovalDecisionSnapshotV1>(await source.ReadDecisionAsync(Kit.Context(), good.Id, default));
        Assert.True(snapshot.Pending);
        Assert.False(snapshot.Item.Excludes(Kit.CallerText));
        await Assert.ThrowsAsync<InvalidOperationException>(() => source.ReadDecisionAsync(Kit.Context(), bad.Id, default));
        // The follow-up's own decision read still answers from the proposal and its step (the cycle is pending).
        Assert.Equal(WorkInboxDecisionAnswerV1.StillPending(),
            await source.ReadDecisionAsync(Kit.Company, bad.Id, managerAt.AddMinutes(1), default));
        Assert.False(kit.Db.ChangeTracker.HasChanges());
    }
}
