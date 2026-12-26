using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// The one TL opening with foreign open items: every invoice at its own rate (1.000 × 40 + 500 × 42 = 61.000 TL), compared with Finance per
/// currency, rate and side in the currency and in TL, tolerance 0. SENTETIK figures.
/// </summary>
public sealed partial class AccountingOpeningJournalGateV1Tests
{
    private static readonly Guid Customers = Guid.Parse("0be0a000-0000-4000-8000-000000000120");

    [Fact]
    public async Task Two_invoices_at_their_own_rates_are_one_TL_opening_of_61000_and_can_be_approved()
    {
        var check = await ForeignHarness().Gate().CheckAsync(Company, ForeignDraft((1000m, 40m, 40000m), (500m, 42m, 21000m)));

        Assert.True(check.CanApprove, string.Join(",", check.Refusals));
        Assert.Equal(("1500", "1500", "0"), check.Lines.Where(line => line.SubledgerKind == AccountingSubledgerKindsV1.Party)
            .Select(line => (line.TrialBalance, line.Subledger, line.Difference)).Single());
        Assert.Equal([("40", "1000", "40000"), ("42", "500", "21000")],
            check.ForeignItems!.Select(row => (row.ExchangeRate, row.DraftAmount, row.DraftLocalAmount)));
        Assert.All(check.ForeignItems!, row => Assert.Equal((row.Amount, row.LocalAmount), (row.DraftAmount, row.DraftLocalAmount)));
    }

    [Theory]
    [InlineData(1500, 40.66666667, 61000)]
    [InlineData(1500, 40, 60000)]
    public async Task One_average_or_single_rate_over_both_invoices_is_refused(int amount, double rate, int tl)
    {
        var check = await ForeignHarness().Gate().CheckAsync(Company, ForeignDraft((amount, (decimal)rate, tl)));

        Assert.Equal([AccountingOpeningJournalCodesV1.ForeignItemsDifference], check.Refusals);
    }

    [Fact]
    public async Task One_kurus_in_TL_stops_while_the_foreign_amounts_agree()
    {
        var check = await ForeignHarness().Gate().CheckAsync(Company, ForeignDraft((1000m, 40m, 40000.01m), (500m, 42m, 21000m)));

        Assert.Equal([AccountingOpeningJournalCodesV1.ForeignItemsDifference], check.Refusals);
        Assert.Equal(("40000", "40000.01"), check.ForeignItems!.Where(row => !row.Equal).Select(row => (row.LocalAmount, row.DraftLocalAmount)).Single());
    }

    /// <summary>Three invoices of 0.10 at 34.5555 are 3.46 TL each: 10.38 together, while 0.30 × 34.5555 is 10.37.</summary>
    [Theory]
    [InlineData(3, "10.38", true)]
    [InlineData(1, "10.38", false)]
    [InlineData(1, "10.37", true)]
    [InlineData(3, "10.40", false)]
    public async Task Items_rounded_one_by_one_may_differ_from_the_product_only_by_their_own_rounding(int items, string tl, bool readable)
    {
        var amount = decimal.Parse(tl, System.Globalization.CultureInfo.InvariantCulture);
        var harness = ForeignHarness();
        harness.ForeignItems = new(AccountingOpeningForeignItemsStatusV1.Read, [new(PostingSide.Debit, Dollar, 34.5555m, .30m, amount, items)], 0);
        harness.Port.Answers[(AccountingSubledgerKindsV1.Party, null)] = AccountingSubledgerReadAnswerV1.Found([new(Dollar, .30m)]);

        var check = await harness.Gate().CheckAsync(Company, ForeignDraft((.30m, 34.5555m, amount)));

        Assert.Equal(readable ? [] : [AccountingOpeningJournalCodesV1.ForeignItemsUnavailable], check.Refusals);
    }

    [Fact]
    public async Task TL_moved_between_two_lines_of_one_rate_does_not_hide_behind_an_equal_total()
    {
        var harness = ForeignHarness();
        harness.ForeignItems = new(AccountingOpeningForeignItemsStatusV1.Read, [new(PostingSide.Debit, Dollar, 40m, 1500m, 60000m, 2)], 0);

        Assert.Empty((await harness.Gate().CheckAsync(Company, ForeignDraft((1000m, 40m, 40000m), (500m, 40m, 20000m)))).Refusals);
        Assert.Equal([AccountingOpeningJournalCodesV1.ForeignItemsDifference],
            (await harness.Gate().CheckAsync(Company, ForeignDraft((1000m, 40m, 30000m), (500m, 40m, 30000m)))).Refusals);
    }

