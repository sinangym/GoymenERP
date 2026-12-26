using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D312 over real SQL (SENTETIK data only): money marked as paying a supplier return closes that return's receivable once,
/// in parts, also when two people act at once; a reversal opens it again; it is neither an advance refund nor a customer payment.
/// </summary>
public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task FNS_D312_a_return_refund_lowers_the_suppliers_refund_debt_and_a_reversal_opens_it_again()
    {
        await using var run = await Run.StartAsync();
        await PlainAdvanceAsync(run, "200000.00");
        var given = await run.SeedReturnDueAsync("10000.00");
        Assert.Equal(10000.00m, await run.ReturnDebtAsync());

        // 4,000.00 in part; then 8,000.00: 6,000.00 closes the rest and 2,000.00 is nobody's (it may be the open advance).
        var first = await run.RecordReturnRefundAsync(given, "4000.00", "d312-a");
        Assert.Equal((CommandOutcome.Succeeded, 6000.00m), (first.Outcome, await run.ReturnDebtAsync()));
        var second = await run.RecordReturnRefundAsync(given, "8000.00", "d312-b");
        Assert.Equal((CommandOutcome.Succeeded, 0m), (second.Outcome, await run.ReturnDebtAsync()));
        Assert.Equal("6000.00", await run.ScalarAsync<string>("SELECT AdvanceAmountText FROM finance.ReceiptDrafts WHERE Id = @r", ("@r", second.Id)));
        Assert.Equal("2000.00", await ReviewToldAsync(run, second.Id));
        Assert.Equal((2000.00m, 2000.00m), await run.HeldAsync(Party, Account));
        Assert.Equal((CommandOutcome.ValidationFailed, ManualReceiptPurposeCodesV1.ReturnSettled),
            await run.RefusedReturnDraftAsync(given, "0.01", "d312-c"));

        // No customer invoice is closed with it, and the advance is whole.
        var sale = (await run.AdmitAsync(FinanceInvoiceProducerV1.Sales, "4000.00")).Installments[0].OpenItemId;
        Assert.Equal((CommandOutcome.ValidationFailed, ManualReceiptPurposeCodesV1.IsReturnRefund),
            await AllocateAsync(run, "d312-sale", first.Id, "2", sale, "1", "0.01"));

        await run.ApproveReceiptReversalAsync(first.Id);
        Assert.Equal(4000.00m, await run.ReturnDebtAsync());
        Assert.Equal(CommandOutcome.Succeeded, (await run.RecordReturnRefundAsync(given, "4000.00", "d312-d")).Outcome);
        Assert.Equal(0m, await run.ReturnDebtAsync());
    }

    [SqlServerFact]
    public async Task FNS_D312_two_refunds_of_one_return_recorded_at_once_never_close_it_twice()
    {
        await using var run = await Run.StartAsync();
        var given = await run.SeedReturnDueAsync("10000.00");
        var drafts = new[] { await run.ReturnDraftAsync(given, "8000.00", "d312-r-a"), await run.ReturnDraftAsync(given, "8000.00", "d312-r-b") };
        var answers = await Task.WhenAll(drafts.Select((id, index) => run.RecordDraftAsync(id, $"d312-r-{index}")));
        // A lost race may answer "try again"; a repeat records it. Either way 10,000.00 is closed in all, never 16,000.00.
        for (var index = 0; index < drafts.Length; index++)
            if (answers[index] != CommandOutcome.Succeeded)
                Assert.Equal(CommandOutcome.Succeeded, await run.RecordDraftAsync(drafts[index], $"d312-r-again-{index}"));
        Assert.Equal(10000.00m, await run.ScalarAsync<decimal>(
            "SELECT SUM(CAST(AdvanceAmountText AS decimal(19,2))) FROM finance.ReceiptDrafts WHERE RefundsReturnId = @r", ("@r", given)));
        Assert.Equal(0m, await run.ReturnDebtAsync());
    }

    [SqlServerFact]
    public async Task FNS_D312_the_return_refund_migrations_Down_passes_with_an_advance_refund_and_refuses_while_a_return_refund_exists()
    {
        await using var run = await Run.StartAsync();
        var advance = await PlainAdvanceAsync(run, "200000.00");
        var given = await run.SeedReturnDueAsync("10000.00");
        Assert.Equal(CommandOutcome.Succeeded, (await run.RecordMarkedAsync("100.00", ManualReceiptPurposeV1.SupplierAdvanceRefund,
            advance, "d312-m")).Outcome);
        var guard = Assert.IsType<SqlOperation>(new AddSupplierReturnRefund().DownOperations[0]).Sql;
        Assert.Equal(-1, await run.ScalarAsync<int>(guard + "; SELECT -1"));
        var draft = await run.ReturnDraftAsync(given, "4000.00", "d312-m-draft");
        Assert.Equal(52798, (await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "; SELECT -1"))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ReceiptDrafts WHERE Id = @r AND RefundsReturnId IS NOT NULL",
            ("@r", draft)));
        // The database itself refuses a return refund without a return, and a return on another purpose.
        foreach (var change in new[] { "RefundsReturnId = NULL", "Purpose = 1" })
            Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
                $"UPDATE finance.ReceiptDrafts SET {change} WHERE Id = @r; SELECT 1", ("@r", draft)))).Number);
    }

    private sealed partial class Run
    {
        public async Task<Guid> SeedReturnDueAsync(string due)
        {
            var invoice = Guid.NewGuid();
            await SeedReturnCreditAsync(invoice, due);
            return await ScalarAsync<Guid>("SELECT Id FROM finance.CustomerReturnCredits WHERE OriginalInvoiceId = @i", ("@i", invoice));
        }

        /// <summary>The returns part of what the supplier owes back (FNS-D253's one reading).</summary>
        public async Task<decimal> ReturnDebtAsync()
        {
            await using var db = Context(CompanyA, null);
            var debts = await FinanceSupplierRefundDebt.MeasureAsync(db, null, CompanyA, Party, CancellationToken.None);
            Assert.NotNull(debts);
            return debts.Sum(x => decimal.Parse(x.Returns.Text, System.Globalization.CultureInfo.InvariantCulture));
        }

        public async Task<Guid> ReturnDraftAsync(Guid given, string amount, string key)
        {
            var saved = await ReceiptsAsync((service, context) => service.DraftSaveAsync(context, new CommandMetadata(key + "-draft"),
                ReturnRefund(given, amount), CancellationToken.None));
            Assert.Equal(CommandOutcome.Succeeded, saved.Outcome);
            return saved.Resource!.Source.Id;
        }

        public async Task<(CommandOutcome Outcome, Guid Id)> RecordReturnRefundAsync(Guid given, string amount, string key)
        {
            var draft = await ReturnDraftAsync(given, amount, key);
            return (await RecordDraftAsync(draft, key), draft);
        }

        public async Task<(CommandOutcome Outcome, string Code)> RefusedReturnDraftAsync(Guid given, string amount, string key)
        {
            var refused = await ReceiptsAsync((service, context) => service.DraftSaveAsync(context, new CommandMetadata(key),
                ReturnRefund(given, amount), CancellationToken.None));
            return (refused.Outcome, Assert.Single(refused.Issues).Code);
        }

        private static DraftSaveRequest ReturnRefund(Guid given, string amount)
        {
            var request = Marked(amount, ManualReceiptPurposeV1.SupplierReturnRefund, null);
            return request with { Preparation = request.Preparation with { RefundsReturnId = given } };
        }
    }
}
