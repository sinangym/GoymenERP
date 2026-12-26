using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-043 inceleme over real SQL (SENTETIK data only). P3-4 / ASSUMPTION-AG043-REFUND-1: a supplier's unallocated incoming
/// money counts as the advance paid back — a 200,000.00 advance refunded 200,000.00 is not offset; when 100,000.00 of that money
/// is allocated to the dual-role account's own customer invoice, 100,000.00 of the advance is offset again and 100,000.01 is
/// not; a reversed refund frees the advance. P2-1: the AG-080 return cap holds at approval (438,000.00 item, 250,000.00
/// pending return: 188,000.00 passes, 188,000.01 is refused). P3-1: generating proposals takes pending ones off. P3-2: a
/// proposal nothing of which can be approved any more closes with its one reason.
/// </summary>
public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task AG043_a_refunded_advance_is_not_offset_and_only_money_beyond_the_advance_closes_a_customer_invoice()
    {
        await using var run = await Run.StartAsync();
        var advance = await LinkedAdvanceAsync(run, "200000.00", "ag043-rf");
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder], "500000.00");
        var item = invoice.Installments[0].OpenItemId;
        var proposal = await ProposalAsync(run, advance, item);

        // The supplier pays the 200,000.00 back: nothing of the advance is usable; the proposal stays pending.
        var refund = await run.RecordReceiptAsync("200000.00");
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.RefundPending),
            await DecideAsync(run, Accountant, proposal, "ag043-rf-all", "1", approve: true));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT Status FROM finance.SupplierAdvanceOffsetProposals WHERE Id = @id",
            ("@id", proposal)));
        Assert.Equal("500000.00", await OutstandingAsync(run, item));

        // FNS-D263: that money may be the refund, so it closes no customer invoice either — it is used in neither place until
        // it is explained. A further 100,000.00 receipt is beyond the advance: 100,000.00 in all is free, not one kuruş more.
        var sale = await run.AdmitAsync(FinanceInvoiceProducerV1.Sales, "150000.00");
        Assert.Equal((CommandOutcome.ValidationFailed, ManualReceiptPurposeCodesV1.UnderReview),
            await AllocateAsync(run, "ag043-rf-sale", refund, "1", sale.Installments[0].OpenItemId, "1", "100000.00"));
        await run.RecordReceiptAsync("100000.00");
        Assert.Equal((CommandOutcome.Succeeded, (string?)null),
            await AllocateAsync(run, "ag043-rf-sale-2", refund, "1", sale.Installments[0].OpenItemId, "1", "100000.00"));
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.RefundPending),
            await DecideAsync(run, Accountant, proposal, "ag043-rf-over", "1", approve: true, amount: "0.01"));
        Assert.Equal("500000.00", await OutstandingAsync(run, item));
    }

    [SqlServerFact]
    public async Task AG043_a_reversed_refund_frees_the_advance_and_a_new_invoice_proposes_only_what_is_not_refunded()
    {
        await using var run = await Run.StartAsync();
        var advance = await LinkedAdvanceAsync(run, "200000.00", "ag043-rv");
        var refund = await run.RecordReceiptAsync("50000.00");

        // Proposal generation takes the refund off: 150,000.00 is proposed, not 200,000.00.
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder], "500000.00");
        var proposal = await ProposalAsync(run, advance, invoice.Installments[0].OpenItemId);
        Assert.Equal("150000.00", await run.ScalarAsync<string>(
            "SELECT ProposedAmountText FROM finance.SupplierAdvanceOffsetProposals WHERE Id = @id", ("@id", proposal)));

        // The refund was a mistake and is reversed (approved reversal): the advance is whole again.
        await run.ApproveReceiptReversalAsync(refund);
        Assert.Equal((CommandOutcome.Succeeded, (string?)null), await DecideAsync(run, Accountant, proposal, "ag043-rv-ok", "1",
            approve: true));
        Assert.Equal("350000.00", await OutstandingAsync(run, invoice.Installments[0].OpenItemId));
    }

    [SqlServerFact]
    public async Task AG043_generating_proposals_takes_pending_ones_off_and_an_unusable_proposal_closes_with_its_one_reason()
    {
        await using var run = await Run.StartAsync();
        var advance = await LinkedAdvanceAsync(run, "200000.00", "ag043-pd");
        var first = await run.AdmitOrderInvoiceAsync([AdvanceOrder], "300000.00");
        var proposal = await ProposalAsync(run, advance, first.Installments[0].OpenItemId);

        // The whole advance waits in the first proposal: a second invoice of the order proposes nothing.
        await run.AdmitOrderInvoiceAsync([AdvanceOrder], "100000.00");
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.SupplierAdvanceOffsetProposals WHERE PaymentId = @p",
            ("@p", advance)));

        // FNS-D253: the waiting advance is not allocated by hand. The item is paid in full by another (unlinked) payment
        // instead: nothing of the proposal can be approved any more — it closes (Rejected, the stale code as its one reason).
        var other = await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "200000.00");
        Assert.Contains((await run.CreateAsync("ag043-pd-hand", Allocate(advance, other.Installments[0].OpenItemId, "200000.00")
            with { ExpectedPaymentVersion = "3" })).Issues, x => x.Code == FinanceSupplierAdvanceCodesV1.LinkedOffsetPending);
        var unlinked = await run.RecordPaymentAsync("300000.00");
        Assert.Equal(CommandOutcome.Succeeded, (await run.CreateAsync("ag043-pd-other", Allocate(unlinked,
            first.Installments[0].OpenItemId, "300000.00"))).Outcome);
        Assert.Equal((CommandOutcome.VersionConflict, FinanceSupplierAdvanceCodesV1.Stale),
            await DecideAsync(run, Accountant, proposal, "ag043-pd-close", "1", approve: true));
        Assert.Equal((3, FinanceSupplierAdvanceCodesV1.Stale, 2L), (
            await run.ScalarAsync<int>("SELECT Status FROM finance.SupplierAdvanceOffsetProposals WHERE Id = @id", ("@id", proposal)),
            await run.ScalarAsync<string>("SELECT DecisionReason FROM finance.SupplierAdvanceOffsetProposals WHERE Id = @id",
                ("@id", proposal)),
            await run.ScalarAsync<long>("SELECT Version FROM finance.SupplierAdvanceOffsetProposals WHERE Id = @id", ("@id", proposal))));
        Assert.Equal("0.00", await OutstandingAsync(run, first.Installments[0].OpenItemId));
    }

    [SqlServerFact]
    public async Task AG043_the_return_cap_holds_at_approval_188000_passes_and_one_kurus_more_does_not()
    {
        await using var run = await Run.StartAsync();
        var advance = await LinkedAdvanceAsync(run, "200000.00", "ag043-cap");
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder], "438000.00");
        var item = invoice.Installments[0].OpenItemId;
        var proposal = await ProposalAsync(run, advance, item);
        var returns = new CardPendingReturns(invoice.InvoiceId, "250000.00");

        async Task<(CommandOutcome, string?)> ApproveAsync(string key, string amount)
        {
            var result = await run.AdvanceAsync(Accountant, (service, context) => service.ApproveOffsetAsync(context,
                new CommandMetadata(key), proposal, new DecideFinanceSupplierAdvanceOffsetV1("1", amount), CancellationToken.None),
                returns);
            return (result.Outcome, result.Code);
        }

        Assert.Equal((CommandOutcome.ValidationFailed, FinanceSupplierReturnPaymentCap.ExceedsCode),
            await ApproveAsync("ag043-cap-over", "188000.01"));
        Assert.Equal("438000.00", await OutstandingAsync(run, item));
        Assert.Equal((CommandOutcome.Succeeded, (string?)null), await ApproveAsync("ag043-cap-ok", "188000.00"));
        Assert.Equal("250000.00", await OutstandingAsync(run, item));
    }

    [SqlServerFact]
    public async Task AG043_two_advances_share_one_refund_and_the_systems_own_proposal_is_approved()
    {
        // inceleme: two 100,000.00 advances on one order, 100,000.00 refunded. Proposal and approval use the same share
        // rule, so the account's usable total is 200,000.00 - 100,000.00 and what is proposed can be approved in full.
        await using var run = await Run.StartAsync();
        var first = await LinkedAdvanceAsync(run, "100000.00", "ag043-two-a");
        var second = await LinkedAdvanceAsync(run, "100000.00", "ag043-two-b");
        await run.RecordReceiptAsync("100000.00");
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder], "500000.00");
        var item = invoice.Installments[0].OpenItemId;

        var proposed = await run.ScalarAsync<string>("SELECT CAST(SUM(CAST(ProposedAmountText AS decimal(19,2))) AS nvarchar(40)) "
            + "FROM finance.SupplierAdvanceOffsetProposals WHERE OpenItemId = @i", ("@i", item));
        Assert.Equal("100000.00", proposed);
        var ids = new List<Guid>();
        foreach (var advance in new[] { first, second })
            if (await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.SupplierAdvanceOffsetProposals WHERE PaymentId = @p",
                    ("@p", advance)) == 1)
                ids.Add(await ProposalAsync(run, advance, item));
        Assert.Single(ids);
        Assert.Equal((CommandOutcome.Succeeded, (string?)null),
            await DecideAsync(run, Accountant, ids[0], "ag043-two-ok", "1", approve: true));
        Assert.Equal("400000.00", await OutstandingAsync(run, item));
    }

    [SqlServerFact]
    public async Task AG043_two_proposals_of_one_advance_approved_at_once_never_offset_more_than_is_usable()
    {
        // inceleme: one 100,000.00 advance, one invoice in two installments (60,000.00 + 40,000.00) → two proposals.
        // 30,000.00 is refunded afterwards: 70,000.00 is usable, each proposal fits alone, both together do not. Two
        // accountants approve them at the same moment: exactly one passes, the advance is never offset beyond 70,000.00.
        await using var run = await Run.StartAsync();
        var advance = await LinkedAdvanceAsync(run, "100000.00", "ag043-race2");
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder], "60000.00", "40000.00");
        var first = await ProposalAsync(run, advance, invoice.Installments[0].OpenItemId);
        var second = await ProposalAsync(run, advance, invoice.Installments[1].OpenItemId);
        await run.RecordReceiptAsync("30000.00");

        var answers = await Task.WhenAll(
            DecideAsync(run, Accountant, first, "ag043-race2-a", "1", approve: true),
            DecideAsync(run, OtherAccountant, second, "ag043-race2-b", "1", approve: true));
        Assert.Equal(1, answers.Count(answer => answer.Outcome == CommandOutcome.Succeeded));
        Assert.True(await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PaymentAllocations WHERE PaymentId = @p "
            + "AND CAST(AmountText AS decimal(19,2)) > 0", ("@p", advance)) == 1);
        Assert.True(await run.ScalarAsync<decimal>("SELECT SUM(CAST(AmountText AS decimal(19,2))) FROM finance.PaymentAllocations "
            + "WHERE PaymentId = @p", ("@p", advance)) <= 70000.00m);
    }

    [SqlServerFact]
    public async Task AG043_two_advances_offset_at_once_on_one_invoice_never_pass_its_return_cap_together()
    {
        // inceleme, the race the account lock exists for: two advances (40,000.00 each) on one invoice of 60,000.00 +
        // 40,000.00 with 50,000.00 awaiting return — the invoice's cap is 50,000.00. A's 40,000.00 (first installment) and
        // B's 20,000.00 (second installment) each fit alone, not together; they touch different payments and installments,
        // so only the lock taken first orders them. Two accountants at once: exactly one passes, the cap holds.
        await using var run = await Run.StartAsync();
        var a = await LinkedAdvanceAsync(run, "40000.00", "ag043-cap2-a");
        var b = await LinkedAdvanceAsync(run, "40000.00", "ag043-cap2-b");
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder], "60000.00", "40000.00");
        var first = invoice.Installments[0].OpenItemId;
        var second = invoice.Installments[1].OpenItemId;
        var proposalA = await ProposalAsync(run, a, first);
        var proposalB = await ProposalAsync(run, b, second);
        var returns = new CardPendingReturns(invoice.InvoiceId, "50000.00");

        Task<FinanceSupplierAdvanceCommandResultV1> Approve(string actor, Guid proposal, string key) =>
            run.AdvanceAsync(actor, (service, context) => service.ApproveOffsetAsync(context, new CommandMetadata(key), proposal,
                new DecideFinanceSupplierAdvanceOffsetV1("1", null), CancellationToken.None), returns);

        var answers = await Task.WhenAll(Approve(Accountant, proposalA, "ag043-cap2-1"),
            Approve(OtherAccountant, proposalB, "ag043-cap2-2"));
        Assert.Equal(1, answers.Count(answer => answer.Outcome == CommandOutcome.Succeeded));
        var paid = await run.ScalarAsync<decimal>("SELECT ISNULL(SUM(CAST(AmountText AS decimal(19,2))), 0) "
            + "FROM finance.PaymentAllocations WHERE OpenItemId IN (@f, @s)", ("@f", first), ("@s", second));
        Assert.True(paid <= 50000.00m, $"offset {paid} passes the 50,000.00 cap");
    }

    [SqlServerFact]
    public async Task AG043_one_advance_two_installments_approved_by_two_accountants_at_once_both_pass_and_nothing_is_left()
    {
        // inceleme: one 100,000.00 advance, one invoice of 60,000.00 + 60,000.00 → proposals 60,000.00 and 40,000.00.
        // Two accountants approve both at the same moment. The account lock orders them: both pass, 0.00 of the advance is
        // left and the installments owe 0.00 and 20,000.00 — never a lost or doubled offset.
        await using var run = await Run.StartAsync();
        var advance = await LinkedAdvanceAsync(run, "100000.00", "ag043-two-inst");
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder], "60000.00", "60000.00");
        var first = invoice.Installments[0].OpenItemId;
        var second = invoice.Installments[1].OpenItemId;
        var proposalFirst = await ProposalAsync(run, advance, first);
        var proposalSecond = await ProposalAsync(run, advance, second);

        var answers = await Task.WhenAll(
            DecideAsync(run, Accountant, proposalFirst, "ag043-two-inst-1", "1", approve: true),
            DecideAsync(run, OtherAccountant, proposalSecond, "ag043-two-inst-2", "1", approve: true));
        Assert.All(answers, answer => Assert.Equal((CommandOutcome.Succeeded, (string?)null), answer));
        Assert.Equal("0.00", await run.ScalarAsync<string>(
            "SELECT UnallocatedAmountText FROM finance.PaymentAllocationStates WHERE PaymentId = @p", ("@p", advance)));
        Assert.Equal("0.00", await OutstandingAsync(run, first));
        Assert.Equal("20000.00", await OutstandingAsync(run, second));
    }

    private static async Task<Guid> LinkedAdvanceAsync(Run run, string amount, string key)
    {
        var advance = await run.RecordPaymentAsync(amount);
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdvanceAsync("SENTETIK-linker", (service, context) => service.LinkAsync(
            context, new CommandMetadata(key + "-link"), new LinkFinanceSupplierAdvanceV1(advance, AdvanceOrder),
            CancellationToken.None))).Outcome);
        return advance;
    }

    private static Task<string> OutstandingAsync(Run run, Guid item) =>
        run.ScalarAsync<string>("SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @i", ("@i", item));

    private sealed partial class Run
    {
        /// <summary>SENTETIK: an approved reversal of the recorded receipt (the barrier's effect on the receipt is not needed here).</summary>
        public async Task ApproveReceiptReversalAsync(Guid receipt)
        {
            await using var db = Context(CompanyA, null);
            var now = DateTimeOffset.UtcNow;
            var reversalSource = Guid.NewGuid();
            db.ReceiptDrafts.Add(new ReceiptDraftRow
            {
                Id = reversalSource, CompanyId = CompanyA, Version = 1, PartyId = Party, CompanyAccountId = Account, CurrencyId = Lira,
                TreasuryAccountId = Guid.NewGuid(), AmountText = "0.01", ProfileId = "SENTETIK", ProfileVersion = "v1",
                OccurredOn = DateOnly.FromDateTime(now.UtcDateTime), Stage = ReceiptStages.Draft, CreatedAtUtc = now,
                UpdatedAtUtc = now, CreatedBy = Actor, UpdatedBy = Actor,
            });
            db.ReversalProposals.Add(new ReversalProposalRow
            {
                Id = Guid.NewGuid(), CompanyId = CompanyA, OriginalSourceId = receipt, OccurredOn = new DateOnly(2026, 12, 23),
                Reason = "SENTETIK yanlış kayıt", Status = ReversalProposalStatuses.Approved, ProposedBy = "SENTETIK-a",
                ProposedAtUtc = DateTimeOffset.UtcNow, DecidedBy = "SENTETIK-b", DecidedAtUtc = DateTimeOffset.UtcNow,
                ReversalSourceId = reversalSource, Version = 2,
            });
            await db.SaveChangesAsync();
        }
    }
}
