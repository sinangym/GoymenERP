using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static GoymenERP.Modules.Finance.Infrastructure.FinanceCustomerRefundCashUseGuard;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// S10 + FNS-D270 golden table of THE one refundable measure. <see cref="FinanceCustomerRefundCashUseGuard.Compute"/>
/// is the pure arithmetic <see cref="FinanceCustomerRefundCashUseGuard.MeasureAsync"/> calls; inputs → every Measure field;
/// "-" = null (unknown). Copy verbatim. The composed facts read SYNTHETIC Finance rows through MeasureAsync with the agreed
/// CollectedAvailable: unallocated approved receipts + the return credit advance + the REMAINING open amount of opening 340
/// advances − the UNLINKED part of recorded refunds + (FNS-D276, kural, replacing SAT-D527 (2)'s interim "ciro
/// sayılmaz") the unallocated part of VERIFIED endorsement settlements only.
/// The refund-linkage rows use an opening 340 advance as the linkable credit (a return credit's advance is not an open item, so
/// a refund cannot be linked to it; its full amount is then unlinked and deducted once). Reserved = Draft and Approved refund
/// requests (FNS-D270; a draft is approvable as it is), except the measured payment.
/// </summary>
public sealed class FinanceCustomerRefundableAdvanceGoldenTests
{
    // collected | reserved | held | invoices (used/allocated/returned/known[/offset]; ';' between) || status | closed | active | refundable
    [Theory]
    // S10 offset fix: 100 000 paid, 60 000 shipped and invoiced. (a) closed by the same receipt → 40 000; (b) closed by a party
    // offset → 100 000 (the cash was never used); 20 000 of it by offset → 60 000; the offset reversed → back to 40 000.
    [InlineData("40000", "0", "60000", "60000/60000/0/true", "Known", "60000", "0", "40000")]
    [InlineData("100000", "0", "60000", "60000/0/0/true/60000", "Known", "60000", "0", "100000")]
    [InlineData("100000", "0", "60000", "60000/0/0/true/20000", "Known", "20000", "40000", "60000")]
    [InlineData("100000", "0", "60000", "60000/0/0/true/0", "Known", "0", "60000", "40000")]
    // Allocation + offset never close more than the use (never both).
    [InlineData("100000", "0", "60000", "60000/50000/0/true/30000", "Known", "60000", "0", "100000")]
    // The proje example: collected 13 000 = 10 000 + 2 000 return advance + 1 500 opening 340 − 500 unlinked refund
    // part; reserved 1 600 = 700 approved + 900 draft; held 6 000; one invoice used 6 000, allocated 1 000.
    [InlineData("13000", "1600", "6000", "6000/1000/0/true", "Known", "1000", "5000", "6400")]
    // Decision (a): 10 000 received, 6 000 used, nothing closed → 4 000.
    [InlineData("10000", "0", "6000", "", "Known", "0", "6000", "4000")]
    // Decision (b): after a 4 000 refund and a 2 000 return on the 6 000 invoice → 2 000.
    [InlineData("6000", "0", "6000", "6000/0/2000/true", "Known", "2000", "4000", "2000")]
    // Allocation + return never close more than the invoice's use; an unknown invoice closes nothing.
    [InlineData("8000", "0", "7000", "6000/5000/3000/true;1000/1000/0/false", "Known", "6000", "1000", "7000")]
    // Floor at zero: more held and reserved than collected.
    [InlineData("1000", "700", "6000", "", "Known", "0", "6000", "0")]
    // No shipment use: still capped (FNS-D270, every customer): 1 000 refundable, 1 000.01 would be refused.
    [InlineData("1000", "0", "0", "", "Known", "0", "0", "1000")]
    // CashUseUnknown: the shipment side unreadable; Finance's own figures kept, the rest null. Refund: 503 at every step.
    [InlineData("13000", "1600", "-", "-", "CashUseUnknown", "-", "-", "-")]
    // FinanceUnknown: Finance's own read failed; everything null. Refund: 503 at every step.
    [InlineData("-", "1600", "6000", "", "FinanceUnknown", "-", "-", "-")]
    [InlineData("13000", "-", "6000", "", "FinanceUnknown", "-", "-", "-")]
    // FNS-D276 golden: 100 000 settled and verified, 30 000 offset to an invoice → 70 000 collected; a 50 000 refund approved →
    // 20 000 left (the shipment may use it); the shipment then holding 20 000 leaves 0.
    [InlineData("70000", "50000", "0", "", "Known", "0", "0", "20000")]
    [InlineData("70000", "50000", "20000", "", "Known", "0", "20000", "0")]
    // FNS-D276: the settlement revoked → the endorsement is no collected money (0); the approved refund is held off by the cap.
    [InlineData("0", "50000", "0", "", "Known", "0", "0", "0")]
    public void The_refundable_measure_matches_the_golden_table(string collected, string reserved, string held, string invoices,
        string status, string closed, string active, string refundable)
    {
        var measure = Compute(Amount(collected), Amount(reserved), Amount(held), Invoices(invoices));

        Assert.Equal(Enum.Parse<MeasureStatus>(status), measure.Status);
        Assert.Equal(status == "FinanceUnknown" ? "-" : collected, Text(measure.CollectedAvailable));
        Assert.Equal(status == "FinanceUnknown" ? "-" : reserved, Text(measure.ReservedRefunds));
        Assert.Equal(status == "Known" ? held : "-", Text(measure.Held));
        Assert.Equal((closed, active, refundable), (Text(measure.Closed), Text(measure.ActiveUses), Text(measure.Refundable)));
    }

