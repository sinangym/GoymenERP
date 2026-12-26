using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D262 (KT-39) over real SQL (SENTETIK data only): what a supplier paid back of an advance is not allocated by hand
/// either — the same rule as the AG-043 offset (RefundSharesAsync). A partial refund leaves only the rest; unmarked money
/// counts as possibly paid back; a manual allocation and a refund receipt racing for one advance never use one amount twice.
/// </summary>
public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task FNS_D262_a_marked_partial_refund_leaves_only_the_rest_of_the_advance_for_a_manual_allocation()
    {
        await using var run = await Run.StartAsync();
        var advance = await PlainAdvanceAsync(run, "1000.00");
        Assert.Equal(CommandOutcome.Succeeded,
            (await run.RecordMarkedAsync("400.00", ManualReceiptPurposeV1.SupplierAdvanceRefund, advance, "d262-m")).Outcome);
        var item = (await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "1000.00")).Installments[0].OpenItemId;

        var over = await run.CreateAsync("d262-m-over", Allocate(advance, item, "600.01"));
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.RefundPending),
            (over.Outcome, Assert.Single(over.Issues).Code));
        var rest = await run.CreateAsync("d262-m-rest", Allocate(advance, item, "600.00"));
        Assert.Equal(CommandOutcome.Succeeded, rest.Outcome);
        Assert.Equal("400.00", await OutstandingAsync(run, item));
        // Nothing of the advance is left for a second allocation.
        var item2 = (await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "10.00")).Installments[0].OpenItemId;
        Assert.NotEqual(CommandOutcome.Succeeded,
            (await run.CreateAsync("d262-m-more", Allocate(advance, item2, "0.01"))).Outcome);
    }

    [SqlServerFact]
    public async Task FNS_D262_unmarked_money_of_the_supplier_holds_the_same_part_of_the_advance_and_a_reversed_refund_frees_it()
    {
        await using var run = await Run.StartAsync();
        var advance = await PlainAdvanceAsync(run, "1000.00");
        var unmarked = await run.RecordReceiptAsync("300.00");
        var item = (await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "1000.00")).Installments[0].OpenItemId;

        Assert.Equal(FinanceSupplierAdvanceCodesV1.RefundPending,
            Assert.Single((await run.CreateAsync("d262-u-over", Allocate(advance, item, "700.01"))).Issues).Code);
        await run.ApproveReceiptReversalAsync(unmarked);
        var whole = await run.CreateAsync("d262-u-whole", Allocate(advance, item, "1000.00"));
        Assert.Equal(CommandOutcome.Succeeded, whole.Outcome);
        Assert.Equal("0.00", await OutstandingAsync(run, item));
    }

    [SqlServerFact]
    public async Task FNS_D262_a_manual_allocation_and_a_refund_receipt_at_once_never_use_one_amount_twice()
    {
        await using var run = await Run.StartAsync();
        var advance = await PlainAdvanceAsync(run, "1000.00");
        var item = (await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "1000.00")).Installments[0].OpenItemId;
        var draft = await run.MarkedDraftAsync("600.00", ManualReceiptPurposeV1.SupplierAdvanceRefund, advance, "d262-r");

        var allocation = run.CreateAsync("d262-r-alloc", Allocate(advance, item, "700.00"));
        var refund = run.RecordDraftAsync(draft, "d262-r-record");
        await Task.WhenAll(allocation, refund);

        // Whatever order the lock gave them: allocated + marked never exceeds the advance.
        var allocated = await run.ScalarAsync<decimal>(
            "SELECT ISNULL(SUM(CAST(AmountText AS decimal(19,2))), 0) FROM finance.PaymentAllocations WHERE PaymentId = @p AND Status = 1",
            ("@p", advance));
        var marked = await run.ScalarAsync<decimal>(
            "SELECT ISNULL(SUM(CAST(AdvanceAmountText AS decimal(19,2))), 0) FROM finance.ReceiptDrafts WHERE RefundsAdvanceId = @a AND Stage = 1",
            ("@a", advance));
        Assert.True(allocated + marked <= 1000.00m, $"allocated {allocated} + marked {marked}");
        Assert.True(allocation.Result.Outcome == CommandOutcome.Succeeded || refund.Result == CommandOutcome.Succeeded);
    }

    [SqlServerFact]
    public async Task FNS_D262_a_passive_supplier_may_be_paid_what_it_paid_back_of_its_advance_and_a_reversed_refund_takes_it_away()
    {
        // inceleme on FNS-D263: 1,000.00 owed, 200.00 advance, 50.00 of it paid back → 850.00 may be paid, 850.01 not.
        await using var run = await Run.StartAsync();
        await run.GateOpenItemAsync(CompanyA, FinanceOpenItemDirectionCodes.Payable, "1000.00");
        var advance = await PlainAdvanceAsync(run, "200.00");
        Assert.Null(await run.GateAsync(CompanyA, "800.00", FinancePassivePartyGate.Direction.Outgoing));
        Assert.Equal(FinancePassivePartyGate.ExceedsCode,
            await run.GateAsync(CompanyA, "800.01", FinancePassivePartyGate.Direction.Outgoing));

        // A draft refund is not yet money back: the limit stays.
        await run.MarkedDraftAsync("30.00", ManualReceiptPurposeV1.SupplierAdvanceRefund, advance, "d262-p-draft");
        Assert.Equal(FinancePassivePartyGate.ExceedsCode,
            await run.GateAsync(CompanyA, "800.01", FinancePassivePartyGate.Direction.Outgoing));

        var (outcome, refund) = await run.RecordMarkedAsync("50.00", ManualReceiptPurposeV1.SupplierAdvanceRefund, advance, "d262-p");
        Assert.Equal(CommandOutcome.Succeeded, outcome);
        Assert.Null(await run.GateAsync(CompanyA, "850.00", FinancePassivePartyGate.Direction.Outgoing));
        Assert.Equal(FinancePassivePartyGate.ExceedsCode,
            await run.GateAsync(CompanyA, "850.01", FinancePassivePartyGate.Direction.Outgoing));

        await run.ApproveReceiptReversalAsync(refund);
        Assert.Null(await run.GateAsync(CompanyA, "800.00", FinancePassivePartyGate.Direction.Outgoing));
        Assert.Equal(FinancePassivePartyGate.ExceedsCode,
            await run.GateAsync(CompanyA, "800.01", FinancePassivePartyGate.Direction.Outgoing));
    }
}
