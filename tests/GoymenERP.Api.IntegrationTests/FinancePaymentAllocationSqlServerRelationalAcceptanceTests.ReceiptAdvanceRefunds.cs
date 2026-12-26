using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D263 over real SQL (SENTETIK data only): a receipt marked as an advance's refund lowers that advance alone; of a
/// receipt nobody marked only the part that may overlap the open advances waits; neither part is used twice, also when two
/// people act at once; a reversal gives the advance back; the migration's Down refuses while a purpose is recorded (52700).
/// </summary>
public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task FNS_D263_an_unmarked_300000_receipt_beside_a_200000_advance_gives_100000_and_holds_200000()
    {
        await using var run = await Run.StartAsync();
        await PlainAdvanceAsync(run, "200000.00");
        var receipt = await run.RecordMarkedAsync("300000.00", null, null, "d263-u");
        Assert.Equal((CommandOutcome.Succeeded, "200000.00"), (receipt.Outcome, await ReviewToldAsync(run, receipt.Id)));
        var sale = (await run.AdmitAsync(FinanceInvoiceProducerV1.Sales, "300000.00")).Installments[0].OpenItemId;

        Assert.Equal((CommandOutcome.ValidationFailed, ManualReceiptPurposeCodesV1.UnderReview),
            await AllocateAsync(run, "d263-u-over", receipt.Id, "2", sale, "1", "100000.01"));
        // The refusal is recorded, and nothing else is: no allocation, the receipt and the invoice as they were.
        Assert.Equal("0|1|300000.00", await run.ScalarAsync<string>("SELECT CONCAT((SELECT COUNT(*) FROM finance.Allocations), '|', "
            + "(SELECT Version FROM finance.OpenItems WHERE Id = @i), '|', ISNULL((SELECT UnallocatedAmountText "
            + "FROM finance.SourceAllocationStates WHERE SourceId = @r), N'300000.00'))", ("@i", sale), ("@r", receipt.Id)));
        Assert.Equal("300000.00", await OutstandingAsync(run, sale));
        Assert.Equal((CommandOutcome.Succeeded, (string?)null),
            await AllocateAsync(run, "d263-u-free", receipt.Id, "2", sale, "1", "100000.00"));
        Assert.Equal((CommandOutcome.ValidationFailed, ManualReceiptPurposeCodesV1.UnderReview),
            await AllocateAsync(run, "d263-u-more", receipt.Id, "2", sale, "2", "0.01"));
        Assert.Equal("200000.00", await OutstandingAsync(run, sale));
    }

    [SqlServerFact]
    public async Task FNS_D263_a_marked_refund_lowers_its_own_advance_only_and_closes_no_customer_invoice()
    {
        // Two order advances of 100,000.00; 60,000.00 is marked as the refund of the SECOND. The first stays whole.
        await using var run = await Run.StartAsync();
        var first = await LinkedAdvanceAsync(run, "100000.00", "d263-m-a");
        var second = await LinkedAdvanceAsync(run, "100000.00", "d263-m-b");
        var refund = await run.RecordMarkedAsync("60000.00", ManualReceiptPurposeV1.SupplierAdvanceRefund, second, "d263-m");
        Assert.Equal(CommandOutcome.Succeeded, refund.Outcome);
        Assert.Equal("60000.00", await run.ScalarAsync<string>(
            "SELECT AdvanceAmountText FROM finance.ReceiptDrafts WHERE Id = @r", ("@r", refund.Id)));
        Assert.Null(await ReviewToldAsync(run, refund.Id));

        var sale = (await run.AdmitAsync(FinanceInvoiceProducerV1.Sales, "60000.00")).Installments[0].OpenItemId;
        Assert.Equal((CommandOutcome.ValidationFailed, ManualReceiptPurposeCodesV1.IsAdvanceRefund),
            await AllocateAsync(run, "d263-m-sale", refund.Id, "2", sale, "1", "0.01"));

        var item = (await run.AdmitOrderInvoiceAsync([AdvanceOrder], "500000.00")).Installments[0].OpenItemId;
        async Task<string> ProposedAsync(Guid advance) => await run.ScalarAsync<string>(
            "SELECT ProposedAmountText FROM finance.SupplierAdvanceOffsetProposals WHERE PaymentId = @p", ("@p", advance));
        Assert.Equal(("100000.00", "40000.00"), (await ProposedAsync(first), await ProposedAsync(second)));
        Assert.Equal((CommandOutcome.Succeeded, (string?)null),
            await DecideAsync(run, Accountant, await ProposalAsync(run, first, item), "d263-m-1", "1", approve: true));
        var other = await ProposalAsync(run, second, item);
        Assert.Equal(CommandOutcome.ValidationFailed,
            (await DecideAsync(run, Accountant, other, "d263-m-2-over", "1", approve: true, amount: "40000.01")).Outcome);
        Assert.Equal((CommandOutcome.Succeeded, (string?)null),
            await DecideAsync(run, Accountant, other, "d263-m-2", "1", approve: true));
        Assert.Equal("360000.00", await OutstandingAsync(run, item));
    }

    [SqlServerFact]
    public async Task FNS_D263_two_refunds_of_one_advance_recorded_at_once_never_mark_more_than_it_has()
    {
        await using var run = await Run.StartAsync();
        var advance = await PlainAdvanceAsync(run, "200000.00");
        var drafts = new[]
        {
            await run.MarkedDraftAsync("150000.00", ManualReceiptPurposeV1.SupplierAdvanceRefund, advance, "d263-r-a"),
            await run.MarkedDraftAsync("150000.00", ManualReceiptPurposeV1.SupplierAdvanceRefund, advance, "d263-r-b"),
        };
        var answers = await Task.WhenAll(drafts.Select((id, index) => run.RecordDraftAsync(id, $"d263-r-{index}")));
        // A lost race may answer "try again"; a repeat then records it. Either way 200,000.00 is marked in all, never 300,000.00.
        for (var index = 0; index < drafts.Length; index++)
            if (answers[index] != CommandOutcome.Succeeded)
                Assert.Equal(CommandOutcome.Succeeded, await run.RecordDraftAsync(drafts[index], $"d263-r-again-{index}"));
        Assert.Equal(200000.00m, await run.ScalarAsync<decimal>(
            "SELECT SUM(CAST(AdvanceAmountText AS decimal(19,2))) FROM finance.ReceiptDrafts WHERE RefundsAdvanceId = @a", ("@a", advance)));
    }

    [SqlServerFact]
    public async Task FNS_D263_two_receipts_allocated_at_once_never_use_the_money_under_review()
    {
        // Advance 200,000.00, two unmarked receipts of 150,000.00: 100,000.00 is free between them.
        await using var run = await Run.StartAsync();
        await PlainAdvanceAsync(run, "200000.00");
        var one = await run.RecordReceiptAsync("150000.00");
        var two = await run.RecordReceiptAsync("150000.00");
        var first = (await run.AdmitAsync(FinanceInvoiceProducerV1.Sales, "100000.00")).Installments[0].OpenItemId;
        var second = (await run.AdmitAsync(FinanceInvoiceProducerV1.Sales, "100000.00")).Installments[0].OpenItemId;
        var answers = await Task.WhenAll(
            AllocateAsync(run, "d263-c-a", one, "1", first, "1", "100000.00"),
            AllocateAsync(run, "d263-c-b", two, "1", second, "1", "100000.00"));
        Assert.Equal(1, answers.Count(answer => answer.Outcome == CommandOutcome.Succeeded));
        Assert.Equal(ManualReceiptPurposeCodesV1.UnderReview, Assert.Single(answers, x => x.Outcome != CommandOutcome.Succeeded).Code);
        Assert.Equal(100000.00m, await run.ScalarAsync<decimal>(
            "SELECT SUM(CAST(AmountText AS decimal(19,2))) FROM finance.Allocations"));
    }

    [SqlServerFact]
    public async Task FNS_D263_a_reversed_refund_gives_the_advance_back_and_a_receipt_over_the_advance_marks_only_its_remainder()
    {
        await using var run = await Run.StartAsync();
        var advance = await PlainAdvanceAsync(run, "200000.00");
        var wrong = await run.RecordMarkedAsync("200000.00", ManualReceiptPurposeV1.SupplierAdvanceRefund, advance, "d263-g-1");
        Assert.Equal((CommandOutcome.ValidationFailed, ManualReceiptPurposeCodesV1.AdvanceUsedUp),
            await run.RefusedDraftAsync("1.00", advance, "d263-g-2"));
        await run.ApproveReceiptReversalAsync(wrong.Id);

        // 300,000.00 names the same 200,000.00 advance: 200,000.00 is its refund, the other 100,000.00 is ordinary free money.
        var again = await run.RecordMarkedAsync("300000.00", ManualReceiptPurposeV1.SupplierAdvanceRefund, advance, "d263-g-3");
        Assert.Equal("200000.00", await run.ScalarAsync<string>(
            "SELECT AdvanceAmountText FROM finance.ReceiptDrafts WHERE Id = @r", ("@r", again.Id)));
        var sale = (await run.AdmitAsync(FinanceInvoiceProducerV1.Sales, "300000.00")).Installments[0].OpenItemId;
        Assert.Equal((CommandOutcome.ValidationFailed, ManualReceiptPurposeCodesV1.IsAdvanceRefund),
            await AllocateAsync(run, "d263-g-over", again.Id, "2", sale, "1", "100000.01"));
        Assert.Equal((CommandOutcome.Succeeded, (string?)null),
            await AllocateAsync(run, "d263-g-ok", again.Id, "2", sale, "1", "100000.00"));
    }

    [SqlServerFact]
    public async Task FNS_D263_a_customer_receipt_chosen_with_the_open_advance_confirmed_is_free_and_holds_no_offset_back()
    {
        // The account's receivable and debt stay apart: 300,000.00 is the customer's by choice, the 200,000.00 advance is whole.
        await using var run = await Run.StartAsync();
        var advance = await LinkedAdvanceAsync(run, "200000.00", "d263-k");
        var receipt = await run.RecordMarkedAsync("300000.00", ManualReceiptPurposeV1.CustomerReceipt, null, "d263-k", "200000.00");
        Assert.Equal((CommandOutcome.Succeeded, (string?)null), (receipt.Outcome, await ReviewToldAsync(run, receipt.Id)));
        Assert.Equal((Actor, "200000.00"), (
            await run.ScalarAsync<string>("SELECT PurposeChosenBy FROM finance.ReceiptDrafts WHERE Id = @r", ("@r", receipt.Id)),
            await run.ScalarAsync<string>("SELECT ConfirmedOpenAdvanceText FROM finance.ReceiptDrafts WHERE Id = @r", ("@r", receipt.Id))));
        var sale = (await run.AdmitAsync(FinanceInvoiceProducerV1.Sales, "300000.00")).Installments[0].OpenItemId;
        Assert.Equal((CommandOutcome.Succeeded, (string?)null),
            await AllocateAsync(run, "d263-k-all", receipt.Id, "2", sale, "1", "250000.00"));
        var item = (await run.AdmitOrderInvoiceAsync([AdvanceOrder], "500000.00")).Installments[0].OpenItemId;
        Assert.Equal((CommandOutcome.Succeeded, (string?)null),
            await DecideAsync(run, Accountant, await ProposalAsync(run, advance, item), "d263-k-offset", "1", approve: true));
        Assert.Equal("300000.00", await OutstandingAsync(run, item));
    }

    [SqlServerFact]
    public async Task FNS_D263_what_a_marked_refund_has_beyond_its_advance_waits_when_another_advance_is_open()
    {
        // 300,000.00 pays the 200,000.00 advance back; the other 100,000.00 may belong to the second advance (80,000.00).
        await using var run = await Run.StartAsync();
        var advance = await PlainAdvanceAsync(run, "200000.00");
        await PlainAdvanceAsync(run, "80000.00");
        var receipt = await run.RecordMarkedAsync("300000.00", ManualReceiptPurposeV1.SupplierAdvanceRefund, advance, "d263-x");
        Assert.Equal((CommandOutcome.Succeeded, "80000.00"), (receipt.Outcome, await ReviewToldAsync(run, receipt.Id)));
        var sale = (await run.AdmitAsync(FinanceInvoiceProducerV1.Sales, "300000.00")).Installments[0].OpenItemId;
        Assert.Equal((CommandOutcome.ValidationFailed, ManualReceiptPurposeCodesV1.UnderReview),
            await AllocateAsync(run, "d263-x-over", receipt.Id, "2", sale, "1", "20000.01"));
        Assert.Equal((CommandOutcome.Succeeded, (string?)null),
            await AllocateAsync(run, "d263-x-free", receipt.Id, "2", sale, "1", "20000.00"));

        // Accounting learns that this money is the refund's excess bound to an invoice, not a customer advance leaving 340.
        var told = Assert.Single(await EventsAsync(run, FinanceAdvanceAllocationEventsV1.Applied));
        Assert.Equal((FinanceAdvanceAllocationEventsV1.AdvanceRefundExcess, FinanceAdvanceAllocationEventsV1.ReceiptSource, receipt.Id,
            "20000.00", sale), (told.Direction, told.Source.Kind, told.Source.Id, told.Money.Amount, told.OpenItemId));
        Assert.Equal(CommandOutcome.Succeeded, (await run.ReceiptWithRatesAsync((service, context) => service.ReleaseAsync(context,
            new CommandMetadata("d263-x-back"), new(told.AllocationId, "1", "2", "SENTETIK geri"), CancellationToken.None))).Outcome);
        var back = Assert.Single(await EventsAsync(run, FinanceAdvanceAllocationEventsV1.Released));
        Assert.Equal((FinanceAdvanceAllocationEventsV1.AdvanceRefundExcess, "20000.00", (Guid?)told.AllocationId),
            (back.Direction, back.Money.Amount, back.ReleasesAllocationId));
    }

    [SqlServerFact]
    public async Task FNS_D263_the_receipt_purpose_migrations_Down_passes_with_unmarked_receipts_and_refuses_while_a_purpose_exists()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddReceiptPurposeAndAdvanceRefund().DownOperations[0]).Sql;
        var receipt = await run.RecordReceiptAsync("10.00");
        Assert.Equal(-1, await run.ScalarAsync<int>(guard + "; SELECT -1"));

        // The store itself refuses a refund without its advance and an advance another company (or nobody) paid.
        foreach (var values in new[] { "Purpose = 2", "RefundsAdvanceId = NEWID()", "Purpose = 3", "Purpose = 1",
                     "Purpose = 2, PurposeChosenBy = N'SENTETIK', RefundsAdvanceId = NEWID()" })
            Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
                $"UPDATE finance.ReceiptDrafts SET {values} WHERE Id = @r; SELECT 1", ("@r", receipt)))).Number);

        await run.ScalarAsync<int>("UPDATE finance.ReceiptDrafts SET Purpose = 1, PurposeChosenBy = N'SENTETIK' WHERE Id = @r; SELECT 1", ("@r", receipt));
        Assert.Equal(52700, (await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "; SELECT -1"))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT Purpose FROM finance.ReceiptDrafts WHERE Id = @r", ("@r", receipt)));
    }

    /// <summary>SENTETIK: a recorded supplier payment without an invoice or an order link — an advance.</summary>
    private static async Task<Guid> PlainAdvanceAsync(Run run, string amount)
    {
        var advance = await run.RecordPaymentAsync(amount);
        await run.ScalarAsync<int>("UPDATE finance.ManualBankPayments SET Purpose = 1, AdvanceAmountText = @a WHERE Id = @p; SELECT 1",
            ("@a", amount), ("@p", advance));
        return advance;
    }

    private static async Task<(CommandOutcome Outcome, string? Code)> AllocateAsync(Run run, string key, Guid receipt,
        string receiptVersion, Guid item, string itemVersion, string amount)
    {
        var result = await run.ReceiptWithRatesAsync((service, context) => service.CreateAsync(context, new CommandMetadata(key),
            new CreateFinanceAllocationRequest(Guid.NewGuid(), receipt, receiptVersion, item, itemVersion, amount, "SENTETIK dagitim"),
            CancellationToken.None));
        return (result.Outcome, result.Issues.Count == 0 ? null : result.Issues[0].Code);
    }

    /// <summary>The review amount the receipt's money event told Accounting; null when it told none.</summary>
    private static async Task<string?> ReviewToldAsync(Run run, Guid receipt)
    {
        var body = await run.ScalarAsync<string>("SELECT TOP 1 PayloadJson FROM finance.OutboxMessages WHERE EventType = 'finance.party-receipt.recorded.v1' "
            + "AND PayloadJson LIKE '%' + @r + '%'", ("@r", receipt.ToString("D")));
        return JsonDocument.Parse(body).RootElement.TryGetProperty("reviewAmount", out var amount) ? amount.GetString() : null;
    }

    private sealed partial class Run
    {
        private static readonly Guid MarkedBank = Guid.Parse("7a5b0f6e-2d11-4c3e-9f7a-0263aaaa0001");
        private static readonly Guid MarkedProfile = Guid.Parse("7a5b0f6e-2d11-4c3e-9f7a-0263aaaa0002");

        /// <summary>A receipt prepared and recorded through the real receipt service.</summary>
        public async Task<(CommandOutcome Outcome, Guid Id)> RecordMarkedAsync(string amount, ManualReceiptPurposeV1? purpose,
            Guid? advance, string key, string? confirmed = null)
        {
            var draft = await MarkedDraftAsync(amount, purpose, advance, key, confirmed);
            return (await RecordDraftAsync(draft, key), draft);
        }

        public async Task<Guid> MarkedDraftAsync(string amount, ManualReceiptPurposeV1? purpose, Guid? advance, string key,
            string? confirmed = null)
        {
            var saved = await ReceiptsAsync((service, context) => service.DraftSaveAsync(context, new CommandMetadata(key + "-draft"),
                Marked(amount, purpose, advance, confirmed), CancellationToken.None));
            Assert.Equal(CommandOutcome.Succeeded, saved.Outcome);
            return saved.Resource!.Source.Id;
        }

        public async Task<(CommandOutcome Outcome, string Code)> RefusedDraftAsync(string amount, Guid advance, string key)
        {
            var refused = await ReceiptsAsync((service, context) => service.DraftSaveAsync(context, new CommandMetadata(key),
                Marked(amount, ManualReceiptPurposeV1.SupplierAdvanceRefund, advance), CancellationToken.None));
            return (refused.Outcome, Assert.Single(refused.Issues).Code);
        }

        public async Task<CommandOutcome> RecordDraftAsync(Guid draft, string key) => (await RecordResultAsync(draft, key)).Outcome;

        public Task<CommandResult> RecordResultAsync(Guid draft, string key, IFinanceBankTransactionEvidenceV1? evidence = null) =>
            ReceiptsAsync((service, context) => service.RecordAsync(context, new CommandMetadata(key + "-record"),
                new RecordRequest(draft, "1"), CancellationToken.None), evidence);

        private static DraftSaveRequest Marked(string amount, ManualReceiptPurposeV1? purpose, Guid? advance,
            string? confirmed = null) =>
            new(null, null, new ReceiptPreparation(Party, Account, MarkedBank, new MoneyText(amount, Lira),
                new ProfileReference(MarkedProfile.ToString("D"), "1"), new DateOnly(2026, 12, 22), new DateOnly(2026, 12, 22),
                "SENTETIK-REF", null, Purpose: purpose, RefundsAdvanceId: advance, ConfirmedOpenAdvance: confirmed));

        private async Task<CommandResult> ReceiptsAsync(Func<ReceiptDraftService, FinanceContext, Task<CommandResult>> call,
            IFinanceBankTransactionEvidenceV1? evidence = null)
        {
            var (companyContext, collector) = Scope(CompanyA);
            await using var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            if (await dbContext.BankAccounts.FindAsync(MarkedBank) is null)
            {
                dbContext.BankAccounts.Add(new BankAccountRow
                {
                    Id = MarkedBank, CompanyId = CompanyA, CurrencyId = Lira, DisplayName = "SENTETIK banka", BankName = "SENTETIK",
                    AccountType = "Vadesiz", Iban = "TR330006100519786457841326", MoneyMovementEligible = true, Status = 2, Version = 2,
                    ProposedBy = "SENTETIK-bank-maker", ProposedAtUtc = DateTimeOffset.UtcNow, ApprovedBy = "SENTETIK-bank-checker",
                    ApprovedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow,
                });
                await dbContext.SaveChangesAsync();
            }
            var service = new ReceiptDraftService(dbContext, companyContext, new FixedCurrentUser(Actor, CompanyA),
                new OffsetPermissions(), new MarkedBankReader(), new CapParties(), new CapSettings(MarkedProfile), collector,
                new FinanceReceiptDraftBinding(FinanceMoneyOperations.ManualBankReceiptV1),
                new FinanceAuditEnvelope(ReceiptDraftService.SaveDraftCommand, ["SENTETIK-FINANCE"], "Web"), TimeProvider.System,
                new FinanceAuditEnvelope(ReceiptDraftService.RecordCommand, ["SENTETIK-FINANCE"], "Web"), new OffsetOpenPeriod(),
                documentNumbers: new SyntheticFinanceRecordNumbers(), bankEvidence: evidence ?? new SyntheticFinanceBankEvidence());
            return await call(service, new FinanceContext(CompanyA, Actor, $"d263-{Guid.NewGuid():N}", null));
        }

        private sealed class MarkedBankReader : IFinanceBankAccountReader
        {
            public Task<ReadResult<BankAccountPage>> ListAuthorizedAsync(FinanceContext context, CancellationToken cancellationToken) =>
                throw new NotSupportedException();

            public Task<ReadResult<BankAccountView>> GetAuthorizedAsync(FinanceContext context, Guid accountId,
                CancellationToken cancellationToken) => Task.FromResult(new ReadResult<BankAccountView>(ReadOutcome.Found,
                new BankAccountView(MarkedBank, CompanyA, Lira, "SENTETIK banka", true, true, "1")));
        }
    }
}
