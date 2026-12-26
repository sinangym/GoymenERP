using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// The first-release party ledger (cari hesap ekstresi) over facts written by the REAL receipt, reversal, portfolio and
/// allocation services, in memory: an admitted open item, a recorded receipt (its Record replayed), its FIN-T06
/// reversal, a recorded payment's outgoing event, a cheque collection distributed by F-03 to the open item, a second
/// currency, a draft, another party and another company. Only recorded facts are rows, each once; the reversal is its
/// own row; the allocation is no row; the balance runs from zero (OPEN-018) per currency; amounts are redacted without
/// the amount grant. SENTETIK / NOT_ENV; the SQL evidence is <c>FinancePartyLedgerSqlServerRelationalAcceptanceTests</c>.
/// </summary>
public sealed partial class PartyLedgerServiceTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OtherCompany = Guid.Parse("99999999-9999-4999-8999-999999999999");
    private static readonly Guid Currency = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Usd = Guid.Parse("23232323-2323-4232-8232-232323232323");
    private static readonly Guid Bank = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid Party = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid Account = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid Profile = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private const string Operation = "SENTETIK-operation";
    private static readonly DateOnly From = new(2026, 9, 1);
    private static readonly DateOnly To = new(2026, 9, 30);

    [Fact]
    public async Task Only_recorded_facts_are_rows_each_once_with_the_reversal_as_its_own_row_and_a_balance_from_zero()
    {
        await using var run = new Run();
        var facts = await run.SeedStoryAsync();

        PartyLedgerResult result;
        await using (var reader = run.Ledger("reader", Company))
        {
            result = await reader.Service.ReadAuthorizedAsync(reader.Context, Request(), CancellationToken.None);
        }

        Assert.Equal(PartyLedgerOutcome.Found, result.Outcome);
        var ledger = result.Ledger!;
        Assert.Equal((Company, Party, Account, From, To, PartyLedgerCarryForward.NoneOpen018),
            (ledger.CompanyId, ledger.PartyId, ledger.CompanyAccountId, ledger.From, ledger.To, ledger.CarryForward));
        Assert.Equal([Currency, Usd], ledger.Currencies.Select(currency => currency.CurrencyId).Order().ToArray());

        var tl = ledger.Currencies.Single(currency => currency.CurrencyId == Currency);
        Assert.Equal(
            [
                (PartyLedgerEntryKind.OpenItem, new DateOnly(2026, 9, 11), PartyLedgerSide.Debit, "1000.00", PartyLedgerBalanceSide.Debit, "1000.00", facts.OpenItem),
                (PartyLedgerEntryKind.ManualReceipt, new DateOnly(2026, 9, 15), PartyLedgerSide.Credit, "400.00", PartyLedgerBalanceSide.Debit, "600.00", facts.Receipt),
                (PartyLedgerEntryKind.ManualReceiptReversal, new DateOnly(2026, 9, 20), PartyLedgerSide.Debit, "400.00", PartyLedgerBalanceSide.Debit, "1000.00", facts.Reversal),
                (PartyLedgerEntryKind.ManualBankPayment, new DateOnly(2026, 9, 22), PartyLedgerSide.Debit, "50.00", PartyLedgerBalanceSide.Debit, "1050.00", facts.Payment),
                (PartyLedgerEntryKind.CustomerInstrumentCollection, new DateOnly(2026, 9, 25), PartyLedgerSide.Credit, "1200.00", PartyLedgerBalanceSide.Credit, "150.00", facts.Collection),
            ],
            tl.Entries.Select(entry => (entry.Kind, entry.OccurredOn, entry.Side, entry.Amount.Money!.Amount,
                entry.RunningBalance.Side!.Value, entry.RunningBalance.Amount.Money!.Amount, entry.SourceId)).ToArray());
        Assert.Equal(("1450.00", "1600.00", PartyLedgerBalanceSide.Credit, "150.00"),
            (tl.DebitTotal.Money!.Amount, tl.CreditTotal.Money!.Amount, tl.ClosingBalance.Side!.Value,
                tl.ClosingBalance.Amount.Money!.Amount));

        // Each row links to what opens it: the reversal to its original, the collection to its cheque, the open item to
        // its official document and due date.
        var reversal = tl.Entries.Single(entry => entry.Kind == PartyLedgerEntryKind.ManualReceiptReversal);
        Assert.Equal(facts.Receipt, reversal.ReversesSourceId);
        Assert.Equal(facts.Instrument, tl.Entries.Single(entry => entry.Kind == PartyLedgerEntryKind.CustomerInstrumentCollection).InstrumentId);
        var openItem = tl.Entries.Single(entry => entry.Kind == PartyLedgerEntryKind.OpenItem);
        Assert.Equal((facts.Document, (DateOnly?)new DateOnly(2026, 10, 10)), (openItem.DocumentId, openItem.DueOn));
        Assert.All(tl.Entries, entry => Assert.Equal(entry.Amount.Money!.CurrencyId, Currency));

        // OPEN-012: the second currency has its own rows and balance; nothing is converted or added across.
        var usd = ledger.Currencies.Single(currency => currency.CurrencyId == Usd);
        var usdRow = Assert.Single(usd.Entries);
        Assert.Equal((PartyLedgerEntryKind.ManualReceipt, "75.5", PartyLedgerBalanceSide.Credit, "75.5"),
            (usdRow.Kind, usdRow.Amount.Money!.Amount, usd.ClosingBalance.Side!.Value, usd.ClosingBalance.Amount.Money!.Amount));
        Assert.Equal(("0.0", "75.5"), (usd.DebitTotal.Money!.Amount, usd.CreditTotal.Money!.Amount));
    }

    [Fact]
    public async Task The_range_starts_from_zero_with_nothing_carried_in_and_reopening_answers_the_same()
    {
        await using var run = new Run();
        await run.SeedStoryAsync();

        PartyLedgerView first;
        PartyLedgerView reopened;
        await using (var reader = run.Ledger("reader", Company))
        {
            first = (await reader.Service.ReadAuthorizedAsync(reader.Context,
                Request(new DateOnly(2026, 9, 16), new DateOnly(2026, 9, 24)), CancellationToken.None)).Ledger!;
        }

        await using (var again = run.Ledger("reader", Company))
        {
            reopened = (await again.Service.ReadAuthorizedAsync(again.Context,
                Request(new DateOnly(2026, 9, 16), new DateOnly(2026, 9, 24)), CancellationToken.None)).Ledger!;
        }

        Assert.Equal(Json(first), Json(reopened));
        var tl = Assert.Single(first.Currencies);
        // The open item (admitted 10 September 23.30 UTC, business day 09-11) and the receipt (09-15) are before the range: nothing of them is carried in (OPEN-018).
        Assert.Equal(
            [(PartyLedgerEntryKind.ManualReceiptReversal, "400.00"), (PartyLedgerEntryKind.ManualBankPayment, "450.00")],
            tl.Entries.Select(entry => (entry.Kind, entry.RunningBalance.Amount.Money!.Amount)).ToArray());
        Assert.Equal((PartyLedgerBalanceSide.Debit, "450.00"), (tl.ClosingBalance.Side!.Value, tl.ClosingBalance.Amount.Money!.Amount));

        // An empty range is an empty ledger, not a zero row.
        await using var empty = run.Ledger("reader", Company);
        var none = (await empty.Service.ReadAuthorizedAsync(empty.Context,
            Request(new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31)), CancellationToken.None)).Ledger!;
        Assert.Empty(none.Currencies);
    }

    [Fact]
    public async Task The_balance_summary_is_the_ledgers_all_time_totals_per_currency_and_the_still_open_items()
    {
        // F1b / API-04 (FNS-D6): every fact of the story lies inside the ledger's range, so the all-time summary must
        // equal the range's totals and closing balance, currency by currency; the open amounts come from OPEN items only.
        await using var run = new Run();
        await run.SeedStoryAsync();

        PartyLedgerView ledger;
        PartyBalanceResult summary;
        await using (var reader = run.Ledger("reader", Company))
        {
            ledger = (await reader.Service.ReadAuthorizedAsync(reader.Context, Request(), CancellationToken.None)).Ledger!;
            summary = await reader.Service.SummarizeAuthorizedAsync(reader.Context, new PartyBalanceRequest(Party, Account),
                CancellationToken.None);
        }

        Assert.Equal(PartyBalanceOutcome.Found, summary.Outcome);
        Assert.Equal((Company, Party, Account), (summary.Balance!.CompanyId, summary.Balance.PartyId, summary.Balance.CompanyAccountId));
        Assert.Equal(
            ledger.Currencies.Select(currency => (currency.CurrencyId, currency.DebitTotal, currency.CreditTotal, currency.ClosingBalance)),
            summary.Balance.Currencies.Select(currency => (currency.CurrencyId, currency.DebitTotal, currency.CreditTotal, currency.Balance)));
        var tl = summary.Balance.Currencies.Single(currency => currency.CurrencyId == Currency);
        Assert.Equal("0", tl.OpenPayable.Money!.Amount);
        Assert.True(FinanceExactDecimalText.TryParseNonNegative(tl.OpenReceivable.Money!.Amount, out _));

        await using var blind = run.Ledger("reader", Company, new DenyAmount());
        var withheld = await blind.Service.SummarizeAuthorizedAsync(blind.Context, new PartyBalanceRequest(Party, Account),
            CancellationToken.None);
        Assert.Equal(PartyBalanceOutcome.Found, withheld.Outcome);
        Assert.All(withheld.Balance!.Currencies, currency =>
        {
            Assert.All(new[] { currency.DebitTotal, currency.CreditTotal, currency.Balance.Amount, currency.OpenReceivable,
                currency.OpenPayable }, view => Assert.Equal((AmountDisclosure.Redacted, (MoneyText?)null), (view.Disclosure, view.Money)));
            Assert.Null(currency.Balance.Side);
        });

        await using var invalid = run.Ledger("reader", Company);
        Assert.Equal(PartyBalanceOutcome.Invalid, (await invalid.Service.SummarizeAuthorizedAsync(invalid.Context,
            new PartyBalanceRequest(Guid.Empty, Account), CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task An_approved_payment_reversal_is_its_own_credit_row_linked_to_the_payment_and_counts_in_the_summary()
    {
        // API-23: the payment's debit row stays as recorded; the approved reversal is its own row on the reverse side
        // (credit), sourced by its proposal and pointing at the payment it reverses.
        await using var run = new Run();
        var facts = await run.SeedStoryAsync();
        var proposal = Guid.NewGuid();
        await using (var db = run.Context(Company))
        {
            var original = await db.OutgoingMoneyEvents.SingleAsync(row => row.PaymentId == facts.Payment);
            db.OutgoingMoneyEventReversals.Add(new OutgoingMoneyEventReversalRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, PaymentId = facts.Payment, OriginalEventId = original.Id,
                ProposalId = proposal, PartyId = Party, CompanyAccountId = Account, TreasuryAccountId = Bank,
                CurrencyId = Currency, AmountText = "50.00", ProfileId = Profile.ToString("D"), ProfileVersion = "1",
                OccurredOn = new DateOnly(2026, 9, 23), RecordedAtUtc = DateTimeOffset.UtcNow,
                RecordedBy = "SENTETIK-checker", CorrelationId = "SENTETIK-payment-reversal",
            });
            await db.SaveChangesAsync();
        }

        PartyLedgerView ledger;
        PartyBalanceResult summary;
        await using (var reader = run.Ledger("reader", Company))
        {
            ledger = (await reader.Service.ReadAuthorizedAsync(reader.Context, Request(), CancellationToken.None)).Ledger!;
            summary = await reader.Service.SummarizeAuthorizedAsync(reader.Context, new PartyBalanceRequest(Party, Account),
                CancellationToken.None);
        }

        var tl = ledger.Currencies.Single(currency => currency.CurrencyId == Currency);
        Assert.Equal(
            [
                (PartyLedgerEntryKind.ManualBankPayment, PartyLedgerSide.Debit, "50.00", PartyLedgerBalanceSide.Debit, "1050.00"),
                (PartyLedgerEntryKind.ManualBankPaymentReversal, PartyLedgerSide.Credit, "50.00", PartyLedgerBalanceSide.Debit, "1000.00"),
            ],
            tl.Entries.Where(entry => entry.OccurredOn is { Day: 22 or 23 })
                .Select(entry => (entry.Kind, entry.Side, entry.Amount.Money!.Amount, entry.RunningBalance.Side!.Value,
                    entry.RunningBalance.Amount.Money!.Amount)).ToArray());
        var row = tl.Entries.Single(entry => entry.Kind == PartyLedgerEntryKind.ManualBankPaymentReversal);
        Assert.Equal((proposal, (Guid?)facts.Payment), (row.SourceId, row.ReversesSourceId));
        Assert.Equal((PartyLedgerBalanceSide.Credit, "200.00"),
            (tl.ClosingBalance.Side!.Value, tl.ClosingBalance.Amount.Money!.Amount));

        Assert.Equal(PartyBalanceOutcome.Found, summary.Outcome);
        Assert.Equal(
            ledger.Currencies.Select(currency => (currency.CurrencyId, currency.DebitTotal, currency.CreditTotal, currency.ClosingBalance)),
            summary.Balance!.Currencies.Select(currency => (currency.CurrencyId, currency.DebitTotal, currency.CreditTotal, currency.Balance)));
    }

    [Fact]
    public async Task Without_the_amount_grant_every_amount_total_and_balance_side_is_withheld()
    {
        await using var run = new Run();
        await run.SeedStoryAsync();

        await using var blind = run.Ledger("reader", Company, new DenyAmount());
        var result = await blind.Service.ReadAuthorizedAsync(blind.Context, Request(), CancellationToken.None);
        Assert.Equal(PartyLedgerOutcome.Found, result.Outcome);
        using var document = JsonDocument.Parse(Json(result.Ledger!));
        var views = AmountViews(document.RootElement).ToList();
        // TRY: 5 rows × (amount + balance) + debit + credit + closing; USD: 1 × 2 + 3.
        Assert.Equal(5 * 2 + 3 + 1 * 2 + 3, views.Count);
        Assert.All(views, view =>
        {
            Assert.Equal("Redacted", view.GetProperty("disclosure").GetString());
            Assert.Equal(JsonValueKind.Null, view.GetProperty("money").ValueKind);
        });
        var balances = BalanceViews(document.RootElement).ToList();
        Assert.Equal(5 + 1 + 1 + 1, balances.Count);
        Assert.All(balances, balance => Assert.Equal(JsonValueKind.Null, balance.GetProperty("side").ValueKind));
        string[] stored = ["1000.00", "400.00", "50.00", "1200.00", "600.00", "1050.00", "150.00", "1450.00", "1600.00", "75.5"];
        Assert.DoesNotContain(ScalarTokens(document.RootElement), token => stored.Contains(token, StringComparer.Ordinal));
        // The rows themselves stay: kind, date, column and link are not amounts.
        Assert.Equal(5, result.Ledger!.Currencies.Single(currency => currency.CurrencyId == Currency).Entries.Count);
    }

    [Fact]
    public async Task Another_company_reads_nothing_and_refusals_answer_before_any_fact()
    {
        await using var run = new Run();
        await run.SeedStoryAsync();

        await using (var foreign = run.Ledger("reader", OtherCompany))
        {
            var ledger = (await foreign.Service.ReadAuthorizedAsync(foreign.Context, Request(), CancellationToken.None)).Ledger!;
            // Company B's own seeded fact for the same ids is its own; company A's facts never appear.
            var only = Assert.Single(Assert.Single(ledger.Currencies).Entries);
            Assert.Equal((OtherCompany, "999.00"), (ledger.CompanyId, only.Amount.Money!.Amount));
        }

        await using (var denied = run.Ledger("reader", Company, new DenyAll()))
        {
            Assert.Equal(new PartyLedgerResult(PartyLedgerOutcome.Denied, null),
                await denied.Service.ReadAuthorizedAsync(denied.Context, Request(), CancellationToken.None));
        }

        await using (var unavailable = run.Ledger("reader", Company, new UnavailableAll()))
        {
            Assert.Equal(new PartyLedgerResult(PartyLedgerOutcome.Unavailable, null),
                await unavailable.Service.ReadAuthorizedAsync(unavailable.Context, Request(), CancellationToken.None));
        }

        // Revoked between the reads: nothing is answered.
        await using (var revoked = run.Ledger("reader", Company, new RevokedAfterFirstRead()))
        {
            Assert.Equal(new PartyLedgerResult(PartyLedgerOutcome.Denied, null),
                await revoked.Service.ReadAuthorizedAsync(revoked.Context, Request(), CancellationToken.None));
        }

        // A context that is not the request's own company is refused before the permission is even asked.
        await using (var mismatched = run.Ledger("reader", Company))
        {
            var foreignContext = mismatched.Context with { CompanyId = OtherCompany };
            Assert.Equal(PartyLedgerOutcome.Denied,
                (await mismatched.Service.ReadAuthorizedAsync(foreignContext, Request(), CancellationToken.None)).Outcome);
        }
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000", "55555555-5555-4555-8555-555555555555", "2026-09-01", "2026-09-30")]
    [InlineData("44444444-4444-4444-8444-444444444444", "00000000-0000-0000-0000-000000000000", "2026-09-01", "2026-09-30")]
    [InlineData("44444444-4444-4444-8444-444444444444", "55555555-5555-4555-8555-555555555555", "2026-09-30", "2026-09-01")]
    [InlineData("44444444-4444-4444-8444-444444444444", "55555555-5555-4555-8555-555555555555", "2026-09-01", "9999-12-31")]
    public async Task A_malformed_request_is_invalid(string partyId, string accountId, string from, string to)
    {
        await using var run = new Run();
        await using var reader = run.Ledger("reader", Company);
        var result = await reader.Service.ReadAuthorizedAsync(reader.Context,
            new PartyLedgerRequest(Guid.Parse(partyId), Guid.Parse(accountId), DateOnly.Parse(from), DateOnly.Parse(to)),
            CancellationToken.None);
        Assert.Equal(new PartyLedgerResult(PartyLedgerOutcome.Invalid, null), result);
    }

    [Fact]
    public async Task More_rows_than_one_answer_carries_are_refused_rather_than_cut()
    {
        await using var run = new Run();
        await using (var db = run.Context(Company))
        {
            for (var index = 0; index <= PartyLedgerRules.MaximumEntries; index++)
            {
                db.MoneyEvents.Add(Run.Event(Company, Guid.NewGuid(), MoneyEventKinds.ManualBankReceiptRecorded, Currency,
                    "1.00", new DateOnly(2026, 9, 1 + index % 28)));
            }

            await db.SaveChangesAsync();
        }

        await using var reader = run.Ledger("reader", Company);
        Assert.Equal(new PartyLedgerResult(PartyLedgerOutcome.TooManyEntries, null),
            await reader.Service.ReadAuthorizedAsync(reader.Context, Request(), CancellationToken.None));
        Assert.Equal(PartyLedgerOutcome.Found, (await reader.Service.ReadAuthorizedAsync(reader.Context,
            Request(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 1)), CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task A_money_event_kind_the_ledger_does_not_know_withholds_the_ledger_and_the_summary_instead_of_hiding_a_row()
    {
        await using var run = new Run();
        await using (var db = run.Context(Company))
        {
            db.MoneyEvents.Add(Run.Event(Company, Guid.NewGuid(), 99, Currency, "1.00", new DateOnly(2026, 9, 3)));
            await db.SaveChangesAsync();
        }

        await using var reader = run.Ledger("reader", Company);
        var read = await reader.Service.ReadAuthorizedAsync(reader.Context, Request(), CancellationToken.None);
        Assert.Equal(PartyLedgerOutcome.Unavailable, read.Outcome);
        Assert.Null(read.Ledger);
        var summary = await reader.Service.SummarizeAuthorizedAsync(reader.Context, new PartyBalanceRequest(Party, Account),
            CancellationToken.None);
        Assert.Equal(PartyBalanceOutcome.Unavailable, summary.Outcome);
        Assert.Null(summary.Balance);
    }

    [Fact]
    public async Task A_reversal_whose_original_cannot_be_found_withholds_the_ledger_and_the_summary()
    {
        await using var run = new Run();
        await using (var db = run.Context(Company))
        {
            db.MoneyEvents.Add(Run.Event(Company, Guid.NewGuid(), MoneyEventKinds.ManualBankReceiptReversed, Currency,
                "1.00", new DateOnly(2026, 9, 3)));
            await db.SaveChangesAsync();
        }

        await using var reader = run.Ledger("reader", Company);
        Assert.Equal(PartyLedgerOutcome.Unavailable,
            (await reader.Service.ReadAuthorizedAsync(reader.Context, Request(), CancellationToken.None)).Outcome);
        Assert.Equal(PartyBalanceOutcome.Unavailable, (await reader.Service.SummarizeAuthorizedAsync(reader.Context,
            new PartyBalanceRequest(Party, Account), CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task The_dated_company_party_balance_adds_every_accounts_own_closing_balance_per_currency_and_hides_nothing()
    {
        // İP-08 / M1: the story's account closes 150.00 credit on 09-30 (the cheque collected more than
        // the invoice); another party's receipt is 888.00 credit; the USD receipt 75.5 credit; company B is never read.
        await using var run = new Run();
        await run.SeedStoryAsync();

        async Task<ReadResult<FinancePartyBalanceAsOfViewV1>> ReadAsync(DateOnly through, IFinancePermissionPort? permissions = null)
        {
            await using var reader = run.PartyBalances("reader", Company, permissions);
            return await reader.Service.ReadAuthorizedAsync(reader.Context, through, CancellationToken.None);
        }

        static (Guid, PartyLedgerBalanceSide?, string?)[] Figures(ReadResult<FinancePartyBalanceAsOfViewV1> result) =>
            [.. result.Resource!.Currencies.Select(currency => (currency.CurrencyId, currency.Balance.Side,
                currency.Balance.Amount.Money?.Amount)).OrderBy(figure => figure.CurrencyId)];

        var monthEnd = await ReadAsync(To);
        Assert.Equal(ReadOutcome.Found, monthEnd.Outcome);
        Assert.Equal((Company, To, 2), (monthEnd.Resource!.CompanyId, monthEnd.Resource.ThroughDate, monthEnd.Resource.PartyAccountCount));
        Assert.Equal(
            [(Currency, PartyLedgerBalanceSide.Credit, "1038.00"), (Usd, PartyLedgerBalanceSide.Credit, "75.5")],
            Figures(monthEnd));

        // Before the receipt (09-15): the invoice's 1000.00 debit less the other party's 888.00 credit.
        Assert.Equal([(Currency, PartyLedgerBalanceSide.Debit, "112.00"), (Usd, PartyLedgerBalanceSide.Credit, "75.5")],
            Figures(await ReadAsync(new DateOnly(2026, 9, 14))));
        // Before any other fact: only the invoice; a currency without a fact through the date is not listed.
        Assert.Equal([(Currency, PartyLedgerBalanceSide.Debit, "1000.00")], Figures(await ReadAsync(new DateOnly(2026, 9, 11))));

        var redacted = await ReadAsync(To, new DenyAmount());
        Assert.Equal(ReadOutcome.Found, redacted.Outcome);
        Assert.All(redacted.Resource!.Currencies, currency => Assert.Equal(
            (null, AmountDisclosure.Redacted, (MoneyText?)null),
            (currency.Balance.Side, currency.Balance.Amount.Disclosure, currency.Balance.Amount.Money)));
        Assert.Equal(new ReadResult<FinancePartyBalanceAsOfViewV1>(ReadOutcome.Denied, null), await ReadAsync(To, new DenyAll()));
        Assert.Equal(new ReadResult<FinancePartyBalanceAsOfViewV1>(ReadOutcome.Unavailable, null),
            await ReadAsync(To, new UnavailableAll()));
        Assert.Equal(ReadOutcome.Denied, (await ReadAsync(To, new RevokedAfterFirstRead())).Outcome);

        // A fact the ledger cannot tell withholds the whole answer, never a partial total.
        await using (var db = run.Context(Company))
        {
            db.MoneyEvents.Add(Run.Event(Company, Guid.NewGuid(), 99, Currency, "1.00", new DateOnly(2026, 9, 3),
                party: Guid.NewGuid(), account: Guid.NewGuid()));
            await db.SaveChangesAsync();
        }

        Assert.Equal(new ReadResult<FinancePartyBalanceAsOfViewV1>(ReadOutcome.Unavailable, null), await ReadAsync(To));
    }

    [Fact]
    public async Task The_dated_party_balance_notes_invoices_accepted_after_the_date_with_an_earlier_document_date_and_changes_no_balance()
    {
        // İP-08 / M1c (kural 5 (a)): the ledger dates an open item by its admission day; an
        // invoice accepted after the date but dated on or before it is noted, never added to the balance.
        await using var run = new Run();
        await run.SeedStoryAsync();

        async Task<ReadResult<FinancePartyBalanceAsOfViewV1>> ReadAsync(DateOnly through, IFinancePermissionPort? permissions = null)
        {
            await using var reader = run.PartyBalances("reader", Company, permissions);
            return await reader.Service.ReadAuthorizedAsync(reader.Context, through, CancellationToken.None);
        }

        var before = await ReadAsync(To);
        Assert.Empty(before.Resource!.LateAcceptances);
        await using (var db = run.Context(Company))
        {
            var october = new DateTimeOffset(2026, 10, 2, 0, 15, 0, TimeSpan.Zero);
            db.OpenItems.AddRange(
                // Noted: a sales invoice of 09-05 accepted 10-02 (500.00 receivable) and a purchase invoice of 09-30 accepted
                // 10-02 (120.00 payable): net 380.00 debit in two items.
                LateItem(FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, "500.00", new DateOnly(2026, 9, 5), october),
                LateItem(FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment, "120.00", To, october),
                // Not noted: dated after the date, without a recorded economic date (never guessed), an opening item, and an
                // invoice of 09-02 accepted 09-30 23.59 UTC: that is 1 October in Istanbul, so 09-30 notes it too.
                LateItem(FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, "7.00", new DateOnly(2026, 10, 1), october),
                LateItem(FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, "8.00", null, october),
                LateItem(FinanceOpenItemSourceKinds.OpeningReceivableInvoice, "9.00", new DateOnly(2026, 9, 1), october),
                LateItem(FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, "10.00", new DateOnly(2026, 9, 2),
                    new DateTimeOffset(2026, 9, 30, 23, 59, 0, TimeSpan.Zero)));
            await db.SaveChangesAsync();
        }

        var noted = await ReadAsync(new DateOnly(2026, 9, 29));
        Assert.Equal(ReadOutcome.Found, noted.Outcome);
        var late = Assert.Single(noted.Resource!.LateAcceptances);
        // 09-29: the 09-30 purchase invoice is after the date; the 10.00 one was accepted after it.
        Assert.Equal((Currency, 2, PartyLedgerBalanceSide.Debit, "510.00"),
            (late.CurrencyId, late.OpenItemCount, late.Amount.Side, late.Amount.Amount.Money!.Amount));

        var monthEnd = await ReadAsync(To);
        late = Assert.Single(monthEnd.Resource!.LateAcceptances);
        Assert.Equal((Currency, 3, PartyLedgerBalanceSide.Debit, "390.00"),
            (late.CurrencyId, late.OpenItemCount, late.Amount.Side, late.Amount.Amount.Money!.Amount));
        // The balance is the ledger's own: no noted item is in it.
        Assert.Equal(
            before.Resource.Currencies.Select(currency => (currency.CurrencyId, currency.Balance.Side)).ToArray(),
            monthEnd.Resource.Currencies.Select(currency => (currency.CurrencyId, currency.Balance.Side)).ToArray());
        Assert.Equal("1038.00", monthEnd.Resource.Currencies.Single(currency => currency.CurrencyId == Currency).Balance.Amount.Money!.Amount);

        // After the acceptance day the ledger counts them: nothing is noted.
        Assert.Empty((await ReadAsync(new DateOnly(2026, 10, 2))).Resource!.LateAcceptances);

        var redacted = Assert.Single((await ReadAsync(To, new DenyAmount())).Resource!.LateAcceptances);
        Assert.Equal((3, (PartyLedgerBalanceSide?)null, AmountDisclosure.Redacted, (MoneyText?)null),
            (redacted.OpenItemCount, redacted.Amount.Side, redacted.Amount.Amount.Disclosure, redacted.Amount.Amount.Money));

        // A noted row the note cannot tell withholds the whole answer.
        await using (var db = run.Context(Company))
        {
            var broken = LateItem(FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, "1,5", new DateOnly(2026, 9, 3),
                new DateTimeOffset(2026, 10, 3, 0, 0, 0, TimeSpan.Zero));
            db.OpenItems.Add(broken);
            await db.SaveChangesAsync();
        }

        Assert.Equal(new ReadResult<FinancePartyBalanceAsOfViewV1>(ReadOutcome.Unavailable, null), await ReadAsync(To));
    }

    [Fact]
    public async Task The_dated_party_balance_ends_the_year_at_Istanbul_midnight_and_every_invoice_is_in_the_balance_or_in_the_note()
    {
        await using var run = new Run();
        await run.SeedStoryAsync();
        await using (var db = run.Context(Company))
        {
            // Both dated 30 December: accepted 31 December 23.30 and 1 January 00.30 Istanbul time (UTC+3), the same UTC day.
            db.OpenItems.AddRange(
                LateItem(FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, "100.00", new DateOnly(2026, 12, 30),
                    new DateTimeOffset(2026, 12, 31, 20, 30, 0, TimeSpan.Zero)),
                LateItem(FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, "7.00", new DateOnly(2026, 12, 30),
                    new DateTimeOffset(2026, 12, 31, 21, 30, 0, TimeSpan.Zero)));
            await db.SaveChangesAsync();
        }

        async Task<(string Balance, string[] Noted)> ReadAsync(DateOnly through)
        {
            await using var reader = run.PartyBalances("reader", Company, null);
            var view = (await reader.Service.ReadAuthorizedAsync(reader.Context, through, CancellationToken.None)).Resource!;
            return (view.Currencies.Single(row => row.CurrencyId == Currency).Balance.Amount.Money!.Amount,
                [.. view.LateAcceptances.Select(row => row.Amount.Amount.Money!.Amount)]);
        }

        // The story leaves 1038.00 credit.
        Assert.Equal(("1038.00", ["107.00"]), await ReadAsync(new DateOnly(2026, 12, 30)), Same);
        Assert.Equal(("938.00", ["7.00"]), await ReadAsync(new DateOnly(2026, 12, 31)), Same);
        Assert.Equal(("931.00", []), await ReadAsync(new DateOnly(2027, 1, 1)), Same);

        static bool Same((string Balance, string[] Noted) expected, (string Balance, string[] Noted) actual) =>
            expected.Balance == actual.Balance && expected.Noted.SequenceEqual(actual.Noted);
    }

    private static FinanceOpenItemRow LateItem(string kind, string amount, DateOnly? economicDate, DateTimeOffset admitted) =>
        new()
        {
            Direction = FinanceOpenItemDirectionCodes.ForSourceKind(kind)!.Value,
            Id = Guid.NewGuid(), CompanyId = Company, SourceKind = kind, SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(),
            SourceVersion = "1", SourceBatchId = Guid.NewGuid(), SourceBatchVersion = "synthetic-v1",
            SourceBatchChecksum = new string('f', 64), PartyId = Party, CompanyAccountId = Account, CurrencyId = Currency,
            OriginalAmountText = amount, OutstandingAmountText = amount, EconomicDate = economicDate, DueOn = To,
            Status = FinanceOpenItemStatuses.Open, Version = 1, CreatedBy = "synthetic", CreatedAtUtc = admitted,
            UpdatedBy = "synthetic", UpdatedAtUtc = admitted,
        };

    private static PartyLedgerRequest Request(DateOnly? from = null, DateOnly? to = null) =>
        new(Party, Account, from ?? From, to ?? To);

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, FinanceJson.CreateOptions());

    private static IEnumerable<JsonElement> AmountViews(JsonElement element) =>
        Walk(element).Where(item => item.TryGetProperty("disclosure", out _) && item.TryGetProperty("money", out _));

    private static IEnumerable<JsonElement> BalanceViews(JsonElement element) =>
        Walk(element).Where(item => item.TryGetProperty("side", out _) && item.TryGetProperty("amount", out _)
            && !item.TryGetProperty("kind", out _));

    private static IEnumerable<JsonElement> Walk(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            yield return element;
            foreach (var nested in element.EnumerateObject().SelectMany(property => Walk(property.Value)))
            {
                yield return nested;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var nested in element.EnumerateArray().SelectMany(Walk))
            {
                yield return nested;
            }
        }
    }

    /// <summary>Every string and number value, whole tokens only (no substring matching: ids contain digits too).</summary>
    private static IEnumerable<string> ScalarTokens(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().SelectMany(property => ScalarTokens(property.Value)),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(ScalarTokens),
        JsonValueKind.String => [element.GetString()!],
        JsonValueKind.Number => [element.GetRawText()],
        _ => [],
    };

    private static CommandMetadata Key(string key) => new(key);

    private sealed record Story(Guid OpenItem, Guid Document, Guid Receipt, Guid Reversal, Guid Payment, Guid Collection,
        Guid Instrument);

    private sealed class Run : IAsyncDisposable
    {
        private readonly string databaseName = $"finance-ledger-{Guid.NewGuid():N}";

        public FinanceDbContext Context(Guid company)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseInMemoryDatabase(databaseName).Options, companyContext);
        }

        public Scope<IPartyLedgerService> Ledger(string actor, Guid company, IFinancePermissionPort? permissions = null,
            IFinanceTryRateSourceV1? rates = null)
        {
            var (context, companyContext, _) = Tracked(company);
            var service = new PartyLedgerService(context, companyContext, new User(actor, company),
                permissions ?? new AllowAll(), rates);
            return new Scope<IPartyLedgerService>(context, service, Finance(company, actor));
        }

        public Scope<IFinancePartyBalanceAsOfReadV1> PartyBalances(string actor, Guid company,
            IFinancePermissionPort? permissions = null)
        {
            var (context, companyContext, _) = Tracked(company);
            var service = new FinancePartyBalanceAsOfReadService(context, companyContext, new User(actor, company),
                permissions ?? new AllowAll());
            return new Scope<IFinancePartyBalanceAsOfReadV1>(context, service, Finance(company, actor));
        }

        /// <summary>
        /// The ledger's story through the real services: an admitted open item (09-10, 1000.00, due 10-10); a receipt
        /// recorded on 09-15 (400.00) and its Record replayed; its reversal dated 09-20; a recorded payment's outgoing
        /// event on 09-22 (50.00); a cheque collected on 09-25 (1200.00) and distributed by F-03 to the open item. Also,
        /// none of which may appear: a USD receipt kept for its own currency (75.5), a draft, another party's receipt
        /// and company B's own fact.
        /// </summary>
        public async Task<Story> SeedStoryAsync()
        {
            var document = Guid.NewGuid();
            var openItem = await SeedOpenItemAsync(document);

            Guid receipt;
            await using (var clerk = Receipts("clerk"))
            {
                var saved = await clerk.Service.DraftSaveAsync(clerk.Context, Key("save"), Save("400.00", new DateOnly(2026, 9, 15)),
                    CancellationToken.None);
                Assert.Equal(CommandOutcome.Succeeded, saved.Outcome);
                receipt = saved.Resource!.Source.Id;
                var record = new RecordRequest(receipt, saved.Resource.Source.Version);
                Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.RecordAsync(clerk.Context, Key("record"), record,
                    CancellationToken.None)).Outcome);
                var replay = await clerk.Service.RecordAsync(clerk.Context, Key("record"), record, CancellationToken.None);
                Assert.True(replay.IsReplay);
                // A draft that is never recorded: no money event, so never a row.
                Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.DraftSaveAsync(clerk.Context, Key("draft-only"),
                    Save("333.00", new DateOnly(2026, 9, 16)), CancellationToken.None)).Outcome);
            }

            Guid reversal;
            await using (var maker = Reversals("maker"))
            {
                var proposed = await maker.Service.ProposeAsync(maker.Context, Key("propose"),
                    new ProposeReversalRequest(receipt, "2", new DateOnly(2026, 9, 20), "SENTETIK ters kayıt"),
                    CancellationToken.None);
                Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome);
                await using var checker = Reversals("checker");
                var approved = await checker.Service.ApproveAsync(checker.Context, Key("approve"),
                    new ApproveReversalRequest(proposed.Resource!.Id, "1"), CancellationToken.None);
                Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
                reversal = approved.Resource!.ReversalSourceId!.Value;
            }

            var payment = Guid.NewGuid();
            Guid instrument;
            Guid collection;
            await using (var clerk = Instruments("clerk"))
            {
                var received = await clerk.Service.ReceiveAsync(clerk.Context, Key("receive"),
                    new CustomerInstrumentReceiveRequest(CustomerInstrumentKind.Cheque, Party, Account, "SENTETIK-EKSTRE-1",
                        "SENTETIK Keşideci", "SENTETIK Banka", null, new DateOnly(2026, 10, 1), new DateOnly(2026, 9, 21),
                        new MoneyText("1200.00", Currency), null), CancellationToken.None);
                Assert.Equal(CommandOutcome.Succeeded, received.Outcome);
                instrument = received.Resource!.Id;
                var collected = await clerk.Service.CollectAsync(clerk.Context, Key("collect"),
                    new CustomerInstrumentCollectRequest(instrument, "1", Bank, new DateOnly(2026, 9, 25), null),
                    CancellationToken.None);
                Assert.Equal(CommandOutcome.Succeeded, collected.Outcome);
                collection = collected.Resource!.CollectionSourceId!.Value;
            }

            await using (var allocator = Allocations("allocator"))
            {
                var allocated = await allocator.Service.CreateAsync(allocator.Context, Key("allocate"),
                    new CreateFinanceAllocationRequest(Guid.NewGuid(), collection, "1", openItem, "1", "1000.00",
                        "SENTETIK ekstre kapama"), CancellationToken.None);
                Assert.Equal(CommandOutcome.Succeeded, allocated.Outcome);
            }

            await using (var db = Context(Company))
            {
                db.OutgoingMoneyEvents.Add(new OutgoingMoneyEventRow
                {
                    Id = Guid.NewGuid(), CompanyId = Company, PaymentId = payment, PartyId = Party, CompanyAccountId = Account,
                    TreasuryAccountId = Bank, CurrencyId = Currency, AmountText = "50.00", ProfileId = Profile.ToString("D"),
                    ProfileVersion = "1", OccurredOn = new DateOnly(2026, 9, 22), RecordedAtUtc = DateTimeOffset.UtcNow,
                    RecordedBy = "SENTETIK-payer", CorrelationId = "SENTETIK-payment",
                });
                db.MoneyEvents.Add(Event(Company, Guid.NewGuid(), MoneyEventKinds.ManualBankReceiptRecorded, Usd, "75.5",
                    new DateOnly(2026, 9, 12)));
                db.MoneyEvents.Add(Event(Company, Guid.NewGuid(), MoneyEventKinds.ManualBankReceiptRecorded, Currency, "888.00",
                    new DateOnly(2026, 9, 12), party: Guid.NewGuid(), account: Guid.NewGuid()));
                await db.SaveChangesAsync();
            }

            await using (var foreign = Context(OtherCompany))
            {
                foreign.MoneyEvents.Add(Event(OtherCompany, Guid.NewGuid(), MoneyEventKinds.ManualBankReceiptRecorded, Currency,
                    "999.00", new DateOnly(2026, 9, 12)));
                await foreign.SaveChangesAsync();
            }

            await using (var db = Context(Company))
            {
                // Replay, reversal and collection each stored exactly one money event.
                Assert.Equal(4, await db.MoneyEvents.CountAsync(row => row.CurrencyId == Currency));
                Assert.Single(await db.Allocations.ToListAsync());
            }

            return new Story(openItem, document, receipt, reversal, payment, collection, instrument);
        }

        public static MoneyEventRow Event(Guid company, Guid sourceId, int kind, Guid currency, string amount,
            DateOnly occurredOn, Guid? party = null, Guid? account = null) =>
            new()
            {
                Id = Guid.NewGuid(), CompanyId = company, SourceId = sourceId, Kind = kind, PartyId = party ?? Party,
                CompanyAccountId = account ?? Account, TreasuryAccountId = Bank, CurrencyId = currency, AmountText = amount,
                ProfileId = Profile.ToString("D"), ProfileVersion = "1", OccurredOn = occurredOn,
                RecordedAtUtc = DateTimeOffset.UtcNow, RecordedBy = "SENTETIK-seed", CorrelationId = "SENTETIK-seed",
            };

        public async ValueTask DisposeAsync()
        {
            await using var context = Context(Company);
            await context.Database.EnsureDeletedAsync();
        }

        private async Task<Guid> SeedOpenItemAsync(Guid document)
        {
            await using var context = Context(Company);
            var admitted = new DateTimeOffset(2026, 9, 10, 23, 30, 0, TimeSpan.Zero);
            var row = new FinanceOpenItemRow
            { Direction = FinanceOpenItemDirectionCodes.Receivable,
                Id = Guid.NewGuid(), CompanyId = Company, SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
                SourceId = document, SourceLineId = Guid.NewGuid(), SourceVersion = "1",
                SourceBatchId = Guid.NewGuid(), SourceBatchVersion = "synthetic-v1", SourceBatchChecksum = new string('f', 64),
                PartyId = Party, CompanyAccountId = Account, CurrencyId = Currency,
                OriginalAmountText = "1000.00", OutstandingAmountText = "1000.00", DueOn = new DateOnly(2026, 10, 10),
                Status = FinanceOpenItemStatuses.Open, Version = 1,
                CreatedBy = "synthetic", CreatedAtUtc = admitted, UpdatedBy = "synthetic", UpdatedAtUtc = admitted,
            };
            context.OpenItems.Add(row);
            await context.SaveChangesAsync();
            return row.Id;
        }

        private Scope<IManualReceiptService> Receipts(string actor)
        {
            var (context, companyContext, collector) = Tracked(Company);
            var service = new ReceiptDraftService(context, companyContext, new User(actor, Company), new AllowAll(),
                new BankReader(), new PartyPort(), new SettingsPort(), collector, new FinanceReceiptDraftBinding(Operation),
                Envelope(FinancePermissionNames.DraftSave), TimeProvider.System, Envelope(FinancePermissionNames.Record),
                new OpenPeriod(), documentNumbers: new SyntheticFinanceRecordNumbers(), bankEvidence: new SyntheticFinanceBankEvidence());
            return new Scope<IManualReceiptService>(context, service, Finance(Company, actor));
        }

        private Scope<IReversalProposalService> Reversals(string actor)
        {
            var (context, companyContext, collector) = Tracked(Company);
            var user = new User(actor, Company);
            var service = new ReversalProposalService(context, companyContext, user, new AllowAll(), new OpenPeriod(),
                new FinanceAllocationReversalGate(context, companyContext, user), collector,
                new FinanceReversalEnvelopes(Envelope(FinancePermissionNames.ReversePropose),
                    Envelope(FinancePermissionNames.ReverseApprove)), TimeProvider.System, new SyntheticSufficientTreasuryBalanceGuard());
            return new Scope<IReversalProposalService>(context, service, Finance(Company, actor));
        }

        private Scope<ICustomerInstrumentService> Instruments(string actor)
        {
            var (context, companyContext, collector) = Tracked(Company);
            var service = new CustomerInstrumentService(context, companyContext, new User(actor, Company), new AllowAll(),
                new BankReader(), new PartyPort(), new SettingsPort(), new OpenPeriod(), collector,
                new FinanceReceiptDraftBinding(Operation),
                new CustomerInstrumentAuditEnvelopes(Envelope(FinancePermissionNames.CustomerInstrumentReceive),
                    Envelope(FinancePermissionNames.CustomerInstrumentStatusChange),
                    Envelope(FinancePermissionNames.CustomerInstrumentCollect)),
                TimeProvider.System, documentNumbers: new SyntheticFinanceRecordNumbers(), bankEvidence: new SyntheticFinanceBankEvidence());
            return new Scope<ICustomerInstrumentService>(context, service, Finance(Company, actor));
        }

        private Scope<IFinanceAllocationService> Allocations(string actor)
        {
            var (context, companyContext, collector) = Tracked(Company);
            var service = new FinanceAllocationService(context, companyContext, new User(actor, Company), new AllowAll(),
                collector, Envelope(FinancePermissionNames.AllocationWrite), TimeProvider.System);
            return new Scope<IFinanceAllocationService>(context, service, Finance(Company, actor));
        }

        private static DraftSaveRequest Save(string amount, DateOnly occurredOn) =>
            new(null, null, new ReceiptPreparation(Party, Account, Bank, new MoneyText(amount, Currency),
                new ProfileReference(Profile.ToString("D"), "1"), occurredOn, null, "SENTETIK-EKSTRE", null));

        private (FinanceDbContext Context, CompanyContext Company, AuditEventCollector Collector) Tracked(Guid company)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            var collector = new AuditEventCollector();
            var context = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseInMemoryDatabase(databaseName)
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext)).Options, companyContext);
            return (context, companyContext, collector);
        }

        private static FinanceContext Finance(Guid company, string actor) =>
            new(company, actor, $"ledger-{Guid.NewGuid():N}", null);

        private static FinanceAuditEnvelope Envelope(string permission) =>
            new(permission, ["SENTETIK-FINANCE"], SourceChannels.Web);
    }

    private sealed class Scope<T>(FinanceDbContext db, T service, FinanceContext context) : IAsyncDisposable
    {
        public T Service => service;
        public FinanceContext Context => context;
        public ValueTask DisposeAsync() => db.DisposeAsync();
    }

    private sealed class AllowAll : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    private sealed class DenyAll : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Denied);
    }

    private sealed class UnavailableAll : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Unavailable);
    }

    private sealed class DenyAmount : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(action == FinanceAction.ReadPartyLedgerAmount
            ? PermissionDecision.Denied
            : PermissionDecision.Allowed);
    }

    /// <summary>Allows the first ledger read and denies every later measurement (a grant revoked mid-request).</summary>
    private sealed class RevokedAfterFirstRead : IFinancePermissionPort
    {
        private int reads;

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(
            action == FinanceAction.ReadPartyLedger && Interlocked.Increment(ref reads) == 1
                ? PermissionDecision.Allowed
                : PermissionDecision.Denied);
    }

    private sealed class BankReader : IFinanceBankAccountReader
    {
        private static BankAccountView View(Guid company) =>
            new(Bank, company, Currency, "SENTETIK ekstre bankası", true, true, "2");

        public Task<ReadResult<BankAccountPage>> ListAuthorizedAsync(FinanceContext context,
            CancellationToken cancellationToken) => Task.FromResult(new ReadResult<BankAccountPage>(ReadOutcome.Found,
            new BankAccountPage(context.CompanyId, [View(context.CompanyId)])));

        public Task<ReadResult<BankAccountView>> GetAuthorizedAsync(FinanceContext context, Guid accountId,
            CancellationToken cancellationToken) => Task.FromResult(accountId == Bank
            ? new ReadResult<BankAccountView>(ReadOutcome.Found, View(context.CompanyId))
            : new ReadResult<BankAccountView>(ReadOutcome.NotFound, null));
    }

    private sealed class PartyPort : IFinancePartyAccountPort
    {
        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken) => Task.FromResult(
            partyId == Party && companyAccountId == Account
                ? new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
                    new PartyAccountEligibility(Party, Account, context.CompanyId, true, IsPartyActive: true))
                : new ReadResult<PartyAccountEligibility>(ReadOutcome.NotFound, null));
    }

    /// <summary>SENTETIK scale-2 profile for whatever company asks — a test input, not a production scale.</summary>
    private sealed class SettingsPort : ISettingsPrerequisiteProvider
    {
        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) => Task.FromResult(new MoneyProfileV1(
            Company, Currency, "TRY", operation, new ProfileVersionV1(Profile, 1), 2, true, new DateOnly(2026, 1, 1), null));

        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn,
            DateOnly? valueOn, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>A TEST INPUT that answers "open" for any date; not a period policy.</summary>
    private sealed class OpenPeriod : IFinanceRecordPeriodRule
    {
        public Task<RecordPeriodAnswer> CheckAsync(FinanceContext context, DateOnly occurredOn, DateOnly? valueOn,
            DateTimeOffset recordedAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult(new RecordPeriodAnswer(RecordPeriodOutcome.Open, null));
    }

    private sealed class User(string actor, Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => actor;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}
