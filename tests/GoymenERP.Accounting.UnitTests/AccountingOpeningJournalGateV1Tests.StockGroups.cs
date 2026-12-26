using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// YOL-D151 / kural: the gate's per-account stock rules over the root table, removed and not-in-trial-balance rows, the
/// purpose choosers and stale purposes. Every code, account and amount is SENTETIK.
/// </summary>
public sealed partial class AccountingOpeningJournalGateV1Tests
{
    private static readonly Guid SemiFinished = Guid.Parse("0be0a000-0000-4000-8000-000000000152");
    private static readonly Guid Advances = Guid.Parse("0be0a000-0000-4000-8000-000000000159");

    [Fact]
    public async Task A_stock_root_account_with_a_balance_outside_the_list_stops_named_and_159_outside_the_roots_does_not()
    {
        var harness = StockHarness(1000m);
        harness.PlanRows.Add(new(new AccountRef(Company, SemiFinished), "152.SENTETIK", "SENTETIK yarı mamul"));
        harness.PlanRows.Add(new(new AccountRef(Company, Advances), "159.SENTETIK", "SENTETIK avans"));

        var unlisted = await harness.Gate().CheckAsync(Company, StockDraft(("raw", RawMaterial, 600m),
            ("trade", TradeGoods, 400m), ("semi", SemiFinished, 0.01m)));
        var advance = await harness.Gate().CheckAsync(Company, StockDraft(("raw", RawMaterial, 600m),
            ("trade", TradeGoods, 400m), ("advance", Advances, 250m)));

        Assert.Contains(AccountingOpeningJournalCodesV1.StockAccountUnlisted, unlisted.Refusals);
        var row = Assert.Single(unlisted.StockAccounts, row => row.AccountId == SemiFinished);
        Assert.Equal(("152.SENTETIK", "0.01", AccountingOpeningStockAccountStatusesV1.Unlisted), (row.AccountCode, row.TrialBalance, row.Status));
        Assert.True(advance.CanApprove, string.Join(",", advance.Refusals));
        Assert.DoesNotContain(advance.StockAccounts, row => row.AccountId == Advances);
    }

    [Fact]
    public async Task An_active_stock_account_with_no_trial_balance_row_is_not_in_the_trial_balance_and_stops()
    {
        var harness = StockHarness(1000m);
        harness.PlanRows.Add(new(new AccountRef(Company, SemiFinished), "152.SENTETIK", "SENTETIK yarı mamul"));
        harness.Controls.Add(Control(SemiFinished, AccountingSubledgerKindsV1.Stock, null, "152.SENTETIK"));

        var check = await harness.Gate().CheckAsync(Company, StockDraft(("raw", RawMaterial, 600m), ("trade", TradeGoods, 400m)));

        Assert.Equal([AccountingOpeningJournalCodesV1.StockAccountNotInTrialBalance], check.Refusals);
        Assert.Equal(AccountingOpeningStockAccountStatusesV1.NotInTrialBalance,
            Assert.Single(check.StockAccounts, row => row.AccountId == SemiFinished).Status);
    }

    [Fact]
    public async Task A_removed_stock_row_shows_who_removed_it_and_stops_only_with_a_balance_or_a_purpose_mapped_to_it()
    {
        var remover = Guid.Parse("0be0a000-0000-4000-8000-0000000000d4");
        var removedAt = At.AddDays(-1);
        AccountingSubledgerControlAccountRecordV1 Removed(Guid account, string code) =>
            new(Guid.NewGuid(), Company, account, code, AccountingSubledgerKindsV1.Stock, null, null, false, 4, Actor, At, Checker, At,
                ApprovedByUserId: Checker, ApprovedAtUtc: removedAt, ApprovedRequestedByUserId: remover);
        var quiet = StockHarness(1000m);
        quiet.PlanRows.Add(new(new AccountRef(Company, SemiFinished), "152.SENTETIK", "SENTETIK yarı mamul"));
        quiet.Controls.Add(Removed(SemiFinished, "152.SENTETIK"));
        var balance = StockHarness(1000m);
        balance.PlanRows.Add(new(new AccountRef(Company, SemiFinished), "152.SENTETIK", "SENTETIK yarı mamul"));
        balance.Controls.Add(Removed(SemiFinished, "152.SENTETIK"));
        var mapped = StockHarness(1000m);
        mapped.Controls.RemoveAll(row => row.AccountId == RawMaterial);
        mapped.Controls.Add(Removed(RawMaterial, "150.SENTETIK"));

        var shown = await quiet.Gate().CheckAsync(Company, StockDraft(("raw", RawMaterial, 600m), ("trade", TradeGoods, 400m)));
        var held = await balance.Gate().CheckAsync(Company, StockDraft(("raw", RawMaterial, 600m), ("trade", TradeGoods, 400m),
            ("semi", SemiFinished, 5m)));
        var used = await mapped.Gate().CheckAsync(Company, StockDraft(("trade", TradeGoods, 400m)));

        Assert.True(shown.CanApprove, string.Join(",", shown.Refusals));
        var row = Assert.Single(shown.StockAccounts, row => row.AccountId == SemiFinished);
        Assert.Equal((AccountingOpeningStockAccountStatusesV1.Removed, (Guid?)remover, (Guid?)Checker, (DateTimeOffset?)removedAt),
            (row.Status, row.RemovedByUserId, row.RemovalApprovedByUserId, row.RemovedAtUtc));
        Assert.Contains(AccountingOpeningJournalCodesV1.StockRemovedAccountInUse, held.Refusals);
        Assert.Equal(AccountingOpeningStockAccountStatusesV1.RemovedInUse,
            Assert.Single(held.StockAccounts, row => row.AccountId == SemiFinished).Status);
        // 150 was taken out of the list while code A's purpose still maps to it (and the stock total no longer has it).
        Assert.Contains(AccountingOpeningJournalCodesV1.StockRemovedAccountInUse, used.Refusals);
        Assert.Equal(AccountingOpeningStockAccountStatusesV1.RemovedInUse,
            Assert.Single(used.StockAccounts, row => row.AccountId == RawMaterial).Status);
    }