    [Fact]
    public async Task A_customer_balance_written_only_in_TL_does_not_hide_the_missing_foreign_lines()
    {
        var check = await ForeignHarness().Gate().CheckAsync(Company, Draft(
        [
            new ProposedLine("bank", new AccountRef(Company, Bank), PostingSide.Debit, 1000m),
            new ProposedLine("customers", new AccountRef(Company, Customers), PostingSide.Debit, 61000m),
            new ProposedLine("equity", new AccountRef(Company, Equity), PostingSide.Credit, 62000m),
        ]));

        Assert.Equal([AccountingOpeningJournalCodesV1.ForeignItemsDifference, AccountingOpeningJournalCodesV1.SubledgerDifference], check.Refusals);
    }

    [Fact]
    public async Task An_item_without_its_own_rate_waits_and_an_owner_that_cannot_tell_is_503_not_none()
    {
        var draft = ForeignDraft((1000m, 40m, 40000m), (500m, 42m, 21000m));
        var missing = ForeignHarness();
        missing.ForeignItems = missing.ForeignItems! with { ItemsWithoutRate = 1 };
        var undecided = ForeignHarness();
        undecided.ForeignItems = undecided.ForeignItems! with { InstrumentsWithoutRule = 1 };
        Assert.Equal([AccountingOpeningJournalCodesV1.ForeignInstrumentPending], (await undecided.Gate().CheckAsync(Company, draft)).Refusals);
        Assert.Contains(AccountingOpeningJournalCodesV1.ForeignInstrumentPending, AccountingOpeningJournalCodesV1.ApprovalConflicts);
        var down = ForeignHarness();
        down.ForeignItems = null;
        var unbound = ForeignHarness();
        unbound.ForeignItemsUnbound = true;

        Assert.Equal([AccountingOpeningJournalCodesV1.ForeignRateMissing], (await missing.Gate().CheckAsync(Company, draft)).Refusals);
        Assert.Equal([AccountingOpeningJournalCodesV1.ForeignItemsUnavailable], (await down.Gate().CheckAsync(Company, draft)).Refusals);
        Assert.Equal([AccountingOpeningJournalCodesV1.ForeignItemsUnavailable], (await unbound.Gate().CheckAsync(Company, draft)).Refusals);
        Assert.DoesNotContain(AccountingOpeningJournalCodesV1.ForeignItemsUnavailable, AccountingOpeningJournalCodesV1.ApprovalConflicts);
    }

    [Fact]
    public async Task A_foreign_line_on_the_bank_account_waits_for_the_rate_rule()
    {
        var harness = ForeignHarness();
        var draft = ForeignDraft((1000m, 40m, 40000m), (500m, 42m, 21000m));
        var foreign = draft.Foreign!.ToArray();
        foreign[0] = foreign[1];

        var check = await harness.Gate().CheckAsync(Company, draft with { Foreign = foreign });

        Assert.Equal(AccountingOpeningJournalCodesV1.ForeignCashRatePending, check.Refusals[0]);
    }

    /// <summary>Until Finance has answered that there is none, a company without foreign balances is not told apart from one whose balances cancel out.</summary>
    [Fact]
    public async Task A_company_without_foreign_items_passes_only_after_Finance_has_said_so()
    {
        var harness = new Harness(bankBalance: 1000m);
        var check = await harness.Gate().CheckAsync(Company, Draft("1000.00"));

        Assert.True(check.CanApprove, string.Join(",", check.Refusals));
        Assert.Null(check.ForeignItems);
        Assert.Equal(1, harness.ForeignItemsReads);
        var unbound = new Harness(bankBalance: 1000m) { ForeignItemsUnbound = true };
        Assert.Equal([AccountingOpeningJournalCodesV1.ForeignItemsUnavailable], (await unbound.Gate().CheckAsync(Company, Draft("1000.00"))).Refusals);
    }

    /// <summary>A customer owes 1,000 USD at 40 and a supplier is owed 1,000 USD at 42 (and the other way round): the party balance is 0.</summary>
    [Theory]
    [InlineData(PostingSide.Debit, PostingSide.Credit, true)]
    [InlineData(PostingSide.Credit, PostingSide.Debit, true)]
    [InlineData(PostingSide.Debit, PostingSide.Credit, false)]
    public async Task Foreign_items_that_cancel_out_still_stop_an_opening_that_does_not_carry_them(PostingSide first, PostingSide second, bool closedCurrencyIsListed)
    {
        var harness = ForeignHarness();
        harness.Port.Answers[(AccountingSubledgerKindsV1.Party, null)] =
            AccountingSubledgerReadAnswerV1.Found(closedCurrencyIsListed ? [new(Dollar, 0m)] : []);
        harness.ForeignItems = new(AccountingOpeningForeignItemsStatusV1.Read, [new(first, Dollar, 40m, 1000m, 40000m, 1), new(second, Dollar, 42m, 1000m, 42000m, 1)], 0);

        var check = await harness.Gate().CheckAsync(Company, Draft("1000.00"));

        Assert.Equal([AccountingOpeningJournalCodesV1.ForeignItemsDifference], check.Refusals);
        Assert.Equal([("40000", "0"), ("42000", "0")], check.ForeignItems!.OrderBy(row => row.ExchangeRate).Select(row => (row.LocalAmount, row.DraftLocalAmount)));
        harness.ForeignItems = new(AccountingOpeningForeignItemsStatusV1.Read, [], 3);
        Assert.Equal([AccountingOpeningJournalCodesV1.ForeignRateMissing], (await harness.Gate().CheckAsync(Company, Draft("1000.00"))).Refusals);
    }

