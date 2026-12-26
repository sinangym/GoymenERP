using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>S7: an opening batch with 100.000 TL applied and 20.000 TL left stops the approval although every comparison is equal. SENTETIK.</summary>
public sealed partial class AccountingOpeningJournalGateV1Tests
{
    [Fact]
    public async Task A_half_applied_opening_batch_stops_the_approval_although_the_ledger_agrees_and_passes_when_it_is_finished()
    {
        var line = new AccountingOpeningPendingLineV1("openItems", Guid.NewGuid(), 2, "SENTETIK-2", "20000.00", Lira, "opening_line_not_applied");
        var harness = new Harness(bankBalance: 1000m) { Pending = new(AccountingOpeningPendingLinesStatusV1.Read, [line]) };

        var half = await harness.Gate().CheckAsync(Company, Draft("1000.00"));

        Assert.Equal([AccountingOpeningJournalCodesV1.BatchLinesPending], half.Refusals);
        Assert.Contains(AccountingOpeningJournalCodesV1.BatchLinesPending, AccountingOpeningJournalCodesV1.ApprovalConflicts);
        Assert.All(half.Lines, row => Assert.Equal(AccountingSubledgerReconciliationStatusesV1.Equal, row.Status));
        Assert.Equal(line, Assert.Single(half.PendingBatchLines!));

        harness.Pending = new(AccountingOpeningPendingLinesStatusV1.Read, []);
        var finished = await harness.Gate().CheckAsync(Company, Draft("1000.00"));
        Assert.True(finished.CanApprove, string.Join(",", finished.Refusals));
        Assert.Null(finished.PendingBatchLines);
    }

    [Theory]
    [InlineData("throws")]
    [InlineData("unavailable")]
    [InlineData("unbound")]
    public async Task Unfinished_lines_that_cannot_be_read_are_never_read_as_none(string how)
    {
        var harness = new Harness(bankBalance: 1000m)
        {
            Pending = how == "throws" ? null : AccountingOpeningPendingLinesAnswerV1.Unavailable(),
            PendingUnbound = how == "unbound",
        };

        var check = await harness.Gate().CheckAsync(Company, Draft("1000.00"));

        Assert.Equal([AccountingOpeningJournalCodesV1.BatchLinesUnavailable], check.Refusals);
        Assert.DoesNotContain(AccountingOpeningJournalCodesV1.BatchLinesUnavailable, AccountingOpeningJournalCodesV1.ApprovalConflicts);
    }

    private sealed class PendingLinesPort(Harness harness) : IAccountingOpeningPendingLinesReadPortV1
    {
        public Task<AccountingOpeningPendingLinesAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(harness.Pending ?? throw new InvalidOperationException("SENTETIK: Finance down."));
    }
}