    [Fact]
    public async Task An_empty_or_unapproved_root_table_stops_and_a_plan_with_two_separators_is_unclassifiable()
    {
        var empty = StockHarness(1000m);
        empty.Roots.Clear();
        var unapproved = StockHarness(1000m);
        unapproved.Roots.Clear();
        unapproved.Roots.Add(new AccountingAccountRootRecordV1(Guid.NewGuid(), Company, "150", AccountingAccountRootClassesV1.Stock,
            false, 1, Actor, At, Actor, At, PendingIsActive: true, RequestedByUserId: Actor, RequestedAtUtc: At));
        var twoSeparators = StockHarness(1000m);
        twoSeparators.PlanRows.Add(new(new AccountRef(Company, SemiFinished), "152-SENTETIK", "SENTETIK yarı mamul"));
        var draft = StockDraft(("raw", RawMaterial, 600m), ("trade", TradeGoods, 400m));

        Assert.Equal([AccountingOpeningJournalCodesV1.AccountRootsMissing], (await empty.Gate().CheckAsync(Company, draft)).Refusals);
        Assert.Equal([AccountingOpeningJournalCodesV1.AccountRootsMissing],
            (await unapproved.Gate().CheckAsync(Company, draft)).Refusals);
        Assert.Equal([AccountingOpeningJournalCodesV1.AccountRootsUnclassifiable],
            (await twoSeparators.Gate().CheckAsync(Company, draft)).Refusals);
    }

    [Fact]
    public async Task A_code_without_a_purpose_stops_named_and_a_purpose_changed_after_the_draft_makes_it_stale()
    {
        var missing = StockHarness(1000m);
        missing.Purposes.RemoveAll(row => row.MikroCode == "SYN-B");
        missing.History.RemoveAll(row => row.MikroCode == "SYN-B");
        var stale = StockHarness(1000m);
        stale.Choose("SYN-B", AccountingOpeningStockPurposesV1.Resale, at: At.AddMinutes(1));
        var draft = StockDraft(("raw", RawMaterial, 600m), ("trade", TradeGoods, 400m));

        var unnamed = await missing.Gate().CheckAsync(Company, draft);
        var changed = await stale.Gate().CheckAsync(Company, draft);

        Assert.Contains(AccountingOpeningJournalCodesV1.StockPurposeMissing, unnamed.Refusals);
        var code = Assert.Single(unnamed.StockCodes, code => code.Purpose is null);
        Assert.Equal(("SYN-B", AccountingOpeningStockCodeStatusesV1.PurposeMissing), (code.MikroCode, code.Status));
        Assert.Equal([AccountingOpeningJournalCodesV1.StockPurposesStale], changed.Refusals);
        Assert.Equal([Purposer], changed.StockPurposeChooserIds);
    }

    [Fact]
    public async Task Whoever_first_chose_a_purpose_another_person_later_changed_stays_a_chooser_read_from_the_history()
    {
        // inceleme: the choosers come from the append-only change history, not from the current purpose rows. A chose
        // production input for SYN-A, B changed it to resale (and chose SYN-B): every current row names B, A only the history.
        var changer = Guid.Parse("0be0a000-0000-4000-8000-0000000000d5");
        var harness = StockHarness(1000m);
        harness.Controls.RemoveAll(row => row.AccountId == RawMaterial);
        harness.Purposes.RemoveAll(row => row.MikroCode == "SYN-B");
        harness.History.RemoveAll(row => row.MikroCode == "SYN-B");
        harness.Choose("SYN-A", AccountingOpeningStockPurposesV1.Resale, by: changer, at: At.AddMinutes(-30));
        harness.Choose("SYN-B", AccountingOpeningStockPurposesV1.Resale, by: changer, at: At.AddMinutes(-30));

        var check = await harness.Gate().CheckAsync(Company, StockDraft(("trade", TradeGoods, 1000m)));

        Assert.All(harness.Purposes, row => Assert.Equal(changer, row.ChosenByUserId));
        Assert.Equal((AccountingOpeningStockPurposesV1.ProductionInput, Purposer),
            harness.History.Where(row => row.MikroCode == "SYN-A").OrderBy(row => row.Version)
                .Select(row => (row.Purpose, row.ChosenByUserId)).First());
        Assert.True(check.CanApprove, string.Join(",", check.Refusals));
        Assert.Equal([Purposer, changer], check.StockPurposeChooserIds);
    }

    [Fact]
    public async Task An_unreadable_split_stops_as_unavailable_and_shows_the_listed_rows_not_compared()
    {
        var harness = StockHarness(1000m);
        harness.SplitDown = true;

        var check = await harness.Gate().CheckAsync(Company, StockDraft(("raw", RawMaterial, 600m), ("trade", TradeGoods, 400m)));

        Assert.Equal([AccountingOpeningJournalCodesV1.StockGroupUnavailable], check.Refusals);
        Assert.All(check.StockAccounts, row => Assert.Equal((AccountingOpeningStockAccountStatusesV1.NotCompared, (string?)null),
            (row.Status, row.Expected)));
        Assert.DoesNotContain(AccountingOpeningJournalCodesV1.StockGroupUnavailable, AccountingOpeningJournalCodesV1.ApprovalConflicts);
    }
}