    /// <summary>
    /// A recorded 1 000 refund counts exactly once. Its part linked to the customer's credit (an opening 340 advance item)
    /// already lowered that item's REMAINING open amount, so only its unlinked part is deducted from the collected money.
    /// 10 000 received. (a) credit 500, 500 linked → 9 500; (b) credit 1 000, all linked → 10 000; (c) credit 500, nothing
    /// linked → 9 500; (d) credit 800, 300 linked → 9 800.
    /// </summary>
    [Theory]
    [InlineData("500", "500", "9500")]
    [InlineData("1000", "1000", "10000")]
    [InlineData("500", "0", "9500")]
    [InlineData("800", "300", "9800")]
    public async Task A_recorded_refund_is_deducted_exactly_once_never_twice_and_never_zero_times_linked_or_not(string credit,
        string linked, string expectedCollected)
    {
        var refund = Guid.NewGuid();
        var linkedAmount = decimal.Parse(linked, CultureInfo.InvariantCulture);
        var remaining = (decimal.Parse(credit, CultureInfo.InvariantCulture) - linkedAmount).ToString(CultureInfo.InvariantCulture);
        var unlinked = (1000m - linkedAmount).ToString(CultureInfo.InvariantCulture);
        var measure = await MeasureFromRowsAsync(db =>
        {
            db.MoneyEvents.Add(Receipt(Guid.NewGuid(), "10000.00"));
            db.OpenItems.Add(Item(Guid.NewGuid(), FinanceOpenItemSourceKinds.OpeningCustomerAdvance, FinanceOpenItemDirectionCodes.Payable,
                credit, remaining));
            db.OutgoingMoneyEvents.Add(Refund(refund, "1000.00"));
            db.PaymentAllocationStates.Add(new FinancePaymentAllocationStateRow
            {
                CompanyId = Company, PaymentId = refund, CurrencyId = Try, OriginalAmountText = "1000.00", UnallocatedAmountText = unlinked,
                Version = 1, UpdatedBy = "SENTETIK", UpdatedAtUtc = At,
            });
        }, new HeldPort(null));

        Assert.Equal((MeasureStatus.Known, expectedCollected, expectedCollected),
            (measure.Status, Text(measure.CollectedAvailable), Text(measure.Refundable)));
    }

