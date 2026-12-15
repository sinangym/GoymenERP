using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D216 (Sinan, 15 December 2026 — "kasada ileri tarih yok"): a cash receipt is dated no later than the business day when it
/// is saved and again when it is recorded. A bank receipt keeps its own date rule. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class CashReceiptServiceTests
{
    [Fact]
    public async Task A_cash_receipt_dated_after_the_business_day_is_refused_at_draft_save_and_a_bank_one_is_not()
    {
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        await using var receipts = run.Receipts(Cashier);
        var tomorrow = Today.AddDays(1);
        var cashRequest = Save(cash, FinanceTreasuryAccountKindV1.Cash, null);
        cashRequest = cashRequest with { Preparation = cashRequest.Preparation with { OccurredOn = tomorrow } };

        var refused = await receipts.Service.DraftSaveAsync(receipts.Context, Key("future"), cashRequest,
            CancellationToken.None);

        Assert.Equal((CommandOutcome.ValidationFailed, "occurredOn", FinanceCashMovementDate.FutureDatedCode),
            (refused.Outcome, Assert.Single(refused.Issues).Field, refused.Issues[0].Code));
        var bankRequest = Save(Bank, null, null);
        var bank = await receipts.Service.DraftSaveAsync(receipts.Context, Key("bank-future"),
            bankRequest with { Preparation = bankRequest.Preparation with { OccurredOn = tomorrow } }, CancellationToken.None);
        Assert.DoesNotContain(bank.Issues, issue => issue.Code == FinanceCashMovementDate.FutureDatedCode);
        await using var db = run.Context();
        Assert.DoesNotContain(await db.ReceiptDrafts.ToListAsync(), row => row.TreasuryKind == TreasuryKinds.Cash);
    }

    [Fact]
    public async Task A_cash_receipt_whose_date_is_later_than_the_business_day_at_record_is_refused_and_writes_no_money()
    {
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        await using var receipts = run.Receipts(Cashier);
        var saved = await receipts.Service.DraftSaveAsync(receipts.Context, Key("saved"),
            Save(cash, FinanceTreasuryAccountKindV1.Cash, null), CancellationToken.None);
        Assert.Equal(CommandOutcome.Succeeded, saved.Outcome);
        // The clock reads the 9th (Istanbul) at record time while the draft is dated the 10th.
        run.Clock.Now = new DateTimeOffset(2026, 12, 9, 9, 0, 0, TimeSpan.Zero);

        var refused = await receipts.Service.RecordAsync(receipts.Context, Key("record"),
            new RecordRequest(saved.Resource!.Source.Id, saved.Resource.Source.Version), CancellationToken.None);

        Assert.Equal((CommandOutcome.ValidationFailed, FinanceCashMovementDate.FutureDatedCode),
            (refused.Outcome, Assert.Single(refused.Issues).Code));
        await using var db = run.Context();
        Assert.Empty(await db.MoneyEvents.ToListAsync());
    }

    [Fact]
    public async Task A_cash_receipt_reversal_dated_after_the_business_day_is_refused_at_proposal_and_at_approval()
    {
        // FNS-D217 (Sinan, 15 December 2026 — "kasaya yazan her işlem"): the reversal takes money out of the cash book.
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        var recorded = (await run.RecordCashAsync(cash, "500.00", "reverse-future")).Resource!;
        CommandResult approved;
        await using (var checker = run.Approvals(Checker))
        {
            approved = await checker.Service.ApproveAsync(checker.Context, Key("approve-reverse-future"),
                new ApproveCashReceiptRequest(recorded.Source.Id, recorded.Source.Version), CancellationToken.None);
        }

        ReversalProposalCommandResult proposed;
        await using (var proposer = run.Proposals(Checker))
        {
            var future = await proposer.Service.ProposeAsync(proposer.Context, Key("propose-future"),
                new ProposeReversalRequest(recorded.Source.Id, approved.Resource!.Source.Version, new DateOnly(2999, 1, 1),
                    "SENTETIK"), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, "occurredOn", FinanceCashMovementDate.FutureDatedCode),
                (future.Outcome, Assert.Single(future.Issues).Field, future.Issues[0].Code));
            proposed = await proposer.Service.ProposeAsync(proposer.Context, Key("propose-today"),
                new ProposeReversalRequest(recorded.Source.Id, approved.Resource.Source.Version, OccurredOn, "SENTETIK"),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome);
        }

        // The approval clock reads the 9th (Istanbul) while the proposal is dated the 10th.
        run.Clock.Now = new DateTimeOffset(2026, 12, 9, 9, 0, 0, TimeSpan.Zero);

        await using (var third = run.Proposals("SENTETIK-ucuncu"))
        {
            var refused = await third.Service.ApproveAsync(third.Context, Key("approve-reversal-future"),
                new ApproveReversalRequest(proposed.Resource!.Id, proposed.Resource.Version), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceCashMovementDate.FutureDatedCode),
                (refused.Outcome, Assert.Single(refused.Issues).Code));
        }

        Assert.Empty(run.Balance.Kinds);
        await using var verify = run.Context();
        Assert.DoesNotContain(await verify.MoneyEvents.ToListAsync(), row => row.Kind == MoneyEventKinds.ManualBankReceiptReversed);
    }
}
