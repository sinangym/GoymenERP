using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D263 over real SQL (SENTETIK data only): a receipt that may be a supplier advance paid back is counted as the
/// account's unallocated payment, yet nobody has decided it is the customer's — the customer is not paid from it.
/// </summary>
public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    private static readonly Guid HeirParty = Guid.Parse("7c4a2a83-9e5d-4fa0-b132-4d5e6f70b263");
    private static readonly Guid HeirAccount = Guid.Parse("7c4a2a83-9e5d-4fa0-b132-4d5e6f70c263");

    [SqlServerFact]
    public async Task FNS_D263_an_undecided_receipt_beside_an_open_advance_is_no_money_to_pay_back_to_the_customer()
    {
        // The account is customer and supplier: 200,000.00 advance given, 200,000.00 received, nobody said what it is.
        await using var run = await Run.StartAsync();
        await PlainAdvanceAsync(run, "200000.00");
        var receipt = await run.RecordReceiptAsync("200000.00");
        Assert.Equal((200000.00m, 200000.00m), await run.HeldAsync(Party, Account));

        // The customer's own chosen 50,000.00 is not held with it, and money above the advance is free.
        Assert.Equal(CommandOutcome.Succeeded, (await run.RecordMarkedAsync("50000.00", ManualReceiptPurposeV1.CustomerReceipt, null,
            "d263-i-own", "200000.00")).Outcome);
        Assert.Equal((250000.00m, 200000.00m), await run.HeldAsync(Party, Account));
        var above = await run.RecordReceiptAsync("30000.00");
        Assert.Equal((280000.00m, 200000.00m), await run.HeldAsync(Party, Account));

        // Decided, it falls by itself; a reversed receipt holds nothing either.
        await run.ScalarAsync<int>("UPDATE finance.ReceiptDrafts SET Purpose = 1, PurposeChosenBy = N'SENTETIK' WHERE Id = @r; SELECT 1",
            ("@r", receipt));
        Assert.Equal((280000.00m, 30000.00m), await run.HeldAsync(Party, Account));
        await run.ApproveReceiptReversalAsync(above);
        Assert.Equal((250000.00m, 0m), await run.HeldAsync(Party, Account));

        // An amount that cannot be read is not zero.
        await run.ScalarAsync<int>("UPDATE finance.ReceiptDrafts SET Purpose = NULL, PurposeChosenBy = NULL WHERE Id = @r; "
            + "UPDATE finance.ManualBankPayments SET AmountText = N'SENTETIK' WHERE Purpose = 1; SELECT 1", ("@r", receipt));
        Assert.Null((await run.HeldAsync(Party, Account)).Undecided);
    }

    [SqlServerFact]
    public async Task FNS_D263_a_marked_refund_or_a_transfer_holds_only_the_undecided_part_of_the_account_that_has_the_money()
    {
        await using var run = await Run.StartAsync();
        var advance = await PlainAdvanceAsync(run, "200000.00");
        // 80,000.00 is the advance paid back: neither the customer's money nor undecided. 120,000.00 of the advance is open.
        Assert.Equal(CommandOutcome.Succeeded, (await run.RecordMarkedAsync("80000.00", ManualReceiptPurposeV1.SupplierAdvanceRefund,
            advance, "d263-i-m")).Outcome);
        Assert.Equal((0m, 0m), await run.HeldAsync(Party, Account));
        var receipt = await run.RecordReceiptAsync("150000.00");
        Assert.Equal((150000.00m, 120000.00m), await run.HeldAsync(Party, Account));

        // 100,000.00 of it is transferred to a successor account: the transfer decides nothing.
        await run.TransferReceiptAsync(receipt, "100000.00");
        Assert.Equal((50000.00m, 50000.00m), await run.HeldAsync(Party, Account));
        Assert.Equal((100000.00m, 100000.00m), await run.HeldAsync(HeirParty, HeirAccount));
    }

    [SqlServerFact]
    public async Task FNS_D263_an_undecided_receipt_reversed_and_entered_again_with_its_purpose_moves_the_bank_by_nothing_on_its_own_day()
    {
        // The first-use way out: the undecided 200,000.00 is reversed on its own day and entered again as the advance's refund.
        await using var run = await Run.StartAsync();
        var advance = await PlainAdvanceAsync(run, "200000.00");
        var wrong = await run.RecordMarkedAsync("200000.00", null, null, "d263-w");
        Assert.Equal((CommandOutcome.Succeeded, 200000.00m, 200000.00m), (wrong.Outcome, await run.BankNetAsync(),
            (await run.HeldAsync(Party, Account)).Undecided!.Value));

        await run.ReverseReceiptAsync(wrong.Id, "2", new DateOnly(2026, 12, 22), "d263-w");
        Assert.Equal((0m, 0m), (await run.BankNetAsync(), (await run.HeldAsync(Party, Account)).Undecided!.Value));
        var right = await run.RecordMarkedAsync("200000.00", ManualReceiptPurposeV1.SupplierAdvanceRefund, advance, "d263-w-again");
        Assert.Equal((CommandOutcome.Succeeded, 200000.00m), (right.Outcome, await run.BankNetAsync()));
        Assert.Equal((0m, 0m), await run.HeldAsync(Party, Account));

        // One real day of money: the receipt, its counter and the new receipt all stand on 22 December, whenever they were entered.
        Assert.Equal("3|2026-12-22|2026-12-22", await run.ScalarAsync<string>(
            "SELECT CONCAT(COUNT(*), '|', CONVERT(char(10), MIN(OccurredOn), 23), '|', CONVERT(char(10), MAX(OccurredOn), 23)) FROM finance.MoneyEvents"));
    }

    [SqlServerFact]
    public async Task FNS_D130_a_reversed_receipts_verified_bank_transaction_is_not_free_for_the_receipt_entered_again()
    {
        // FNS-D130 keeps the identity for good. With a real bank proof the same transaction therefore cannot be entered again after
        // a reversal: reported with FNS-D263, since "reverse and enter again" is the only way to change an undecided receipt.
        await using var run = await Run.StartAsync();
        var evidence = new OneBankTransaction();
        var first = await run.MarkedDraftAsync("200000.00", null, null, "d130-first");
        Assert.Equal(CommandOutcome.Succeeded, (await run.RecordResultAsync(first, "d130-first", evidence)).Outcome);
        await run.ReverseReceiptAsync(first, "2", new DateOnly(2026, 12, 22), "d130");
        var again = await run.MarkedDraftAsync("200000.00", ManualReceiptPurposeV1.CustomerReceipt, null, "d130-again");
        var refused = await run.RecordResultAsync(again, "d130-again", evidence);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceBankTransactionClaimV1.DuplicateCode),
            (refused.Outcome, Assert.Single(refused.Issues).Code));
        Assert.Equal(0m, await run.BankNetAsync());
    }

    /// <summary>SENTETIK: the one bank transaction both receipts describe.</summary>
    private sealed class OneBankTransaction : IFinanceBankTransactionEvidenceV1
    {
        private static readonly Guid Evidence = Guid.Parse("7a5b0f6e-2d11-4c3e-9f7a-0130aaaa0001");

        public Task<FinanceVerifiedBankTransactionV1?> ReadVerifiedAsync(FinanceContext context, FinanceBankTransactionRequestV1 request,
            CancellationToken token) => Task.FromResult<FinanceVerifiedBankTransactionV1?>(new(request, "SENTETIK-BANK-TX-1", Evidence, "1",
                ConfirmedBy: "SENTETIK-bank-confirmer"));
    }

    private sealed partial class Run
    {
        /// <summary>What the receipts and their counters moved in the bank book.</summary>
        public Task<decimal> BankNetAsync() => ScalarAsync<decimal>("SELECT ISNULL(SUM(CASE WHEN Kind = 2 THEN -1 ELSE 1 END "
            + "* CAST(AmountText AS decimal(19,2))), 0) FROM finance.MoneyEvents WHERE Kind IN (1, 2)");

        /// <summary>The real reversal: one person proposes, another approves.</summary>
        public async Task ReverseReceiptAsync(Guid receipt, string version, DateOnly on, string key)
        {
            async Task<ReversalProposalCommandResult> AsAsync(string actor,
                Func<ReversalProposalService, FinanceContext, Task<ReversalProposalCommandResult>> call)
            {
                var (companyContext, collector) = Scope(CompanyA);
                await using var db = new FinanceDbContext(Options(companyContext, collector), companyContext);
                var user = new FixedCurrentUser(actor, CompanyA);
                var service = new ReversalProposalService(db, companyContext, user, new OffsetPermissions(), new OffsetOpenPeriod(),
                    new FinanceAllocationReversalGate(db, companyContext, user), collector, new FinanceReversalEnvelopes(
                        new FinanceAuditEnvelope(ReversalProposalService.ProposeCommand, ["SENTETIK-FINANCE"], "Web"),
                        new FinanceAuditEnvelope(ReversalProposalService.ApproveCommand, ["SENTETIK-FINANCE"], "Web")),
                    TimeProvider.System, new InternalLedgerTreasuryBalanceGuard(db, companyContext));
                return await call(service, new FinanceContext(CompanyA, actor, $"d263-r-{Guid.NewGuid():N}", null));
            }

            var proposed = await AsAsync("SENTETIK-reverse-maker", (service, context) => service.ProposeAsync(context,
                new CommandMetadata(key + "-propose"), new ProposeReversalRequest(receipt, version, on, "SENTETIK nitelik yanlış"),
                CancellationToken.None));
            Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome);
            var approved = await AsAsync("SENTETIK-reverse-checker", (service, context) => service.ApproveAsync(context,
                new CommandMetadata(key + "-approve"), new ApproveReversalRequest(proposed.Resource!.Id, proposed.Resource.Version),
                CancellationToken.None));
            Assert.Equal((CommandOutcome.Succeeded, 0), (approved.Outcome, approved.Issues.Count));
        }

        /// <summary>What Finance counts as the account's unallocated payments, and how much of it waits for a decision.</summary>
        public async Task<(decimal? Counted, decimal? Undecided)> HeldAsync(Guid party, Guid account)
        {
            await using var db = Context(CompanyA, null);
            var companyContext = new CompanyContext();
            companyContext.Set(CompanyA);
            var counted = await new FinanceSalesPartyRiskReadPortV1(db, companyContext)
                .BalanceDeductionsAsync(CompanyA, party, account, CancellationToken.None);
            var undecided = await FinanceUndecidedReceipts.AmountAsync(db, CompanyA, account, Lira, CancellationToken.None);
            return (counted.Amounts.Sum(x => x.Amount),
                undecided is not { } waiting ? null : decimal.Parse(waiting.Text, System.Globalization.CultureInfo.InvariantCulture));
        }

        /// <summary>SENTETIK: a recorded balance transfer of part of a receipt to the successor account.</summary>
        public async Task TransferReceiptAsync(Guid receipt, string amount) => Assert.Equal(2, await ScalarAsync<int>(
            "INSERT INTO finance.PartyBalanceTransfers (Id, CompanyId, PredecessorPartyId, PredecessorAccountId, "
            + "SuccessorPartyId, SuccessorAccountId, OwnerProofJson, EvidenceJson, CurrenciesJson, AssignmentSnapshotJson, "
            + "SnapshotVersion, OccurredOn, Reason, RecordedBy, RecordedAtUtc) VALUES (@transfer, @company, @party, "
            + "@account, @heirParty, @heirAccount, N'{}', N'{}', N'[]', N'[]', REPLICATE('a', 64), '2026-12-24', "
            + "N'SENTETIK devir', N'SENTETIK-transfer', SYSDATETIMEOFFSET()); "
            + "INSERT INTO finance.PartyBalanceAssignments (CompanyId, Kind, SourceId, CurrentAccountId, OriginalPartyId, "
            + "OriginalAccountId, CurrentPartyId, CurrencyId, AvailableAmountText, LastTransferId, Version) VALUES "
            + "(@company, @kind, @receipt, @heirAccount, @party, @account, @heirParty, @currency, @amount, @transfer, 1); SELECT 2",
            ("@transfer", Guid.NewGuid()), ("@company", CompanyA), ("@party", Party), ("@account", Account),
            ("@heirParty", HeirParty), ("@heirAccount", HeirAccount), ("@receipt", receipt), ("@currency", Lira),
            ("@amount", amount), ("@kind", FinanceBalanceAssignmentKinds.Receipt)));
    }
}
