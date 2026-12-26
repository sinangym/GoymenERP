using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// Q-19 Şekil B: the opening gate (trial balance through the accounting date + draft ↔ sub-ledger, tolerance 0) and the
/// closed flow without an approved opening row. Every account, amount, currency and source here is SENTETIK; no mapping,
/// counter account, scope or rate is chosen.
/// </summary>
public sealed partial class AccountingOpeningJournalGateV1Tests
{
    private static readonly Guid Company = Guid.Parse("0be0a000-0000-4000-8000-000000000001");
    private static readonly Guid Lira = SettingsCurrencyIdentitiesV1.TurkishLira;
    private static readonly Guid Dollar = Guid.Parse("0be0a000-0000-4000-8000-0000000000a2");
    private static readonly Guid Bank = Guid.Parse("0be0a000-0000-4000-8000-000000000102");
    private static readonly Guid Equity = Guid.Parse("0be0a000-0000-4000-8000-000000000500");
    private static readonly Guid BankScope = Guid.Parse("0be0a000-0000-4000-8000-0000000000b1");
    private static readonly Guid CashScope = Guid.Parse("0be0a000-0000-4000-8000-0000000000b2");
    private static readonly Guid RawMaterial = Guid.Parse("0be0a000-0000-4000-8000-000000000150");
    private static readonly Guid TradeGoods = Guid.Parse("0be0a000-0000-4000-8000-000000000153");
    private static readonly Guid Source = Guid.Parse("0be0a000-0000-4000-8000-0000000000c1");
    private static readonly Guid Actor = Guid.Parse("0be0a000-0000-4000-8000-0000000000d1");
    private static readonly Guid Checker = Guid.Parse("0be0a000-0000-4000-8000-0000000000d2");
    private static readonly Guid Purposer = Guid.Parse("0be0a000-0000-4000-8000-0000000000d3");
    private static readonly DateOnly OpeningDate = new(2026, 12, 31);
    private static readonly DateTimeOffset At = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task An_equal_draft_can_be_approved_and_the_draft_lines_are_added_to_the_trial_balance_through_its_date()
    {
        var harness = new Harness(bankBalance: 1000m);

        var check = await harness.Gate().CheckAsync(Company, Draft("1000.00"));

        Assert.True(check.CanApprove);
        Assert.Empty(check.Refusals);
        var line = Assert.Single(check.Lines);
        Assert.Equal((AccountingSubledgerKindsV1.Bank, (Guid?)Lira, "1000", "1000", "0", AccountingSubledgerReconciliationStatusesV1.Equal),
            (line.SubledgerKind, line.CurrencyId, line.TrialBalance, line.Subledger, line.Difference, line.Status));
        Assert.Equal((DateOnly.MinValue, OpeningDate), (harness.Ledger.From, harness.Ledger.Through));
        Assert.Contains((AccountingSubledgerKindsV1.Bank, (Guid?)BankScope, OpeningDate), harness.Port.Calls);
        Assert.All(harness.Port.Calls, call => Assert.Equal(OpeningDate, call.AsOf));
        Assert.Empty(check.Gaps);
        Assert.Equal(AccountingOpeningStockMovementStatusesV1.None, check.StockMovement.Status);
    }

    [Fact]
    public async Task Without_an_approved_cutoff_date_or_on_another_date_the_opening_draft_is_refused()
    {
        var none = new Harness(bankBalance: 1000m) { ApprovedCutoff = null };
        Assert.Equal([AccountingOpeningJournalCodesV1.CutoffMissing], (await none.Gate().CheckAsync(Company, Draft("1000.00"))).Refusals);

        var waiting = new Harness(bankBalance: 1000m) { CutoffOnlyProposed = true };
        Assert.Equal([AccountingOpeningJournalCodesV1.CutoffMissing],
            (await waiting.Gate().CheckAsync(Company, Draft("1000.00"))).Refusals);

        var other = new Harness(bankBalance: 1000m) { ApprovedCutoff = OpeningDate.AddDays(-1) };
        var check = await other.Gate().CheckAsync(Company, Draft("1000.00"));
        Assert.False(check.CanApprove);
        Assert.Equal([AccountingOpeningJournalCodesV1.CutoffMismatch], check.Refusals);
    }

    [Theory]
    [InlineData(AccountingOpeningCutoffReadStatusV1.Missing, false, AccountingOpeningJournalCodesV1.CutoffMissing)]
    [InlineData(AccountingOpeningCutoffReadStatusV1.Unavailable, false, AccountingOpeningJournalCodesV1.CutoffUnavailable)]
    [InlineData(AccountingOpeningCutoffReadStatusV1.Approved, false, AccountingOpeningJournalCodesV1.CutoffUnavailable)]
    [InlineData(null, false, AccountingOpeningJournalCodesV1.CutoffUnavailable)]
    [InlineData(null, true, AccountingOpeningJournalCodesV1.CutoffUnavailable)]
    public async Task Without_an_active_cutoff_date_the_opening_stays_closed(AccountingOpeningCutoffReadStatusV1? status, bool unbound, string code)
    {
        // Approved without a date is an answer nobody may trust; no status = the read throws; a host without the read is closed as well.
        var harness = new Harness(bankBalance: 1000m)
        {
            CutoffUnbound = unbound,
            CutoffAnswer = () => status is { } given ? new(given, null) : throw new InvalidOperationException(),
        };

        var check = await harness.Gate().CheckAsync(Company, Draft("1000.00"));

        Assert.False(check.CanApprove);
        Assert.Equal([code], check.Refusals);
    }

