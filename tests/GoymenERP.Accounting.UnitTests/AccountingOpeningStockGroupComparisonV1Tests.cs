using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// YOL-D151: the per-account opening stock comparison. SENTETIK codes and amounts.
/// </summary>
public sealed class AccountingOpeningStockGroupComparisonV1Tests
{
    private static readonly Guid Account150 = Guid.Parse("15000000-0000-0000-0000-000000000150");
    private static readonly Guid Account153 = Guid.Parse("15300000-0000-0000-0000-000000000153");
    private static readonly Guid Account152 = Guid.Parse("15200000-0000-0000-0000-000000000152");

    private static readonly Dictionary<string, AccountingOpeningStockAccountResolutionV1> Resolve = new(StringComparer.Ordinal)
    {
        [AccountingOpeningStockPurposesV1.ProductionInput] = new(Account150, "150.01", null),
        [AccountingOpeningStockPurposesV1.Resale] = new(Account153, "153.01", null),
    };

    /// <summary>The listed accounts with their trial balances (each has a trial-balance row).</summary>
    private static AccountingOpeningStockGroupComparisonV1.Result Compare(
        IReadOnlyList<(Guid AccountId, string AccountCode, decimal TrialBalance)> listed,
        IReadOnlyList<AccountingOpeningStockCodeValueV1> codes, IReadOnlyDictionary<string, string> purposes,
        IReadOnlyDictionary<string, AccountingOpeningStockAccountResolutionV1> resolve) =>
        AccountingOpeningStockGroupComparisonV1.Compare([.. listed.Select(row => (row.AccountId, row.AccountCode))],
            listed.ToDictionary(row => row.AccountId, row => row.TrialBalance), codes, purposes, resolve);

    [Fact]
    public void A_mixed_152_shows_its_whole_quantity_beside_the_value_and_an_untold_quantity_is_never_a_smaller_sum()
    {
        // 152 holds bought and produced goods: both purposes name it here, so neither is assumed to be the whole account.
        var mixed = new Dictionary<string, AccountingOpeningStockAccountResolutionV1>(StringComparer.Ordinal)
        {
            [AccountingOpeningStockPurposesV1.ProductionInput] = new(Account150, "152.01", null),
            [AccountingOpeningStockPurposesV1.Resale] = new(Account150, "152.01", null),
        };
        var purposes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["SENTETIK-URETILEN"] = AccountingOpeningStockPurposesV1.ProductionInput,
            ["SENTETIK-ALINAN"] = AccountingOpeningStockPurposesV1.Resale,
        };
        var told = Compare([(Account150, "152.01", 700m)],
            [new("SENTETIK-URETILEN", 300m, 10.5m, 1), new("SENTETIK-ALINAN", 400m, 20m)], purposes, mixed);
        var untold = Compare([(Account150, "152.01", 700m)],
            [new("SENTETIK-URETILEN", 300m, 10.5m), new("SENTETIK-ALINAN", 400m)], purposes, mixed);