    /// <summary>
    /// FNS-D276: an endorsed cheque WITHOUT a verified settlement gives no refund right — endorsed, settled without a document
    /// (an earlier or opening settlement), or dishonoured afterwards alike: 10 000 received stays 10 000 refundable.
    /// </summary>
    [Theory]
    [InlineData(CustomerInstrumentStatus.Endorsed)]
    [InlineData(CustomerInstrumentStatus.EndorsementSettled)]
    [InlineData(CustomerInstrumentStatus.Bounced)]
    public async Task An_endorsed_cheque_gives_no_refund_right_settled_or_dishonoured(CustomerInstrumentStatus status)
    {
        var measure = await MeasureFromRowsAsync(db =>
        {
            db.MoneyEvents.Add(Receipt(Guid.NewGuid(), "10000.00"));
            var id = Guid.NewGuid();
            db.CustomerInstruments.Add(new CustomerInstrumentRow
            {
                CompanyId = Company, Id = id, Version = 1, Kind = 1, Status = (int)status, PartyId = Party, CompanyAccountId = Account,
                CurrencyId = Try, SerialNumber = id.ToString("N"), Drawer = "SENTETIK", BankName = "SENTETIK", DueOn = Day.AddMonths(1),
                ReceivedOn = Day, StatusChangedOn = Day, AmountText = "2000.00", ProfileId = "SENTETIK", ProfileVersion = "1",
                ReceivedBy = "SENTETIK", ReceivedAtUtc = At, UpdatedBy = "SENTETIK", UpdatedAtUtc = At,
            });
        }, new HeldPort(null));

        Assert.Equal((MeasureStatus.Known, "10000", "10000"), (measure.Status, Text(measure.CollectedAvailable), Text(measure.Refundable)));
    }

