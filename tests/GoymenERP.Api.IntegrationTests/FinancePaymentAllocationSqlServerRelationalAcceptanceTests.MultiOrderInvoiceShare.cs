using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// kural / FNS-D277 + FNS-D290 over real SQL (SENTETIK data only): one supplier invoice of two orders,
/// 500,000.00 = order A 300,000.00 + order B 200,000.00. An advance linked to A closes at most what A's verified share still
/// certainly owes; it never consumes B's share. An unlinked payment is no order's advance: it is taken off the invoice once and,
/// per order, only the certain open minimum may be offset.
/// </summary>
public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task FNS_D277_an_advance_of_order_A_never_consumes_order_Bs_share_of_their_shared_invoice()
    {
        await using var run = await Run.StartAsync();
        var a = await OrderAdvanceAsync(run, "400000.00", AdvanceOrder, "d277-one-a");
        var b = await OrderAdvanceAsync(run, "200000.00", SecondOrder, "d277-one-b");
        run.OrderShares.Split("300000.00", "200000.00");
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder, SecondOrder], "500000.00");
        await ApproveAllPendingAsync(run, invoice.InvoiceId, "d277-one");
        Assert.Equal((300000.00m, 200000.00m), (await OffsetOfAsync(run, a), await OffsetOfAsync(run, b)));
    }

    [SqlServerFact]
    public async Task FNS_D277_a_partial_shared_invoice_leaves_order_As_advance_for_order_As_next_invoice()
    {
        // First invoice 200,000.00 = A 120,000.00 + B 80,000.00; A's 200,000.00 advance keeps 80,000.00 for A's own next one.
        await using var run = await Run.StartAsync();
        var a = await OrderAdvanceAsync(run, "200000.00", AdvanceOrder, "d277-part-a");
        run.OrderShares.Split("120000.00", "80000.00");
        var shared = await run.AdmitOrderInvoiceAsync([AdvanceOrder, SecondOrder], "200000.00");
        await ApproveAllPendingAsync(run, shared.InvoiceId, "d277-part-1");
        var onShared = await OffsetOfAsync(run, a);
        var own = await run.AdmitOrderInvoiceAsync([AdvanceOrder], "100000.00");
        await ApproveAllPendingAsync(run, own.InvoiceId, "d277-part-2");
        Assert.Equal((120000.00m, 80000.00m), (onShared, await OffsetOfAsync(run, a) - onShared));
    }

    [SqlServerFact]
    public async Task FNS_D277_goods_of_order_A_awaiting_return_lower_order_As_share_not_only_the_invoice_cap()
    {
        // 100,000.00 of A's goods await return: A certainly owes 200,000.00. The invoice cap alone (400,000.00) lets A pass it.
        await using var run = await Run.StartAsync();
        var a = await OrderAdvanceAsync(run, "400000.00", AdvanceOrder, "d277-return-a");
        run.OrderShares.Split("300000.00", "200000.00");
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder, SecondOrder], "500000.00");
        run.OrderShares.Return(invoice.InvoiceId, AdvanceOrder, "100000.00");
        var returns = new CardPendingReturns(invoice.InvoiceId, "100000.00");
        var proposal = await ProposalAsync(run, a, invoice.Installments[0].OpenItemId);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.ExceedsOrderShare),
            await ApproveWithReturnsAsync(run, proposal, "d277-return-over", "200000.01", returns));
        Assert.Equal((CommandOutcome.Succeeded, (string?)null),
            await ApproveWithReturnsAsync(run, proposal, "d277-return", "200000.00", returns));
        var offset = await OffsetOfAsync(run, a);
        Assert.True(offset <= 200000.00m, $"order A's advance closed {offset}, its share certainly owes 200,000.00");
    }

    [SqlServerFact]
    public async Task FNS_D277_offsets_of_two_orders_approved_at_once_each_stay_inside_their_own_share()
    {
        await using var run = await Run.StartAsync();
        var a = await OrderAdvanceAsync(run, "400000.00", AdvanceOrder, "d277-race-a");
        var b = await OrderAdvanceAsync(run, "200000.00", SecondOrder, "d277-race-b");
        run.OrderShares.Split("300000.00", "200000.00");
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder, SecondOrder], "500000.00");
        var item = invoice.Installments[0].OpenItemId;
        var proposals = (await ProposalAsync(run, a, item), await ProposalAsync(run, b, item));
        var answers = await Task.WhenAll(
            DecideAsync(run, Accountant, proposals.Item1, "d277-race-1", "1", approve: true),
            DecideAsync(run, OtherAccountant, proposals.Item2, "d277-race-2", "1", approve: true));
        Assert.All(answers, answer => Assert.Equal((CommandOutcome.Succeeded, (string?)null), answer));
        Assert.Equal((300000.00m, 200000.00m), (await OffsetOfAsync(run, a), await OffsetOfAsync(run, b)));
    }

    [SqlServerFact]
    public async Task FNS_D277_a_repeated_approval_of_a_shared_invoice_offset_writes_one_allocation()
    {
        await using var run = await Run.StartAsync();
        var a = await OrderAdvanceAsync(run, "100000.00", AdvanceOrder, "d277-repeat-a");
        run.OrderShares.Split("300000.00", "200000.00");
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder, SecondOrder], "500000.00");
        var proposal = await ProposalAsync(run, a, invoice.Installments[0].OpenItemId);
        foreach (var _ in new[] { 1, 2 })
            Assert.Equal((CommandOutcome.Succeeded, (string?)null),
                await DecideAsync(run, Accountant, proposal, "d277-repeat", "1", approve: true));
        Assert.Equal(CommandOutcome.VersionConflict,
            (await DecideAsync(run, Accountant, proposal, "d277-repeat-new-key", "1", approve: true)).Outcome);
        Assert.Equal(100000.00m, await OffsetOfAsync(run, a));
    }

    [SqlServerFact]
    public async Task FNS_D290_an_unlinked_payment_leaves_each_order_only_its_certain_open_minimum()
    {
        // 150,000.00 paid without an order: A certainly owes 300,000.00 - 150,000.00. 150,000.01 is not certain, so refused.
        await using var run = await Run.StartAsync();
        var a = await OrderAdvanceAsync(run, "400000.00", AdvanceOrder, "d290-a");
        run.OrderShares.Split("300000.00", "200000.00");
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder, SecondOrder], "500000.00");
        var item = invoice.Installments[0].OpenItemId;
        var proposal = await ProposalAsync(run, a, item);
        var unlinked = await run.RecordPaymentAsync("150000.00");
        Assert.Equal(CommandOutcome.Succeeded, (await run.CreateAsync("d290-unlinked", Allocate(unlinked, item, "150000.00"))).Outcome);
        Assert.Equal("350000.00", await OutstandingAsync(run, item));
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.ExceedsOrderShare),
            await DecideAsync(run, Accountant, proposal, "d290-over", "1", approve: true, amount: "150000.01"));
        Assert.Equal((CommandOutcome.Succeeded, (string?)null),
            await DecideAsync(run, Accountant, proposal, "d290-certain", "1", approve: true, amount: "150000.00"));
        Assert.Equal("200000.00", await OutstandingAsync(run, item));
    }

    [SqlServerFact]
    public async Task FNS_D277_order_Bs_advance_closes_its_whole_share_while_only_order_As_goods_await_return_and_a_cancelled_return_gives_As_share_back()
    {
        // proje kuralı (26 December 2026): the return is order A's, so B's right offset is never stuck; once cancelled, A's is whole.
        await using var run = await Run.StartAsync();
        var a = await OrderAdvanceAsync(run, "300000.00", AdvanceOrder, "d277-cancel-a");
        var b = await OrderAdvanceAsync(run, "200000.00", SecondOrder, "d277-cancel-b");
        run.OrderShares.Split("300000.00", "200000.00");
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder, SecondOrder], "500000.00");
        var item = invoice.Installments[0].OpenItemId;
        var (proposalA, proposalB) = (await ProposalAsync(run, a, item), await ProposalAsync(run, b, item));
        run.OrderShares.Return(invoice.InvoiceId, AdvanceOrder, "100000.00");
        var returns = new CardPendingReturns(invoice.InvoiceId, "100000.00");
        // While the invoice still has room for it (cap 400,000.00), only A's own share stops A's 300,000.00.
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.ExceedsOrderShare),
            await ApproveWithReturnsAsync(run, proposalA, "d277-cancel-a0", null, returns));
        Assert.Equal((CommandOutcome.Succeeded, (string?)null), await ApproveWithReturnsAsync(run, proposalB, "d277-cancel-b", null, returns));
        // Once B's share is closed the invoice's own return cap (200,000.00) is passed too, and it is named first.
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceSupplierReturnPaymentCap.ExceedsCode),
            await ApproveWithReturnsAsync(run, proposalA, "d277-cancel-a1", null, returns));
        run.OrderShares.Return(invoice.InvoiceId, AdvanceOrder, "0");
        Assert.Equal((CommandOutcome.Succeeded, (string?)null), await ApproveWithReturnsAsync(run, proposalA, "d277-cancel-a2", null,
            new CardPendingReturns(invoice.InvoiceId, "0")));
        Assert.Equal((300000.00m, 200000.00m, "0.00"),
            (await OffsetOfAsync(run, a), await OffsetOfAsync(run, b), await OutstandingAsync(run, item)));
    }

    [SqlServerFact]
    public async Task FNS_D277_a_return_of_unproven_order_is_held_back_from_both_orders_with_its_own_reason_and_an_unread_share_waits()
    {
        await using var run = await Run.StartAsync();
        var b = await OrderAdvanceAsync(run, "200000.00", SecondOrder, "d277-unproven-b");
        run.OrderShares.Split("300000.00", "200000.00");
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder, SecondOrder], "500000.00");
        var proposal = await ProposalAsync(run, b, invoice.Installments[0].OpenItemId);
        run.OrderShares.Return(invoice.InvoiceId, null, "50000.00");
        var returns = new CardPendingReturns(invoice.InvoiceId, "50000.00");
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.ReturnShareUnproven),
            await ApproveWithReturnsAsync(run, proposal, "d277-unproven", null, returns));
        run.OrderShares.Unreadable = true;
        Assert.Equal((CommandOutcome.Unavailable, FinanceSupplierAdvanceCodesV1.OrderShareUnavailable),
            await ApproveWithReturnsAsync(run, proposal, "d277-unread", "150000.00", returns));
        run.OrderShares.Unreadable = false;
        Assert.Equal((CommandOutcome.Succeeded, (string?)null),
            await ApproveWithReturnsAsync(run, proposal, "d277-unread", "150000.00", returns));
        Assert.Equal(150000.00m, await OffsetOfAsync(run, b));
    }

    [SqlServerFact]
    public async Task FNS_D277_a_part_only_divided_by_ratio_is_certain_for_no_order_and_a_hand_allocation_meets_the_same_share()
    {
        // 500,000.00: 250,000.00 surely A's, 150,000.00 surely B's, 100,000.00 one line of both orders (a ratio, not a payment).
        await using var run = await Run.StartAsync();
        run.OrderShares.Split("250000.00", "150000.00");
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder, SecondOrder], "500000.00");
        var item = invoice.Installments[0].OpenItemId;
        var advance = await OrderAdvanceAsync(run, "400000.00", AdvanceOrder, "d277-hand");
        Assert.Contains((await run.CreateAsync("d277-hand-over", Allocate(advance, item, "250000.01"))).Issues,
            x => x.Code == FinanceSupplierAdvanceCodesV1.ExceedsOrderShare);
        Assert.Equal(CommandOutcome.Succeeded, (await run.CreateAsync("d277-hand-ok", Allocate(advance, item, "250000.00"))).Outcome);
        Assert.Equal("250000.00", await OutstandingAsync(run, item));
    }

    private static async Task<(CommandOutcome, string?)> ApproveWithReturnsAsync(Run run, Guid proposal, string key, string? amount,
        IFinanceSupplierReturnPendingPortV1 returns)
    {
        var result = await run.AdvanceAsync(Accountant, (service, context) => service.ApproveOffsetAsync(context,
            new CommandMetadata(key), proposal, new DecideFinanceSupplierAdvanceOffsetV1("1", amount), CancellationToken.None), returns);
        return (result.Outcome, result.Code);
    }

    private sealed partial class Run
    {
        public SyntheticOrderShares OrderShares { get; } = new();
    }

    /// <summary>SENTETIK: an invoice of one order is wholly that order's; <see cref="Split"/> says the next shared invoice's parts.</summary>
    private sealed class SyntheticOrderShares : IFinanceInvoiceOrderSharePortV1
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, FinanceInvoiceOrderShareAnswerV1> answers = new();
        private string[] split = [];

        public bool Unreadable { get; set; }

        public void Split(params string[] verified) => split = verified;

        public void Admitted(FinanceInvoiceOpenItemAdmissionV1 invoice)
        {
            var payable = invoice.Installments.Sum(x => decimal.Parse(x.Amount, System.Globalization.CultureInfo.InvariantCulture))
                .ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
            var orders = invoice.PurchaseOrderIds!;
            answers[invoice.InvoiceId] = new(FinanceInvoiceOrderShareOutcomeV1.Found, invoice.InvoiceId, invoice.CurrencyId, payable,
                [.. orders.Select((order, index) => new FinanceInvoiceOrderShareV1(order,
                    orders.Count == 1 ? payable : split.Length == orders.Count ? split[index] : "0"))]);
        }

        /// <summary>An invoice admitted without its orders by a helper, wholly <paramref name="order"/>'s.</summary>
        public void Whole(Guid invoice, Guid currency, Guid order, string payable) => answers[invoice] =
            new(FinanceInvoiceOrderShareOutcomeV1.Found, invoice, currency, payable, [new(order, payable)]);

        public void Return(Guid invoice, Guid? order, string amount) => answers[invoice] = order is null
            ? answers[invoice] with { UnprovenReturnedAmount = amount }
            : answers[invoice] with { Orders = [.. answers[invoice].Orders!.Select(x => x.PurchaseOrderId == order ? x with { ReturnedAmount = amount } : x)] };

        public Task<FinanceInvoiceOrderShareAnswerV1> ReadAsync(Guid companyId, Guid invoiceId, CancellationToken cancellationToken) =>
            Task.FromResult(!Unreadable && companyId == CompanyA && answers.TryGetValue(invoiceId, out var answer) ? answer
                : FinanceInvoiceOrderShareAnswerV1.Unavailable(invoiceId));
    }

    private static async Task<Guid> OrderAdvanceAsync(Run run, string amount, Guid order, string key)
    {
        var advance = await run.RecordPaymentAsync(amount);
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdvanceAsync("SENTETIK-linker", (service, context) => service.LinkAsync(
            context, new CommandMetadata(key + "-link"), new LinkFinanceSupplierAdvanceV1(advance, order),
            CancellationToken.None))).Outcome);
        return advance;
    }

    /// <summary>Every pending proposal of the invoice, approved as proposed; a refused one stays pending.</summary>
    private static async Task ApproveAllPendingAsync(Run run, Guid invoice, string key, IFinanceSupplierReturnPendingPortV1? returns = null)
    {
        foreach (var order in new[] { AdvanceOrder, SecondOrder })
        {
            if (await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.SupplierAdvanceOffsetProposals WHERE InvoiceId = @i "
                    + "AND PurchaseOrderId = @o AND Status = 1", ("@i", invoice), ("@o", order)) == 0) continue;
            var proposal = await run.ScalarAsync<Guid>("SELECT Id FROM finance.SupplierAdvanceOffsetProposals WHERE InvoiceId = @i "
                + "AND PurchaseOrderId = @o AND Status = 1", ("@i", invoice), ("@o", order));
            await run.AdvanceAsync(Accountant, (service, context) => service.ApproveOffsetAsync(context,
                new CommandMetadata($"{key}-{order:N}"), proposal, new DecideFinanceSupplierAdvanceOffsetV1("1", null),
                CancellationToken.None), returns);
        }
    }

    private static Task<decimal> OffsetOfAsync(Run run, Guid advance) =>
        run.ScalarAsync<decimal>("SELECT ISNULL(SUM(CAST(AmountText AS decimal(19,2))), 0) FROM finance.PaymentAllocations "
            + "WHERE PaymentId = @p AND Status = 1", ("@p", advance));
}
