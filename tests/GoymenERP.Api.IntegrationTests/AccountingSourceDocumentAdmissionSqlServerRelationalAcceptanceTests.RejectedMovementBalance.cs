using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-078 with the Finance rejection reversal: a 1,000 receipt taken back by Finance keeps its balances and its waiting row until the one
/// reversal journal is posted; then every account of the movement is at zero and the row leaves the waiting list. SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_receipt_rejected_in_Finance_leaves_its_cash_bank_and_customer_accounts_at_zero_with_one_counter_journal()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await ActivateMovementMappingAsync(run);

        var cash = Guid.NewGuid();
        await DeliverOriginalCashReceiptAsync(run, cash);
        var draft = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND InvoiceId=@o",
            ("@c", CompanyA), ("@o", cash));
        var cashJournal = (await ApproveVoucher(run, draft, _ => Task.CompletedTask)).JournalId!.Value;
        var cashBack = Guid.NewGuid();
        await RejectAsync(PartyReceiptReversal(Guid.NewGuid(), "Cash", cash, cashBack, "1000.00"));
        Assert.Equal((2, 1000m), await BalancesAsync(cashJournal));
        Assert.Equal([cashBack], await WaitingAsync());

        await ApproveSourceReversal(run, await ProposalAsync(cashBack), ReversalChecker);
        Assert.Equal((0, 0m), await BalancesAsync(cashJournal));
        Assert.Empty(await WaitingAsync());

        // The bank receipt's voucher is a person's own draft; its reversal needs the General Manager and waits visibly until then.
        var bank = Guid.NewGuid();
        var bankJournal = await ApproveBankReceiptDraftAsync(run, await PrepareBankReceiptDraftAsync(run, bank, 1000m));
        var bankBack = Guid.NewGuid();
        var plain = PartyReceiptReversal(Guid.NewGuid(), "Bank", bank, bankBack, "1000.00");
        await RejectAsync(plain with { PayloadJson = plain.PayloadJson.TrimEnd()[..^1] + $",\"reversesRecordedBy\":\"{BankReceiptRecorder}\"}}" });
        var proposal = await ProposalAsync(bankBack);
        await DecideBankReversalAsync(run, proposal, ReversalChecker, BankStep.Approve);
        Assert.Equal((2, 1000m), await BalancesAsync(bankJournal));
        Assert.Equal([bankBack], await WaitingAsync());

        await DecideBankReversalAsync(run, proposal, OffsetGeneralManager, BankStep.GeneralManager);
        Assert.Equal((0, 0m), await BalancesAsync(bankJournal));
        Assert.Empty(await WaitingAsync());

        // Later deliveries of the same rejections change nothing; the held rows themselves are never rewritten.
        await RejectAsync(PartyReceiptReversal(Guid.NewGuid(), "Cash", cash, cashBack, "1000.00"));
        Assert.Equal(4, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2", ("@c", CompanyA)));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE CompanyId=@c AND Status=1 AND ReasonCode=N'finance_reversal_pending'", ("@c", CompanyA)));
        Assert.Empty(await WaitingAsync());

        // Both consumers of the event: the admission holds the row, the rejection consumer owns the reversal journal.
        async Task RejectAsync(WorkInboxEventV1 item)
        {
            await WithAdmissionAsync(run, false, (admission, company) =>
                new GoymenERP.Modules.Accounting.Application.Inbox.AccountingFinancePartyMovementInboxConsumerV1(admission, company)
                    .HandleAsync(item, CancellationToken.None));
            await DeliverPartyReversalAsync(run, item);
        }

        Task<Guid> ProposalAsync(Guid reversal) => run.ScalarAsync<Guid>(
            "SELECT ProposalId FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND ReversalSourceId=@r", ("@c", CompanyA), ("@r", reversal));

        // The accounts of the original journal that are not at zero, and the size of the largest balance.
        async Task<(int Open, decimal Largest)> BalancesAsync(Guid journal)
        {
            const string net = "FROM (SELECT SUM(l.Debit-l.Credit) Net FROM accounting.JournalLines l JOIN accounting.Journals j ON j.Id=l.JournalId "
                + "WHERE l.CompanyId=@c AND (j.Id=@j OR j.LinkedJournalId=@j) GROUP BY l.AccountId) x";
            return (await run.ScalarAsync<int>("SELECT COUNT(CASE WHEN Net<>0 THEN 1 END) " + net, ("@c", CompanyA), ("@j", journal)),
                await run.ScalarAsync<decimal>("SELECT MAX(ABS(Net)) " + net, ("@c", CompanyA), ("@j", journal)));
        }

        async Task<Guid[]> WaitingAsync()
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            return [.. (await scope.ServiceProvider.GetRequiredService<IAccountingSourceVoucherStoreV1>().ListWaitingAsync()).Select(x => x.InvoiceId)];
        }
    }
}