    /// <summary>
    /// FNS-D276 golden from SYNTHETIC Finance rows: a 100 000 cheque endorsed and settled WITH a verifying document, 30 000 of it
    /// offset to an invoice (allocation; its state 70 000 unallocated), a 50 000 refund approved → collected 70 000, refundable
    /// 20 000. The same settlement without the document counts nothing; revoked (Bounced) counts nothing either, and its
    /// offset is no longer a payment of the invoice for the cash cover.
    /// </summary>
    [Theory]
    [InlineData(true, CustomerInstrumentStatus.EndorsementSettled, "70000", "20000")]
    [InlineData(false, CustomerInstrumentStatus.EndorsementSettled, "0", "0")]
    [InlineData(true, CustomerInstrumentStatus.Bounced, "0", "0")]
    public async Task A_verified_settled_endorsement_counts_its_unused_part_once_and_shares_it_with_the_refund(bool verified,
        CustomerInstrumentStatus status, string expectedCollected, string expectedRefundable)
    {
        var instrument = Guid.NewGuid();
        var invoice = Item(Guid.NewGuid(), FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
            FinanceOpenItemDirectionCodes.Receivable, "30000", "0");
        invoice.Status = FinanceOpenItemStatuses.Closed;
        var measure = await MeasureFromRowsAsync(db =>
        {
            db.CustomerInstruments.Add(new CustomerInstrumentRow
            {
                CompanyId = Company, Id = instrument, Version = 3, Kind = 1, Status = (int)status, PartyId = Party, CompanyAccountId = Account,
                CurrencyId = Try, SerialNumber = "SENTETIK-CIRO-1", Drawer = "SENTETIK", BankName = "SENTETIK", DueOn = Day.AddDays(-10),
                ReceivedOn = Day.AddMonths(-2), StatusChangedOn = Day, AmountText = "100000.00", ProfileId = "SENTETIK",
                ProfileVersion = "1", ReceivedBy = "SENTETIK", ReceivedAtUtc = At, UpdatedBy = "SENTETIK", UpdatedAtUtc = At,
                EndorseePartyId = Guid.NewGuid(), EndorseeCompanyAccountId = Guid.NewGuid(),
            });
            db.CustomerInstrumentMovements.Add(new CustomerInstrumentMovementRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, InstrumentId = instrument, Version = 3,
                FromStatus = (int)CustomerInstrumentStatus.Endorsed, ToStatus = (int)CustomerInstrumentStatus.EndorsementSettled,
                OccurredOn = Day.AddDays(-5), RecordedBy = "SENTETIK", RecordedAtUtc = At, CorrelationId = "SENTETIK",
                EvidenceKind = verified ? 2 : null, EvidenceReference = verified ? "SENTETIK-EKSTRE-1" : null,
                EvidenceReferenceKey = verified ? "2:SENTETIK-EKSTRE-1" : null, EvidenceDocumentOn = verified ? Day.AddDays(-5) : null,
            });
            db.CustomerInstrumentAllocationStates.Add(new CustomerInstrumentAllocationStateRow
            {
                CompanyId = Company, InstrumentId = instrument, CurrencyId = Try, OriginalAmountText = "100000.00",
                UnallocatedAmountText = "70000.00", Version = 2, UpdatedBy = "SENTETIK", UpdatedAtUtc = At,
            });
            db.OpenItems.Add(invoice);
            db.CustomerInstrumentAllocations.Add(new CustomerInstrumentAllocationRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, InstrumentId = instrument, OpenItemId = invoice.Id, CurrencyId = Try,
                AmountText = "30000.00", Status = FinanceAllocationStatuses.Active, Version = 1, Reason = "SENTETIK mahsup",
                EconomicDate = Day.AddDays(-20), CreatedBy = "SENTETIK", CreatedAtUtc = At,
            });
            db.ManualBankPayments.Add(Manual(ManualBankPaymentStatuses.Approved, "50000.00"));
        }, new HeldPort(null));

        Assert.Equal((MeasureStatus.Known, expectedCollected, "50000", expectedRefundable),
            (measure.Status, Text(measure.CollectedAvailable), Text(measure.ReservedRefunds), Text(measure.Refundable)));
    }

    /// <summary>Refund cancel/reject slice: a cancelled or rejected request reserves nothing (6 400 stays 6 400 with them added).</summary>
    [Fact]
    public async Task Cancelled_and_rejected_refund_requests_reserve_nothing()
    {
        var measure = await MeasureFromRowsAsync(db =>
        {
            db.MoneyEvents.Add(Receipt(Guid.NewGuid(), "10000.00"));
            var cancelled = Manual(ManualBankPaymentStatuses.Cancelled, "900.00");
            cancelled.ClosedBy = cancelled.PreparedBy;
            cancelled.ClosedAtUtc = At;
            var rejected = Manual(ManualBankPaymentStatuses.Rejected, "700.00");
            rejected.ClosedBy = "SENTETIK-checker";
            rejected.ClosedAtUtc = At;
            rejected.ClosedReason = "SENTETIK";
            db.ManualBankPayments.AddRange(cancelled, rejected, Manual(ManualBankPaymentStatuses.Draft, "1000.00"));
        }, new HeldPort(null));

        Assert.Equal(("1000", "9000"), (Text(measure.ReservedRefunds), Text(measure.Refundable)));
    }

    /// <summary>
    /// S10 offset fix from SYNTHETIC rows: 100 000 paid, a 60 000 shipment and its invoice. An approved 20 000 party offset on
    /// the invoice item frees 20 000 (refundable 60 000); a further approved 40 000 offset frees the rest (100 000); its
    /// approved reversal holds 40 000 again (60 000).
    /// </summary>
    [Fact]
    public async Task An_approved_party_offset_on_the_invoice_frees_its_part_of_the_shipment_use_and_its_reversal_holds_it_again()
    {
        var invoice = Guid.NewGuid();
        var item = Item(invoice, FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, FinanceOpenItemDirectionCodes.Receivable,
            "60000", "40000");
        var partial = Offset(item.Id, "20000");
        var rest = Offset(item.Id, "40000");
        var reversal = new FinancePartyOffsetReversalRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, OffsetId = rest.Id, OccurredOn = Day, Reason = "SENTETIK",
            Status = FinancePartyOffsetStatuses.Approved, ProposedBy = "SENTETIK-a", ProposedAtUtc = At, DecidedBy = "SENTETIK-b",
            DecidedAtUtc = At, Version = 2,
        };
        var database = $"refundable-offset-{Guid.NewGuid():N}";
        Assert.Equal("60000", Text((await MeasureFromRowsAsync(db =>
        {
            db.MoneyEvents.Add(Receipt(Guid.NewGuid(), "100000.00"));
            db.OpenItems.Add(item);
            db.PartyOffsets.Add(partial);
        }, new HeldPort(invoice, "60000"), database)).Refundable));
        Assert.Equal("100000", Text((await MeasureFromRowsAsync(db => db.PartyOffsets.Add(rest), new HeldPort(invoice, "60000"),
            database)).Refundable));
        Assert.Equal("60000", Text((await MeasureFromRowsAsync(db => db.PartyOffsetReversals.Add(reversal),
            new HeldPort(invoice, "60000"), database)).Refundable));
    }

    /// <summary>
    /// S10 inceleme: a 1 000 invoice, 600 by an endorsed cheque's allocation and 400 by bank, then fully
    /// returned — the return advance counts only up to what the ACTIVE allocations really collected
    /// (<see cref="FinanceEndorsementCollectionEvidence.CountedAdvance"/>; columns: advance, pending receipts, collected by the
    /// active allocations, counted). A released (dishonoured) allocation is neither counted nor deducted.
    /// </summary>
    [Theory]
    // (1) dishonoured BEFORE the return, the 600 re-paid by bank, then a full return: 400 + 600 collected → 1 000.
    [InlineData("1", "1000", "0", "1000", "1000")]
    // (2) dishonoured, never re-paid: the return applied 600 to the re-opened item, the advance is 400; 400 collected → 400.
    [InlineData("2", "400", "0", "400", "400")]
    // (3) dishonoured, 200 re-paid: 400 applied, 600 advance; 400 + 200 collected → 600.
    [InlineData("3", "600", "0", "600", "600")]
    // (4) dishonoured AFTER the return: the 1 000 advance stays, only the 400 bank allocation is active → 400.
    [InlineData("4", "1000", "0", "400", "400")]
    // (5) the endorsement allocation released by command BEFORE the return and the 600 paid by bank → 1 000; still Endorsed
    // and active (not yet collected) → 400; settled by the endorsee → 1 000.
    [InlineData("5-released", "1000", "0", "1000", "1000")]
    [InlineData("5-endorsed", "1000", "0", "400", "400")]
    // FNS-D241 kept: a pending 400 receipt on the invoice withholds 400 and is not collected either.
    [InlineData("pending", "1000", "400", "600", "600")]
    [InlineData("zero", "0", "0", "0", "0")]
    public void A_return_advance_counts_only_up_to_what_the_active_allocations_collected(string row, string advance, string awaiting,
        string collected, string counted)
    {
        Assert.False(string.IsNullOrEmpty(row));
        Assert.Equal(counted, Text(FinanceEndorsementCollectionEvidence.CountedAdvance(Exact(advance), Exact(awaiting), Exact(collected))));
        // The credit (Vadeli) risk does not cap by collection: only the pending receipts are withheld.
        Assert.Equal(Text(Exact(advance).CompareTo(Exact(awaiting)) > 0 ? Exact(advance).Subtract(Exact(awaiting)) : Exact("0")),
            Text(FinanceEndorsementCollectionEvidence.CountedAdvance(Exact(advance), Exact(awaiting), null)));
    }

    /// <summary>The proje example read from SYNTHETIC Finance rows through MeasureAsync: Known, refundable 6 400.</summary>
    [Fact]
    public async Task The_coordinators_example_from_finance_rows_measures_13000_collected_1600_reserved_and_6400_refundable()
    {
        var invoice = Guid.NewGuid();
        var receipt = Guid.NewGuid();
        var refund = Guid.NewGuid();
        var item = Item(invoice, FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, FinanceOpenItemDirectionCodes.Receivable,
            "6000", "5000");
        var measure = await MeasureFromRowsAsync(db =>
        {
            db.MoneyEvents.Add(Receipt(receipt, "11000.00"));
            db.SourceAllocationStates.Add(new FinanceSourceAllocationStateRow
            {
                CompanyId = Company, SourceId = receipt, CurrencyId = Try, OriginalAmountText = "11000.00", UnallocatedAmountText = "10000.00",
                Version = 1, UpdatedBy = "SENTETIK", UpdatedAtUtc = At,
            });
            db.OpenItems.Add(item);
            db.Allocations.Add(new FinanceAllocationRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, SourceId = receipt, OpenItemId = item.Id, CurrencyId = Try, AmountText = "1000",
                Reason = "SENTETIK", Status = FinanceAllocationStatuses.Active, Version = 1, CreatedBy = "SENTETIK", CreatedAtUtc = At,
            });
            db.OpenItems.Add(Item(Guid.NewGuid(), FinanceOpenItemSourceKinds.OpeningCustomerAdvance, FinanceOpenItemDirectionCodes.Payable,
                "1500", "1500"));
            // The returned invoice was paid in full by its own 2 000 bank receipt (fully allocated: no unallocated money), so the
            // whole 2 000 advance is collected money.
            var returned = Guid.NewGuid();
            var returnedReceipt = Guid.NewGuid();
            var returnedItem = Item(returned, FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
                FinanceOpenItemDirectionCodes.Receivable, "2000", "0");
            db.OpenItems.Add(returnedItem);
            db.MoneyEvents.Add(Receipt(returnedReceipt, "2000.00"));
            db.SourceAllocationStates.Add(new FinanceSourceAllocationStateRow
            {
                CompanyId = Company, SourceId = returnedReceipt, CurrencyId = Try, OriginalAmountText = "2000.00",
                UnallocatedAmountText = "0.00", Version = 1, UpdatedBy = "SENTETIK", UpdatedAtUtc = At,
            });
            db.Allocations.Add(new FinanceAllocationRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, SourceId = returnedReceipt, OpenItemId = returnedItem.Id, CurrencyId = Try,
                AmountText = "2000", Reason = "SENTETIK", Status = FinanceAllocationStatuses.Active, Version = 1, CreatedBy = "SENTETIK",
                CreatedAtUtc = At,
            });
            db.CustomerReturnCredits.Add(new FinanceCustomerReturnCreditRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, SourceKind = "official.customer-return-invoice.v1", DocumentId = Guid.NewGuid(),
                DocumentVersion = "1", OriginalInvoiceId = returned, OriginalInvoiceVersion = "1", PartyId = Party,
                CompanyAccountId = Account, CurrencyId = Try, AmountText = "2000", AppliedAmountText = "0", AdvanceAmountText = "2000",
                BusinessDate = Day, IdempotencyKeyHash = new string('b', 64), PayloadHash = new string('c', 64), ActorId = "SENTETIK",
                ResultJson = "{}", CorrelationId = "SENTETIK", AcceptedAtUtc = At,
            });
            db.OutgoingMoneyEvents.Add(Refund(refund, "1000.00"));
            db.PaymentAllocationStates.Add(new FinancePaymentAllocationStateRow
            {
                CompanyId = Company, PaymentId = refund, CurrencyId = Try, OriginalAmountText = "1000.00", UnallocatedAmountText = "500.00",
                Version = 1, UpdatedBy = "SENTETIK", UpdatedAtUtc = At,
            });
            db.ManualBankPayments.AddRange(Manual(ManualBankPaymentStatuses.Approved, "700.00"), Manual(ManualBankPaymentStatuses.Draft, "900.00"));
        }, new HeldPort(invoice));

        Assert.Equal(MeasureStatus.Known, measure.Status);
        Assert.Equal(("13000", "1600", "6000", "1000", "5000", "6400"), (Text(measure.CollectedAvailable), Text(measure.ReservedRefunds),
            Text(measure.Held), Text(measure.Closed), Text(measure.ActiveUses), Text(measure.Refundable)));
    }

    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Party = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid Account = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly Guid Try = Guid.Parse("88888888-8888-4888-8888-888888888888");
    private static readonly DateOnly Day = new(2026, 12, 23);
    private static readonly DateTimeOffset At = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static async Task<Measure> MeasureFromRowsAsync(Action<FinanceDbContext> seed, IFinanceCustomerCashUsePortV1 port,
        string? database = null)
    {
        var company = new CompanyContext();
        company.Set(Company);
        database ??= $"refundable-golden-{Guid.NewGuid():N}";
        await using (var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(database).Options, company))
        {
            seed(db);
            await db.SaveChangesAsync();
        }

        await using var read = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(database).Options, company);
        return await MeasureAsync(read, company, port, Company, Party, Account, Try, Day, CancellationToken.None);
    }

    private static FinanceExactDecimalText? Amount(string text) =>
        text == "-" ? null : FinanceExactDecimalText.TryParseNonNegative(text, out var value) ? value : throw new ArgumentException(text);

    private static FinanceExactDecimalText Exact(string text) => Amount(text)!.Value;

    private static string Text(FinanceExactDecimalText? value) => value is { } some ? FinancePartyCashCoverReadV1.Canonical(some) : "-";

    private static List<InvoiceUse>? Invoices(string text) => text == "-" ? null : text.Length == 0 ? [] :
        [.. text.Split(';').Select(row => row.Split('/')).Select(part => new InvoiceUse(Amount(part[0])!.Value, Amount(part[1])!.Value,
            Amount(part[2])!.Value, bool.Parse(part[3]), part.Length > 4 ? Amount(part[4])!.Value : default))];

    private static MoneyEventRow Receipt(Guid source, string amount) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, SourceId = source, Kind = MoneyEventKinds.ManualBankReceiptRecorded, PartyId = Party,
        CompanyAccountId = Account, TreasuryAccountId = Guid.NewGuid(), CurrencyId = Try, AmountText = amount, ProfileId = "SENTETIK",
        ProfileVersion = "1", OccurredOn = Day, RecordedAtUtc = At, RecordedBy = "SENTETIK", CorrelationId = "SENTETIK",
    };

    private static OutgoingMoneyEventRow Refund(Guid payment, string amount) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, PaymentId = payment, PartyId = Party, CompanyAccountId = Account,
        TreasuryAccountId = Guid.NewGuid(), CurrencyId = Try, AmountText = amount, ProfileId = "SENTETIK", ProfileVersion = "1",
        OccurredOn = Day, RecordedAtUtc = At, RecordedBy = "SENTETIK", CorrelationId = "SENTETIK",
        Purpose = (int)ManualBankPaymentPurpose.CustomerAdvanceRefund,
    };

    private static FinanceOpenItemRow Item(Guid source, string kind, int direction, string original, string outstanding) => new()
    {
        Direction = direction, Id = Guid.NewGuid(), CompanyId = Company, SourceKind = kind, SourceId = source, SourceLineId = Guid.NewGuid(),
        SourceVersion = "1", SourceBatchId = Guid.NewGuid(), SourceBatchVersion = "1", SourceBatchChecksum = new string('a', 64),
        PartyId = Party, CompanyAccountId = Account, CurrencyId = Try, OriginalAmountText = original, OutstandingAmountText = outstanding,
        DueOn = Day.AddDays(30), Status = FinanceOpenItemStatuses.Open, Version = 1, CreatedBy = "SENTETIK", CreatedAtUtc = At,
        UpdatedBy = "SENTETIK", UpdatedAtUtc = At,
    };

    private static ManualBankPaymentRow Manual(int status, string amount) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, Version = 2, PartyId = Party, CompanyAccountId = Account, TreasuryAccountId = Guid.NewGuid(),
        CurrencyId = Try, AmountText = amount, ProfileId = "SENTETIK", ProfileVersion = "1", OccurredOn = Day, Status = status,
        PreparedBy = "SENTETIK-maker", PreparedAtUtc = At, Purpose = (int)ManualBankPaymentPurpose.CustomerAdvanceRefund,
    };

    private static FinancePartyOffsetRow Offset(Guid receivableItem, string amount) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, PartyId = Party, CompanyAccountId = Account, CurrencyId = Try,
        ReceivableOpenItemId = receivableItem, PayableOpenItemId = Guid.NewGuid(), AmountText = amount, OccurredOn = Day,
        Reason = "SENTETIK mahsup", Status = FinancePartyOffsetStatuses.Approved, ProposedBy = "SENTETIK-a", ProposedAtUtc = At,
        DecidedBy = "SENTETIK-b", DecidedAtUtc = At, Version = 2,
    };

    /// <summary>A SYNTHETIC shipment owner: <c>held</c> (6 000 by default) on the invoice, or nothing used (null invoice).</summary>
    private sealed class HeldPort(Guid? invoice, string held = "6000") : IFinanceCustomerCashUsePortV1
    {
        public string LockResource(Guid companyId, Guid companyAccountId) => "SENTETIK";

        public Task<FinanceCustomerCashUseV1?> ReadAsync(Guid companyId, Guid partyId, Guid companyAccountId, Guid currencyId,
            CancellationToken cancellationToken) => Task.FromResult<FinanceCustomerCashUseV1?>(invoice is { } id
                ? new(companyId, partyId, companyAccountId, currencyId, held, [new FinanceCashUseInvoiceV1(id, held)])
                : new(companyId, partyId, companyAccountId, currencyId, "0", []));
    }
}
