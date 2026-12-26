using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// #1423 review P3-B: the cash receipt four-eyes (FNS-D204/D207) and its rejection reversal (FNS-D211/D214) apply to cash
/// receipts only. A recorded bank receipt is neither approved nor rejected through the cash path: both answer
/// <c>cash_receipt_not_pending</c> and nothing is written (no rejection, no reversal, no money). SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class CashReceiptServiceTests
{
    [Fact]
    public async Task A_recorded_bank_receipt_is_neither_approved_nor_rejected_through_the_cash_path_and_writes_nothing()
    {
        await using var run = new Run();
        CommandResult recorded;
        await using (var receipts = run.Receipts(Cashier))
        {
            var saved = await receipts.Service.DraftSaveAsync(receipts.Context, Key("bank-draft"), Save(Bank, null, null),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, saved.Outcome);
            recorded = await receipts.Service.RecordAsync(receipts.Context, Key("bank-record"),
                new RecordRequest(saved.Resource!.Source.Id, saved.Resource.Source.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, recorded.Outcome);
        }

        var source = recorded.Resource!.Source;
        await using (var checker = run.Approvals(Checker))
        {
            var approve = await checker.Service.ApproveAsync(checker.Context, Key("bank-approve"),
                new ApproveCashReceiptRequest(source.Id, source.Version), CancellationToken.None);
            var reject = await checker.Service.RejectAsync(checker.Context, Key("bank-reject"),
                new RejectCashReceiptRequest(source.Id, source.Version, Today, "SENTETIK"), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, "sourceId", ReceiptDraftService.CashNotPendingCode),
                (approve.Outcome, Assert.Single(approve.Issues).Field, approve.Issues[0].Code));
            Assert.Equal((CommandOutcome.ValidationFailed, "sourceId", ReceiptDraftService.CashNotPendingCode),
                (reject.Outcome, Assert.Single(reject.Issues).Field, reject.Issues[0].Code));
        }

        await using var db = run.Context();
        var receipt = await db.ReceiptDrafts.SingleAsync();
        Assert.Equal((TreasuryKinds.Bank, (string?)null), (receipt.TreasuryKind, receipt.ApprovedBy));
        Assert.Empty(await db.ReceiptRejections.ToListAsync());
        Assert.Single(await db.MoneyEvents.ToListAsync());
        Assert.Empty(run.Balance.Days);
    }
}
