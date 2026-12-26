using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D253 over real SQL (SENTETIK data only): an advance linked to an order never pays older debt while the
/// order is open, and is never locked in. A pending offset proposal holds the advance; an invoice of the order (one an offset
/// was ever proposed for, also a rejected one) takes it by hand; another debt is refused while the order is Open; a closed,
/// cancelled or fully invoiced order frees it, and the return cap still holds (480,000.00 − 42,000.00: 438,000.00 passes,
/// 438,000.01 does not).
/// </summary>
public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task FNS_D253_a_rejected_offset_frees_the_advance_for_its_own_invoice_but_not_for_older_debt_while_the_order_is_open()
    {
        await using var run = await Run.StartAsync();
        var old = await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "50000.00");
        var advance = await LinkedAdvanceAsync(run, "100000.00", "d253-rej");
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder], "100000.00");
        var item = invoice.Installments[0].OpenItemId;
        var proposal = await ProposalAsync(run, advance, item);

        // Waiting: the advance is not allocated by hand anywhere.
        Assert.Contains((await run.CreateAsync("d253-rej-wait", Allocate(advance, item, "10000.00"))).Issues,
            x => x.Code == FinanceSupplierAdvanceCodesV1.LinkedOffsetPending);

        // Rejected: its own invoice takes it by hand; older debt is refused, with its stated way out, while the order is open.
        Assert.Equal((CommandOutcome.Succeeded, (string?)null), await DecideAsync(run, Accountant, proposal, "d253-rej-no", "1",
            approve: false, reason: "SENTETIK ret"));
        Assert.Contains((await run.CreateAsync("d253-rej-old", Allocate(advance, old.Installments[0].OpenItemId, "50000.00"))).Issues,
            x => x.Code == FinanceSupplierAdvanceCodesV1.LinkedToOpenOrder && x.Field == "openItemId");
        Assert.Equal("50000.00", await OutstandingAsync(run, old.Installments[0].OpenItemId));
        Assert.Equal(CommandOutcome.Succeeded, (await run.CreateAsync("d253-rej-own", Allocate(advance, item, "60000.00"))).Outcome);
        Assert.Equal("40000.00", await OutstandingAsync(run, item));
    }

    [SqlServerFact]
    public async Task FNS_D253_an_advance_linked_after_its_own_orders_invoice_pays_that_invoice_while_the_order_is_open()
    {
        // proje kuralı (23 December 2026): the invoice came first (no proposal), the advance was linked afterwards. The
        // invoice's admission named only the advance's order, so it is the advance's own invoice — free while Open.
        await using var run = await Run.StartAsync();
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder], "80000.00");
        var item = invoice.Installments[0].OpenItemId;
        var advance = await LinkedAdvanceAsync(run, "100000.00", "d253-own");
        Assert.Equal(CommandOutcome.Succeeded, (await run.CreateAsync("d253-own-pay", Allocate(advance, item, "80000.00"))).Outcome);
        Assert.Equal("0.00", await OutstandingAsync(run, item));
    }

    [SqlServerFact]
    public async Task FNS_D253_another_orders_a_mixed_or_an_orderless_invoice_is_refused_while_the_order_is_open_then_freed()
    {
        foreach (var state in new[] { FinancePurchaseOrderStateV1.FullyInvoiced, FinancePurchaseOrderStateV1.Cancelled,
                     FinancePurchaseOrderStateV1.Closed })
        {
            await using var run = await Run.StartAsync();
            var other = await run.AdmitOrderInvoiceAsync([SecondOrder], "10000.00");
            var mixed = await run.AdmitOrderInvoiceAsync([AdvanceOrder, SecondOrder], "10000.00");
            var orderless = await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "10000.00");
            var advance = await LinkedAdvanceAsync(run, "30000.00", $"d253-mix-{state}");
            Assert.Contains((await run.CreateAsync($"d253-other-{state}", Allocate(advance, other.Installments[0].OpenItemId,
                "10000.00"))).Issues, x => x.Code == FinanceSupplierAdvanceCodesV1.InvoiceHasOtherOrders);
            Assert.Contains((await run.CreateAsync($"d253-mixed-{state}", Allocate(advance, mixed.Installments[0].OpenItemId,
                "10000.00"))).Issues, x => x.Code == FinanceSupplierAdvanceCodesV1.ExceedsOrderShare);
            Assert.Contains((await run.CreateAsync($"d253-none-{state}", Allocate(advance, orderless.Installments[0].OpenItemId,
                "10000.00"))).Issues, x => x.Code == FinanceSupplierAdvanceCodesV1.LinkedToOpenOrder);
            // The order closes, is cancelled or fully invoiced: the advance is free (the return cap would still apply).
            run.OrderStates[AdvanceOrder] = state;
            Assert.Equal(CommandOutcome.Succeeded, (await run.CreateAsync($"d253-free-{state}",
                Allocate(advance, orderless.Installments[0].OpenItemId, "10000.00"))).Outcome);
        }
    }

    [SqlServerFact]
    public async Task FNS_D253_another_companys_invoice_order_row_never_makes_an_invoice_the_advances_own()
    {
        // Company B names the same invoice id for the advance's order; company A's invoice has no row of its own: refused.
        await using var run = await Run.StartAsync();
        var invoice = await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "10000.00");
        await run.ScalarAsync<int>("INSERT INTO finance.InvoicePurchaseOrders (CompanyId, InvoiceId, PurchaseOrderId) "
            + "VALUES (@b, @i, @o); SELECT 1", ("@b", CompanyB), ("@i", invoice.InvoiceId), ("@o", AdvanceOrder));
        var advance = await LinkedAdvanceAsync(run, "10000.00", "d253-co");
        Assert.Contains((await run.CreateAsync("d253-co-pay", Allocate(advance, invoice.Installments[0].OpenItemId,
            "10000.00"))).Issues, x => x.Code == FinanceSupplierAdvanceCodesV1.LinkedToOpenOrder);
    }

    [SqlServerFact]
    public async Task FNS_D253_a_freed_advance_still_meets_the_return_cap_438000_passes_and_one_kurus_more_does_not()
    {
        // proje kuralı figures: debt 480,000.00 with 42,000.00 awaiting return; the advance's order is closed, so the
        // advance is free — and paying that debt with it is still capped at 438,000.00.
        foreach (var (amount, passes) in new[] { ("438000.01", false), ("438000.00", true) })
        {
            await using var run = await Run.StartAsync();
            var advance = await LinkedAdvanceAsync(run, "500000.00", $"d253-cap-{passes}");
            run.OrderStates[AdvanceOrder] = FinancePurchaseOrderStateV1.Closed;
            var debt = await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "480000.00");
            run.AllocationReturns = new CardPendingReturns(debt.InvoiceId, "42000.00");
            var result = await run.CreateAsync($"d253-cap-{passes}-pay", Allocate(advance, debt.Installments[0].OpenItemId, amount));
            if (passes)
            {
                Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
                Assert.Equal("42000.00", await OutstandingAsync(run, debt.Installments[0].OpenItemId));
            }
            else
            {
                Assert.Contains(result.Issues, x => x.Code == FinanceSupplierReturnPaymentCap.ExceedsCode);
                Assert.Equal("480000.00", await OutstandingAsync(run, debt.Installments[0].OpenItemId));
            }
        }
    }

    [SqlServerFact]
    public async Task FNS_D253_an_unreadable_order_is_a_temporary_refusal_and_an_unlinked_payment_is_unchanged()
    {
        await using var run = await Run.StartAsync();
        var debt = await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "10000.00");
        var advance = await LinkedAdvanceAsync(run, "10000.00", "d253-un");
        run.OrderStates[AdvanceOrder] = (FinancePurchaseOrderStateV1)0; // SENTETIK: the port answers Unavailable
        var unknown = await run.CreateAsync("d253-un-pay", Allocate(advance, debt.Installments[0].OpenItemId, "5000.00"));
        Assert.Equal(CommandOutcome.Unavailable, unknown.Outcome);
        Assert.Contains(unknown.Issues, x => x.Code == FinanceSupplierAdvanceCodesV1.OrderUnavailable);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PaymentAllocations WHERE PaymentId = @p",
            ("@p", advance)));

        var unlinked = await run.RecordPaymentAsync("10000.00");
        Assert.Equal(CommandOutcome.Succeeded,
            (await run.CreateAsync("d253-un-free", Allocate(unlinked, debt.Installments[0].OpenItemId, "10000.00"))).Outcome);
    }

    [SqlServerFact]
    public async Task FNS_D253_a_linked_order_Purchasing_cannot_find_keeps_the_advance_waiting_and_an_unlinked_payment_is_unchanged()
    {
        await using var run = await Run.StartAsync();
        var debt = await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "10000.00");
        var advance = await LinkedAdvanceAsync(run, "10000.00", "d253-nf");
        run.OrderStates[AdvanceOrder] = (FinancePurchaseOrderStateV1)(-1); // SENTETIK: the port answers NotFound
        var waiting = await run.CreateAsync("d253-nf-pay", Allocate(advance, debt.Installments[0].OpenItemId, "5000.00"));
        Assert.Equal(CommandOutcome.Unavailable, waiting.Outcome);
        Assert.Contains(waiting.Issues, x => x.Code == FinanceSupplierAdvanceCodesV1.OrderNotFound);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PaymentAllocations WHERE PaymentId = @p",
            ("@p", advance)));
        var unlinked = await run.RecordPaymentAsync("10000.00");
        Assert.Equal(CommandOutcome.Succeeded,
            (await run.CreateAsync("d253-nf-free", Allocate(unlinked, debt.Installments[0].OpenItemId, "10000.00"))).Outcome);
    }

    private sealed partial class Run
    {
        /// <summary>FNS-D253: the linked orders' states as the synthetic Purchasing port answers them (default Open).</summary>
        public Dictionary<Guid, FinancePurchaseOrderStateV1> OrderStates { get; } = [];

        /// <summary>AG-080 pending returns for hand allocations; null applies no cap (the default of the older facts).</summary>
        public IFinanceSupplierReturnPendingPortV1? AllocationReturns { get; set; }
    }
}
