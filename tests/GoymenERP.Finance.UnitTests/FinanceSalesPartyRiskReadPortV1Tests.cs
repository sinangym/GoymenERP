using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// MOD-01: Finance's answer to the Sales-declared risk-input port over SYNTHETIC open-item rows. Open receivables are the
/// outstanding amounts of the customer account's OPEN items, summed per currency exactly; closed items and other customers,
/// accounts or companies never enter. A row Finance cannot read makes the figure unavailable (never a partial sum). The credit
/// limit is the account's one approved API-85a record: an approved Set is available, none or an approved Remove is "NoSource",
/// never zero; a pending proposal never counts. Collateral is the API-85b master's weighted figure: none held is a recorded
/// zero (Available, empty). The read writes nothing.
/// </summary>
public sealed class FinanceSalesPartyRiskReadPortV1Tests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OtherCompany = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Party = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid Account = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly Guid Try = Guid.Parse("88888888-8888-4888-8888-888888888888");
    private static readonly Guid Usd = Guid.Parse("99999999-9999-4999-8999-999999999999");
    private static readonly Guid Eur = Guid.Parse("aaaaaaaa-9999-4999-8999-999999999999");

    [Fact]
    public async Task Open_receivables_are_the_outstanding_amounts_of_the_accounts_open_items_per_currency_the_limit_has_no_source_and_no_collateral_is_zero()
    {
        await using var run = await Run.CreateAsync(
            Row("125.50", "75.25"),
            Row("10", "10.00"),
            Row("300.00", "0.00", FinanceOpenItemStatuses.Closed),
            Row("40.00", "40.00", currency: Usd),
            Row("999.00", "999.00", party: Guid.NewGuid()),
            Row("999.00", "999.00", account: Guid.NewGuid()),
            Row("999.00", "999.00", company: OtherCompany));

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        Assert.Equal((Company, Party, Account), (answer.CompanyId, answer.PartyId, answer.CompanyAccountId));
        Assert.Equal((SalesPartyRiskFigureStateV1.Available, FinanceSalesPartyRiskReadPortV1.OpenItemsSource, (bool?)true, (string?)null),
            (answer.OpenReceivables.State, answer.OpenReceivables.Source, answer.OpenReceivables.IncludesTax, answer.OpenReceivables.ReasonCode));
        // 75.25 + 10.00 in TRY (exact, never rounded); USD apart, never converted; ordered by currency identity.
        Assert.Equal([new SalesPartyRiskAmountV1(Try, 85.25m), new SalesPartyRiskAmountV1(Usd, 40m)], answer.OpenReceivables.Amounts);
        Assert.Equal((SalesPartyRiskFigureStateV1.NoSource, FinanceSalesPartyRiskReadPortV1.CreditLimitSource, (bool?)null,
                FinanceSalesPartyRiskReadPortV1.CreditLimitNotSet),
            (answer.CreditLimit.State, answer.CreditLimit.Source, answer.CreditLimit.IncludesTax, answer.CreditLimit.ReasonCode));
        Assert.Empty(answer.CreditLimit.Amounts);
        Assert.Equal((SalesPartyRiskFigureStateV1.Available, FinanceSalesPartyRiskReadPortV1.CollateralSource, (bool?)null,
                (string?)null),
            (answer.Collateral.State, answer.Collateral.Source, answer.Collateral.IncludesTax, answer.Collateral.ReasonCode));
        Assert.Empty(answer.Collateral.Amounts);
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task Unallocated_customer_payments_are_deducted_per_currency_down_to_zero_and_reversed_ones_never()
    {
        var reversedReceipt = Guid.NewGuid();
        var pendingReversal = Guid.NewGuid();
        var allocatedCheque = Guid.NewGuid();
        await using var run = await Run.CreateAsync(
            [Row("125.50", "75.25"), Row("10", "10.00"), Row("40.00", "40.00", currency: Usd)],
            payments:
            [
                // A recorded bank receipt with no allocation yet: wholly unallocated.
                Payment(Guid.NewGuid(), "30.00"),
                // A COLLECTED cheque, 15.00 of it allocated to an invoice: 5.00 left.
                Payment(allocatedCheque, "20.00", MoneyEventKinds.CustomerInstrumentCollected),
                // A receipt with an APPROVED reversal: not a payment any more (its reversing event is not one either).
                Payment(reversedReceipt, "50.00"),
                Payment(Guid.NewGuid(), "50.00", MoneyEventKinds.ManualBankReceiptReversed),
                // A pending reversal proposal undoes nothing yet: still a payment.
                Payment(pendingReversal, "1.00"),
                // More USD paid than USD owed: the USD receivable stops at zero, never negative, never offset against TRY.
                Payment(Guid.NewGuid(), "100.00", currency: Usd),
                // A currency the customer owes nothing in: deducted from nothing.
                Payment(Guid.NewGuid(), "10.00", currency: Eur),
                // Another customer's and another company's payments never reach this one.
                Payment(Guid.NewGuid(), "500.00", party: Guid.NewGuid()),
                Payment(Guid.NewGuid(), "500.00", company: OtherCompany),
            ],
            states: [State(allocatedCheque, "20.00", "5.00"), State(reversedReceipt, "50.00", "0.00")],
            reversals: [Reversal(reversedReceipt, approved: true), Reversal(pendingReversal, approved: false)]);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        // SAT-D492: the port answers the gross receivables (TRY 85.25, USD 40.00) and, on their own, the deductions the
        // balance nets off them — TRY 30.00 + 5.00 + 1.00 unallocated, USD 100.00, EUR 10.00 (netted by Sales in TL, not here).
        Assert.Equal(SalesPartyRiskFigureStateV1.Available, answer.OpenReceivables.State);
        AssertAmounts(answer.OpenReceivables, new(Try, 85.25m), new(Usd, 40m));
        AssertAmounts(answer.BalanceDeductions!, new(Try, 36m), new(Usd, 100m), new(Eur, 10m));
        Assert.Equal(FinanceSalesPartyRiskReadPortV1.BalanceDeductionsSource, answer.BalanceDeductions!.Source);
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task Supplier_debt_closed_by_a_given_cheque_or_an_endorsement_to_a_dual_role_account_is_not_deducted()
    {
        // SINAN-CEVAP 7568133617 item 3 (SAT-D492 deducts only OPEN supplier debt). Dual-role account: receivable 40, supplier
        // invoice 80. An own cheque of 80 given to it (P2-f1b, issued) or a customer cheque of 80 endorsed to it (P2-f1a)
        // closed that debt, so the 80 is no longer a deduction (risk 40, Sales golden 11); a returned own cheque or an
        // endorsement that came back unpaid re-opened it (deducted again); an excess is an advance, never below zero.
        FinanceOpenItemRow SupplierInvoice(string amount)
        {
            var row = Row(amount, amount);
            row.SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment;
            row.Direction = FinanceOpenItemDirectionCodes.Payable;
            return row;
        }

        GivenInstrumentRow Given(GivenInstrumentStatus status, string amount, Guid? currency = null) => new()
        {
            Id = Guid.NewGuid(), CompanyId = Company, Version = 1, Kind = 1, Status = (int)status, PartyId = Party,
            CompanyAccountId = Account, BankAccountId = Guid.NewGuid(), SerialNumber = "SENTETIK-" + Guid.NewGuid().ToString("N")[..8],
            DueOn = new DateOnly(2027, 1, 15), IssuedOn = new DateOnly(2026, 12, 1), CurrencyId = currency ?? Try,
            AmountText = amount, ProfileId = "SENTETIK-profile", ProfileVersion = "1", StatusChangedOn = new DateOnly(2026, 12, 1),
            IssuedBy = "SENTETIK", UpdatedBy = "SENTETIK",
        };

        CustomerInstrumentRow EndorsedToIt(CustomerInstrumentStatus status, string amount) => new()
        {
            Id = Guid.NewGuid(), CompanyId = Company, Version = 2, Kind = 1, Status = (int)status, PartyId = Guid.NewGuid(),
            CompanyAccountId = Guid.NewGuid(), SerialNumber = "SENTETIK-" + Guid.NewGuid().ToString("N")[..8], Drawer = "SENTETIK",
            BankName = "SENTETIK BANKA", DueOn = new DateOnly(2027, 1, 15), ReceivedOn = new DateOnly(2026, 12, 1), CurrencyId = Try,
            AmountText = amount, ProfileId = "SENTETIK-profile", ProfileVersion = "1", StatusChangedOn = new DateOnly(2026, 12, 2),
            ReceivedBy = "SENTETIK", UpdatedBy = "SENTETIK", EndorseePartyId = Party, EndorseeCompanyAccountId = Account,
        };

        async Task<SalesPartyRiskReadAnswerV1> Read(GivenInstrumentRow[] given, CustomerInstrumentRow[] instruments,
            string supplierInvoice = "80.00")
        {
            await using var run = await Run.CreateAsync([Row("40.00", "40.00"), SupplierInvoice(supplierInvoice)], payments: [],
                instruments: instruments, given: given);
            return await run.Port(Company).ReadPartyRiskAsync(Party, Account);
        }

        // Without any instrument the open supplier invoice is deducted (the SAT-D492 baseline).
        AssertAmounts((await Read([], [])).BalanceDeductions!, new SalesPartyRiskAmountV1(Try, 80m));
        // Golden: the own cheque of 80 given to the supplier closed the 80 — nothing is deducted; the receivable stays 40.
        var givenAnswer = await Read([Given(GivenInstrumentStatus.Issued, "80.00")], []);
        AssertAmounts(givenAnswer.BalanceDeductions!, new SalesPartyRiskAmountV1(Try, 0m));
        AssertAmounts(givenAnswer.OpenReceivables, new SalesPartyRiskAmountV1(Try, 40m));
        AssertAmounts((await Read([Given(GivenInstrumentStatus.Paid, "80.00")], [])).BalanceDeductions!, new SalesPartyRiskAmountV1(Try, 0m));
        // Endorsement variant: a customer cheque of 80 endorsed to this account (endorsed or settled) closed it as well.
        AssertAmounts((await Read([], [EndorsedToIt(CustomerInstrumentStatus.Endorsed, "80.00")])).BalanceDeductions!, new SalesPartyRiskAmountV1(Try, 0m));
        AssertAmounts((await Read([], [EndorsedToIt(CustomerInstrumentStatus.EndorsementSettled, "80.00")])).BalanceDeductions!,
            new SalesPartyRiskAmountV1(Try, 0m));
        // Re-opened: a returned / cancelled own cheque, or an endorsement that came back unpaid, closes nothing.
        AssertAmounts((await Read([Given(GivenInstrumentStatus.Returned, "80.00"), Given(GivenInstrumentStatus.Cancelled, "80.00")],
            [EndorsedToIt(CustomerInstrumentStatus.Bounced, "80.00")])).BalanceDeductions!, new SalesPartyRiskAmountV1(Try, 80m));
        // Partial: 30 closed, 50 still open; an excess (100 for 80) is an advance — down to zero, never a negative deduction.
        AssertAmounts((await Read([Given(GivenInstrumentStatus.Issued, "30.00")], [])).BalanceDeductions!, new SalesPartyRiskAmountV1(Try, 50m));
        AssertAmounts((await Read([Given(GivenInstrumentStatus.Issued, "60.00")],
            [EndorsedToIt(CustomerInstrumentStatus.Endorsed, "40.00")])).BalanceDeductions!, new SalesPartyRiskAmountV1(Try, 0m));
        // Another currency's instrument never closes this currency's debt.
        AssertAmounts((await Read([Given(GivenInstrumentStatus.Issued, "80.00", Usd)], [])).BalanceDeductions!, new SalesPartyRiskAmountV1(Try, 80m));
    }

    [Fact]
    public async Task Open_supplier_invoices_of_the_same_account_are_deductions_and_a_supplier_advance_we_gave_is_neither()
    {
        FinanceOpenItemRow Payable(string kind, string outstanding, Guid? currency = null, int direction = FinanceOpenItemDirectionCodes.Payable,
            int status = FinanceOpenItemStatuses.Open)
        {
            var row = Row(outstanding, outstanding, status, currency);
            row.SourceKind = kind;
            row.Direction = direction;
            return row;
        }

        await using var run = await Run.CreateAsync(
        [
            Row("500.00", "500.00"),
            // SAT-D490: open supplier invoices, due or not, official or opening, in any currency.
            Payable(FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment, "120.00"),
            Payable(FinanceOpenItemSourceKinds.OpeningPayableInvoice, "30.50"),
            Payable(FinanceOpenItemSourceKinds.OpeningPayableInvoice, "10.00", currency: Usd),
            // A closed supplier invoice is not open.
            Payable(FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment, "999.00", status: FinanceOpenItemStatuses.Closed),
            // SAT-D494: a supplier advance or overpayment we gave (a receivable-direction item) is neither added nor deducted.
            Payable(FinanceOpenItemSourceKinds.OpeningSupplierAdvance, "70.00", direction: FinanceOpenItemDirectionCodes.Receivable),
            Payable(FinanceOpenItemSourceKinds.OpeningSupplierOverpayment, "5.00", direction: FinanceOpenItemDirectionCodes.Receivable),
        ], payments: []);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        Assert.Equal([new SalesPartyRiskAmountV1(Try, 500m)], answer.OpenReceivables.Amounts);
        AssertAmounts(answer.BalanceDeductions!, new(Try, 150.50m), new(Usd, 10m));
        Assert.True(answer.BalanceDeductions!.IncludesTax);

        // A payable item of a kind Finance does not know here: never a partial deduction.
        await using var unknown = await Run.CreateAsync([Row("500.00", "500.00"), Payable("someone.else.v1", "1.00")], payments: []);
        var refused = (await unknown.Port(Company).ReadPartyRiskAsync(Party, Account)).BalanceDeductions!;
        Assert.Equal((SalesPartyRiskFigureStateV1.Unavailable, FinanceSalesPartyRiskReadPortV1.OpenItemUnreadable),
            (refused.State, refused.ReasonCode));
    }

    [Fact]
    public async Task Uncollected_bounced_and_protested_cheques_and_notes_are_the_documentary_risk_and_collected_or_returned_ones_are_not()
    {
        CustomerInstrumentRow Instrument(CustomerInstrumentStatus status, string amount, Guid? currency = null, Guid? party = null,
            Guid? company = null) => new()
        {
            Id = Guid.NewGuid(), CompanyId = company ?? Company, Version = 1, Kind = 1, Status = (int)status, PartyId = party ?? Party,
            CompanyAccountId = Account, SerialNumber = "SENTETIK-" + Guid.NewGuid().ToString("N")[..8], Drawer = "SENTETIK",
            BankName = "SENTETIK BANKA", DueOn = new DateOnly(2027, 1, 15), ReceivedOn = new DateOnly(2026, 12, 1),
            CurrencyId = currency ?? Try, AmountText = amount, ProfileId = "SENTETIK-profile", ProfileVersion = "1",
            StatusChangedOn = new DateOnly(2026, 12, 1), ReceivedBy = "SENTETIK", UpdatedBy = "SENTETIK",
            TreasuryAccountId = status is CustomerInstrumentStatus.AtBankForCollection or CustomerInstrumentStatus.Collected
                ? Guid.NewGuid() : null,
            CollectionSourceId = status == CustomerInstrumentStatus.Collected ? Guid.NewGuid() : null,
        };
        await using var run = await Run.CreateAsync([Row("100.00", "100.00")], payments: [], instruments:
        [
            Instrument(CustomerInstrumentStatus.InPortfolio, "30.00"),
            Instrument(CustomerInstrumentStatus.AtBankForCollection, "10.00"),
            Instrument(CustomerInstrumentStatus.InPortfolio, "5.00", currency: Usd),
            // SINAN-CEVAP 7551598203: bounced and protested ones are documentary risk too (never netted).
            Instrument(CustomerInstrumentStatus.Bounced, "50.00"),
            Instrument(CustomerInstrumentStatus.Protested, "7.00", currency: Usd),
            // Collected (its money is a payment) and returned (an ordinary open receivable): not counted.
            Instrument(CustomerInstrumentStatus.Collected, "999.00"),
            Instrument(CustomerInstrumentStatus.ReturnedToCustomer, "999.00"),
            // Another customer's and another company's instruments never reach this one.
            Instrument(CustomerInstrumentStatus.InPortfolio, "999.00", party: Guid.NewGuid()),
            Instrument(CustomerInstrumentStatus.InPortfolio, "999.00", company: OtherCompany),
        ]);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        Assert.Equal(FinanceSalesPartyRiskReadPortV1.DocumentaryRiskSource, answer.DocumentaryRisk!.Source);
        // SINAN-CEVAP 7697199223 item 3: the bounced 50 is within the TRY receivable of 100; the protested USD note has no USD
        // receivable to back it, so it counts 0 (the USD in the portfolio keeps its 5).
        AssertAmounts(answer.DocumentaryRisk, new(Try, 90m), new(Usd, 5m));
        // The receivable stays gross; Sales takes the covered part out of the balance.
        Assert.Equal([new SalesPartyRiskAmountV1(Try, 100m)], answer.OpenReceivables.Amounts);
    }

    [Fact]
    public async Task An_opening_dishonoured_instrument_receivable_is_an_open_receivable_and_its_opening_instrument_covers_it_once()
    {
        // P2-e3 (YOL-D115): the open receivables file's KarsiliksizEvrak item is the receivable; the instrument opening's bounced
        // cheque (documentary risk, no party row) is in the covering part, like a dishonour in the ERP — counted once by Sales.
        var dishonoured = Row("50.00", "50.00");
        dishonoured.SourceKind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable;
        var instrument = new CustomerInstrumentRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, Version = 1, Kind = 1, Status = (int)CustomerInstrumentStatus.Bounced,
            OpeningStatus = (int)CustomerInstrumentStatus.Bounced, OpeningOn = new DateOnly(2026, 12, 31), PartyId = Party,
            CompanyAccountId = Account, SerialNumber = "SENTETIK-KE-1", Drawer = "SENTETIK", BankName = "SENTETIK BANKA",
            DueOn = new DateOnly(2026, 11, 20), ReceivedOn = new DateOnly(2026, 10, 1), CurrencyId = Try, AmountText = "50.00",
            ProfileId = "SENTETIK-profile", ProfileVersion = "1", StatusChangedOn = new DateOnly(2026, 11, 20), ReceivedBy = "SENTETIK",
            UpdatedBy = "SENTETIK",
        };
        await using var run = await Run.CreateAsync([Row("100.00", "100.00"), dishonoured], payments: [], instruments: [instrument]);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        AssertAmounts(answer.OpenReceivables, new SalesPartyRiskAmountV1(Try, 150m));
        AssertAmounts(answer.DocumentaryRisk!, new SalesPartyRiskAmountV1(Try, 50m));
        AssertAmounts(answer.DocumentaryRiskCovering!, new SalesPartyRiskAmountV1(Try, 50m));
    }

    [Fact]
    public async Task A_supplier_payment_linked_to_a_supplier_invoice_is_never_deducted_twice()
    {
        // Review A P1-2 (SAT-D492): a customer advance of 1000 and a supplier invoice of 1000 paid in full by an outgoing
        // payment linked to it (the invoice is closed, the payment's unallocated part is 0) — the deduction stays the advance.
        var paid = Outgoing("1000.00");
        var halfLinked = Outgoing("300.00");
        FinancePaymentAllocationStateRow State(OutgoingMoneyEventRow payment, string unallocated) => new()
        {
            CompanyId = Company, PaymentId = payment.PaymentId, CurrencyId = Try, OriginalAmountText = payment.AmountText,
            UnallocatedAmountText = unallocated, Version = 1, UpdatedBy = "SENTETIK-seed",
            UpdatedAtUtc = new DateTimeOffset(2026, 10, 27, 12, 0, 0, TimeSpan.Zero),
        };
        await using (var run = await Run.CreateAsync([Row("500.00", "500.00")], payments: [Payment(Guid.NewGuid(), "1000.00")],
            outgoing: [paid], paymentStates: [State(paid, "0.00")]))
        {
            var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);
            Assert.Equal([new SalesPartyRiskAmountV1(Try, 1000m)], answer.BalanceDeductions!.Amounts);
            // The credit panel keeps its historical per-currency netting.
            Assert.Equal([new SalesPartyRiskAmountV1(Try, 500m)], (await run.Port(Company).OpenReceivablesAsync(Company, Party, Account,
                default)).Amounts);
        }

        // Only the unlinked part (100 of 300) of a partly linked payment is a refund: it goes to the receivable side (500 + 100),
        // the deduction stays the advance (review A P1-1: netted in TL by Sales, never per currency here).
        await using (var partly = await Run.CreateAsync([Row("500.00", "500.00")], payments: [Payment(Guid.NewGuid(), "1000.00")],
            outgoing: [halfLinked], paymentStates: [State(halfLinked, "100.00")]))
        {
            var answer = await partly.Port(Company).ReadPartyRiskAsync(Party, Account);
            Assert.Equal([new SalesPartyRiskAmountV1(Try, 600m)], answer.OpenReceivables.Amounts);
            Assert.Equal([new SalesPartyRiskAmountV1(Try, 1000m)], answer.BalanceDeductions!.Amounts);
        }

        // A state Finance cannot reconcile with its payment: unavailable, never a guess.
        var broken = Outgoing("50.00");
        await using var bad = await Run.CreateAsync([Row("500.00", "500.00")], payments: [Payment(Guid.NewGuid(), "100.00")],
            outgoing: [broken], paymentStates: [State(broken, "60.00")]);
        Assert.Equal(SalesPartyRiskFigureStateV1.Unavailable,
            (await bad.Port(Company).ReadPartyRiskAsync(Party, Account)).BalanceDeductions!.State);
    }

    [Fact]
    public async Task An_approved_reversal_alone_excludes_the_payment_even_without_a_zeroed_allocation_state()
    {
        // Review A P3-2: the reversal barrier also zeroes the state, but the exclusion must hold on its own.
        var reversed = Guid.NewGuid();
        await using var run = await Run.CreateAsync([Row("125.50", "75.25")], payments: [Payment(reversed, "50.00")],
            states: [], reversals: [Reversal(reversed, approved: true)]);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        Assert.Equal([new SalesPartyRiskAmountV1(Try, 75.25m)], answer.OpenReceivables.Amounts);
        Assert.Empty(answer.BalanceDeductions!.Amounts);
    }

    [Fact]
    public async Task A_refund_to_the_customer_is_added_to_the_receivable_side_in_its_own_currency_never_floored_away()
    {
        // SAT-D492 with SINAN-CEVAP 7545246157 (review A P1-1): an unlinked outgoing payment is a refund; it reverses customer
        // credit, so the risk port adds it to the gross receivables and Sales nets every item in one TL pool. An advance of
        // 100.00, not yet allocated, refunded in full: the deduction stays 100.00 and the receivable side grows by 100.00.
        await using (var refunded = await Run.CreateAsync([Row("125.50", "75.25")], payments: [Payment(Guid.NewGuid(), "100.00")],
            outgoing: [Outgoing("100.00")]))
        {
            var answer = await refunded.Port(Company).ReadPartyRiskAsync(Party, Account);
            Assert.Equal([new SalesPartyRiskAmountV1(Try, 175.25m)], answer.OpenReceivables.Amounts);
            Assert.Equal([new SalesPartyRiskAmountV1(Try, 100m)], answer.BalanceDeductions!.Amounts);
        }

        // A refund in a currency with no customer credit (EUR) or larger than the credit is not lost; a refund to another customer
        // or in another company changes nothing.
        await using (var partial = await Run.CreateAsync([Row("125.50", "75.25"), Row("40.00", "40.00", currency: Usd)],
            payments: [Payment(Guid.NewGuid(), "50.00"), Payment(Guid.NewGuid(), "10.00", currency: Usd)],
            outgoing:
            [
                Outgoing("30.00"), Outgoing("25.00", currency: Usd), Outgoing("20.00", currency: Eur),
                Outgoing("500.00", party: Guid.NewGuid()), Outgoing("500.00", company: OtherCompany),
            ]))
        {
            var answer = await partial.Port(Company).ReadPartyRiskAsync(Party, Account);
            AssertAmounts(answer.OpenReceivables, new(Try, 105.25m), new(Usd, 65m), new(Eur, 20m));
            AssertAmounts(answer.BalanceDeductions!, new(Try, 50m), new(Usd, 10m));
        }

        // An outgoing row Finance cannot read: both figures that read it are unavailable, never a partial netting.
        await using var broken = await Run.CreateAsync([Row("125.50", "75.25")], payments: [Payment(Guid.NewGuid(), "10.00")],
            outgoing: [Outgoing("-1")]);
        var unreadable = await broken.Port(Company).ReadPartyRiskAsync(Party, Account);
        Assert.Equal((SalesPartyRiskFigureStateV1.Unavailable, SalesPartyRiskFigureStateV1.Unavailable),
            (unreadable.OpenReceivables.State, unreadable.BalanceDeductions!.State));
    }

    [Fact]
    public async Task A_supplier_payment_is_never_a_refund_and_a_customer_advance_refund_or_an_older_payment_is()
    {
        // SINAN-CEVAP 7545246157 (SAT-D494): the unlinked part of a payment recorded as a supplier payment is an advance given to
        // the supplier — neither on the receivable side nor netted off the credit; a customer advance refund is a refund, and a
        // payment recorded before the purpose existed (null) keeps the conservative reading (a refund).
        var supplier = Outgoing("70.00");
        supplier.Purpose = (int)ManualBankPaymentPurpose.SupplierPayment;
        var refund = Outgoing("30.00");
        refund.Purpose = (int)ManualBankPaymentPurpose.CustomerAdvanceRefund;
        var older = Outgoing("5.00");
        await using var run = await Run.CreateAsync([Row("100.00", "100.00")], payments: [Payment(Guid.NewGuid(), "50.00")],
            outgoing: [supplier, refund, older]);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);
        Assert.Equal([new SalesPartyRiskAmountV1(Try, 135m)], answer.OpenReceivables.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Try, 50m)], answer.BalanceDeductions!.Amounts);
        // The credit panel nets only the refunds off the same-currency credit: 50 − 30 − 5 = 15 → 100 − 15 = 85.
        var panel = await run.Port(Company).OpenReceivablesAsync(Company, Party, Account, default, netPayments: true);
        Assert.Equal([new SalesPartyRiskAmountV1(Try, 85m)], panel.Amounts);
    }

    [Fact]
    public async Task The_credit_panel_keeps_netting_a_refund_off_the_same_currency_credit_down_to_zero()
    {
        // The panel's per-currency view (netPayments: true) is unchanged until it follows SAT-D492 in its own slice.
        await using var run = await Run.CreateAsync([Row("125.50", "75.25")], payments: [Payment(Guid.NewGuid(), "50.00")],
            outgoing: [Outgoing("30.00"), Outgoing("20.00", currency: Eur)]);
        var panel = await run.Port(Company).OpenReceivablesAsync(Company, Party, Account, default, netPayments: true);
        Assert.Equal([new SalesPartyRiskAmountV1(Try, 55.25m)], panel.Amounts);
    }

    [Fact]
    public async Task A_refund_whose_payment_reversal_was_approved_gave_nothing_back_and_is_not_netted()
    {
        // API-23: the refund of 100.00 was reversed (approved), so it gave nothing back and is not on the receivable side; the
        // kept refund of 30.00 is (125.50 + 30.00), and the 100.00 advance is deducted in full.
        var refund = Outgoing("100.00");
        var kept = Outgoing("30.00");
        await using var run = await Run.CreateAsync([Row("125.50", "125.50")], payments: [Payment(Guid.NewGuid(), "100.00")],
            outgoing: [refund, kept], paymentReversals: [PaymentReversal(refund)]);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);
        Assert.Equal([new SalesPartyRiskAmountV1(Try, 155.50m)], answer.OpenReceivables.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Try, 100m)], answer.BalanceDeductions!.Amounts);
    }

    [Fact]
    public async Task An_unreadable_payment_or_allocation_state_makes_the_receivables_unavailable_never_a_wrong_deduction()
    {
        var source = Guid.NewGuid();
        foreach (var (payment, state) in new (MoneyEventRow, FinanceSourceAllocationStateRow?)[]
                 {
                     (Payment(source, "-1.00"), null),
                     (Payment(source, "abc"), null),
                     (Payment(source, "20.00"), State(source, "20.00", "25.00")),
                     (Payment(source, "20.00"), State(source, "19.00", "5.00")),
                     (Payment(source, "20.00"), State(source, "20.00", "5.00", currency: Usd)),
                     (Payment(source, "20.00"), State(source, "20.00", "x")),
                 })
        {
            await using var run = await Run.CreateAsync([Row("125.50", "75.25")], payments: [payment],
                states: state is null ? [] : [state]);

            var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

            Assert.Equal((SalesPartyRiskFigureStateV1.Unavailable, FinanceSalesPartyRiskReadPortV1.OpenItemUnreadable),
                (answer.BalanceDeductions!.State, answer.BalanceDeductions.ReasonCode));
        }
    }

    [Fact]
    public async Task Another_company_sees_none_of_the_items_and_a_customer_without_open_items_is_a_recorded_zero()
    {
        await using var run = await Run.CreateAsync(Row("125.50", "75.25"));

        var foreign = await run.Port(OtherCompany).ReadPartyRiskAsync(Party, Account);
        Assert.Equal((OtherCompany, SalesPartyRiskFigureStateV1.Available), (foreign.CompanyId, foreign.OpenReceivables.State));
        Assert.Empty(foreign.OpenReceivables.Amounts);

        var unknown = await run.Port(Company).ReadPartyRiskAsync(Guid.NewGuid(), Account);
        Assert.Empty(unknown.OpenReceivables.Amounts);
        // Review B P3: no customer named is not a recorded zero — nothing can be read for it.
        foreach (var (party, account) in new[] { (Guid.Empty, Guid.Empty), (Party, Guid.Empty), (Guid.Empty, Account) })
        {
            var empty = await run.Port(Company).ReadPartyRiskAsync(party, account);
            Assert.Equal((SalesPartyRiskFigureStateV1.Unavailable, FinanceSalesPartyRiskReadPortV1.CustomerUnidentified),
                (empty.OpenReceivables.State, empty.OpenReceivables.ReasonCode));
            Assert.Empty(empty.OpenReceivables.Amounts);
        }
    }

    [Fact]
    public async Task A_payable_of_the_same_party_is_neither_added_to_its_receivables_nor_netted_off_them()
    {
        // MOD-15 / ALS-D42: the party is also a supplier (DEC-CAR-001). Its purchase invoice installment is the company's
        // own debt: the risk read ignores it — it neither raises the receivable nor makes the figure unavailable.
        var payable = Row("500.00", "500.00");
        payable.SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment;
        payable.Direction = FinanceOpenItemDirectionCodes.Payable;
        await using var run = await Run.CreateAsync(Row("125.50", "75.25"), payable);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        Assert.Equal(SalesPartyRiskFigureStateV1.Available, answer.OpenReceivables.State);
        Assert.Equal([new SalesPartyRiskAmountV1(Try, 75.25m)], answer.OpenReceivables.Amounts);
    }

    [Theory]
    [InlineData("-1.00", "official.invoice-installment.v1")]
    [InlineData("1,00", "official.invoice-installment.v1")]
    [InlineData(" 1.00", "official.invoice-installment.v1")]
    [InlineData("1.00", "synthetic.opening-balance.v1")]
    public async Task A_row_finance_cannot_read_makes_the_receivables_unavailable_never_a_partial_sum(string outstanding, string sourceKind)
    {
        var broken = Row("5.00", "5.00");
        broken.OutstandingAmountText = outstanding;
        broken.SourceKind = sourceKind;
        await using var run = await Run.CreateAsync(Row("125.50", "75.25"), broken);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        Assert.Equal((SalesPartyRiskFigureStateV1.Unavailable, FinanceSalesPartyRiskReadPortV1.OpenItemUnreadable),
            (answer.OpenReceivables.State, answer.OpenReceivables.ReasonCode));
        Assert.Empty(answer.OpenReceivables.Amounts);
    }

    [Fact]
    public async Task A_sum_an_exact_decimal_cannot_hold_is_unavailable_never_rounded()
    {
        // Finance keeps amounts without a digit limit: two of them can exceed System.Decimal.
        await using var run = await Run.CreateAsync(
            Row("79228162514264337593543950335", "79228162514264337593543950335"),
            Row("1", "1"));

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);
        Assert.Equal(SalesPartyRiskFigureStateV1.Unavailable, answer.OpenReceivables.State);

        await using var precise = await Run.CreateAsync(Row("0.12345678901234567890123456789", "0.12345678901234567890123456789"));
        Assert.Equal(SalesPartyRiskFigureStateV1.Unavailable,
            (await precise.Port(Company).ReadPartyRiskAsync(Party, Account)).OpenReceivables.State);
    }

    [Fact]
    public async Task The_credit_limit_is_the_accounts_one_approved_set_record_and_a_pending_proposal_never_counts()
    {
        await using var run = await Run.CreateAsync([Row("1", "1")], [], limits:
        [
            Limit(PartyCreditLimitStatus.Superseded, "100.00", revision: 1),
            Limit(PartyCreditLimitStatus.Approved, "250000.50", revision: 2),
            Limit(PartyCreditLimitStatus.Proposed, "999999.00"),
            Limit(PartyCreditLimitStatus.Approved, "5.00", revision: 1, account: Guid.NewGuid()),
            Limit(PartyCreditLimitStatus.Approved, "7.00", revision: 1, company: OtherCompany),
        ]);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        Assert.Equal((SalesPartyRiskFigureStateV1.Available, FinanceSalesPartyRiskReadPortV1.CreditLimitSource, (bool?)null,
                (string?)null),
            (answer.CreditLimit.State, answer.CreditLimit.Source, answer.CreditLimit.IncludesTax, answer.CreditLimit.ReasonCode));
        // The exact amount in its own currency: never rounded, never converted.
        Assert.Equal([new SalesPartyRiskAmountV1(Try, 250000.50m)], answer.CreditLimit.Amounts);
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task An_approved_remove_or_only_a_pending_or_rejected_proposal_is_no_source_never_zero()
    {
        await using (var removed = await Run.CreateAsync([Row("1", "1")], [], limits:
            [
                Limit(PartyCreditLimitStatus.Superseded, "100.00", revision: 1),
                Limit(PartyCreditLimitStatus.Approved, null, revision: 2),
            ]))
        {
            var answer = await removed.Port(Company).ReadPartyRiskAsync(Party, Account);
            Assert.Equal((SalesPartyRiskFigureStateV1.NoSource, FinanceSalesPartyRiskReadPortV1.CreditLimitNotSet),
                (answer.CreditLimit.State, answer.CreditLimit.ReasonCode));
            Assert.Empty(answer.CreditLimit.Amounts);
        }

        await using var pending = await Run.CreateAsync([Row("1", "1")], [], limits:
            [Limit(PartyCreditLimitStatus.Proposed, "100.00"), Limit(PartyCreditLimitStatus.Rejected, "50.00")]);
        var none = await pending.Port(Company).ReadPartyRiskAsync(Party, Account);
        Assert.Equal((SalesPartyRiskFigureStateV1.NoSource, FinanceSalesPartyRiskReadPortV1.CreditLimitNotSet),
            (none.CreditLimit.State, none.CreditLimit.ReasonCode));
        Assert.Empty(none.CreditLimit.Amounts);
    }

    [Theory]
    [InlineData("-1.00", false)]
    [InlineData("1,00", false)]
    [InlineData("0", false)]
    [InlineData("79228162514264337593543950336", false)]
    [InlineData("100.00", true)]
    public async Task A_limit_finance_cannot_read_or_one_of_another_party_is_unavailable_never_zero(string amount, bool otherParty)
    {
        await using var run = await Run.CreateAsync([Row("1", "1")], [], limits:
            [Limit(PartyCreditLimitStatus.Approved, amount, revision: 1, party: otherParty ? Guid.NewGuid() : null)]);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        Assert.Equal((SalesPartyRiskFigureStateV1.Unavailable, FinanceSalesPartyRiskReadPortV1.CreditLimitUnreadable),
            (answer.CreditLimit.State, answer.CreditLimit.ReasonCode));
        Assert.Empty(answer.CreditLimit.Amounts);
    }

    [Fact]
    public async Task Without_a_named_customer_the_credit_limit_is_unavailable()
    {
        await using var run = await Run.CreateAsync([Row("1", "1")], [], limits:
            [Limit(PartyCreditLimitStatus.Approved, "100.00", revision: 1)]);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Guid.Empty);

        Assert.Equal((SalesPartyRiskFigureStateV1.Unavailable, FinanceSalesPartyRiskReadPortV1.CustomerUnidentified),
            (answer.CreditLimit.State, answer.CreditLimit.ReasonCode));
    }

    [Fact]
    public async Task Without_a_resolved_company_nothing_is_read()
    {
        await using var run = await Run.CreateAsync(Row("1", "1"));
        var unresolved = new CompanyContext();
        var port = new FinanceSalesPartyRiskReadPortV1(run.Context(unresolved), unresolved);

        await Assert.ThrowsAsync<InvalidOperationException>(() => port.ReadPartyRiskAsync(Party, Account));
    }

    [Fact]
    public async Task Balance_transfer_assignments_move_only_the_transferred_amounts_between_the_predecessor_and_the_successor()
    {
        var successorParty = Guid.Parse("66666666-6666-4666-8666-000000000002");
        var successorAccount = Guid.Parse("77777777-7777-4777-8777-000000000002");
        var item = Row("100.00", "100.00");
        var receipt = Payment(Guid.NewGuid(), "30.00");
        var refund = Outgoing("8.00");
        FinancePartyBalanceAssignmentRow Assigned(int kind, Guid source, string available) => new()
        {
            CompanyId = Company, Kind = kind, SourceId = source, OriginalPartyId = Party, OriginalAccountId = Account,
            CurrentPartyId = successorParty, CurrentAccountId = successorAccount, CurrencyId = Try,
            AvailableAmountText = available, LastTransferId = Guid.NewGuid(), Version = 1,
        };
        await using var run = await Run.CreateAsync([item], [receipt], outgoing: [refund], assignments:
        [
            Assigned(FinanceBalanceAssignmentKinds.OpenItem, item.Id, "60.00"),
            Assigned(FinanceBalanceAssignmentKinds.Receipt, receipt.SourceId, "20.00"),
            Assigned(FinanceBalanceAssignmentKinds.Payment, refund.PaymentId, "5.00"),
        ]);

        // Predecessor: item 100 - 60 = 40 plus the refund's 8 - 5 = 3 on the receivable side (SAT-D492, review A P1-1);
        // receipt 30 - 20 = 10 unallocated is the deduction.
        var predecessor = await run.Port(Company).ReadPartyRiskAsync(Party, Account);
        Assert.Equal(SalesPartyRiskFigureStateV1.Available, predecessor.OpenReceivables.State);
        Assert.Equal([new SalesPartyRiskAmountV1(Try, 43m)], predecessor.OpenReceivables.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Try, 10m)], predecessor.BalanceDeductions!.Amounts);

        // Successor: item 60 plus the refund's 5; receipt 20 is the deduction. Nothing is read twice across the two accounts.
        var successor = await run.Port(Company).ReadPartyRiskAsync(successorParty, successorAccount);
        Assert.Equal(SalesPartyRiskFigureStateV1.Available, successor.OpenReceivables.State);
        Assert.Equal([new SalesPartyRiskAmountV1(Try, 65m)], successor.OpenReceivables.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Try, 20m)], successor.BalanceDeductions!.Amounts);
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task An_assignment_larger_than_its_source_makes_the_receivable_unavailable_never_a_partial_sum()
    {
        var item = Row("100.00", "50.00");
        await using var run = await Run.CreateAsync([item], [], assignments:
        [
            new FinancePartyBalanceAssignmentRow
            {
                CompanyId = Company, Kind = FinanceBalanceAssignmentKinds.OpenItem, SourceId = item.Id,
                OriginalPartyId = Party, OriginalAccountId = Account, CurrentPartyId = Guid.NewGuid(),
                CurrentAccountId = Guid.NewGuid(), CurrencyId = Try, AvailableAmountText = "60.00",
                LastTransferId = Guid.NewGuid(), Version = 1,
            },
        ]);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);
        Assert.Equal((SalesPartyRiskFigureStateV1.Unavailable, FinanceSalesPartyRiskReadPortV1.OpenItemUnreadable),
            (answer.OpenReceivables.State, answer.OpenReceivables.ReasonCode));
    }

    /// <summary>
    /// SINAN-CEVAP 7697199223 item 3 ("Açık alacakla sınırla", applying 7696971544 item 1): a bounced / protested instrument with
    /// no item link of its own counts at most the account's open receivable in its currency, oldest dishonour first; the same
    /// capped amount is its covering part.
    /// </summary>
    private static CustomerInstrumentRow Dishonoured(string amount, DateOnly dishonouredOn, Guid? currency = null,
        int? openingStatus = null, CustomerInstrumentStatus status = CustomerInstrumentStatus.Bounced) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, Version = 2, Kind = status == CustomerInstrumentStatus.Protested ? 2 : 1,
        Status = (int)status, OpeningStatus = openingStatus, OpeningOn = openingStatus is null ? null : new DateOnly(2026, 9, 1),
        PartyId = Party, CompanyAccountId = Account, SerialNumber = "SENTETIK-" + Guid.NewGuid().ToString("N")[..8],
        Drawer = "SENTETIK", BankName = "SENTETIK BANKA", DueOn = new DateOnly(2026, 11, 1), ReceivedOn = new DateOnly(2026, 8, 1),
        CurrencyId = currency ?? Try, AmountText = amount, ProfileId = "SENTETIK-profile", ProfileVersion = "1",
        StatusChangedOn = dishonouredOn, ReceivedBy = "SENTETIK", UpdatedBy = "SENTETIK",
    };

    [Theory]
    [InlineData("100.00", "100")]
    [InlineData("70.00", "70")]
    [InlineData("0.00", "0")]
    public async Task A_plain_bounced_cheque_counts_at_most_the_open_receivable_and_falls_as_the_customer_pays(string outstanding,
        string risk)
    {
        // Invoice 100 + bounced cheque 100 -> 100; the customer pays 30 -> 70; all paid -> 0 (no status step).
        await using var run = await Run.CreateAsync([Row("100.00", outstanding)], payments: [],
            instruments: [Dishonoured("100.00", new DateOnly(2026, 11, 20))]);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        var expected = decimal.Parse(risk, System.Globalization.CultureInfo.InvariantCulture);
        AssertAmounts(answer.DocumentaryRisk!, new SalesPartyRiskAmountV1(Try, expected));
        AssertAmounts(answer.DocumentaryRiskCovering!, new SalesPartyRiskAmountV1(Try, expected));
    }

    [Fact]
    public async Task Two_unlinked_dishonoured_cheques_share_the_open_receivable_oldest_first_and_only_in_their_own_currency()
    {
        // 60 (older) and 50 with an open receivable of 80 -> 60 + 20; a USD receivable never backs a TRY cheque.
        var older = Dishonoured("60.00", new DateOnly(2026, 11, 10));
        var newer = Dishonoured("50.00", new DateOnly(2026, 11, 20));
        await using var run = await Run.CreateAsync([Row("80.00", "80.00"), Row("500.00", "500.00", currency: Usd)], payments: [],
            instruments: [newer, older]);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        AssertAmounts(answer.DocumentaryRisk!, new SalesPartyRiskAmountV1(Try, 80m));
        AssertAmounts(answer.DocumentaryRiskCovering!, new SalesPartyRiskAmountV1(Try, 80m));
        // #1365 review B P3-3: the order is per cheque (the totals cannot show it) — the older takes its whole 60, the newer
        // what is left (20); with the days swapped the older 50 takes 50 and the newer 60 only 30.
        Assert.Equal([(older.Id, "60"), (newer.Id, "20")], await PerChequeAsync(run, older.Id, newer.Id));
        var olderSmall = Dishonoured("50.00", new DateOnly(2026, 11, 10));
        var newerLarge = Dishonoured("60.00", new DateOnly(2026, 11, 20));
        await using var swapped = await Run.CreateAsync([Row("80.00", "80.00")], payments: [], instruments: [newerLarge, olderSmall]);
        Assert.Equal([(olderSmall.Id, "50"), (newerLarge.Id, "30")], await PerChequeAsync(swapped, olderSmall.Id, newerLarge.Id));
        // Same dishonour day: the earlier due date goes first.
        var dueFirst = Dishonoured("60.00", new DateOnly(2026, 11, 10));
        dueFirst.DueOn = new DateOnly(2026, 10, 1);
        var dueLater = Dishonoured("50.00", new DateOnly(2026, 11, 10));
        await using var byDue = await Run.CreateAsync([Row("80.00", "80.00")], payments: [], instruments: [dueLater, dueFirst]);
        Assert.Equal([(dueFirst.Id, "60"), (dueLater.Id, "20")], await PerChequeAsync(byDue, dueFirst.Id, dueLater.Id));
        // Without a TRY receivable the TRY cheque counts 0 even though the account owes in USD.
        await using var otherCurrency = await Run.CreateAsync([Row("500.00", "500.00", currency: Usd)], payments: [],
            instruments: [Dishonoured("60.00", new DateOnly(2026, 11, 10))]);
        AssertAmounts((await otherCurrency.Port(Company).ReadPartyRiskAsync(Party, Account)).DocumentaryRisk!,
            new SalesPartyRiskAmountV1(Try, 0m));
    }

    /// <summary>
    /// SINAN-CEVAP 7704604342 item 1 (extends 7699654748): the receivable a same-customer, same-currency cheque in the portfolio
    /// or at the bank (the covering part's portfolio / bank instruments) already covers comes off the live bounced cheque's
    /// pool before the oldest-first share-out. Sales: risk = max(0, balance − covering) + documentary — counted once.
    /// </summary>
    [Theory]
    [InlineData("100.00", "0", "100")]
    [InlineData("60.00", "40", "100")]
    public async Task A_covering_portfolio_cheque_takes_its_receivable_out_of_the_live_bounced_cheques_pool(string portfolio,
        string bouncedCounts, string documentary)
    {
        // Golden: invoice 100, bounced 100, portfolio 100 -> 100 (it was 200).
        var bounced = Dishonoured("100.00", new DateOnly(2026, 11, 20));
        var inPortfolio = Dishonoured(portfolio, new DateOnly(2026, 11, 1), status: CustomerInstrumentStatus.InPortfolio);
        await using var run = await Run.CreateAsync([Row("100.00", "100.00")], payments: [], instruments: [bounced, inPortfolio]);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        var expected = decimal.Parse(documentary, System.Globalization.CultureInfo.InvariantCulture);
        AssertAmounts(answer.OpenReceivables, new SalesPartyRiskAmountV1(Try, 100m));
        AssertAmounts(answer.DocumentaryRisk!, new SalesPartyRiskAmountV1(Try, expected));
        AssertAmounts(answer.DocumentaryRiskCovering!, new SalesPartyRiskAmountV1(Try, expected));
        Assert.Equal([(bounced.Id, bouncedCounts)], await PerChequeAsync(run, bounced.Id));
        // The Sales formula with these figures: max(0, 100 − 100) + 100 = 100; the portfolio cheque is deducted once.
        Assert.Equal(100m, Math.Max(0m, 100m - expected) + expected);
    }

    [Fact]
    public async Task Only_a_same_currency_live_portfolio_or_bank_cheque_takes_its_receivable_out_of_the_pool()
    {
        // A USD portfolio cheque, an endorsed one (its receivable closed at the endorsement) and an opening portfolio cheque whose
        // receivable the opening closed cover nothing of the TRY invoice: the bounced cheque keeps its 100.
        var bounced = Dishonoured("100.00", new DateOnly(2026, 11, 20));
        var usd = Dishonoured("100.00", new DateOnly(2026, 11, 1), currency: Usd, status: CustomerInstrumentStatus.InPortfolio);
        var endorsedCheque = Dishonoured("100.00", new DateOnly(2026, 11, 1), status: CustomerInstrumentStatus.Endorsed);
        endorsedCheque.EndorseePartyId = Guid.NewGuid();
        endorsedCheque.EndorseeCompanyAccountId = Guid.NewGuid();
        var openingClosed = Dishonoured("100.00", new DateOnly(2026, 9, 1), openingStatus: (int)CustomerInstrumentStatus.InPortfolio,
            status: CustomerInstrumentStatus.InPortfolio);
        await using var run = await Run.CreateAsync([Row("100.00", "100.00")], payments: [],
            instruments: [bounced, usd, endorsedCheque, openingClosed]);

        Assert.Equal([(bounced.Id, "100")], await PerChequeAsync(run, bounced.Id));
        // At the bank (not yet collected) covers like the portfolio.
        var atBank = Dishonoured("30.00", new DateOnly(2026, 11, 1), status: CustomerInstrumentStatus.AtBankForCollection);
        atBank.TreasuryAccountId = Guid.NewGuid();
        var second = Dishonoured("100.00", new DateOnly(2026, 11, 20));
        await using var bank = await Run.CreateAsync([Row("100.00", "100.00")], payments: [], instruments: [second, atBank]);
        Assert.Equal([(second.Id, "70")], await PerChequeAsync(bank, second.Id));
    }

    [Fact]
    public async Task Two_live_bounced_cheques_share_what_the_covering_cheques_leave_oldest_first()
    {
        // Invoice 150, portfolio 50 -> pool 100; older bounced 60 takes 60, newer 70 takes 40.
        var older = Dishonoured("60.00", new DateOnly(2026, 11, 10));
        var newer = Dishonoured("70.00", new DateOnly(2026, 11, 20));
        var inPortfolio = Dishonoured("50.00", new DateOnly(2026, 11, 1), status: CustomerInstrumentStatus.InPortfolio);
        await using var run = await Run.CreateAsync([Row("150.00", "150.00")], payments: [], instruments: [newer, inPortfolio, older]);

        Assert.Equal([(older.Id, "60"), (newer.Id, "40")], await PerChequeAsync(run, older.Id, newer.Id));
        AssertAmounts((await run.Port(Company).ReadPartyRiskAsync(Party, Account)).DocumentaryRisk!,
            new SalesPartyRiskAmountV1(Try, 150m));
    }

    [Fact]
    public async Task A_receivable_item_held_by_a_linked_instrument_never_backs_an_unlinked_dishonoured_cheque()
    {
        // The opening re-opened receivable (80 open) belongs to its own bounced cheque (SINAN-CEVAP 7696971544 item 1: 100 - 20
        // collected = 80); the plain bounced cheque has only the invoice of 30 to stand on.
        var opening = Dishonoured("100.00", new DateOnly(2026, 11, 5), openingStatus: (int)CustomerInstrumentStatus.InPortfolio);
        var reopened = Row("100.00", "80.00");
        reopened.SourceKind = FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable;
        reopened.SourceId = opening.Id;
        var plain = Dishonoured("90.00", new DateOnly(2026, 11, 1));
        await using var run = await Run.CreateAsync([reopened, Row("30.00", "30.00")], payments: [], instruments: [opening, plain]);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        AssertAmounts(answer.OpenReceivables, new SalesPartyRiskAmountV1(Try, 110m));
        AssertAmounts(answer.DocumentaryRisk!, new SalesPartyRiskAmountV1(Try, 110m));
        AssertAmounts(answer.DocumentaryRiskCovering!, new SalesPartyRiskAmountV1(Try, 110m));
    }

    [Fact]
    public async Task A_linked_KarsiliksizEvrak_item_is_left_out_of_the_pool_of_the_unlinked_cheques()
    {
        var opening = Dishonoured("50.00", new DateOnly(2026, 9, 1), openingStatus: (int)CustomerInstrumentStatus.Bounced);
        var item = Row("50.00", "50.00");
        item.SourceKind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable;
        var plain = Dishonoured("40.00", new DateOnly(2026, 11, 1));
        await using var run = await Run.CreateAsync([item], payments: [], instruments: [opening, plain]);
        await using (var db = run.Context(Seeded()))
        {
            db.OpenItemOpeningBatchLines.Add(new FinanceOpenItemOpeningBatchLineRow
            {
                CompanyId = Company, BatchId = Guid.NewGuid(), LineNumber = 2, SourceSystem = "MIKRO", SourceId = "KE-1",
                PartyCodeAsWritten = "CAR-SNT", PartyCode = "CAR-SNT", LegalName = "SENTETIK", PartyId = Party, CompanyAccountId = Account,
                ItemKind = FinanceOpenItemOpeningBatchFormatV1.ItemDishonouredInstrument,
                OpenItemSourceKind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable, DocumentNumber = "SENTETIK-KE-1",
                DocumentDate = new DateOnly(2026, 9, 1), DueOn = new DateOnly(2026, 10, 20), CurrencyId = Try, CurrencyCode = "TRY",
                OriginalAmountText = "50.00", OutstandingAmountText = "50.00", OpenItemId = item.Id, LinkedInstrumentId = opening.Id,
            });
            await db.SaveChangesAsync();
        }

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        // The linked cheque keeps its 50; the plain one has no other receivable: 0.
        AssertAmounts(answer.DocumentaryRisk!, new SalesPartyRiskAmountV1(Try, 50m));
    }

    // ---- SINAN-CEVAP 7708109041 ("Açılış ve canlı aynı davranır"): one pool for linked and live dishonoured instruments ----

    /// <summary>A SENTETIK opening bounced cheque and its linked KarsiliksizEvrak item (document = item = face).</summary>
    private static async Task<(CustomerInstrumentRow Cheque, FinanceOpenItemRow Item)> KarsiliksizEvrakAsync(Run run, string amount,
        string outstanding)
    {
        var cheque = Dishonoured(amount, new DateOnly(2026, 9, 1), openingStatus: (int)CustomerInstrumentStatus.Bounced);
        var item = Row(amount, outstanding);
        item.SourceKind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable;
        await using var db = run.Context(Seeded());
        db.CustomerInstruments.Add(cheque);
        db.OpenItems.Add(item);
        db.OpenItemOpeningBatchLines.Add(new FinanceOpenItemOpeningBatchLineRow
        {
            CompanyId = Company, BatchId = Guid.NewGuid(), LineNumber = 2, SourceSystem = "MIKRO", SourceId = $"KE-{Guid.NewGuid():N}",
            PartyCodeAsWritten = "CAR-SNT", PartyCode = "CAR-SNT", LegalName = "SENTETIK", PartyId = Party, CompanyAccountId = Account,
            ItemKind = FinanceOpenItemOpeningBatchFormatV1.ItemDishonouredInstrument,
            OpenItemSourceKind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable, DocumentNumber = "SENTETIK-KE-H",
            DocumentDate = new DateOnly(2026, 9, 1), DueOn = new DateOnly(2026, 10, 20), CurrencyId = Try, CurrencyCode = "TRY",
            OriginalAmountText = amount, OutstandingAmountText = outstanding, OpenItemId = item.Id, LinkedInstrumentId = cheque.Id,
        });
        await db.SaveChangesAsync();
        return (cheque, item);
    }

    /// <summary>An instrument whose receivable the opening closed, bounced live, and its re-opened receivable item.</summary>
    private static (CustomerInstrumentRow Cheque, FinanceOpenItemRow Item) Reopened(string amount, string outstanding, DateOnly bouncedOn)
    {
        var cheque = Dishonoured(amount, bouncedOn, openingStatus: (int)CustomerInstrumentStatus.InPortfolio);
        var item = Row(amount, outstanding);
        item.SourceKind = FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable;
        item.SourceId = cheque.Id;
        return (cheque, item);
    }

    private static CustomerInstrumentRow Portfolio(string amount, Guid? currency = null) =>
        Dishonoured(amount, new DateOnly(2026, 11, 1), currency: currency, status: CustomerInstrumentStatus.InPortfolio);

    [Theory]
    [InlineData("100.00", "0")]
    [InlineData("60.00", "40")]
    public async Task A_covering_portfolio_cheque_takes_its_receivable_out_of_an_opening_KarsiliksizEvrak_cheques_risk(
        string portfolio, string linkedCounts)
    {
        // Golden: KarsiliksizEvrak item 100, its opening bounced cheque 100, portfolio cheque 100 -> 100 (it was 200).
        await using var run = await Run.CreateAsync([], payments: [], instruments: [Portfolio(portfolio)]);
        var (cheque, _) = await KarsiliksizEvrakAsync(run, "100.00", "100.00");

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        AssertAmounts(answer.OpenReceivables, new SalesPartyRiskAmountV1(Try, 100m));
        AssertAmounts(answer.DocumentaryRisk!, new SalesPartyRiskAmountV1(Try, 100m));
        AssertAmounts(answer.DocumentaryRiskCovering!, new SalesPartyRiskAmountV1(Try, 100m));
        Assert.Equal([(cheque.Id, linkedCounts)], await PerChequeAsync(run, cheque.Id));
    }

    [Fact]
    public async Task A_covering_portfolio_cheque_takes_its_receivable_out_of_a_reopened_opening_cheques_risk()
    {
        var (cheque, item) = Reopened("100.00", "100.00", new DateOnly(2026, 12, 1));
        await using var run = await Run.CreateAsync([item], payments: [], instruments: [cheque, Portfolio("100.00")]);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        AssertAmounts(answer.DocumentaryRisk!, new SalesPartyRiskAmountV1(Try, 100m));
        AssertAmounts(answer.DocumentaryRiskCovering!, new SalesPartyRiskAmountV1(Try, 100m));
        Assert.Equal([(cheque.Id, "0")], await PerChequeAsync(run, cheque.Id));
    }

    [Fact]
    public async Task Without_covering_every_dishonoured_cheque_counts_what_it_counted_before_even_against_an_older_unlinked_one()
    {
        // #1376 follow-up counter-example (a): plain live A (older, 100) and opening-closed B (newer, reopened item 100), no
        // invoice, no covering. Before: A 0, B 100. Linked first keeps it so (one mixed order would give A 100, B 0).
        var plain = Dishonoured("100.00", new DateOnly(2026, 12, 1));
        var (cheque, item) = Reopened("100.00", "100.00", new DateOnly(2026, 12, 5));
        await using var run = await Run.CreateAsync([item], payments: [], instruments: [plain, cheque]);

        Assert.Equal([(plain.Id, "0"), (cheque.Id, "100")], await PerChequeAsync(run, plain.Id, cheque.Id));
        // With an invoice of 50 the unlinked one gets that (the pool U), the linked one still its own 100.
        var (cheque2, item2) = Reopened("100.00", "70.00", new DateOnly(2026, 12, 5));
        var plain2 = Dishonoured("100.00", new DateOnly(2026, 12, 1));
        await using var withInvoice = await Run.CreateAsync([item2, Row("50.00", "50.00")], payments: [], instruments: [plain2, cheque2]);
        Assert.Equal([(plain2.Id, "50"), (cheque2.Id, "70")], await PerChequeAsync(withInvoice, plain2.Id, cheque2.Id));
    }

    [Fact]
    public async Task A_linked_cheque_whose_item_moved_away_by_a_balance_transfer_still_counts_its_remaining()
    {
        // #1376 follow-up counter-example (b): the re-opened item was transferred to a successor (this account's share 0); the
        // cheque stays here at face − collected (100), exactly as before; a live unlinked one has no receivable here (0).
        var (cheque, item) = Reopened("100.00", "100.00", new DateOnly(2026, 12, 5));
        var plain = Dishonoured("40.00", new DateOnly(2026, 12, 1));
        await using var run = await Run.CreateAsync([item], payments: [], instruments: [cheque, plain], assignments:
        [
            new FinancePartyBalanceAssignmentRow
            {
                CompanyId = Company, Kind = FinanceBalanceAssignmentKinds.OpenItem, SourceId = item.Id, OriginalPartyId = Party,
                OriginalAccountId = Account, CurrentPartyId = Guid.NewGuid(), CurrentAccountId = Guid.NewGuid(), CurrencyId = Try,
                AvailableAmountText = "100.00", LastTransferId = Guid.NewGuid(), Version = 1,
            },
        ]);

        Assert.Equal([(cheque.Id, "100"), (plain.Id, "0")], await PerChequeAsync(run, cheque.Id, plain.Id));
    }

    private static FinancePartyBalanceAssignmentRow MovedAway(FinanceOpenItemRow item, string moved) => new()
    {
        CompanyId = Company, Kind = FinanceBalanceAssignmentKinds.OpenItem, SourceId = item.Id, OriginalPartyId = Party,
        OriginalAccountId = Account, CurrentPartyId = Guid.NewGuid(), CurrentAccountId = Guid.NewGuid(), CurrencyId = Try,
        AvailableAmountText = moved, LastTransferId = Guid.NewGuid(), Version = 1,
    };

    /// <summary>
    /// #1384 review A P2-1 and SINAN-CEVAP 7709839625 item 1 ("Karşılanmasın, risk tam kalsın"): the part of a linked cheque's
    /// item a balance transfer moved to another customer is not this customer's receivable, so this account's portfolio cheque
    /// never covers it — that part counts whole (r − s), only this account's share s is pooled.
    /// </summary>
    [Theory]
    [InlineData("100.00", "100", "200")]
    [InlineData("40.00", "40", "140")]
    public async Task A_portfolio_cheque_never_covers_the_part_of_a_linked_cheques_item_moved_to_another_customer(string moved,
        string linkedCounts, string documentary)
    {
        // Re-opened 100 (all moved: 100 / 40 moved, 60 here) + portfolio 100 on this account.
        var (cheque, item) = Reopened("100.00", "100.00", new DateOnly(2026, 12, 5));
        await using var run = await Run.CreateAsync([item], payments: [], instruments: [cheque, Portfolio("100.00")],
            assignments: [MovedAway(item, moved)]);

        Assert.Equal([(cheque.Id, linkedCounts)], await PerChequeAsync(run, cheque.Id));
        AssertAmounts((await run.Port(Company).ReadPartyRiskAsync(Party, Account)).DocumentaryRisk!,
            new SalesPartyRiskAmountV1(Try, decimal.Parse(documentary, System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// SINAN-CEVAP 7709839625 item 1 for an UNLINKED live cheque: its pool U is this account's share of the open items, so a
    /// transferred receivable is not in it and a portfolio cheque of this account can only take this account's own part.
    /// Proof: with or without the portfolio cheque, a fully transferred invoice leaves the bounced cheque at 0 (that is the
    /// open-receivable cap of 7697199223 item 3 — U is 0 — not covering); with 60 here and 40 moved, a portfolio 50 takes
    /// only from the 60.
    /// </summary>
    [Fact]
    public async Task A_portfolio_cheque_never_covers_a_transferred_receivable_for_an_unlinked_live_cheque_either()
    {
        var invoice = Row("100.00", "100.00");
        var bounced = Dishonoured("100.00", new DateOnly(2026, 12, 1));
        await using (var withCover = await Run.CreateAsync([invoice], payments: [], instruments: [bounced, Portfolio("100.00")],
            assignments: [MovedAway(invoice, "100.00")]))
        {
            Assert.Equal([(bounced.Id, "0")], await PerChequeAsync(withCover, bounced.Id));
        }

        var invoice2 = Row("100.00", "100.00");
        var bounced2 = Dishonoured("100.00", new DateOnly(2026, 12, 1));
        await using (var without = await Run.CreateAsync([invoice2], payments: [], instruments: [bounced2],
            assignments: [MovedAway(invoice2, "100.00")]))
        {
            Assert.Equal([(bounced2.Id, "0")], await PerChequeAsync(without, bounced2.Id));
        }

        var invoice3 = Row("100.00", "100.00");
        var bounced3 = Dishonoured("100.00", new DateOnly(2026, 12, 1));
        await using (var partly = await Run.CreateAsync([invoice3], payments: [], instruments: [bounced3, Portfolio("50.00")],
            assignments: [MovedAway(invoice3, "40.00")]))
        {
            Assert.Equal([(bounced3.Id, "10")], await PerChequeAsync(partly, bounced3.Id));
        }

        var invoice4 = Row("100.00", "100.00");
        var bounced4 = Dishonoured("100.00", new DateOnly(2026, 12, 1));
        await using var partlyNoCover = await Run.CreateAsync([invoice4], payments: [], instruments: [bounced4],
            assignments: [MovedAway(invoice4, "40.00")]);
        Assert.Equal([(bounced4.Id, "60")], await PerChequeAsync(partlyNoCover, bounced4.Id));
    }

    [Fact]
    public async Task Covering_comes_off_the_linked_ones_first_and_the_live_ones_share_what_is_left_oldest_first()
    {
        // Invoice 50, reopened B (newer) remaining 100, plain A (older) 100, portfolio 30: pool = 50 + 100 − 30 = 120;
        // linked first: B 100; then A 20. Without the portfolio cheque: B 100, A 50.
        var plain = Dishonoured("100.00", new DateOnly(2026, 12, 1));
        var (cheque, item) = Reopened("100.00", "100.00", new DateOnly(2026, 12, 5));
        await using var run = await Run.CreateAsync([item, Row("50.00", "50.00")], payments: [],
            instruments: [plain, cheque, Portfolio("30.00")]);
        Assert.Equal([(cheque.Id, "100"), (plain.Id, "20")], await PerChequeAsync(run, cheque.Id, plain.Id));
        // Two linked ones: the older takes first.
        var (older, olderItem) = Reopened("60.00", "60.00", new DateOnly(2026, 12, 2));
        var (newer, newerItem) = Reopened("50.00", "50.00", new DateOnly(2026, 12, 6));
        await using var two = await Run.CreateAsync([olderItem, newerItem], payments: [], instruments: [newer, older, Portfolio("40.00")]);
        Assert.Equal([(older.Id, "60"), (newer.Id, "10")], await PerChequeAsync(two, older.Id, newer.Id));
    }

    [Fact]
    public async Task Another_currency_or_an_endorsed_cheque_never_takes_a_linked_cheques_receivable()
    {
        var endorsedCheque = Dishonoured("100.00", new DateOnly(2026, 11, 1), status: CustomerInstrumentStatus.Endorsed);
        endorsedCheque.EndorseePartyId = Guid.NewGuid();
        endorsedCheque.EndorseeCompanyAccountId = Guid.NewGuid();
        await using var run = await Run.CreateAsync([], payments: [], instruments: [Portfolio("100.00", Usd), endorsedCheque]);
        var (cheque, _) = await KarsiliksizEvrakAsync(run, "100.00", "100.00");

        Assert.Equal([(cheque.Id, "100")], await PerChequeAsync(run, cheque.Id));
    }

    [Fact]
    public async Task An_opening_bounced_cheque_left_unlinked_keeps_its_whole_face_value_without_an_open_receivable()
    {
        // README P2-e3 (#1325 review B P3-1): an opening instrument the receivables file did not link stays at its full risk;
        // the open-receivable cap of SINAN-CEVAP 7697199223 item 3 is for live dishonoured instruments only.
        await using var run = await Run.CreateAsync([], payments: [],
            instruments: [Dishonoured("70.00", new DateOnly(2026, 9, 1), openingStatus: (int)CustomerInstrumentStatus.Bounced)]);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        AssertAmounts(answer.DocumentaryRisk!, new SalesPartyRiskAmountV1(Try, 70m));
        AssertAmounts(answer.DocumentaryRiskCovering!, new SalesPartyRiskAmountV1(Try, 70m));
    }

    [Fact]
    public async Task A_dishonoured_opening_closed_instrument_counts_its_face_value_less_what_its_reopened_item_collected()
    {
        // SINAN-CEVAP 7696971544 item 1: reopened item 100, 40 collected -> 60, documentary and covering.
        var opening = Dishonoured("100.00", new DateOnly(2026, 11, 5), openingStatus: (int)CustomerInstrumentStatus.AtBankForCollection);
        var reopened = Row("100.00", "60.00");
        reopened.SourceKind = FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable;
        reopened.SourceId = opening.Id;
        await using var run = await Run.CreateAsync([reopened], payments: [], instruments: [opening]);

        var answer = await run.Port(Company).ReadPartyRiskAsync(Party, Account);

        AssertAmounts(answer.OpenReceivables, new SalesPartyRiskAmountV1(Try, 60m));
        AssertAmounts(answer.DocumentaryRisk!, new SalesPartyRiskAmountV1(Try, 60m));
        AssertAmounts(answer.DocumentaryRiskCovering!, new SalesPartyRiskAmountV1(Try, 60m));
    }

    /// <summary>The amount each named cheque counts, from the one shared rule (in the order the ids are given).</summary>
    private static async Task<List<(Guid, string)>> PerChequeAsync(Run run, params Guid[] ids)
    {
        await using var db = run.Context(Seeded());
        var counted = await FinanceSalesPartyRiskReadPortV1.DocumentaryInstrumentsAsync(db, Company, Party, Account,
            CancellationToken.None);
        Assert.NotNull(counted);
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        return [.. ids.Select(id => (id, decimal.Parse(counted!.Single(row => row.Id == id).Amount.Text, culture).ToString("0.##", culture)))];
    }

    private static CompanyContext Seeded()
    {
        var company = new CompanyContext();
        company.Set(Company);
        return company;
    }

    private static FinanceOpenItemRow Row(string original, string outstanding, int status = FinanceOpenItemStatuses.Open,
        Guid? currency = null, Guid? party = null, Guid? account = null, Guid? company = null) => new()
    { Direction = FinanceOpenItemDirectionCodes.Receivable,
        Id = Guid.NewGuid(),
        CompanyId = company ?? Company,
        SourceKind = "official.invoice-installment.v1",
        SourceId = Guid.NewGuid(),
        SourceLineId = Guid.NewGuid(),
        SourceVersion = "invoice:v1",
        SourceBatchId = Guid.NewGuid(),
        SourceBatchVersion = "batch:v1",
        SourceBatchChecksum = new string('a', 64),
        PartyId = party ?? Party,
        CompanyAccountId = account ?? Account,
        CurrencyId = currency ?? Try,
        OriginalAmountText = original,
        OutstandingAmountText = outstanding,
        DueOn = new DateOnly(2026, 11, 1),
        Status = status,
        Version = 1,
        CreatedBy = "SENTETIK-seed",
        CreatedAtUtc = new DateTimeOffset(2026, 10, 27, 9, 0, 0, TimeSpan.Zero),
        UpdatedBy = "SENTETIK-seed",
        UpdatedAtUtc = new DateTimeOffset(2026, 10, 27, 9, 0, 0, TimeSpan.Zero),
    };

    private static MoneyEventRow Payment(Guid sourceId, string amount, int kind = MoneyEventKinds.ManualBankReceiptRecorded,
        Guid? currency = null, Guid? party = null, Guid? company = null) => new()
    {
        Id = Guid.NewGuid(),
        CompanyId = company ?? Company,
        SourceId = sourceId,
        Kind = kind,
        PartyId = party ?? Party,
        CompanyAccountId = Account,
        TreasuryAccountId = Guid.NewGuid(),
        CurrencyId = currency ?? Try,
        AmountText = amount,
        ProfileId = "SENTETIK-profile",
        ProfileVersion = "1",
        OccurredOn = new DateOnly(2026, 10, 27),
        RecordedAtUtc = new DateTimeOffset(2026, 10, 27, 9, 0, 0, TimeSpan.Zero),
        RecordedBy = "SENTETIK-seed",
        CorrelationId = "SENTETIK-correlation",
    };

    private static OutgoingMoneyEventRow Outgoing(string amount, Guid? currency = null, Guid? party = null, Guid? company = null) => new()
    {
        Id = Guid.NewGuid(),
        CompanyId = company ?? Company,
        PaymentId = Guid.NewGuid(),
        PartyId = party ?? Party,
        CompanyAccountId = Account,
        TreasuryAccountId = Guid.NewGuid(),
        CurrencyId = currency ?? Try,
        AmountText = amount,
        ProfileId = "SENTETIK-profile",
        ProfileVersion = "1",
        OccurredOn = new DateOnly(2026, 10, 27),
        RecordedAtUtc = new DateTimeOffset(2026, 10, 27, 11, 0, 0, TimeSpan.Zero),
        RecordedBy = "SENTETIK-seed",
        CorrelationId = "SENTETIK-correlation",
    };

    private static OutgoingMoneyEventReversalRow PaymentReversal(OutgoingMoneyEventRow original) => new()
    {
        Id = Guid.NewGuid(),
        CompanyId = original.CompanyId,
        PaymentId = original.PaymentId,
        OriginalEventId = original.Id,
        ProposalId = Guid.NewGuid(),
        PartyId = original.PartyId,
        CompanyAccountId = original.CompanyAccountId,
        TreasuryAccountId = original.TreasuryAccountId,
        CurrencyId = original.CurrencyId,
        AmountText = original.AmountText,
        ProfileId = original.ProfileId,
        ProfileVersion = original.ProfileVersion,
        OccurredOn = new DateOnly(2026, 10, 28),
        RecordedAtUtc = new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero),
        RecordedBy = "SENTETIK-checker",
        CorrelationId = "SENTETIK-correlation",
    };

    private static FinanceSourceAllocationStateRow State(Guid sourceId, string original, string unallocated, Guid? currency = null) => new()
    {
        CompanyId = Company,
        SourceId = sourceId,
        CurrencyId = currency ?? Try,
        OriginalAmountText = original,
        UnallocatedAmountText = unallocated,
        Version = 2,
        UpdatedBy = "SENTETIK-seed",
        UpdatedAtUtc = new DateTimeOffset(2026, 10, 27, 9, 0, 0, TimeSpan.Zero),
    };

    private static ReversalProposalRow Reversal(Guid originalSourceId, bool approved) => new()
    {
        Id = Guid.NewGuid(),
        CompanyId = Company,
        OriginalSourceId = originalSourceId,
        OccurredOn = new DateOnly(2026, 10, 27),
        Reason = "SENTETIK ters kayıt",
        Status = approved ? ReversalProposalStatuses.Approved : ReversalProposalStatuses.Pending,
        ProposedBy = "SENTETIK-maker",
        ProposedAtUtc = new DateTimeOffset(2026, 10, 27, 9, 0, 0, TimeSpan.Zero),
        DecidedBy = approved ? "SENTETIK-checker" : null,
        DecidedAtUtc = approved ? new DateTimeOffset(2026, 10, 27, 10, 0, 0, TimeSpan.Zero) : null,
        ReversalSourceId = approved ? Guid.NewGuid() : null,
        Version = approved ? 2 : 1,
    };

    private static PartyCreditLimitRow Limit(PartyCreditLimitStatus status, string? amount, long? revision = null,
        Guid? party = null, Guid? account = null, Guid? company = null)
    {
        var at = new DateTimeOffset(2026, 11, 12, 9, 0, 0, TimeSpan.Zero);
        var decided = status is PartyCreditLimitStatus.Approved or PartyCreditLimitStatus.Rejected
            || (status == PartyCreditLimitStatus.Superseded && revision is not null);
        return new PartyCreditLimitRow
        {
            Id = Guid.NewGuid(),
            CompanyId = company ?? Company,
            PartyId = party ?? Party,
            CompanyAccountId = account ?? Account,
            Kind = amount is null ? FinancePartyCreditLimitService.RemoveKind : FinancePartyCreditLimitService.SetKind,
            CurrencyId = amount is null ? null : Try,
            AmountText = amount,
            Status = (int)status + 1,
            IsDirect = false,
            BaseRevision = revision is null ? 0 : revision.Value - 1,
            AccountRevision = revision,
            Version = status == PartyCreditLimitStatus.Proposed ? 1 : 2,
            ProposedBy = "SENTETIK-proposer",
            ProposedAtUtc = at,
            DecidedBy = decided ? "SENTETIK-approver" : null,
            DecidedAtUtc = decided ? at : null,
            RejectionReason = status == PartyCreditLimitStatus.Rejected ? "SENTETIK neden" : null,
            SupersededAtUtc = status == PartyCreditLimitStatus.Superseded ? at : null,
            UpdatedAtUtc = at,
        };
    }

    [Fact]
    public async Task The_collateral_is_the_held_received_collaterals_in_force_weighted_by_the_Settings_rate_and_fails_closed_without_it()
    {
        // API-85b (FNS-D31): 1000 TRY at 80% and 200.10 TRY at 50% in force; 40 USD at 80%. A superseded revision, a
        // release, a collateral not yet in force, a given one, another account's and another company's never count.
        var guarantee = Guid.NewGuid();
        var mortgage = Guid.NewGuid();
        await using var run = await Run.CreateAsync([], [], limits: null, collaterals:
        [
            Collateral(guarantee, Try, "1000"),
            Collateral(mortgage, Try, "200.10"),
            Collateral(guarantee, Usd, "40"),
            Collateral(guarantee, Try, "999", status: FinancePartyCollateralService.Superseded),
            Collateral(guarantee, Try, "999", kind: FinancePartyCollateralService.ReleaseKind),
            Collateral(guarantee, Try, "999", from: Today.AddDays(1)),
            Collateral(guarantee, Try, "999", until: Today.AddDays(-1)),
            Collateral(guarantee, Try, "999", direction: FinancePartyCollateralService.Given),
            Collateral(guarantee, Try, "999", account: Guid.NewGuid()),
            Collateral(guarantee, Try, "999", company: OtherCompany),
        ]);

        var answer = await run.Port(Company, new RateCatalog(
            new FinanceCollateralTypeCatalogItem(guarantee, "SENTETIK-K", "SENTETIK kefalet", true, "80", "1", false),
            new FinanceCollateralTypeCatalogItem(mortgage, "SENTETIK-I", "SENTETIK ipotek", true, "50", "1", false)))
            .ReadPartyRiskAsync(Party, Account);

        Assert.Equal((SalesPartyRiskFigureStateV1.Available, FinanceSalesPartyRiskReadPortV1.CollateralSource, (bool?)null,
                (string?)null),
            (answer.Collateral.State, answer.Collateral.Source, answer.Collateral.IncludesTax, answer.Collateral.ReasonCode));
        // Exact, per currency, never converted; ordered by currency identity.
        Assert.Equal([new SalesPartyRiskAmountV1(Try, 900.05m), new SalesPartyRiskAmountV1(Usd, 32m)], answer.Collateral.Amounts);
        Assert.False(run.Db.ChangeTracker.HasChanges());

        // Without a Settings catalog (the registered default today): unavailable, never an assumed rate.
        var closed = await run.Port(Company).ReadPartyRiskAsync(Party, Account);
        Assert.Equal((SalesPartyRiskFigureStateV1.Unavailable, FinancePartyCollateralFigures.TypeRateUnavailable),
            (closed.Collateral.State, closed.Collateral.ReasonCode));
        Assert.Empty(closed.Collateral.Amounts);
    }

    [Fact]
    public async Task A_held_collateral_naming_another_party_on_the_account_makes_the_collateral_unavailable()
    {
        await using var run = await Run.CreateAsync([], [], collaterals:
            [Collateral(Guid.NewGuid(), Try, "100", party: Guid.NewGuid())]);

        var answer = await run.Port(Company, new RateCatalog()).ReadPartyRiskAsync(Party, Account);

        Assert.Equal((SalesPartyRiskFigureStateV1.Unavailable, FinancePartyCollateralFigures.CollateralUnreadable),
            (answer.Collateral.State, answer.Collateral.ReasonCode));
    }

    private static readonly DateOnly Today = new(2026, 11, 15);

    private static PartyCollateralRow Collateral(Guid type, Guid currency, string amount, Guid? company = null,
        Guid? party = null, Guid? account = null, int status = FinancePartyCollateralService.Effective,
        int kind = FinancePartyCollateralService.RecordKind, int direction = FinancePartyCollateralService.Received,
        DateOnly? from = null, DateOnly? until = null)
    {
        var at = new DateTimeOffset(2026, 11, 1, 9, 0, 0, TimeSpan.Zero);
        return new PartyCollateralRow
        {
            Id = Guid.NewGuid(),
            CompanyId = company ?? Company,
            CollateralId = Guid.NewGuid(),
            Revision = 1,
            Direction = direction,
            SourceKind = FinancePartyCollateralService.ManualEntry,
            PartyId = party ?? Party,
            CompanyAccountId = account ?? Account,
            Kind = kind,
            CollateralTypeId = type,
            CollateralTypeVersion = "1",
            CurrencyId = currency,
            AmountText = amount,
            ValidFrom = from ?? Today.AddDays(-10),
            ValidUntil = until,
            Status = status,
            Version = 1,
            RecordedBy = "SENTETIK-recorder",
            RecordedAtUtc = at,
            SupersededAtUtc = status == FinancePartyCollateralService.Superseded ? at : null,
            UpdatedAtUtc = at,
        };
    }

    private sealed class RateCatalog(params FinanceCollateralTypeCatalogItem[] items) : IFinanceCollateralTypeCatalogReader
    {
        public Task<FinanceCollateralTypeCatalogAnswer> ListAsync(Guid companyId, DateOnly asOf,
            CancellationToken cancellationToken) =>
            Task.FromResult(new FinanceCollateralTypeCatalogAnswer(FinanceCollateralTypeCatalogState.Available, items));
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 15, 9, 0, 0, TimeSpan.Zero);
    }

    private sealed class Run : IAsyncDisposable
    {
        private readonly string _database = $"party-risk-{Guid.NewGuid():N}";
        public FinanceDbContext Db { get; private set; } = null!;

        public static Task<Run> CreateAsync(params FinanceOpenItemRow[] rows) => CreateAsync(rows, [], [], []);

        public static async Task<Run> CreateAsync(FinanceOpenItemRow[] rows, MoneyEventRow[] payments,
            FinanceSourceAllocationStateRow[]? states = null, ReversalProposalRow[]? reversals = null,
            OutgoingMoneyEventRow[]? outgoing = null, OutgoingMoneyEventReversalRow[]? paymentReversals = null,
            PartyCreditLimitRow[]? limits = null, PartyCollateralRow[]? collaterals = null,
            FinancePartyBalanceAssignmentRow[]? assignments = null, FinancePaymentAllocationStateRow[]? paymentStates = null,
            CustomerInstrumentRow[]? instruments = null, GivenInstrumentRow[]? given = null)
        {
            var run = new Run();
            var companies = rows.Select(row => row.CompanyId).Concat(payments.Select(row => row.CompanyId))
                .Concat((outgoing ?? []).Select(row => row.CompanyId)).Concat((limits ?? []).Select(row => row.CompanyId))
                .Concat((collaterals ?? []).Select(row => row.CompanyId)).Append(Company).Distinct();
            foreach (var company in companies)
            {
                var seed = new CompanyContext();
                seed.Set(company);
                await using var db = run.Context(seed);
                db.OpenItems.AddRange(rows.Where(row => row.CompanyId == company));
                db.MoneyEvents.AddRange(payments.Where(row => row.CompanyId == company));
                db.SourceAllocationStates.AddRange((states ?? []).Where(row => row.CompanyId == company));
                db.ReversalProposals.AddRange((reversals ?? []).Where(row => row.CompanyId == company));
                db.OutgoingMoneyEvents.AddRange((outgoing ?? []).Where(row => row.CompanyId == company));
                db.OutgoingMoneyEventReversals.AddRange((paymentReversals ?? []).Where(row => row.CompanyId == company));
                db.PartyCreditLimits.AddRange((limits ?? []).Where(row => row.CompanyId == company));
                db.PartyCollaterals.AddRange((collaterals ?? []).Where(row => row.CompanyId == company));
                db.PartyBalanceAssignments.AddRange((assignments ?? []).Where(row => row.CompanyId == company));
                db.PaymentAllocationStates.AddRange((paymentStates ?? []).Where(row => row.CompanyId == company));
                db.CustomerInstruments.AddRange((instruments ?? []).Where(row => row.CompanyId == company));
                db.GivenInstruments.AddRange((given ?? []).Where(row => row.CompanyId == company));
                await db.SaveChangesAsync();
            }

            return run;
        }

        public FinanceSalesPartyRiskReadPortV1 Port(Guid company)
        {
            var context = new CompanyContext();
            context.Set(company);
            Db = Context(context);
            return new FinanceSalesPartyRiskReadPortV1(Db, context);
        }

        public FinanceSalesPartyRiskReadPortV1 Port(Guid company, IFinanceCollateralTypeCatalogReader catalog)
        {
            var context = new CompanyContext();
            context.Set(company);
            Db = Context(context);
            return new FinanceSalesPartyRiskReadPortV1(Db, context, catalog, new FixedClock());
        }

        public FinanceDbContext Context(ICompanyContext company) => new(
            new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(_database).Options, company);

        public async ValueTask DisposeAsync()
        {
            if (Db is not null)
            {
                await Db.DisposeAsync();
            }
        }
    }

    private static void AssertAmounts(SalesPartyRiskFigureV1 figure, params SalesPartyRiskAmountV1[] expected) =>
        Assert.Equal(expected.OrderBy(amount => amount.CurrencyId), figure.Amounts.OrderBy(amount => amount.CurrencyId));

}