    [Fact]
    public async Task The_definition_of_another_company_is_unreadable_and_a_lost_race_with_a_change_keeps_its_own_answer()
    {
        var foreign = new Harness(bankBalance: 1000m) { CutoffCompany = Guid.NewGuid() };
        Assert.Equal([AccountingOpeningJournalCodesV1.CutoffUnavailable],
            (await foreign.Gate().CheckAsync(Company, Draft("1000.00"))).Refusals);

        var lost = new Harness(bankBalance: 1000m)
        {
            CutoffAnswer = () => throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange, "SENTETIK"),
        };
        var thrown = await Assert.ThrowsAsync<AccountingStoreException>(() => lost.Gate().CheckAsync(Company, Draft("1000.00")));
        Assert.Equal(AccountingStoreCodes.ConcurrentChange, thrown.Code);
    }

    [Theory]
    [InlineData("999.99", "-0.01")]
    [InlineData("1000.01", "0.01")]
    public async Task One_kurus_either_way_stops_the_approval_with_the_subledger_difference(string amount, string difference)
    {
        var check = await new Harness(bankBalance: 1000m).Gate().CheckAsync(Company, Draft(amount));

        Assert.False(check.CanApprove);
        Assert.Equal([AccountingOpeningJournalCodesV1.SubledgerDifference], check.Refusals);
        Assert.Equal(difference, Assert.Single(check.Lines).Difference);
    }

    [Fact]
    public async Task An_unreadable_or_denied_subledger_stops_the_approval()
    {
        var unavailable = new Harness(bankBalance: null);

        var check = await unavailable.Gate().CheckAsync(Company, Draft("1000.00"));

        Assert.Equal([AccountingOpeningJournalCodesV1.SubledgerUnavailable], check.Refusals);
        Assert.Equal(AccountingSubledgerReconciliationStatusesV1.Unavailable, Assert.Single(check.Lines).Status);
    }

    [Fact]
    public async Task Without_an_approved_opening_row_the_flow_is_closed_and_the_reason_is_named()
    {
        var harness = new Harness(bankBalance: 1000m) { Bindings = [] };

        var check = await harness.Gate().CheckAsync(Company, Draft("1000.00"));

        Assert.Equal([AccountingOpeningJournalCodesV1.MappingMissing], check.Refusals);
    }

    [Fact]
    public async Task A_draft_of_another_purpose_or_a_source_of_another_kind_is_a_purpose_mismatch()
    {
        var harness = new Harness(bankBalance: 1000m);
        var other = await harness.Gate().CheckAsync(Company, Draft("1000.00", purpose: "approved-normal-receipt"));
        harness.Kind = NormalJournalSourceKindsV1.RecordedManualReceipt;
        var foreignKind = await harness.Gate().CheckAsync(Company, Draft("1000.00"));

        Assert.Equal([AccountingOpeningJournalCodesV1.PurposeMismatch], other.Refusals);
        Assert.Equal([AccountingOpeningJournalCodesV1.PurposeMismatch], foreignKind.Refusals);
        Assert.Empty(foreignKind.Lines);
    }

    [Fact]
    public async Task A_posted_opening_in_the_currency_a_non_opening_stock_movement_or_no_control_rows_stop_the_approval()
    {
        var posted = new Harness(bankBalance: 0m);
        var journal = Guid.NewGuid();
        posted.Posted.Add(new AccountingOpeningJournalPostedRowV1(journal, Source, Lira, OpeningDate));
        var stocked = new Harness(bankBalance: 1000m)
        {
            Stock = new AccountingOpeningStockMovementAnswerV1(AccountingOpeningStockMovementStatusesV1.Exists, 2, At,
                "purchasing.goods-acceptance"),
        };
        var unknownStock = new Harness(bankBalance: 1000m) { Stock = null };
        var unmapped = new Harness(bankBalance: 1000m);
        unmapped.Controls.Clear();

        var second = await posted.Gate().CheckAsync(Company, Draft("1000.00"));
        Assert.Contains(AccountingOpeningJournalCodesV1.AlreadyPosted, second.Refusals);
        Assert.Equal(journal, second.PostedOpeningJournalId);
        Assert.Equal([AccountingOpeningJournalCodesV1.StockMovementExists],
            (await stocked.Gate().CheckAsync(Company, Draft("1000.00"))).Refusals);
        Assert.Equal([AccountingOpeningJournalCodesV1.StockMovementUnavailable],
            (await unknownStock.Gate().CheckAsync(Company, Draft("1000.00"))).Refusals);
        Assert.Equal([AccountingOpeningJournalCodesV1.ControlAccountsMissing],
            (await unmapped.Gate().CheckAsync(Company, Draft("1000.00"))).Refusals);
    }

    [Fact]
    public async Task A_foreign_bank_or_cash_balance_makes_the_one_TL_opening_wait_with_its_reason()
    {
        // The opening is one TL journal: a dollar bank balance left out would never be opened, and its rate is the accountant's (D6).
        var bank = new Harness(bankBalance: 1000m);
        bank.Port.Extra = new AccountingSubledgerBalanceV1(Dollar, 7m);
        var cash = new Harness(bankBalance: 1000m);
        cash.Scopes[AccountingSubledgerKindsV1.Cash] = AccountingSubledgerScopeListAnswerV1.Found([new(CashScope, "SENTETIK kasa")]);
        cash.Port.Answers[(AccountingSubledgerKindsV1.Cash, CashScope)] = AccountingSubledgerReadAnswerV1.Found([new(Dollar, 7m)]);

        var mapped = await bank.Gate().CheckAsync(Company, Draft("1000.00"));
        var unmapped = await cash.Gate().CheckAsync(Company, Draft("1000.00"));

        Assert.False(mapped.CanApprove);
        Assert.Equal(AccountingOpeningJournalCodesV1.ForeignCashRatePending, mapped.Refusals[0]);
        Assert.Equal(("0", "7"), mapped.Lines.Where(line => line.CurrencyId == Dollar).Select(line => (line.TrialBalance, line.Subledger)).Single());
        Assert.Equal([AccountingOpeningJournalCodesV1.ForeignCashRatePending, AccountingOpeningJournalCodesV1.ControlAccountMissing],
            unmapped.Refusals);
        Assert.Equal((AccountingSubledgerKindsV1.Cash, (Guid?)Dollar, "7"),
            unmapped.Gaps.Select(gap => (gap.SubledgerKind, gap.CurrencyId, gap.Subledger)).Single());
        Assert.All(new[] { mapped, unmapped }, check => Assert.Empty(check.NotCompared));
    }

    [Fact]
    public async Task Only_cash_mapped_while_an_unmapped_bank_holds_a_balance_stops_the_approval_and_names_the_bank()
    {
        // v2 item 1: the cash line is Equal, but the bank the owner lists has 500 and no control account.
        var harness = new Harness(bankBalance: 500m);
        harness.Controls.Clear();
        harness.Controls.Add(Control(Bank, AccountingSubledgerKindsV1.Cash, CashScope, "100.SENTETIK"));
        harness.Scopes[AccountingSubledgerKindsV1.Cash] = AccountingSubledgerScopeListAnswerV1.Found([new(CashScope, "SENTETIK kasa")]);
        harness.Port.Answers[(AccountingSubledgerKindsV1.Cash, CashScope)] = AccountingSubledgerReadAnswerV1.Found([new(Lira, 1000m)]);

        var check = await harness.Gate().CheckAsync(Company, Draft("1000.00"));

        Assert.False(check.CanApprove);
        Assert.Equal([AccountingOpeningJournalCodesV1.ControlAccountMissing], check.Refusals);
        Assert.Equal(AccountingSubledgerReconciliationStatusesV1.Equal, Assert.Single(check.Lines).Status);
        Assert.Equal(new AccountingOpeningJournalGapV1(AccountingSubledgerKindsV1.Bank, BankScope, "SENTETIK banka", Lira, "500",
            AccountingOpeningJournalGapStatusesV1.ControlAccountMissing, null, null, null), Assert.Single(check.Gaps));
    }

    [Theory]
    [InlineData(AccountingSubledgerKindsV1.Party)]
    [InlineData(AccountingSubledgerKindsV1.Stock)]
    public async Task An_unmapped_party_or_stock_balance_stops_the_approval_with_its_kind(string kind)
    {
        var harness = new Harness(bankBalance: 1000m);
        harness.Port.Answers[(kind, null)] = kind == AccountingSubledgerKindsV1.Stock
            ? AccountingSubledgerReadAnswerV1.Found([new(Lira, 3m)], At)
            : AccountingSubledgerReadAnswerV1.Found([new(Lira, -3m)]);

        var check = await harness.Gate().CheckAsync(Company, Draft("1000.00"));

        Assert.Equal([AccountingOpeningJournalCodesV1.ControlAccountMissing], check.Refusals);
        var gap = Assert.Single(check.Gaps);
        Assert.Equal((kind, (Guid?)null, AccountingOpeningJournalGapStatusesV1.ControlAccountMissing),
            (gap.SubledgerKind, gap.ScopeId, gap.Status));
    }

    [Fact]
    public async Task An_unmapped_zero_stops_nothing_and_a_draft_that_is_not_in_TL_only_shows_the_other_currencies()
    {
        var harness = new Harness(bankBalance: 1000m);
        harness.Port.Answers[(AccountingSubledgerKindsV1.Party, null)] = AccountingSubledgerReadAnswerV1.Found([new(Lira, 0m), new(Dollar, 0m)]);
        var tl = await harness.Gate().CheckAsync(Company, Draft("1000.00"));
        Assert.True(tl.CanApprove, string.Join(",", tl.Refusals));
        Assert.Empty(tl.Gaps);

        // A dollar draft is refused first of all; the report still names what it does not carry.
        var draft = Draft("1000.00");
        var dollar = await harness.Gate().CheckAsync(Company, draft with { Request = draft.Request with { CurrencyId = Dollar } });
        Assert.Equal(AccountingOpeningJournalCodesV1.TlEquivalentMissing, dollar.Refusals[0]);
        var other = Assert.Single(dollar.NotCompared);
        Assert.Equal((AccountingSubledgerKindsV1.Bank, (Guid?)Lira, "1000", AccountingOpeningJournalGapStatusesV1.NotCompared),
            (other.SubledgerKind, other.CurrencyId, other.Subledger, other.Status));
        var notEntered = AccountingOpeningJournalNotEnteredV1.ByCurrency([dollar]);
        Assert.Equal((dollar.DraftId, Dollar, "1000"), notEntered[Lira].Select(left => (left.DraftId, left.DraftCurrencyId, left.Amount)).Single());
        // A zero balance left out is never warned about.
        Assert.Empty(AccountingOpeningJournalNotEnteredV1.ByCurrency([dollar with { NotCompared = [other with { Subledger = "0" }] }]));
        Assert.Empty(AccountingOpeningJournalNotEnteredV1.ByCurrency([dollar with { NotCompared = [] }]));
    }

    [Fact]
    public async Task An_owner_that_cannot_list_or_read_an_unmapped_scope_stops_the_approval()
    {
        var unlisted = new Harness(bankBalance: 1000m);
        unlisted.Scopes[AccountingSubledgerKindsV1.Cash] = AccountingSubledgerScopeListAnswerV1.Denied();
        var unread = new Harness(bankBalance: 1000m);
        unread.Port.Answers[(AccountingSubledgerKindsV1.Party, null)] = AccountingSubledgerReadAnswerV1.Denied();
        var unconnected = new Harness(bankBalance: 1000m) { ScopeListConnected = false };

        var listed = await unlisted.Gate().CheckAsync(Company, Draft("1000.00"));
        var read = await unread.Gate().CheckAsync(Company, Draft("1000.00"));
        var none = await unconnected.Gate().CheckAsync(Company, Draft("1000.00"));

        Assert.Equal([AccountingOpeningJournalCodesV1.SubledgerUnavailable], listed.Refusals);
        Assert.Equal((AccountingSubledgerKindsV1.Cash, AccountingOpeningJournalGapStatusesV1.Unavailable,
            AccountingSubledgerUnavailableReasonsV1.Denied), (listed.Gaps[0].SubledgerKind, listed.Gaps[0].Status, listed.Gaps[0].UnavailableReason));
        Assert.Equal([AccountingOpeningJournalCodesV1.SubledgerUnavailable], read.Refusals);
        Assert.Equal(AccountingSubledgerKindsV1.Party, Assert.Single(read.Gaps).SubledgerKind);
        Assert.Equal([AccountingOpeningJournalCodesV1.SubledgerUnavailable], none.Refusals);
        Assert.Equal([AccountingSubledgerKindsV1.Bank, AccountingSubledgerKindsV1.Cash], none.Gaps.Select(gap => gap.SubledgerKind));
    }

    [Fact]
    public async Task Stock_is_one_total_and_per_account_the_codes_under_each_purpose_must_match_the_trial_balance()
    {
        // YOL-D151: Inventory 1000 = code A 600 (production input → 150) + code B 400 (resale → 153). 600/400 passes; the
        // swapped 400/600 keeps the total but stops per account (|200| ≥ 0,01).
        var check = await StockHarness(1000m).Gate().CheckAsync(Company,
            StockDraft(("raw", RawMaterial, 600m), ("trade", TradeGoods, 400m)));
        var swapped = await StockHarness(1000m).Gate().CheckAsync(Company,
            StockDraft(("raw", RawMaterial, 400m), ("trade", TradeGoods, 600m)));

        Assert.True(check.CanApprove, string.Join(",", check.Refusals));
        var stock = Assert.Single(check.Lines, line => line.SubledgerKind == AccountingSubledgerKindsV1.Stock);
        Assert.Equal(("1000", "1000", AccountingSubledgerReconciliationStatusesV1.Equal), (stock.TrialBalance, stock.Subledger, stock.Status));
        Assert.Equal(
            [
                new AccountingOpeningJournalStockAccountV1(RawMaterial, "150.SENTETIK", "600", "600", "0",
                    AccountingOpeningStockAccountStatusesV1.Equal, OtherUnitPositions: 0),
                new AccountingOpeningJournalStockAccountV1(TradeGoods, "153.SENTETIK", "400", "400", "0",
                    AccountingOpeningStockAccountStatusesV1.Equal, OtherUnitPositions: 0),
            ],
            check.StockAccounts);
        Assert.Equal([AccountingOpeningJournalCodesV1.StockAccountDifference], swapped.Refusals);
        Assert.Equal(["-200", "200"], swapped.StockAccounts.Select(row => row.Difference));
    }

    [Fact]
    public async Task A_quantity_at_no_value_stops_the_opening_even_when_every_amount_agrees()
    {
        var harness = StockHarness(1000m);
        var (location, product) = (Guid.NewGuid(), Guid.NewGuid());
        harness.Codes[1] = harness.Codes[1] with { QuantityKg = 50m, Unvalued = [new(location, product, 12.5m, true)] };

        var check = await harness.Gate().CheckAsync(Company, StockDraft(("raw", RawMaterial, 600m), ("trade", TradeGoods, 400m)));

        Assert.False(check.CanApprove);
        Assert.Equal([AccountingOpeningJournalCodesV1.StockValueMissing], check.Refusals);
        Assert.Contains(AccountingOpeningJournalCodesV1.StockValueMissing, AccountingOpeningJournalCodesV1.ApprovalConflicts);
        Assert.Equal(new AccountingOpeningJournalUnvaluedStockV1(location, product, "12.5", true),
            Assert.Single(Assert.Single(check.StockCodes, code => code.MikroCode == "SYN-B").Unvalued));
    }

    [Fact]
    public async Task One_kurus_off_the_stock_total_stops_and_unmapped_stock_with_a_value_stops_too()
    {
        var kurus = await StockHarness(1000m).Gate().CheckAsync(Company,
            StockDraft(("raw", RawMaterial, 600m), ("trade", TradeGoods, 399.99m)));
        var unmapped = new Harness(bankBalance: 1000m);
        unmapped.Port.Answers[(AccountingSubledgerKindsV1.Stock, null)] = AccountingSubledgerReadAnswerV1.Found([new(Lira, 1000m)], At);

        Assert.Equal([AccountingOpeningJournalCodesV1.SubledgerDifference, AccountingOpeningJournalCodesV1.StockAccountDifference],
            kurus.Refusals);
        Assert.Equal("-0.01", Assert.Single(kurus.Lines, line => line.SubledgerKind == AccountingSubledgerKindsV1.Stock).Difference);
        var gap = Assert.Single((await unmapped.Gate().CheckAsync(Company, Draft("1000.00"))).Gaps);
        Assert.Equal((AccountingSubledgerKindsV1.Stock, AccountingOpeningJournalGapStatusesV1.ControlAccountMissing, "1000"),
            (gap.SubledgerKind, gap.Status, gap.Subledger));
    }

    [Fact]
    public async Task An_unvalued_product_names_itself_in_the_refusal_with_figures()
    {
        var product = Guid.Parse("0be0a000-0000-4000-8000-0000000000e1");
        var location = Guid.Parse("0be0a000-0000-4000-8000-0000000000e2");
        var harness = StockHarness(0m);
        var compared = new AccountingStockValuationV1(Lira, "Unavailable", null, "uncosted_stock", location, product, []);
        harness.Port.Answers[(AccountingSubledgerKindsV1.Stock, null)] = AccountingSubledgerReadAnswerV1.UnavailableStock(
            AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable, At, new AccountingStockValueDetailV1(compared, null, null, []));

        var check = await harness.Gate().CheckAsync(Company, StockDraft(("raw", RawMaterial, 1000m)));
        var refusal = AccountingOpeningJournalRefusalV1.Of(check, figuresVisible: true);
        var hidden = AccountingOpeningJournalRefusalV1.Of(check, figuresVisible: false);

        Assert.Contains(AccountingOpeningJournalCodesV1.SubledgerUnavailable, check.Refusals);
        var item = Assert.Single(refusal.Items, item => item.SubledgerKind == AccountingSubledgerKindsV1.Stock);
        Assert.Equal(((Guid?)product, (Guid?)location), (item.UnavailableProductId, item.UnavailableLocationId));
        Assert.All(hidden.Items, hiddenItem => Assert.Null(hiddenItem.UnavailableProductId));
    }

    [Fact]
    public async Task A_draft_of_an_older_rule_version_than_the_active_opening_row_is_refused()
    {
        var harness = new Harness(bankBalance: 1000m) { Bindings = [Binding("opening-rule-v2")] };

        var check = await harness.Gate().CheckAsync(Company, Draft("1000.00"));

        Assert.Equal([AccountingOpeningJournalCodesV1.RuleVersionMismatch], check.Refusals);
    }

    [Fact]
    public async Task A_failing_inventory_read_is_unavailable_never_a_crash_or_none()
    {
        var harness = new Harness(bankBalance: 1000m) { StockThrows = true };

        var check = await harness.Gate().CheckAsync(Company, Draft("1000.00"));

        Assert.Equal(AccountingOpeningStockMovementStatusesV1.Unavailable, check.StockMovement.Status);
        Assert.Equal([AccountingOpeningJournalCodesV1.StockMovementUnavailable], check.Refusals);
        Assert.DoesNotContain(AccountingOpeningJournalCodesV1.StockMovementUnavailable, AccountingOpeningJournalCodesV1.ApprovalConflicts);
    }

    [Fact]
    public async Task A_failing_owner_read_or_scope_list_is_unavailable_never_a_crash()
    {
        var harness = new Harness(bankBalance: 1000m) { ThrowingOwners = true };

        var check = await harness.Gate().CheckAsync(Company, Draft("1000.00"));

        Assert.False(check.CanApprove);
        Assert.Equal([AccountingOpeningJournalCodesV1.SubledgerUnavailable], check.Refusals);
        Assert.All(check.Lines, line => Assert.Equal(AccountingSubledgerReconciliationStatusesV1.Unavailable, line.Status));
        Assert.All(check.Gaps, gap => Assert.Equal(AccountingOpeningJournalGapStatusesV1.Unavailable, gap.Status));
    }

    private static Harness StockHarness(decimal stockValue)
    {
        var harness = new Harness(bankBalance: 1000m);
        harness.Controls.Add(Control(RawMaterial, AccountingSubledgerKindsV1.Stock, null, "150.SENTETIK"));
        harness.Controls.Add(Control(TradeGoods, AccountingSubledgerKindsV1.Stock, null, "153.SENTETIK"));
        harness.Port.Answers[(AccountingSubledgerKindsV1.Stock, null)] =
            AccountingSubledgerReadAnswerV1.Found([new(Lira, stockValue)], At);
        // SENTETIK Mikro codes: A (60 %) is production input, B (40 %) resale; chosen before the draft by someone else.
        harness.Codes.Add(new AccountingOpeningStockCodeValueV1("SYN-A", stockValue * 0.6m));
        harness.Codes.Add(new AccountingOpeningStockCodeValueV1("SYN-B", stockValue * 0.4m));
        harness.Choose("SYN-A", AccountingOpeningStockPurposesV1.ProductionInput);
        harness.Choose("SYN-B", AccountingOpeningStockPurposesV1.Resale);
        return harness;
    }

    /// <summary>The bank 1000 (Equal) and the given stock lines against the counter account.</summary>
    private static NormalJournalDraftRecordV1 StockDraft(params (string Key, Guid Account, decimal Amount)[] stock) =>
        Draft([
            new ProposedLine("bank", new AccountRef(Company, Bank), PostingSide.Debit, 1000m),
            .. stock.Select(line => new ProposedLine(line.Key, new AccountRef(Company, line.Account), PostingSide.Debit, line.Amount)),
            new ProposedLine("equity", new AccountRef(Company, Equity), PostingSide.Credit, 1000m + stock.Sum(line => line.Amount)),
        ]);

    private static AccountingSubledgerControlAccountRecordV1 Control(Guid account, string kind, Guid? scope, string code) =>
        new(Guid.NewGuid(), Company, account, code, kind, scope, null, true, 2, Actor, At, Checker, At, ApprovedByUserId: Checker,
            ApprovedAtUtc: At, ApprovedRequestedByUserId: Actor);

    private static NormalJournalDraftRecordV1 Draft(string amount, string purpose = AccountingOpeningJournalV1.PostingPurpose)
    {
        var value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
        return Draft(
            [
                new ProposedLine("bank", new AccountRef(Company, Bank), PostingSide.Debit, value),
                new ProposedLine("equity", new AccountRef(Company, Equity), PostingSide.Credit, value),
            ], purpose);
    }

    private static NormalJournalDraftRecordV1 Draft(IReadOnlyList<ProposedLine> lines,
        string purpose = AccountingOpeningJournalV1.PostingPurpose)
    {
        var request = new PostingRequest("accounting.public-normal-journal.v1", "m", Guid.NewGuid(),
            new SourceReference(Company, Source, purpose), "opening-rule-v1", Lira,
            new PostingDates(OpeningDate, OpeningDate, null, At), lines);
        return new NormalJournalDraftRecordV1(request.JournalId, Company, 1, NormalJournalDraftStatusV1.Draft, Actor, At, null,
            null, null, null, "plan-v1", new string('A', 64), Checker, At, Checker, At, request);
    }

    private static ApprovedNormalJournalSourceBindingV1 Binding(string ruleVersion = "opening-rule-v1")
    {
        var mirror = new AccountPlanMirrorV1(Company, "plan-v1", new string('A', 64), Checker, At,
        [
            new AccountPlanMirrorRowV1(new AccountRef(Company, Bank), "102.SENTETIK", "SENTETIK banka"),
            new AccountPlanMirrorRowV1(new AccountRef(Company, Equity), "500.SENTETIK", "SENTETIK karşı hesap"),
        ]);
        var rule = new NormalJournalPostingRuleV1(mirror, AccountingOpeningJournalV1.PostingPurpose, ruleVersion, Checker, At,
        [
            new NormalJournalMappingV1("bank", PostingSide.Debit, new AccountRef(Company, Bank)),
            new NormalJournalMappingV1("equity", PostingSide.Credit, new AccountRef(Company, Equity)),
        ]);
        return new ApprovedNormalJournalSourceBindingV1(Company, Source, AccountingOpeningJournalV1.SourceKind, "mizan-v1",
            "opening", "1", Lira, rule);
    }

    private sealed class Harness(decimal? bankBalance)
    {
        public IReadOnlyList<ApprovedNormalJournalSourceBindingV1> Bindings { get; set; } = [Binding()];
        public string? Kind { get; set; } = AccountingOpeningJournalV1.SourceKind;
        public List<AccountingOpeningJournalPostedRowV1> Posted { get; } = [];
        public AccountingOpeningStockMovementAnswerV1? Stock { get; set; } =
            new(AccountingOpeningStockMovementStatusesV1.None, 0, null, null);
        public List<AccountingSubledgerControlAccountRecordV1> Controls { get; } =
        [
            new(Guid.NewGuid(), Company, Bank, "102.SENTETIK", AccountingSubledgerKindsV1.Bank, BankScope, null, true, 2, Actor, At,
                Checker, At, ApprovedByUserId: Checker, ApprovedAtUtc: At, ApprovedRequestedByUserId: Actor),
        ];
        public Ledger Ledger { get; } = new();
        public Port Port { get; } = new(bankBalance);
        public bool StockThrows { get; set; }
        public bool ScopeListConnected { get; set; } = true;
        public Dictionary<string, AccountingSubledgerScopeListAnswerV1> Scopes { get; } = new()
        {
            [AccountingSubledgerKindsV1.Bank] = AccountingSubledgerScopeListAnswerV1.Found([new(BankScope, "SENTETIK banka")]),
            [AccountingSubledgerKindsV1.Cash] = AccountingSubledgerScopeListAnswerV1.Found([]),
        };

        public bool ThrowingOwners { get; set; }

        /// <summary>YOL-D151: Inventory's value per Mikro code (Found unless <see cref="SplitDown"/>).</summary>
        public List<AccountingOpeningStockCodeValueV1> Codes { get; } = [];
        public bool SplitDown { get; set; }
        public List<AccountingOpeningStockPurposeRecordV1> Purposes { get; } = [];
        public List<AccountingOpeningStockPurposeChangeRecordV1> History { get; } = [];

        /// <summary>The purchase-invoice inventory account per purpose (the active mapping; SENTETIK).</summary>
        public Dictionary<string, Guid> Mapping { get; } = new(StringComparer.Ordinal)
        {
            [AccountingOpeningStockPurposesV1.ProductionInput] = RawMaterial,
            [AccountingOpeningStockPurposesV1.Resale] = TradeGoods,
        };

        /// <summary>The approved root table: the SENTETIK stock roots, a customer and a supplier root.</summary>
        public List<AccountingAccountRootRecordV1> Roots { get; } =
        [
            .. new[] { "150", "151", "152", "153", "157" }.Select(code => Root(code, AccountingAccountRootClassesV1.Stock)),
            Root("120", AccountingAccountRootClassesV1.Customer),
            Root("320", AccountingAccountRootClassesV1.Supplier),
        ];

        public List<AccountPlanMirrorRowV1> PlanRows { get; } =
        [
            new(new AccountRef(Company, Bank), "102.SENTETIK", "SENTETIK banka"),
            new(new AccountRef(Company, Equity), "500.SENTETIK", "SENTETIK karşı hesap"),
            new(new AccountRef(Company, RawMaterial), "150.SENTETIK", "SENTETIK ilk madde"),
            new(new AccountRef(Company, TradeGoods), "153.SENTETIK", "SENTETIK ticari mal"),
        ];

        public void Choose(string code, string purpose, Guid? by = null, DateTimeOffset? at = null)
        {
            var version = Purposes.Count(row => row.MikroCode == code) + 1L;
            Purposes.RemoveAll(row => row.MikroCode == code);
            Purposes.Add(new(code, purpose, version, by ?? Purposer, at ?? At.AddHours(-1)));
            History.Add(new(Guid.NewGuid(), code, purpose, null, version, by ?? Purposer, at ?? At.AddHours(-1)));
        }

        public AccountingOpeningJournalGateV1 Gate() => new(new Catalog(this), new Kinds(this), new Openings(this),
            new Controls(this), Ledger, ThrowingOwners ? new OwnersDown() : Port, new FixedTime(),
            StockThrows ? new ThrowingStockPort() : Stock is null ? null : new StockPort(Stock),
            ThrowingOwners ? new OwnersDown() : ScopeListConnected ? new ScopeList(this) : null,
            new Split(this), new PurposeStore(this), new MappingResolver(this), new RootStore(this), new Plans(this),
            CutoffUnbound ? null : CutoffAnswer is { } answer ? new CutoffRead(answer) : new AccountingOpeningCutoffReadV1(new Cutoffs(this)),
            ForeignItemsUnbound ? null : new ForeignItemsPort(this), PendingUnbound ? null : new PendingLinesPort(this));

        /// <summary>Finance's foreign open items; null: it cannot tell.</summary>
        public AccountingOpeningForeignItemsAnswerV1? ForeignItems { get; set; } = new(AccountingOpeningForeignItemsStatusV1.Read, [], 0);
        public bool ForeignItemsUnbound { get; set; }
        public bool PendingUnbound { get; set; }

        /// <summary>Finance's unfinished opening lines; null: the read fails.</summary>
        public AccountingOpeningPendingLinesAnswerV1? Pending { get; set; } = new(AccountingOpeningPendingLinesStatusV1.Read, []);
        public int ForeignItemsReads { get; set; }

        /// <summary>Stands in for the read itself; the real read over the definition otherwise.</summary>
        public Func<AccountingOpeningCutoffAnswerV1>? CutoffAnswer { get; set; }

        public bool CutoffUnbound { get; set; }

        public Guid CutoffCompany { get; set; } = Company;

        /// <summary>Q-19 küçük paket (a): the approved opening cutoff date (SENTETIK; the draft's date by default).</summary>
        public DateOnly? ApprovedCutoff { get; set; } = OpeningDate;

        /// <summary>A waiting proposal of <see cref="ApprovedCutoff"/> instead of an approved date.</summary>
        public bool CutoffOnlyProposed { get; set; }
    }

    private sealed class CutoffRead(Func<AccountingOpeningCutoffAnswerV1> answer) : IAccountingOpeningCutoffReadV1
    {
        public Task<AccountingOpeningCutoffAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(answer());
    }

    private static AccountingAccountRootRecordV1 Root(string code, string rootClass) =>
        new(Guid.NewGuid(), Company, code, rootClass, true, 2, Actor, At, Checker, At, ApprovedByUserId: Checker,
            ApprovedAtUtc: At, ApprovedRequestedByUserId: Actor);

    private sealed class Split(Harness harness) : IAccountingOpeningStockByMikroCodeReadPortV1
    {
        public Task<AccountingOpeningStockByMikroCodeAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(harness.SplitDown
                ? AccountingOpeningStockByMikroCodeAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable)
                : new AccountingOpeningStockByMikroCodeAnswerV1(AccountingOpeningStockByMikroCodeStatusesV1.Found,
                    [.. harness.Codes], [], null, null, null));
    }

    private sealed class PurposeStore(Harness harness) : IAccountingOpeningStockPurposeStoreV1
    {
        public Task<IReadOnlyList<AccountingOpeningStockPurposeRecordV1>> ListAsync(Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AccountingOpeningStockPurposeRecordV1>>([.. harness.Purposes]);

        public Task<IReadOnlyList<AccountingOpeningStockPurposeChangeRecordV1>> ListHistoryAsync(Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AccountingOpeningStockPurposeChangeRecordV1>>([.. harness.History]);

        public Task<IReadOnlyList<AccountingOpeningStockPurposeRecordV1>> SetAsync(
            IReadOnlyList<AccountingOpeningStockPurposeChoiceV1> choices, Guid actor, DateTimeOffset now,
            Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class MappingResolver(Harness harness) : IAccountingPostingAccountMappingResolverV1
    {
        public Task<AccountingPostingAccountMappingResolutionV1> ResolveAsync(Guid companyId, string purpose,
            DateOnly businessDate, string mappingKey, string? itemType = null, string? linePurpose = null, bool? isExport = null,
            string? vatRateCode = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(linePurpose is not null && harness.Mapping.TryGetValue(linePurpose, out var account)
                && purpose == AccountingPostingAccountMappingPurposesV1.PurchaseInvoice
                && mappingKey == AccountingPostingAccountMappingKeysV1.Inventory
                ? AccountingPostingAccountMappingResolutionV1.Mapped(account, 1)
                : AccountingPostingAccountMappingResolutionV1.Unmapped(1));

        public Task<AccountingPostingAccountMappingResolutionV1> ResolveForLinePurposeAsync(Guid companyId, string purpose,
            DateOnly businessDate, string mappingKey, string linePurpose, string? itemType = null, bool? isExport = null,
            string? vatRateCode = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class RootStore(Harness harness) : IAccountingAccountRootStoreV1
    {
        public Task<IReadOnlyList<AccountingAccountRootRecordV1>> ListAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AccountingAccountRootRecordV1>>([.. harness.Roots]);

        public Task<AccountingAccountRootRecordV1> CreateAsync(Guid id, string rootCode, string rootClass, Guid actor,
            DateTimeOffset now, Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<AccountingAccountRootRecordV1> SetStateAsync(Guid id, long expectedVersion, bool isActive, Guid actor,
            DateTimeOffset now, Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<AccountingAccountRootRecordV1> ApproveAsync(Guid id, long expectedVersion, Guid actor, DateTimeOffset now,
            Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Plans(Harness harness) : IActiveAccountPlanReaderV1
    {
        public Task<ApprovedAccountingSourceCatalogRecordV1?> ReadActiveAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<ApprovedAccountingSourceCatalogRecordV1?>(new ApprovedAccountingSourceCatalogRecordV1(Guid.NewGuid(),
                Company, ApprovedAccountingSourceCatalogStatusV1.Active, 2, 1, "template-v1", "plan-v1", new string('A', 64),
                new string('A', 64), Actor, At, Checker, At,
                new ApprovedAccountingSourcePackageV1(new AccountPlanMirrorV1(Company, "plan-v1", new string('A', 64), Checker, At,
                    harness.PlanRows), [])));
    }

    private sealed class Cutoffs(Harness harness) : IAccountingOpeningCutoffStoreV1
    {
        public Task<AccountingOpeningCutoffRecordV1?> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(harness.ApprovedCutoff is not { } date
                ? null
                : harness.CutoffOnlyProposed
                    ? new AccountingOpeningCutoffRecordV1(harness.CutoffCompany, null, AccountingOpeningCutoffStatusesV1.Proposed, date, Checker,
                        At, null, null, null, 1, Checker, At, Checker, At)
                    : new AccountingOpeningCutoffRecordV1(harness.CutoffCompany, date, AccountingOpeningCutoffStatusesV1.Approved, date, Checker,
                        At, Company, At, Checker, 2, Checker, At, Company, At));

        public Task<AccountingOpeningCutoffRecordV1> ProposeAsync(DateOnly cutoffDate, long expectedVersion, Guid actor,
            DateTimeOffset now, Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<AccountingOpeningCutoffRecordV1> ApproveAsync(long expectedVersion, Guid actor, DateTimeOffset now,
            Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class OwnersDown : IAccountingSubledgerBalanceReadPortV1, IAccountingSubledgerScopeListPortV1
    {
        public Task<AccountingSubledgerReadAnswerV1> ReadAsync(Guid companyId, string subledgerKind, Guid? scopeId, DateOnly asOf,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("SENTETIK: owner down.");

        public Task<AccountingSubledgerScopeListAnswerV1> ListAsync(Guid companyId, string subledgerKind,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("SENTETIK: owner down.");
    }

    private sealed class ScopeList(Harness harness) : IAccountingSubledgerScopeListPortV1
    {
        public Task<AccountingSubledgerScopeListAnswerV1> ListAsync(Guid companyId, string subledgerKind,
            CancellationToken cancellationToken = default) => Task.FromResult(harness.Scopes[subledgerKind]);
    }

    private sealed class ThrowingStockPort : IAccountingOpeningStockMovementReadPortV1
    {
        public Task<AccountingOpeningStockMovementAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("SENTETIK: Inventory schema missing.");
    }

    private sealed class Catalog(Harness harness) : IAccountingOpeningJournalSourceCatalogV1
    {
        public Task<IReadOnlyList<ApprovedNormalJournalSourceBindingV1>> ListOpeningBindingsAsync(Guid companyId,
            CancellationToken cancellationToken = default) => Task.FromResult(harness.Bindings);
    }

    private sealed class Kinds(Harness harness) : IApprovedNormalJournalSourceKindCatalogV1
    {
        public Task<string?> ResolveKindAsync(Guid companyId, Guid sourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(harness.Kind);
    }

    private sealed class Openings(Harness harness) : IAccountingOpeningJournalLedgerReadV1
    {
        public Task<IReadOnlyList<AccountingOpeningJournalPostedRowV1>> ListPostedAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AccountingOpeningJournalPostedRowV1>>([.. harness.Posted]);

        public Task<IReadOnlyList<AccountingOpeningJournalPendingRowV1>> ListPendingDraftsAsync(
            CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<AccountingOpeningJournalPendingRowV1>>([]);
    }

    private sealed class Controls(Harness harness) : IAccountingSubledgerControlAccountStoreV1
    {
        public Task<IReadOnlyList<AccountingSubledgerControlAccountRecordV1>> ListAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AccountingSubledgerControlAccountRecordV1>>([.. harness.Controls]);

        public Task<AccountingSubledgerControlAccountRecordV1> CreateAsync(Guid id, Guid accountId, string subledgerKind,
            Guid? scopeId, Guid? currencyId, Guid actor, DateTimeOffset now, Func<CancellationToken, Task> freshAuthorityFence,
            AccountingCommandMetadata metadata, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<AccountingSubledgerControlAccountRecordV1> SetStateAsync(Guid id, long expectedVersion, bool isActive,
            Guid actor, DateTimeOffset now, Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<AccountingSubledgerControlAccountRecordV1> ApproveAsync(Guid id, long expectedVersion, Guid actor,
            DateTimeOffset now, Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Ledger : IAccountingTrialBalanceReadStore
    {
        public DateOnly From { get; private set; }
        public DateOnly Through { get; private set; }

        public Task<IReadOnlyList<TrialBalanceReadRowV1>> ReadAsync(DateOnly fromAccountingDate, DateOnly throughAccountingDate,
            Guid? currencyId, CancellationToken cancellationToken = default)
        {
            (From, Through) = (fromAccountingDate, throughAccountingDate);
            return Task.FromResult<IReadOnlyList<TrialBalanceReadRowV1>>([]);
        }
    }

    private sealed class Port(decimal? bankBalance) : IAccountingSubledgerBalanceReadPortV1
    {
        public List<(string Kind, Guid? Scope, DateOnly AsOf)> Calls { get; } = [];
        public AccountingSubledgerBalanceV1? Extra { get; set; }
        public Dictionary<(string Kind, Guid? Scope), AccountingSubledgerReadAnswerV1> Answers { get; } = new()
        {
            [(AccountingSubledgerKindsV1.Party, null)] = AccountingSubledgerReadAnswerV1.Found([]),
            [(AccountingSubledgerKindsV1.Stock, null)] = AccountingSubledgerReadAnswerV1.Found([], At),
        };

        public Task<AccountingSubledgerReadAnswerV1> ReadAsync(Guid companyId, string subledgerKind, Guid? scopeId, DateOnly asOf,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((subledgerKind, scopeId, asOf));
            if (Answers.TryGetValue((subledgerKind, scopeId), out var answer))
            {
                return Task.FromResult(answer);
            }

            return Task.FromResult(bankBalance is { } balance
                ? AccountingSubledgerReadAnswerV1.Found(Extra is null ? [new(Lira, balance)] : [new(Lira, balance), Extra])
                : AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable));
        }
    }

    private sealed class StockPort(AccountingOpeningStockMovementAnswerV1 answer) : IAccountingOpeningStockMovementReadPortV1
    {
        public Task<AccountingOpeningStockMovementAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(answer);
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => At;
    }
}
