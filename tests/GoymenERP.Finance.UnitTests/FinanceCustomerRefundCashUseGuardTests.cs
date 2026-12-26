using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// S10 / S41 over SYNTHETIC rows: cash a shipment used is not refunded (409, typed code), a finalized
/// customer return frees what its goods used, and a return credit's advance counts once — in the collected money, never also
/// as a returned amount; withheld while a cash receipt awaiting its second person sits on the invoice (FNS-D241).
/// </summary>
public sealed class FinanceCustomerRefundCashUseGuardTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Party = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid Account = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly Guid Try = Guid.Parse("88888888-8888-4888-8888-888888888888");
    private static readonly DateOnly AsOf = new(2026, 12, 23);
    private static readonly int? Refund = (int)ManualBankPaymentPurpose.CustomerAdvanceRefund;

    [Fact]
    public async Task Ten_thousand_collected_six_thousand_used_refuses_five_thousand_and_lets_four_thousand_through()
    {
        await using var run = new Run();
        await run.SeedAsync(payments: [Payment("10000.00")]);
        var port = new Port("6000");

        var five = await run.RefusalAsync(port, "5000.00");
        var four = await run.RefusalAsync(port, "4000.00");
        var measure = await run.MeasureAsync(port);

        Assert.Equal((CommandOutcome.VersionConflict, FinanceCustomerRefundCashUseGuard.ExceedsCode, "money.amount"),
            (five!.Value.Outcome, five.Value.Issue.Code, five.Value.Issue.Field));
        Assert.Null(four);
        Assert.Equal(("10000", "6000", "0", "6000", "4000"), Texts(measure));
    }

    [Fact]
    public async Task A_finalized_return_of_two_thousand_frees_two_thousand_of_the_invoice_use()
    {
        var invoice = Guid.NewGuid();
        var item = Item(invoice, original: "6000", outstanding: "4000");
        var credit = Credit(invoice, applied: "2000", advance: "0");
        await using var run = new Run();
        // 10 000 collected, 4 000 already refunded (recorded), 6 000 used by the shipment of the 6 000 invoice.
        await run.SeedAsync(payments: [Payment("10000.00")], items: [item], credits: [credit],
            creditItems: [CreditItem(credit.Id, item.Id, "2000")], outgoing: [Outgoing("4000.00")]);
        var port = new Port("6000", (invoice, "6000"));

        var measure = await run.MeasureAsync(port);

        Assert.Equal(("6000", "6000", "2000", "4000", "2000"), Texts(measure));
        Assert.Null(await run.RefusalAsync(port, "2000.00"));
        Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, (await run.RefusalAsync(port, "2000.01"))!.Value.Issue.Code);
    }

    [Fact]
    public async Task A_return_credit_advance_counts_once_in_the_collected_money_and_never_as_a_returned_amount()
    {
        var invoice = Guid.NewGuid();
        var receipt = Guid.NewGuid();
        // The 6 000 invoice was paid by allocating 6 000 of the 10 000: its use is closed by the allocation. The 3 000 return then
        // found nothing open: all of it is an advance.
        var item = Item(invoice, original: "6000", outstanding: "0");
        var credit = Credit(invoice, applied: "0", advance: "3000");
        await using var run = new Run();
        await run.SeedAsync(payments: [Payment("10000.00", receipt)], items: [item], credits: [credit],
            states: [State(receipt, "10000.00", "4000.00")], allocations: [Allocation(receipt, item.Id, "6000")]);
        var port = new Port("6000", (invoice, "6000"));

        var measure = await run.MeasureAsync(port);
        var cover = await run.CoverAsync([new(invoice, "6000")]);

        // Collected = 4 000 unallocated + 3 000 advance; the use is closed once (by the allocation), the return adds nothing to it.
        Assert.Equal(("7000", "6000", "6000", "0", "7000"), Texts(measure));
        Assert.Equal(("6000", "0"), (cover.CashUseInvoices[0].AllocatedAmountText, cover.CashUseInvoices[0].ReturnedAmountText));
        Assert.Null(await run.RefusalAsync(port, "7000.00"));
        Assert.NotNull(await run.RefusalAsync(port, "7000.01"));
    }

    [Fact]
    public async Task A_return_advance_is_withheld_while_a_cash_receipt_awaiting_approval_paid_its_invoice()
    {
        var invoice = Guid.NewGuid();
        var pending = Guid.NewGuid();
        var item = Item(invoice, original: "6000", outstanding: "0");
        var credit = Credit(invoice, applied: "0", advance: "3000");
        await using var run = new Run();
        await run.SeedAsync(payments: [Payment("6000.00", pending)], drafts: [Draft(pending, "6000.00", ReceiptApprovalStatuses.Pending)],
            items: [item], credits: [credit], states: [State(pending, "6000.00", "0")], allocations: [Allocation(pending, item.Id, "6000")]);

        var cover = await run.CoverAsync([]);

        Assert.Equal("0", cover.CollectedAvailableText);
    }

    /// <summary>FNS-D270: every customer refund is capped, shipment use or not; a supplier payment never is.</summary>
    [Fact]
    public async Task A_refund_exactly_at_the_limit_passes_and_one_kurus_more_is_refused_with_or_without_a_shipment_use()
    {
        await using var run = new Run();
        await run.SeedAsync(payments: [Payment("100.00")]);

        Assert.Null(await run.RefusalAsync(new Port("0"), "100.00"));
        var over = await run.RefusalAsync(new Port("0"), "100.01");
        Assert.Equal((CommandOutcome.VersionConflict, FinanceCustomerRefundCashUseGuard.ExceedsCode), (over!.Value.Outcome, over.Value.Issue.Code));
        Assert.Null(await run.RefusalAsync(new Port("6000"), "5000.00", (int)ManualBankPaymentPurpose.SupplierPayment));
        Assert.Null(await run.RefusalAsync(null, "5000.00", (int)ManualBankPaymentPurpose.SupplierPayment));
    }

    /// <summary>FNS-D270: a cash receipt awaiting its second person (or rejected) gives no refund right.</summary>
    [Fact]
    public async Task A_pending_or_rejected_cash_receipt_gives_no_refund_right()
    {
        var pending = Guid.NewGuid();
        var rejected = Guid.NewGuid();
        await using var run = new Run();
        await run.SeedAsync(payments: [Payment("5000.00", pending), Payment("3000.00", rejected)],
            drafts: [Draft(pending, "5000.00", ReceiptApprovalStatuses.Pending), Draft(rejected, "3000.00", ReceiptApprovalStatuses.Rejected)]);

        Assert.Equal("0", FinancePartyCashCoverReadV1.Canonical((await run.MeasureAsync(new Port("0"))).Refundable!.Value));
        Assert.NotNull(await run.RefusalAsync(new Port("0"), "0.01"));
    }

    /// <summary>proje (23 Aralık): fail-closed. The refund is refused 503; the measure itself never throws, it says Unknown.</summary>
    [Fact]
    public async Task An_uncomposed_failing_or_mismatched_cash_use_port_refuses_the_refund_503_and_the_measure_keeps_finance_figures()
    {
        await using var run = new Run();
        await run.SeedAsync(payments: [Payment("10000.00")]);

        foreach (var port in new IFinanceCustomerCashUsePortV1?[] { null, new Port(null), new Port("6000") { OtherAccount = true },
                     new Port("6000") { Throws = true } })
        {
            var refused = await run.RefusalAsync(port, "1.00");
            Assert.Equal((CommandOutcome.Unavailable, FinanceCustomerRefundCashUseGuard.UnavailableCode),
                (refused!.Value.Outcome, refused.Value.Issue.Code));
            var measure = await run.MeasureAsync(port);
            Assert.Equal(FinanceCustomerRefundCashUseGuard.MeasureStatus.CashUseUnknown, measure.Status);
            Assert.All(new[] { measure.Held, measure.Closed, measure.ActiveUses, measure.Refundable }, Assert.Null);
            Assert.Equal(("10000", "0"), (FinancePartyCashCoverReadV1.Canonical(measure.CollectedAvailable!.Value),
                FinancePartyCashCoverReadV1.Canonical(measure.ReservedRefunds!.Value)));
        }
    }

    /// <summary>Finance's own read failing (an unreadable stored amount) answers FinanceUnknown with every figure null; the refund: 503.</summary>
    [Fact]
    public async Task An_unreadable_finance_row_answers_finance_unknown_with_every_figure_null_and_refuses_the_refund_503()
    {
        var broken = ManualPayment(ManualBankPaymentStatuses.Approved, "1500.00");
        broken.AmountText = "SENTETIK-okunamaz";
        await using var run = new Run();
        await run.SeedAsync(payments: [Payment("10000.00")], manual: [broken]);
        var port = new Port("6000");

        var measure = await run.MeasureAsync(port);
        Assert.Equal(FinanceCustomerRefundCashUseGuard.MeasureStatus.FinanceUnknown, measure.Status);
        Assert.All(new[] { measure.CollectedAvailable, measure.Held, measure.Closed, measure.ActiveUses, measure.ReservedRefunds,
            measure.Refundable }, Assert.Null);
        Assert.Equal((CommandOutcome.Unavailable, FinanceCustomerRefundCashUseGuard.UnavailableCode),
            ((await run.RefusalAsync(port, "1.00"))!.Value.Outcome, (await run.RefusalAsync(port, "1.00"))!.Value.Issue.Code));
    }

    /// <summary>
    /// The one formula (FNS-D270): refundable = collected (unallocated + return advance − recorded refunds) − reserved refund
    /// requests (Draft and Approved; a Draft is approvable as it is) − used by shipments. The payment being checked is not
    /// counted against itself (a resubmitted request is never reserved twice); a refund whose reversal is approved gives its
    /// amount back.
    /// </summary>
    [Fact]
    public async Task Draft_and_approved_refund_requests_are_reserved_once_and_an_approved_reversal_frees_its_refund()
    {
        var approved = ManualPayment(ManualBankPaymentStatuses.Approved, "1500.00");
        var draft = ManualPayment(ManualBankPaymentStatuses.Draft, "900.00");
        var reversed = Outgoing("1000.00");
        await using var run = new Run();
        await run.SeedAsync(payments: [Payment("10000.00")], manual: [approved, draft], outgoing: [reversed]);
        var port = new Port("6000");

        // 10 000 − 1 000 recorded − (1 500 + 900) reserved − 6 000 used = 600.
        Assert.Equal(("9000", "6000", "0", "6000", "600"), Texts(await run.MeasureAsync(port)));
        Assert.Equal("2400", FinancePartyCashCoverReadV1.Canonical((await run.MeasureAsync(port)).ReservedRefunds!.Value));
        // The draft resubmitted (checked again): its own 900 is not reserved twice → 1 500 refundable for it.
        Assert.Equal("1500", FinancePartyCashCoverReadV1.Canonical((await run.MeasureAsync(port, draft.Id)).Refundable!.Value));
        Assert.Equal("2100", FinancePartyCashCoverReadV1.Canonical((await run.MeasureAsync(port, approved.Id)).Refundable!.Value));
        Assert.NotNull(await run.RefusalAsync(port, "600.01"));
        Assert.Null(await run.RefusalAsync(port, "600.00"));

        // The 1 000 refund's reversal is approved: the money is the customer's again.
        await run.SeedAsync(reversals: [Reversal(reversed)]);
        Assert.Equal(("10000", "6000", "0", "6000", "1600"), Texts(await run.MeasureAsync(port)));
        Assert.Null(await run.RefusalAsync(port, "1600.00"));
    }

    private static (string, string, string, string, string) Texts(FinanceCustomerRefundCashUseGuard.Measure measure)
    {
        Assert.Equal(FinanceCustomerRefundCashUseGuard.MeasureStatus.Known, measure.Status);
        return (FinancePartyCashCoverReadV1.Canonical(measure.CollectedAvailable!.Value),
            FinancePartyCashCoverReadV1.Canonical(measure.Held!.Value), FinancePartyCashCoverReadV1.Canonical(measure.Closed!.Value),
            FinancePartyCashCoverReadV1.Canonical(measure.ActiveUses!.Value), FinancePartyCashCoverReadV1.Canonical(measure.Refundable!.Value));
    }

    private sealed class Port(string? held, params (Guid Invoice, string Used)[] invoices) : IFinanceCustomerCashUsePortV1
    {
        public bool OtherAccount { get; init; }

        public bool Throws { get; init; }

        public string LockResource(Guid companyId, Guid companyAccountId) => $"SENTETIK:{companyId:N}:{companyAccountId:N}";

        public Task<FinanceCustomerCashUseV1?> ReadAsync(Guid companyId, Guid partyId, Guid companyAccountId, Guid currencyId,
            CancellationToken cancellationToken) => Throws ? throw new InvalidOperationException("SENTETIK") : Task.FromResult(held is null ? null : new FinanceCustomerCashUseV1(companyId,
                partyId, OtherAccount ? Guid.NewGuid() : companyAccountId, currencyId, held,
                [.. invoices.Select(invoice => new FinanceCashUseInvoiceV1(invoice.Invoice, invoice.Used))]));
    }

    private static readonly DateTimeOffset At = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static MoneyEventRow Payment(string amount, Guid? source = null) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, SourceId = source ?? Guid.NewGuid(), Kind = MoneyEventKinds.ManualBankReceiptRecorded,
        PartyId = Party, CompanyAccountId = Account, TreasuryAccountId = Guid.NewGuid(), CurrencyId = Try, AmountText = amount,
        ProfileId = "SENTETIK-profile", ProfileVersion = "1", OccurredOn = new DateOnly(2026, 12, 1), RecordedAtUtc = At,
        RecordedBy = "SENTETIK-seed", CorrelationId = "SENTETIK-correlation",
    };

    private static OutgoingMoneyEventRow Outgoing(string amount) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, PaymentId = Guid.NewGuid(), PartyId = Party, CompanyAccountId = Account,
        TreasuryAccountId = Guid.NewGuid(), CurrencyId = Try, AmountText = amount, ProfileId = "SENTETIK-profile", ProfileVersion = "1",
        OccurredOn = new DateOnly(2026, 12, 2), RecordedAtUtc = At, RecordedBy = "SENTETIK-seed", CorrelationId = "SENTETIK-correlation",
        Purpose = (int)ManualBankPaymentPurpose.CustomerAdvanceRefund,
    };

    private static ManualBankPaymentRow ManualPayment(int status, string amount) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, Version = 2, PartyId = Party, CompanyAccountId = Account, TreasuryAccountId = Guid.NewGuid(),
        CurrencyId = Try, AmountText = amount, ProfileId = "SENTETIK-profile", ProfileVersion = "1", OccurredOn = new DateOnly(2026, 12, 2),
        Status = status, PreparedBy = "SENTETIK-maker", PreparedAtUtc = At, ApprovedBy = status == 0 ? null : "SENTETIK-checker",
        ApprovedAtUtc = status == 0 ? null : At, Purpose = (int)ManualBankPaymentPurpose.CustomerAdvanceRefund,
    };

    private static OutgoingMoneyEventReversalRow Reversal(OutgoingMoneyEventRow original) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, PaymentId = original.PaymentId, OriginalEventId = original.Id, ProposalId = Guid.NewGuid(),
        PartyId = Party, CompanyAccountId = Account, TreasuryAccountId = original.TreasuryAccountId, CurrencyId = Try,
        AmountText = original.AmountText, ProfileId = "SENTETIK-profile", ProfileVersion = "1", OccurredOn = new DateOnly(2026, 12, 3),
        RecordedAtUtc = At, RecordedBy = "SENTETIK-checker", CorrelationId = "SENTETIK-reversal",
    };

    private static ReceiptDraftRow Draft(Guid id, string amount, int? approval) => new()
    {
        Id = id, CompanyId = Company, Version = 2, PartyId = Party, CompanyAccountId = Account, TreasuryAccountId = Guid.NewGuid(),
        CurrencyId = Try, AmountText = amount, ProfileId = "SENTETIK-profile", ProfileVersion = "1", OccurredOn = new DateOnly(2026, 12, 1),
        CreatedAtUtc = At, CreatedBy = "SENTETIK-seed", UpdatedAtUtc = At, UpdatedBy = "SENTETIK-seed", Stage = ReceiptStages.Recorded,
        RecordedAtUtc = At, RecordedBy = "SENTETIK-seed", TreasuryKind = TreasuryKinds.Cash, ApprovalStatus = approval,
    };

    private static FinanceOpenItemRow Item(Guid invoice, string original, string outstanding) => new()
    {
        Direction = FinanceOpenItemDirectionCodes.Receivable, Id = Guid.NewGuid(), CompanyId = Company,
        SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, SourceId = invoice, SourceLineId = Guid.NewGuid(),
        SourceVersion = "invoice:v1", SourceBatchId = Guid.NewGuid(), SourceBatchVersion = "batch:v1", SourceBatchChecksum = new string('a', 64),
        PartyId = Party, CompanyAccountId = Account, CurrencyId = Try, OriginalAmountText = original, OutstandingAmountText = outstanding,
        DueOn = AsOf.AddDays(30), Status = outstanding == "0" ? FinanceOpenItemStatuses.Closed : FinanceOpenItemStatuses.Open, Version = 1,
        CreatedBy = "SENTETIK-seed", CreatedAtUtc = At, UpdatedBy = "SENTETIK-seed", UpdatedAtUtc = At,
    };

    private static FinanceCustomerReturnCreditRow Credit(Guid invoice, string applied, string advance) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, SourceKind = "official.customer-return-invoice.v1", DocumentId = Guid.NewGuid(),
        DocumentVersion = "1", OriginalInvoiceId = invoice, OriginalInvoiceVersion = "1", PartyId = Party, CompanyAccountId = Account,
        CurrencyId = Try, AmountText = (decimal.Parse(applied, System.Globalization.CultureInfo.InvariantCulture)
            + decimal.Parse(advance, System.Globalization.CultureInfo.InvariantCulture)).ToString(System.Globalization.CultureInfo.InvariantCulture),
        AppliedAmountText = applied, AdvanceAmountText = advance, BusinessDate = AsOf, IdempotencyKeyHash = new string('b', 64),
        PayloadHash = new string('c', 64), ActorId = "SENTETIK-seed", ResultJson = "{}", CorrelationId = "SENTETIK-correlation",
        AcceptedAtUtc = At,
    };

    private static FinanceCustomerReturnCreditItemRow CreditItem(Guid credit, Guid item, string reduced) => new()
    {
        CompanyId = Company, CreditId = credit, OpenItemId = item, ReducedAmountText = reduced,
    };

    private static FinanceSourceAllocationStateRow State(Guid source, string original, string unallocated) => new()
    {
        CompanyId = Company, SourceId = source, CurrencyId = Try, OriginalAmountText = original, UnallocatedAmountText = unallocated,
        Version = 1, UpdatedBy = "SENTETIK-seed", UpdatedAtUtc = At,
    };

    private static FinanceAllocationRow Allocation(Guid source, Guid item, string amount) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, SourceId = source, OpenItemId = item, CurrencyId = Try, AmountText = amount,
        Reason = "SENTETIK eşleme", Status = FinanceAllocationStatuses.Active, Version = 1, CreatedBy = "SENTETIK-seed", CreatedAtUtc = At,
    };

    private sealed class Run : IAsyncDisposable
    {
        private readonly string database = $"refund-cash-use-{Guid.NewGuid():N}";
        private readonly List<FinanceDbContext> contexts = [];
        private readonly CompanyContext company = Resolved();

        private static CompanyContext Resolved()
        {
            var context = new CompanyContext();
            context.Set(Company);
            return context;
        }

        public async Task SeedAsync(MoneyEventRow[]? payments = null, FinanceOpenItemRow[]? items = null,
            FinanceCustomerReturnCreditRow[]? credits = null, FinanceCustomerReturnCreditItemRow[]? creditItems = null,
            OutgoingMoneyEventRow[]? outgoing = null, ReceiptDraftRow[]? drafts = null, FinanceSourceAllocationStateRow[]? states = null,
            FinanceAllocationRow[]? allocations = null, ManualBankPaymentRow[]? manual = null,
            OutgoingMoneyEventReversalRow[]? reversals = null)
        {
            await using var db = Context();
            db.MoneyEvents.AddRange(payments ?? []);
            db.OpenItems.AddRange(items ?? []);
            db.CustomerReturnCredits.AddRange(credits ?? []);
            db.CustomerReturnCreditItems.AddRange(creditItems ?? []);
            db.OutgoingMoneyEvents.AddRange(outgoing ?? []);
            db.ReceiptDrafts.AddRange(drafts ?? []);
            db.SourceAllocationStates.AddRange(states ?? []);
            db.Allocations.AddRange(allocations ?? []);
            db.ManualBankPayments.AddRange(manual ?? []);
            db.OutgoingMoneyEventReversals.AddRange(reversals ?? []);
            await db.SaveChangesAsync();
        }

        public Task<(CommandOutcome Outcome, ValidationIssue Issue)?> RefusalAsync(IFinanceCustomerCashUsePortV1? port, string amount,
            int? purpose = null) => FinanceCustomerRefundCashUseGuard.RefusalAsync(Tracked(), company, port, Company, Party, Account,
                Try, purpose ?? Refund, amount, AsOf, CancellationToken.None);

        public Task<FinanceCustomerRefundCashUseGuard.Measure> MeasureAsync(IFinanceCustomerCashUsePortV1? port, Guid? paymentId = null) =>
            FinanceCustomerRefundCashUseGuard.MeasureAsync(Tracked(), company, port, Company, Party, Account, Try, AsOf,
                CancellationToken.None, paymentId);

        public async Task<FinancePartyCashCoverV1> CoverAsync(IReadOnlyList<FinanceCashUseInvoiceV1> uses) =>
            (await new FinancePartyCashCoverReadV1(Tracked(), company).ReadAsync(
                new FinancePartyCashCoverRequestV1(Company, Party, Account, Try, AsOf, uses), CancellationToken.None))!;

        private FinanceDbContext Tracked()
        {
            var db = Context();
            contexts.Add(db);
            return db;
        }

        private FinanceDbContext Context() => new(
            new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(database).Options, company);

        public async ValueTask DisposeAsync()
        {
            foreach (var context in contexts)
            {
                await context.DisposeAsync();
            }
        }
    }
}