        Assert.False(told.Difference || told.Unvalued);
        Assert.Equal(("700", "30.5", (int?)1), (told.Accounts[0].Expected, told.Accounts[0].QuantityKg, told.Accounts[0].OtherUnitPositions));
        Assert.Equal((null, (int?)0), (untold.Accounts[0].QuantityKg, untold.Accounts[0].OtherUnitPositions));
        Assert.False(untold.Difference);
    }

    [Fact]
    public void Two_purposes_mapped_to_one_account_are_summed_per_account()
    {
        var both = new Dictionary<string, AccountingOpeningStockAccountResolutionV1>(StringComparer.Ordinal)
        {
            [AccountingOpeningStockPurposesV1.ProductionInput] = new(Account150, "150.01", null),
            [AccountingOpeningStockPurposesV1.Resale] = new(Account150, "150.01", null),
        };
        var result = Compare([(Account150, "150.01", 700m)], [new("SENTETIK-A", 300m), new("SENTETIK-B", 400m)],
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["SENTETIK-A"] = AccountingOpeningStockPurposesV1.ProductionInput,
                ["SENTETIK-B"] = AccountingOpeningStockPurposesV1.Resale,
            }, both);

        Assert.False(result.Difference);
        var row = Assert.Single(result.Accounts);
        Assert.Equal(("700", "700", "0", AccountingOpeningStockAccountStatusesV1.Equal), (row.TrialBalance, row.Expected!, row.Difference!, row.Status));
    }

    [Fact]
    public void A_listed_account_without_any_trial_balance_row_is_not_in_the_trial_balance()
    {
        var result = AccountingOpeningStockGroupComparisonV1.Compare([(Account150, "150.01"), (Account152, "152.01")],
            new Dictionary<Guid, decimal> { [Account150] = 0m }, [], new Dictionary<string, string>(), Resolve);

        Assert.True(result.NotInTrialBalance);
        Assert.Equal([(Account150, AccountingOpeningStockAccountStatusesV1.Equal), (Account152, AccountingOpeningStockAccountStatusesV1.NotInTrialBalance)],
            result.Accounts.Select(row => (row.AccountId, row.Status)));
    }

    [Fact]
    public void A_removed_row_with_a_balance_or_a_mapped_purpose_is_in_use_and_without_either_only_shown()
    {
        var at = new DateTimeOffset(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);
        var removed = new AccountingOpeningStockRemovedAccountV1[]
        {
            new(Account152, "152.01", Guid.Parse("00000000-0000-4000-8000-0000000000a1"), Guid.Parse("00000000-0000-4000-8000-0000000000a2"), at),
        };
        var quiet = AccountingOpeningStockGroupComparisonV1.Compare([(Account150, "150.01")], new Dictionary<Guid, decimal> { [Account150] = 0m },
            [], new Dictionary<string, string>(), Resolve, removed);
        var balance = AccountingOpeningStockGroupComparisonV1.Compare([(Account150, "150.01")],
            new Dictionary<Guid, decimal> { [Account150] = 0m, [Account152] = 3m }, [], new Dictionary<string, string>(), Resolve, removed);
        var mapped = AccountingOpeningStockGroupComparisonV1.Compare([(Account150, "150.01")], new Dictionary<Guid, decimal> { [Account150] = 0m },
            [new("SENTETIK-A", 5m)], new Dictionary<string, string> { ["SENTETIK-A"] = AccountingOpeningStockPurposesV1.Resale },
            new Dictionary<string, AccountingOpeningStockAccountResolutionV1> { [AccountingOpeningStockPurposesV1.Resale] = new(Account152, "152.01", null) },
            removed);

        Assert.False(quiet.RemovedInUse);
        Assert.Equal(AccountingOpeningStockAccountStatusesV1.Removed, Assert.Single(quiet.Accounts, row => row.AccountId == Account152).Status);
        Assert.True(balance.RemovedInUse);
        Assert.True(mapped.RemovedInUse);
        Assert.False(mapped.Difference);
        var row = Assert.Single(mapped.Accounts, row => row.AccountId == Account152);
        Assert.Equal(("0", "5", AccountingOpeningStockAccountStatusesV1.RemovedInUse), (row.TrialBalance, row.Expected, row.Status));
    }

    [Fact]
    public void A_stock_class_account_with_a_balance_outside_the_list_is_unlisted_and_a_zero_one_is_not_shown()
    {
        var result = AccountingOpeningStockGroupComparisonV1.Compare([(Account150, "150.01")],
            new Dictionary<Guid, decimal> { [Account150] = 0m, [Account152] = 0.01m, [Account153] = 0m }, [],
            new Dictionary<string, string>(), Resolve, null, [(Account152, "152.01"), (Account153, "153.01")]);

        Assert.True(result.Unlisted);
        Assert.Equal([("150.01", AccountingOpeningStockAccountStatusesV1.Equal), ("152.01", AccountingOpeningStockAccountStatusesV1.Unlisted)],
            result.Accounts.Select(row => (row.AccountCode, row.Status)));
    }

    [Theory]
    [InlineData("150", "150")]
    [InlineData("150.02", "150")]
    [InlineData("150.01", "150.01")]
    [InlineData("150.01.001", "150.01")]
    [InlineData("1500.01", null)]
    [InlineData("15.01", "15")]
    [InlineData("1520", null)]
    [InlineData("152.9", "152")]
    [InlineData("159.01", null)]
    public void A_code_falls_under_its_longest_root_only_on_the_plan_separator_boundary(string code, string? root)
    {
        var at = new DateTimeOffset(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);
        var actor = Guid.Parse("00000000-0000-4000-8000-0000000000a1");
        var roots = new[] { "15", "150", "150.01", "152", "153" }.Select(rootCode => new AccountingAccountRootRecordV1(Guid.NewGuid(),
            Guid.Parse("00000000-0000-4000-8000-0000000000c1"), rootCode, AccountingAccountRootClassesV1.Stock, true, 2, actor, at,
            actor, at)).ToArray();
        var (found, separator) = AccountingAccountRootClassifierV1.Separator(["100.01", "150.01.001", "153"]);

        Assert.Equal((true, (char?)'.'), (found, separator));
        Assert.Equal(root, AccountingAccountRootClassifierV1.Classify(code, roots, separator)?.RootCode);
    }

    [Fact]
    public void The_separator_is_read_from_the_plan_none_is_exact_only_and_two_are_unclassifiable()
    {
        Assert.Equal((true, (char?)null), AccountingAccountRootClassifierV1.Separator(["150", "15001"]));
        Assert.Equal((false, (char?)null), AccountingAccountRootClassifierV1.Separator(["150.01", "153-01"]));
        Assert.Equal((true, (char?)'-'), AccountingAccountRootClassifierV1.Separator(["150-01", "153-01-9"]));
        Assert.False(AccountingAccountRootClassifierV1.Under("15001", "150", null));
        Assert.True(AccountingAccountRootClassifierV1.Under("150", "150", null));
    }

    [Fact]
    public void A_total_that_agrees_still_stops_when_150_is_100000_over_and_153_100000_under()
    {
        var result = Compare(
            [(Account150, "150.01", 600_000m), (Account153, "153.01", 400_000m)],
            [new("SENTETIK-A", 500_000m), new("SENTETIK-B", 500_000m)],
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["SENTETIK-A"] = AccountingOpeningStockPurposesV1.ProductionInput,
                ["SENTETIK-B"] = AccountingOpeningStockPurposesV1.Resale,
            }, Resolve);

        Assert.True(result.Difference);
        Assert.Equal([("150.01", "600000", "500000", "100000", AccountingOpeningStockAccountStatusesV1.Difference),
                ("153.01", "400000", "500000", "-100000", AccountingOpeningStockAccountStatusesV1.Difference)],
            result.Accounts.Select(row => (row.AccountCode, row.TrialBalance, row.Expected!, row.Difference!, row.Status)));
    }

    [Fact]
    public void A_code_without_a_purpose_is_named_and_stops()
    {
        var result = Compare([(Account150, "150.01", 0m)],
            [new("SENTETIK-NOPURPOSE", 1_000m)], new Dictionary<string, string>(StringComparer.Ordinal), Resolve);

        Assert.True(result.PurposeMissing);
        var code = Assert.Single(result.Codes);
        Assert.Equal(("SENTETIK-NOPURPOSE", AccountingOpeningStockCodeStatusesV1.PurposeMissing), (code.MikroCode, code.Status));
    }

    [Fact]
    public void A_one_kurus_balance_on_an_account_no_purpose_maps_to_stops()
    {
        var result = Compare(
            [(Account150, "150.01", 1_000m), (Account152, "152.01", 0.01m)],
            [new("SENTETIK-A", 1_000m)],
            new Dictionary<string, string>(StringComparer.Ordinal) { ["SENTETIK-A"] = AccountingOpeningStockPurposesV1.ProductionInput },
            Resolve);

        Assert.True(result.Difference);
        var row152 = Assert.Single(result.Accounts, row => row.AccountId == Account152);
        Assert.Equal(("0", "0.01", AccountingOpeningStockAccountStatusesV1.Difference), (row152.Expected, row152.Difference, row152.Status));
        Assert.Equal(AccountingOpeningStockAccountStatusesV1.Equal, Assert.Single(result.Accounts, row => row.AccountId == Account150).Status);
    }

    [Theory]
    [InlineData("0.01", true)]
    [InlineData("-0.01", true)]
    [InlineData("0.009", false)]
    [InlineData("0", false)]
    public void The_difference_stops_from_one_kurus_on_inclusive(string gapText, bool stops)
    {
        var gap = decimal.Parse(gapText, System.Globalization.CultureInfo.InvariantCulture);
        var result = Compare([(Account150, "150.01", 1_000m + gap)],
            [new("SENTETIK-A", 1_000m)],
            new Dictionary<string, string>(StringComparer.Ordinal) { ["SENTETIK-A"] = AccountingOpeningStockPurposesV1.ProductionInput },
            Resolve);

        Assert.Equal(stops, result.Difference);
    }

    [Fact]
    public void A_purpose_the_mapping_cannot_resolve_stops_and_names_the_reason()
    {
        var result = Compare([(Account150, "150.01", 0m)], [new("SENTETIK-A", 10m)],
            new Dictionary<string, string>(StringComparer.Ordinal) { ["SENTETIK-A"] = AccountingOpeningStockPurposesV1.Resale },
            new Dictionary<string, AccountingOpeningStockAccountResolutionV1>(StringComparer.Ordinal)
            {
                [AccountingOpeningStockPurposesV1.Resale] = new(null, null, "Ambiguous"),
            });

        Assert.True(result.AccountUnresolved);
        Assert.Equal((AccountingOpeningStockCodeStatusesV1.AccountUnresolved, "Ambiguous"),
            (Assert.Single(result.Codes).Status, result.Codes[0].Reason));
    }

    [Fact]
    public void An_account_a_purpose_names_that_is_not_a_stock_control_account_is_compared_with_zero_and_stops()
    {
        var outside = Guid.Parse("15700000-0000-0000-0000-000000000157");
        var result = Compare([(Account150, "150.01", 0m)], [new("SENTETIK-A", 5m)],
            new Dictionary<string, string>(StringComparer.Ordinal) { ["SENTETIK-A"] = AccountingOpeningStockPurposesV1.Resale },
            new Dictionary<string, AccountingOpeningStockAccountResolutionV1>(StringComparer.Ordinal)
            {
                [AccountingOpeningStockPurposesV1.Resale] = new(outside, "157.01", null),
            });

        Assert.True(result.Difference);
        var row = Assert.Single(result.Accounts, account => account.AccountId == outside);
        Assert.Equal(("0", "5", "-5"), (row.TrialBalance, row.Expected, row.Difference));
    }

    [Fact]
    public async Task The_finished_goods_purpose_is_defined_but_disabled_it_cannot_be_chosen_and_never_maps()
    {
        // FNS-D271: 152 (finished goods) is a defined purpose behind one gate; it opens only with the accountant's written
        // mapping and reconciliation. While closed it is not choosable, not counted and never resolves to an account.
        Assert.False(AccountingOpeningStockPurposesV1.FinishedGoodsEnabled);
        Assert.Contains(AccountingOpeningStockPurposesV1.FinishedGoods, AccountingOpeningStockPurposesV1.Defined);
        Assert.DoesNotContain(AccountingOpeningStockPurposesV1.FinishedGoods, AccountingOpeningStockPurposesV1.All);
        Assert.False(AccountingOpeningStockPurposesV1.IsKnown(AccountingOpeningStockPurposesV1.FinishedGoods));
        Assert.False(AccountingPurchaseLinePurposesV1IsUnchanged());

        var result = Compare([(Account152, "152.01", 5m)], [new("SENTETIK-MAMUL", 5m)],
            new Dictionary<string, string>(StringComparer.Ordinal) { ["SENTETIK-MAMUL"] = AccountingOpeningStockPurposesV1.FinishedGoods },
            new Dictionary<string, AccountingOpeningStockAccountResolutionV1>(StringComparer.Ordinal)
            {
                [AccountingOpeningStockPurposesV1.FinishedGoods] = new(Account152, "152.01", null),
            });
        Assert.True(result.PurposeMissing);
        Assert.Equal((AccountingOpeningStockCodeStatusesV1.PurposeMissing, (Guid?)null),
            (Assert.Single(result.Codes).Status, result.Codes[0].AccountId));

        var service = new AccountingOpeningStockPurposeServiceV1(null!, new NormalJournalPermissionBindingV1(), null!, null!, null!, null!,
            null!, TimeProvider.System);
        var refused = await service.SetAsync(new SetAccountingOpeningStockPurposesRequestV1(
            [new SetAccountingOpeningStockPurposeItemV1("SENTETIK-MAMUL", AccountingOpeningStockPurposesV1.FinishedGoods, "0")]),
            "SENTETIK-finished-goods");
        Assert.Equal((AccountingApiStatus.Invalid, "purpose"), (refused.Status, refused.Field));
    }

    /// <summary>FNS-D271 adds no purchase line purpose: a purchase invoice line still cannot say "finished-goods".</summary>
    private static bool AccountingPurchaseLinePurposesV1IsUnchanged() =>
        GoymenERP.Modules.Accounting.Application.Contracts.AccountingPurchaseLinePurposesV1.IsKnown(AccountingOpeningStockPurposesV1.FinishedGoods);
}