    /// <summary>
    /// kural: 120, 320, 159 and 340 are compared as one group in TL. This fact only shows what follows: 1,370,000 receivable and
    /// 80,000 payable written as 1,400,000 and 110,000 have the same net and pass, with both sides named as a warning. A change of that rule must change this fact.
    /// </summary>
    [Fact]
    public async Task In_TL_the_party_accounts_are_one_group_so_equal_mistakes_on_both_sides_are_a_warning_and_no_refusal()
    {
        var harness = ForeignHarness();
        harness.ForeignItems = new(AccountingOpeningForeignItemsStatusV1.Read, [], 0) { PartySides = new(1_370_000m, 80_000m) };
        harness.Port.Answers[(AccountingSubledgerKindsV1.Party, null)] = AccountingSubledgerReadAnswerV1.Found([new(Lira, 1_290_000m)]);

        var draft = Draft(
        [
            new ProposedLine("bank", new AccountRef(Company, Bank), PostingSide.Debit, 1000m),
            new ProposedLine("receivable", new AccountRef(Company, Customers), PostingSide.Debit, 1_400_000m),
            new ProposedLine("payable", new AccountRef(Company, Customers), PostingSide.Credit, 110_000m),
            new ProposedLine("equity", new AccountRef(Company, Equity), PostingSide.Credit, 1_291_000m),
        ]);
        var check = await harness.Gate().CheckAsync(Company, draft);

        Assert.True(check.CanApprove, string.Join(",", check.Refusals));
        Assert.Equal(new AccountingOpeningPartySideWarningV1("1370000", "1400000", "30000", "80000", "110000", "30000"), check.PartySides);

        harness.ForeignItems = harness.ForeignItems with { PartySides = new(1_400_000m, 110_000m) };
        Assert.Null((await harness.Gate().CheckAsync(Company, draft)).PartySides);
        harness.ForeignItems = harness.ForeignItems with { PartySides = null };
        Assert.Null((await harness.Gate().CheckAsync(Company, draft)).PartySides);
    }

    private static Harness ForeignHarness()
    {
        var harness = new Harness(bankBalance: 1000m)
        {
            ForeignItems = new(AccountingOpeningForeignItemsStatusV1.Read,
            [
                new(PostingSide.Debit, Dollar, 40m, 1000m, 40000m, 1),
                new(PostingSide.Debit, Dollar, 42m, 500m, 21000m, 1),
            ], 0),
        };
        harness.Controls.Add(Control(Customers, AccountingSubledgerKindsV1.Party, null, "120.SENTETIK"));
        harness.PlanRows.Add(new(new AccountRef(Company, Customers), "120.SENTETIK", "SENTETIK alıcılar"));
        harness.Port.Answers[(AccountingSubledgerKindsV1.Party, null)] = AccountingSubledgerReadAnswerV1.Found([new(Dollar, 1500m)]);
        return harness;
    }

    /// <summary>The bank 1000 TL, one customer line per given (amount, rate, TL) and the counter account.</summary>
    private static NormalJournalDraftRecordV1 ForeignDraft(params (decimal Amount, decimal Rate, decimal Tl)[] invoices) =>
        Draft(
        [
            new ProposedLine("bank", new AccountRef(Company, Bank), PostingSide.Debit, 1000m),
            .. invoices.Select(invoice => new ProposedLine("customers", new AccountRef(Company, Customers), PostingSide.Debit, invoice.Tl)),
            new ProposedLine("equity", new AccountRef(Company, Equity), PostingSide.Credit, 1000m + invoices.Sum(invoice => invoice.Tl)),
        ]) with
        {
            Foreign =
            [
                null,
                .. invoices.Select(invoice => new AccountingForeignAmountV1(Dollar, invoice.Amount, invoice.Rate, OpeningDate,
                    AccountingOpeningForeignLinesV1.RateType, "source-document")),
                null,
            ],
        };

    private sealed class ForeignItemsPort(Harness harness) : IAccountingOpeningForeignItemsReadPortV1
    {
        public Task<AccountingOpeningForeignItemsAnswerV1> ReadAsync(Guid companyId, DateOnly cutoff, CancellationToken cancellationToken = default)
        {
            Assert.Equal((Company, OpeningDate), (companyId, cutoff));
            harness.ForeignItemsReads++;
            return Task.FromResult(harness.ForeignItems ?? throw new InvalidOperationException("SENTETIK: Finance down."));
        }
    }
}
