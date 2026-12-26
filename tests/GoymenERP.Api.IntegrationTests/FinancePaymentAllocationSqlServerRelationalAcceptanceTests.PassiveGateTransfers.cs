using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Pasif cari çekirdeği, inceleme/P3-2 (SENTETIK data only): the gate reads unallocated receipt credit the way the sales
/// risk port does — a balance transfer (KLN-D38) moves it to the account that holds it now. A 100.00 receipt of account A,
/// moved to passive account X, already covers X's 100.00 item (no second receipt), and no longer uses A's own item.
/// </summary>
public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    private static readonly Guid TransferSuccessorParty = Guid.Parse("7c5b3b94-af6e-40b1-a243-5e6f70819001");
    private static readonly Guid TransferSuccessorAccount = Guid.Parse("7c5b3b94-af6e-40b1-a243-5e6f70819002");

    [SqlServerFact]
    public async Task Passive_gate_counts_a_transferred_unallocated_receipt_on_the_account_that_holds_it_now()
    {
        await using var run = await Run.StartAsync();
        await run.GateOpenItemAsync(CompanyA, FinanceOpenItemDirectionCodes.Receivable, "100.00");
        await run.GateOpenItemAsync(CompanyA, FinanceOpenItemDirectionCodes.Receivable, "100.00",
            TransferSuccessorParty, TransferSuccessorAccount);
        var receipt = await run.GateReceiptAsync(CompanyA, "100.00");

        // Before the transfer: A's receipt uses A's item; X's item is free.
        Assert.Equal(FinancePassivePartyGate.NoOpenBalanceCode, await run.GateAsync(CompanyA, "0.01",
            FinancePassivePartyGate.Direction.Incoming));
        Assert.Null(await run.GateAsync(CompanyA, "100.00", FinancePassivePartyGate.Direction.Incoming,
            TransferSuccessorParty, TransferSuccessorAccount));

        // The whole unallocated 100.00 moves to X: X's item is covered (no second 100.00), A's item is free again.
        await run.GateTransferReceiptAsync(CompanyA, receipt, "100.00", TransferSuccessorParty, TransferSuccessorAccount);
        Assert.Equal(FinancePassivePartyGate.NoOpenBalanceCode, await run.GateAsync(CompanyA, "0.01",
            FinancePassivePartyGate.Direction.Incoming, TransferSuccessorParty, TransferSuccessorAccount));
        Assert.Null(await run.GateAsync(CompanyA, "100.00", FinancePassivePartyGate.Direction.Incoming));
        Assert.Equal(FinancePassivePartyGate.ExceedsCode, await run.GateAsync(CompanyA, "100.01",
            FinancePassivePartyGate.Direction.Incoming));
        // A customer advance refund follows the credit too: X may be refunded the 100.00, A nothing.
        Assert.Null(await run.GateAsync(CompanyA, "100.00", FinancePassivePartyGate.Direction.OutgoingRefund,
            TransferSuccessorParty, TransferSuccessorAccount));
        Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, await run.GateAsync(CompanyA, "0.01",
            FinancePassivePartyGate.Direction.OutgoingRefund));
    }

    private sealed partial class Run
    {
        public async Task<string?> GateAsync(Guid company, string amount, FinancePassivePartyGate.Direction direction,
            Guid party, Guid account)
        {
            await using var db = Context(company, null);
            // A refund is measured by the one measure with a SENTETIK cash-use owner holding 0.00 (none composed: 503).
            var refusal = await FinancePassivePartyGate.RefusalAsync(db, company, party, account, Lira, amount, direction,
                "money.amount", null, CancellationToken.None, NothingHeld(company));
            return refusal?.Issue.Code;
        }

        public async Task GateOpenItemAsync(Guid company, int direction, string amount, Guid party, Guid account)
        {
            await using var db = Context(company, null);
            var batch = Guid.NewGuid();
            var checksum = new string('e', 64);
            var kind = direction == FinanceOpenItemDirectionCodes.Receivable
                ? FinanceOpenItemSourceKinds.OpeningReceivableInvoice : FinanceOpenItemSourceKinds.OpeningPayableInvoice;
            db.OpenItemSourceBatches.Add(new FinanceOpenItemSourceBatchRow
            {
                Id = batch, CompanyId = company, SourceKind = kind, SourceVersion = "1", SourceChecksum = checksum,
                IdempotencyKeyHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), PayloadHash = new string('c', 64),
                ActorId = "SENTETIK-gate", ResultJson = "{}", CorrelationId = "SENTETIK-gate", AdmittedAtUtc = DateTimeOffset.UtcNow,
            });
            db.OpenItems.Add(new FinanceOpenItemRow
            {
                Id = Guid.NewGuid(), CompanyId = company, SourceKind = kind, SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(),
                SourceVersion = "1", SourceBatchId = batch, SourceBatchVersion = "1", SourceBatchChecksum = checksum,
                Direction = direction, PartyId = party, CompanyAccountId = account, CurrencyId = Lira, OriginalAmountText = amount,
                OutstandingAmountText = amount, Status = FinanceOpenItemStatuses.Open, Version = 1,
                EconomicDate = new DateOnly(2026, 9, 1), CreatedBy = "SENTETIK", UpdatedBy = "SENTETIK",
                CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        /// <summary>A recorded, wholly unallocated bank receipt of the test account (its one money event).</summary>
        public async Task<Guid> GateReceiptAsync(Guid company, string amount)
        {
            await using var db = Context(company, null);
            var now = DateTimeOffset.UtcNow;
            var source = Guid.NewGuid();
            var treasury = Guid.NewGuid();
            var today = DateOnly.FromDateTime(now.UtcDateTime);
            db.ReceiptDrafts.Add(new ReceiptDraftRow
            {
                Id = source, CompanyId = company, Version = 2, PartyId = Party, CompanyAccountId = Account,
                TreasuryAccountId = treasury, CurrencyId = Lira, AmountText = amount, ProfileId = Guid.NewGuid().ToString("D"),
                ProfileVersion = "1", OccurredOn = today, ValueOn = today, CreatedAtUtc = now, CreatedBy = "SENTETIK-gate",
                UpdatedAtUtc = now, UpdatedBy = "SENTETIK-gate", Stage = ReceiptStages.Recorded, RecordedAtUtc = now,
                RecordedBy = "SENTETIK-gate",
            });
            db.MoneyEvents.Add(new MoneyEventRow
            {
                Id = Guid.NewGuid(), CompanyId = company, SourceId = source, Kind = MoneyEventKinds.ManualBankReceiptRecorded,
                PartyId = Party, CompanyAccountId = Account, TreasuryAccountId = treasury, CurrencyId = Lira,
                AmountText = amount, ProfileId = Guid.NewGuid().ToString("D"), ProfileVersion = "1",
                OccurredOn = today, RecordedAtUtc = now, RecordedBy = "SENTETIK-recorder",
                CorrelationId = "SENTETIK-gate-receipt",
            });
            await db.SaveChangesAsync();
            return source;
        }

        /// <summary>A balance transfer (KLN-D38) assigning <paramref name="amount"/> of the receipt to the successor.</summary>
        public async Task GateTransferReceiptAsync(Guid company, Guid receipt, string amount, Guid successorParty,
            Guid successorAccount)
        {
            await using var db = Context(company, null);
            var transfer = Guid.NewGuid();
            db.PartyBalanceTransfers.Add(new FinancePartyBalanceTransferRow
            {
                Id = transfer, CompanyId = company, PredecessorPartyId = Party, PredecessorAccountId = Account,
                SuccessorPartyId = successorParty, SuccessorAccountId = successorAccount, OwnerProofJson = "{}",
                EvidenceJson = "{}", CurrenciesJson = "[]", AssignmentSnapshotJson = "[]", SnapshotVersion = new string('a', 64),
                OccurredOn = new DateOnly(2026, 9, 2), Reason = "SENTETIK devir", RecordedBy = "SENTETIK-transfer",
                RecordedAtUtc = DateTimeOffset.UtcNow,
            });
            db.PartyBalanceAssignments.Add(new FinancePartyBalanceAssignmentRow
            {
                CompanyId = company, Kind = FinanceBalanceAssignmentKinds.Receipt, SourceId = receipt, OriginalPartyId = Party,
                OriginalAccountId = Account, CurrentPartyId = successorParty, CurrentAccountId = successorAccount, CurrencyId = Lira,
                AvailableAmountText = amount, LastTransferId = transfer, Version = 1,
            });
            await db.SaveChangesAsync();
        }
    }
}
