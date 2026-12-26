using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Pasif cari çekirdeği, v8 inceleme (SENTETIK data only): the passive gate's own reads name the company explicitly, so the
/// same party account in another company never lends or takes balance — its open items, its recorded payments and its
/// waiting payments count only in that company, on real SQL.
/// </summary>
public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{

    [SqlServerFact]
    public async Task Passive_gate_reads_only_its_own_company_for_the_same_party_account_in_two_companies()
    {
        await using var run = await Run.StartAsync();
        // Company B: the same party account owes 1,000.00 and was paid 900.00 (recorded, unallocated) and 50.00 (approved).
        await run.GateOpenItemAsync(CompanyB, FinanceOpenItemDirectionCodes.Receivable, "1000.00");
        await run.GateOpenItemAsync(CompanyB, FinanceOpenItemDirectionCodes.Payable, "1000.00");
        await run.GatePaymentAsync(CompanyB, "900.00", ManualBankPaymentStatuses.Recorded);
        await run.GatePaymentAsync(CompanyB, "50.00", ManualBankPaymentStatuses.Approved);

        // Company A sees none of it: nothing owed either way.
        Assert.Equal(FinancePassivePartyGate.NoOpenBalanceCode, await run.GateAsync(CompanyA, "0.01",
            FinancePassivePartyGate.Direction.Incoming));
        Assert.Equal(FinancePassivePartyGate.NoOpenBalanceCode, await run.GateAsync(CompanyA, "0.01",
            FinancePassivePartyGate.Direction.Outgoing));

        // Company A's own 500.00 each way: B's payments are not subtracted from A's payable.
        await run.GateOpenItemAsync(CompanyA, FinanceOpenItemDirectionCodes.Receivable, "500.00");
        await run.GateOpenItemAsync(CompanyA, FinanceOpenItemDirectionCodes.Payable, "500.00");
        Assert.Null(await run.GateAsync(CompanyA, "500.00", FinancePassivePartyGate.Direction.Incoming));
        Assert.Null(await run.GateAsync(CompanyA, "500.00", FinancePassivePartyGate.Direction.Outgoing));
        Assert.Equal(FinancePassivePartyGate.ExceedsCode, await run.GateAsync(CompanyA, "500.01",
            FinancePassivePartyGate.Direction.Outgoing));

        // And B still measures its own: 1,000.00 − 900.00 − 50.00 = 50.00 out; 1,000.00 in.
        Assert.Null(await run.GateAsync(CompanyB, "50.00", FinancePassivePartyGate.Direction.Outgoing));
        Assert.Equal(FinancePassivePartyGate.ExceedsCode, await run.GateAsync(CompanyB, "50.01",
            FinancePassivePartyGate.Direction.Outgoing));
        Assert.Null(await run.GateAsync(CompanyB, "1000.00", FinancePassivePartyGate.Direction.Incoming));
    }

    private sealed partial class Run
    {
        /// <summary>
        /// The passive gate's answer (its code, or null when it fits) in <paramref name="company"/>; a refund is measured with a
        /// SENTETIK cash-use owner holding 0.00.
        /// </summary>
        public async Task<string?> GateAsync(Guid company, string amount, FinancePassivePartyGate.Direction direction)
        {
            await using var db = Context(company, null);
            var refusal = await FinancePassivePartyGate.RefusalAsync(db, company, Party, Account, Lira, amount, direction,
                "money.amount", null, CancellationToken.None, NothingHeld(company));
            return refusal?.Issue.Code;
        }

        public async Task GateOpenItemAsync(Guid company, int direction, string amount)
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
                Direction = direction, PartyId = Party, CompanyAccountId = Account, CurrencyId = Lira, OriginalAmountText = amount,
                OutstandingAmountText = amount, Status = FinanceOpenItemStatuses.Open, Version = 1,
                EconomicDate = new DateOnly(2026, 9, 1), LedgerOn = new DateOnly(2026, 9, 30),
                OpeningCutoffOn = new DateOnly(2026, 9, 30), CreatedBy = "SENTETIK", UpdatedBy = "SENTETIK",
                CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        public async Task GatePaymentAsync(Guid company, string amount, int status)
        {
            await using var db = Context(company, null);
            var now = DateTimeOffset.UtcNow;
            var today = DateOnly.FromDateTime(now.UtcDateTime);
            var id = Guid.NewGuid();
            var treasury = Guid.NewGuid();
            var recorded = status == ManualBankPaymentStatuses.Recorded;
            db.ManualBankPayments.Add(new ManualBankPaymentRow
            {
                Id = id, CompanyId = company, Version = 3, PartyId = Party, CompanyAccountId = Account, TreasuryAccountId = treasury,
                CurrencyId = Lira, AmountText = amount, ProfileId = Guid.NewGuid().ToString("D"), ProfileVersion = "1",
                OccurredOn = today, ValueOn = today, Status = status, PreparedBy = "SENTETIK-preparer", PreparedAtUtc = now,
                ApprovedBy = "SENTETIK-approver", ApprovedAtUtc = now, RecordedBy = recorded ? "SENTETIK-recorder" : null,
                RecordedAtUtc = recorded ? now : null, BankResultConfirmed = recorded,
                Purpose = (int)ManualBankPaymentPurpose.SupplierPayment,
            });
            if (recorded)
                db.OutgoingMoneyEvents.Add(new OutgoingMoneyEventRow
                {
                    Id = Guid.NewGuid(), CompanyId = company, PaymentId = id, PartyId = Party, CompanyAccountId = Account,
                    TreasuryAccountId = treasury, CurrencyId = Lira, AmountText = amount, ProfileId = Guid.NewGuid().ToString("D"),
                    ProfileVersion = "1", OccurredOn = today, ValueOn = today, RecordedAtUtc = now, RecordedBy = "SENTETIK-recorder",
                    CorrelationId = "SENTETIK-gate-payment",
                });
            await db.SaveChangesAsync();
        }
    }
}
