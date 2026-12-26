using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// kural (real SQL, SENTETIK data only), through the one refundable-money measure (FinanceCustomerRefundCashUseGuard.MeasureAsync,
/// whose collected figure is the cash cover's): the passive customer's refundable money subtracts only the UNLINKED part of a
/// recorded refund — its allocation state's unallocated amount, the risk port's reading — because the linked part is
/// already out of the remaining amount of the item it was allocated to (here an opening customer advance, Mikro 340). Receipt
/// 10,000.00; a 1,000.00 refund recorded: wholly unlinked, partly linked (500.00) or wholly linked. Each case refunds exactly
/// what is left and refuses one kuruş more, so a recorded refund is never paid back a second time (the former P1) and its
/// linked part is never subtracted twice.
/// </summary>
public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Passive_refundable_advance_subtracts_a_wholly_unlinked_recorded_refund_once()
    {
        // 10,000.00 + opening advance 500.00 − refund 1,000.00 unlinked = 9,500.00.
        await using var run = await Run.StartAsync();
        await run.GateReceiptAsync(CompanyA, "10000.00");
        await run.OpeningCustomerAdvanceAsync("500.00");
        await run.RecordRefundAsync("1000.00");
        await AssertRefundableAsync(run, "9500.00", "9500.01");
        // S10 / FNS-D245: with no cash-use owner composed the measure is not Known: the same 9,500.00 waits (Unavailable,
        // its own code) and so does one kuruş more — nothing is measured as zero.
        Assert.Equal((CommandOutcome.Unavailable, FinancePassivePartyGate.RefundShippedPrepaymentUnavailableCode),
            await run.UnwiredRefundGateAsync("9500.00"));
        Assert.Equal((CommandOutcome.Unavailable, FinancePassivePartyGate.RefundShippedPrepaymentUnavailableCode),
            await run.UnwiredRefundGateAsync("9500.01"));
    }

    [SqlServerFact]
    public async Task Passive_refundable_advance_subtracts_only_the_unlinked_half_of_a_partly_linked_recorded_refund()
    {
        // 10,000.00 + opening advance (500.00 − 500.00 linked = 0.00) − refund's unlinked 500.00 = 9,500.00.
        await using var run = await Run.StartAsync();
        await run.GateReceiptAsync(CompanyA, "10000.00");
        var advance = await run.OpeningCustomerAdvanceAsync("500.00");
        var refund = await run.RecordRefundAsync("1000.00");
        Assert.Equal(CommandOutcome.Succeeded,
            (await run.CreateAsync("refund-partly-linked", Allocate(refund, advance, "500.00"))).Outcome);
        Assert.Equal("500.00", await run.ScalarAsync<string>(
            "SELECT UnallocatedAmountText FROM finance.PaymentAllocationStates WHERE PaymentId = @id", ("@id", refund)));
        await AssertRefundableAsync(run, "9500.00", "9500.01");
    }

    [SqlServerFact]
    public async Task Passive_refundable_advance_subtracts_nothing_more_for_a_wholly_linked_recorded_refund()
    {
        // 10,000.00 + opening advance (1,000.00 − 1,000.00 linked = 0.00) − refund's unlinked 0.00 = 10,000.00.
        await using var run = await Run.StartAsync();
        await run.GateReceiptAsync(CompanyA, "10000.00");
        var advance = await run.OpeningCustomerAdvanceAsync("1000.00");
        var refund = await run.RecordRefundAsync("1000.00");
        Assert.Equal(CommandOutcome.Succeeded,
            (await run.CreateAsync("refund-wholly-linked", Allocate(refund, advance, "1000.00"))).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems WHERE Id = @id AND OutstandingAmountText = '0.00'", ("@id", advance)));
        await AssertRefundableAsync(run, "10000.00", "10000.01");
    }

    private static async Task AssertRefundableAsync(Run run, string refundable, string overByOneKurus)
    {
        Assert.Null(await run.RefundGateAsync(refundable));
        Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, await run.RefundGateAsync(overByOneKurus));
    }

    private sealed partial class Run
    {
        /// <summary>The passive gate on a customer advance refund, with a SENTETIK cash-use owner holding 0.00.</summary>
        public async Task<string?> RefundGateAsync(string amount)
        {
            await using var db = Context(CompanyA, null);
            var refusal = await FinancePassivePartyGate.RefusalAsync(db, CompanyA, Party, Account, Lira, amount,
                FinancePassivePartyGate.Direction.OutgoingRefund, "money.amount", null, CancellationToken.None,
                NothingHeld(CompanyA));
            return refusal?.Issue.Code;
        }

        /// <summary>The passive gate on a customer advance refund with no cash-use owner composed.</summary>
        public async Task<(CommandOutcome Outcome, string Code)?> UnwiredRefundGateAsync(string amount)
        {
            await using var db = Context(CompanyA, null);
            var refusal = await FinancePassivePartyGate.RefusalAsync(db, CompanyA, Party, Account, Lira, amount,
                FinancePassivePartyGate.Direction.OutgoingRefund, "money.amount", null, CancellationToken.None,
                new FinancePassivePartyGate.RefundMeasure(Company(CompanyA), null, Today));
            return refusal is { } found ? (found.Outcome, found.Issue.Code) : null;
        }

        /// <summary>SENTETIK: an opening customer advance (Mikro 340 at 31.12), an open payable item of the test account.</summary>
        public async Task<Guid> OpeningCustomerAdvanceAsync(string amount)
        {
            await using var db = Context(CompanyA, null);
            var batch = Guid.NewGuid();
            var checksum = new string('f', 64);
            const string kind = FinanceOpenItemSourceKinds.OpeningCustomerAdvance;
            db.OpenItemSourceBatches.Add(new FinanceOpenItemSourceBatchRow
            {
                Id = batch, CompanyId = CompanyA, SourceKind = kind, SourceVersion = "1", SourceChecksum = checksum,
                IdempotencyKeyHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), PayloadHash = new string('c', 64),
                ActorId = "SENTETIK-advance", ResultJson = "{}", CorrelationId = "SENTETIK-advance", AdmittedAtUtc = DateTimeOffset.UtcNow,
            });
            var id = Guid.NewGuid();
            db.OpenItems.Add(new FinanceOpenItemRow
            {
                Id = id, CompanyId = CompanyA, SourceKind = kind, SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(),
                SourceVersion = "1", SourceBatchId = batch, SourceBatchVersion = "1", SourceBatchChecksum = checksum,
                Direction = FinanceOpenItemDirectionCodes.Payable, PartyId = Party, CompanyAccountId = Account, CurrencyId = Lira,
                OriginalAmountText = amount, OutstandingAmountText = amount, Status = FinanceOpenItemStatuses.Open, Version = 1,
                EconomicDate = new DateOnly(2026, 9, 1), CreatedBy = "SENTETIK", UpdatedBy = "SENTETIK",
                CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
            return id;
        }

        /// <summary>SENTETIK: a recorded customer advance refund (version 3) and its one outgoing money event.</summary>
        public Task<Guid> RecordRefundAsync(string amount) =>
            RecordPaymentAsync(amount, purpose: (int)ManualBankPaymentPurpose.CustomerAdvanceRefund);

        private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

        /// <summary>The refund measure's inputs with a SENTETIK cash-use owner whose shipments hold nothing.</summary>
        private static FinancePassivePartyGate.RefundMeasure NothingHeld(Guid company) =>
            new FinancePassivePartyGate.RefundMeasure(Company(company), new NothingHeldCashUse(), Today);

        private static CompanyContext Company(Guid company)
        {
            var context = new CompanyContext();
            context.Set(company);
            return context;
        }

        /// <summary>SENTETIK cash-use owner (S10): no shipment of any account holds cash.</summary>
        private sealed class NothingHeldCashUse : IFinanceCustomerCashUsePortV1
        {
            public string LockResource(Guid companyId, Guid companyAccountId) => $"SENTETIK-cash-use:{companyId:N}:{companyAccountId:N}";

            public Task<FinanceCustomerCashUseV1?> ReadAsync(Guid companyId, Guid partyId, Guid companyAccountId, Guid currencyId,
                CancellationToken cancellationToken) =>
                Task.FromResult<FinanceCustomerCashUseV1?>(new(companyId, partyId, companyAccountId, currencyId, "0", []));
        }
    }
}
