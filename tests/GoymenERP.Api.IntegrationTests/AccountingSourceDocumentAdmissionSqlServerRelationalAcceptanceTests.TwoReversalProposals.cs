using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Domain;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// proje item C on real SQL Server: two pending general reversal proposals for one journal, both approved by a person
/// other than the proposer, never produce two reversal journals (UX_Journals_Reversal and the posting outcome check), one
/// after the other or concurrently; the losing approval is a 409 store code and leaves its proposal pending.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Two_pending_general_proposals_for_one_journal_approved_one_after_the_other_post_one_reversal_and_the_second_changes_nothing()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var (journal, period, day) = await PostedSourceOnSql(run, 1);
        // FNS-D264 B: the invoice is officially cancelled, so its reversal is automatic and keeps the one-step approval
        // this fact is about (a manual reversal always waits for the General Manager).
        await CancelVoucherSource(run, Cancellation());
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        await ProposeGeneralReversalOnSql(run, first, journal, period, day);
        await ProposeGeneralReversalOnSql(run, second, journal, period, day);
        Assert.Equal(2, await PendingProposalsFor(run, journal));

        Assert.Equal(AccountingJournalReversalProposalStatusV1.Approved, (await ApproveSourceReversal(run, first, ReversalChecker)).Status);
        var refused = await Assert.ThrowsAnyAsync<Exception>(() => ApproveSourceReversal(run, second, ReversalChecker));

        // The service answers these store codes 409 (AccountingJournalReversalServiceV1.RunAsync).
        Assert.Equal(AccountingJournalReversalStoreCodesV1.PostingConflict, Assert.IsType<AccountingStoreException>(refused).Code);
        Assert.Equal(1, await ReversalsFor(run, journal));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=1 AND Version=1 " +
            "AND DecidedByUserId IS NULL AND ReversalJournalId IS NULL", ("@c", CompanyA), ("@p", second)));
    }

    [SqlServerFact]
    public async Task Two_pending_general_proposals_for_one_journal_approved_concurrently_post_exactly_one_reversal()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var (journal, period, day) = await PostedSourceOnSql(run, 1);
        // FNS-D264 B: the invoice is officially cancelled, so its reversal is automatic and keeps the one-step approval
        // this fact is about (a manual reversal always waits for the General Manager).
        await CancelVoucherSource(run, Cancellation());
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        await ProposeGeneralReversalOnSql(run, first, journal, period, day);
        await ProposeGeneralReversalOnSql(run, second, journal, period, day);

        var outcomes = await Task.WhenAll(Attempt(first), Attempt(second));

        var winner = Assert.Single(outcomes, x => x.Proposal is not null);
        Assert.Equal(AccountingJournalReversalProposalStatusV1.Approved, winner.Proposal!.Status);
        var loser = Assert.Single(outcomes, x => x.Proposal is null).Error!;
        Assert.Contains(Assert.IsType<AccountingStoreException>(loser).Code,
            new[] { AccountingJournalReversalStoreCodesV1.PostingConflict, AccountingStoreCodes.ConcurrentChange });
        Assert.Equal(1, await ReversalsFor(run, journal));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND SourceJournalId=@j AND Status=2",
            ("@c", CompanyA), ("@j", journal)));
        Assert.Equal(1, await PendingProposalsFor(run, journal));

        Task<(AccountingJournalReversalProposalV1? Proposal, Exception? Error)> Attempt(Guid proposal) => Task.Run(async () =>
        {
            try { return ((AccountingJournalReversalProposalV1?)await ApproveSourceReversal(run, proposal, ReversalChecker), (Exception?)null); }
            catch (Exception exception) when (exception is AccountingStoreException or AccountingDomainException or AccountingVersionConflictException)
            { return (null, exception); }
        });
    }

    private static Task<int> ReversalsFor(Run run, Guid journal) => run.ScalarAsync<int>(
        "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2 AND LinkedJournalId=@j", ("@c", CompanyA), ("@j", journal));

    private static Task<int> PendingProposalsFor(Run run, Guid journal) => run.ScalarAsync<int>(
        "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND SourceJournalId=@j AND Status=1",
        ("@c", CompanyA), ("@j", journal));
}
