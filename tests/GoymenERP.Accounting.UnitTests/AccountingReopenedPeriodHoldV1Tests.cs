using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>FNS-D264 A2 (safe hold) test seed: marks a period closed-then-reopened (an approved reopening row; the period
/// stays open), the state the real reopening approval leaves.</summary>
internal static class AccountingReopenedPeriodSeed
{
    public static async Task MarkReopenedAsync(AccountingDbContext db, Guid company, Guid period)
    {
        var at = DateTimeOffset.Parse("2026-10-05T09:00:00Z");
        db.PeriodReopenings.Add(new AccountingPeriodReopeningRow
        {
            Id = Guid.NewGuid(), CompanyId = company, PeriodId = period, ClosureId = Guid.NewGuid(), ClosedPeriodVersion = 3,
            ProposedBy = Guid.NewGuid(), ProposedAtUtc = at, Reason = "SENTETIK yeniden acma", ApprovedBy = Guid.NewGuid(),
            ApprovedAtUtc = at.AddMinutes(5), Version = 2,
        });
        await db.SaveChangesAsync();
    }
}

public sealed partial class NormalJournalDraftApprovalRaceV1Tests
{
    /// <summary>
    /// FNS-D264 A2: a supported manual draft below the limit (which posts with the manager alone in a normal period) waits for
    /// the General Manager when its period was closed and reopened; the General Manager's decision releases exactly one journal.
    /// </summary>
    [Fact]
    public async Task FnsD264_safe_hold_a_draft_into_a_reopened_period_waits_and_the_general_manager_releases_one_journal()
    {
        var book = await Book.CreateAsync();
        var draft = await book.CreateManualDraftAsync();
        await using (var scope = book.Open(Preparer))
            await AccountingReopenedPeriodSeed.MarkReopenedAsync(scope.Db, book.Company, book.September);

        var waiting = await book.ApproveAsync(Checker, draft.Id, "d264-reopened-manager");

        Assert.Equal((AccountingApiStatus.Ok, "AwaitingGeneralManager"), (waiting.Status, waiting.Resource!.Status));
        Assert.Equal(0, await book.JournalCountAsync());
        Assert.True((await book.NormalGeneralManagerStepAsync(draft.Id)).TotalDebit < (await book.NormalGeneralManagerStepAsync(draft.Id)).LimitTl);
        var released = await book.GeneralManagerApproveAsync(GeneralManager, draft.Id, 2, "d264-reopened-gm");
        Assert.Equal(("Approved", draft.Id), (released.Resource!.Draft.Status, released.Resource.Draft.PostedJournalId!.Value));
        Assert.Equal(1, await book.JournalCountAsync());
    }

    /// <summary>
    /// FNS-D264 A2 (safe hold): an automatic posting (no General Manager step of its own) into a reopened period writes nothing
    /// and answers the fixed code, while the same kind of posting into the normal open period was written as today.
    /// </summary>
    [Fact]
    public async Task FnsD264_safe_hold_an_automatic_posting_into_a_reopened_period_writes_nothing_and_a_normal_period_posts()
    {
        var book = await Book.CreateAsync();
        await book.PostOtherFactUnderJournalIdAsync(Guid.NewGuid());
        Assert.Equal(1, await book.JournalCountAsync());
        await using (var scope = book.Open(Preparer))
            await AccountingReopenedPeriodSeed.MarkReopenedAsync(scope.Db, book.Company, book.September);

        var held = await Assert.ThrowsAsync<AccountingDomainException>(() => book.PostOtherFactUnderJournalIdAsync(Guid.NewGuid()));

        Assert.Equal(AccountingErrorCodes.ReopenedPeriodGeneralManagerPending, held.Code);
        Assert.Equal(1, await book.JournalCountAsync());
    }
}

public sealed partial class AccountingJournalReversalStoreFollowUpV1Tests
{
    /// <summary>
    /// FNS-D264 A2: an automatic reversal (cancelled invoice) below the limit keeps the one-step approval in a normal period
    /// (see the B facts) but waits for the General Manager into a reopened period; the General Manager releases one reversal.
    /// </summary>
    [Fact]
    public async Task FnsD264_safe_hold_an_automatic_reversal_into_a_reopened_period_waits_and_the_general_manager_releases_it()
    {
        var book = await Book.CreateAsync();
        var source = await book.PostSourceAsync("SENTETIK-d264-reopened-reversal");
        await book.SeedCancelledInvoiceVoucherAsync(source.Id);
        var proposalId = Guid.NewGuid();
        await book.ProposeAsync(Maker, Proposal(proposalId, source.Id, book.September), "d264-reopened-propose");
        await using (var scope = book.Open(Maker))
            await AccountingReopenedPeriodSeed.MarkReopenedAsync(scope.Db, book.Company, book.September);

        var waiting = await book.ApproveAsync(Checker, proposalId, 1, "d264-reopened-manager");

        Assert.Equal((AccountingApiStatus.Ok, "AwaitingGeneralManager"), (waiting.Status, waiting.Resource!.Status));
        Assert.Empty(await book.ReversalsOfAsync(source.Id));
        var released = await book.GeneralManagerApproveAsync(GeneralManager, proposalId, 2, "d264-reopened-gm");
        Assert.Equal((AccountingApiStatus.Ok, "Approved"), (released.Status, released.Resource!.Status));
        Assert.Single(await book.ReversalsOfAsync(source.Id));
    }
}
