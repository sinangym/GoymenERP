using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// İP-08 / M1b: the stock row compares the ledger through <c>asOf</c> with Inventory's CURRENT stock value (#1189
/// 7871442056) and says so on the line. Every account, amount and currency here is SENTETIK.
/// </summary>
public sealed partial class AccountingSubledgerReconciliationV1Tests
{
    private static readonly DateTimeOffset StockReadAt = new(2026, 12, 19, 8, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task The_stock_row_is_equal_on_an_exact_zero_difference_and_carries_the_current_basis_and_read_moment()
    {
        var store = new FakeStore(
            Row(Receivable, "120.SENTETIK", AccountingSubledgerKindsV1.Party),
            Row(Stock, "150.SENTETIK", AccountingSubledgerKindsV1.Stock));
        var ledger = new FakeLedger(
            new TrialBalanceReadRowV1(Receivable, Lira, 10m, 0m),
            new TrialBalanceReadRowV1(Stock, Lira, 1500m, 0m));
        var port = new FakePort(new()
        {
            [AccountingSubledgerKindsV1.Party] = AccountingSubledgerReadAnswerV1.Found([new(Lira, 10m)]),
            [AccountingSubledgerKindsV1.Stock] = AccountingSubledgerReadAnswerV1.Found([new(Lira, 1500.0000m)], StockReadAt),
        });

        // An asOf in the past is still compared; the line says the stock side is the current value.
        var report = (await Reconciliation(store, ledger, port).ReadAsync(new DateOnly(2026, 11, 30))).Resource!;

        var receivable = Assert.Single(report.Lines, line => line.SubledgerKind == AccountingSubledgerKindsV1.Party);
        Assert.Equal((AccountingSubledgerValuationBasesV1.AsOf, (DateTimeOffset?)null),
            (receivable.ValuationBasis, receivable.SubledgerReadAtUtc));
        var stock = Assert.Single(report.Lines, line => line.SubledgerKind == AccountingSubledgerKindsV1.Stock);
        Assert.Equal((Lira, "1500", "1500", "0", AccountingSubledgerReconciliationStatusesV1.Equal,
                AccountingSubledgerValuationBasesV1.Current, (DateTimeOffset?)StockReadAt),
            (stock.CurrencyId!.Value, stock.TrialBalance, stock.Subledger, stock.Difference, stock.Status, stock.ValuationBasis,
                stock.SubledgerReadAtUtc));
        Assert.Equal(new AccountingSubledgerReconciliationSummaryV1(2, 0, 0), report.Summary);
        Assert.Contains(port.Calls, call => call.Kind == AccountingSubledgerKindsV1.Stock && call.Scope is null
            && call.AsOf == new DateOnly(2026, 11, 30));
    }

    [Fact]
    public async Task A_stock_value_one_kurus_away_from_the_ledger_is_a_difference_and_the_read_moment_changes_the_receipt()
    {
        var store = new FakeStore(Row(Stock, "150.SENTETIK", AccountingSubledgerKindsV1.Stock));
        var ledger = new FakeLedger(new TrialBalanceReadRowV1(Stock, Lira, 1500m, 0.01m));
        var first = new FakePort(new()
        {
            [AccountingSubledgerKindsV1.Stock] = AccountingSubledgerReadAnswerV1.Found([new(Lira, 1500m)], StockReadAt),
        });
        var later = new FakePort(new()
        {
            [AccountingSubledgerKindsV1.Stock] =
                AccountingSubledgerReadAnswerV1.Found([new(Lira, 1500m)], StockReadAt.AddMinutes(1)),
        });

        var report = (await Reconciliation(store, ledger, first).ReadAsync(AsOf)).Resource!;
        var again = (await Reconciliation(store, ledger, later).ReadAsync(AsOf)).Resource!;

        var line = Assert.Single(report.Lines);
        Assert.Equal(("1499.99", "1500", "-0.01", AccountingSubledgerReconciliationStatusesV1.Difference),
            (line.TrialBalance, line.Subledger, line.Difference, line.Status));
        Assert.NotEqual(report.Receipt.SourceVersion, again.Receipt.SourceVersion);
    }

    [Fact]
    public async Task Uncosted_or_denied_stock_and_a_stock_answer_without_its_read_moment_are_unavailable_never_zero()
    {
        var store = new FakeStore(Row(Stock, "150.SENTETIK", AccountingSubledgerKindsV1.Stock));
        var ledger = new FakeLedger(new TrialBalanceReadRowV1(Stock, Lira, 900m, 0m));
        foreach (var (answer, reason) in new[]
                 {
                     (AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable),
                         AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable),
                     (AccountingSubledgerReadAnswerV1.Denied(), AccountingSubledgerUnavailableReasonsV1.Denied),
                     (AccountingSubledgerReadAnswerV1.Found([new(Lira, 900m)]), AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable),
                 })
        {
            var port = new FakePort(new() { [AccountingSubledgerKindsV1.Stock] = answer });

            var line = Assert.Single((await Reconciliation(store, ledger, port).ReadAsync(AsOf)).Resource!.Lines);

            Assert.Equal(("900", (string?)null, (string?)null, AccountingSubledgerReconciliationStatusesV1.Unavailable, reason,
                    AccountingSubledgerValuationBasesV1.Current, (DateTimeOffset?)null),
                (line.TrialBalance, line.Subledger, line.Difference, line.Status, line.UnavailableReason, line.ValuationBasis,
                    line.SubledgerReadAtUtc));
        }

        // A dated owner that claims a current read moment is not trusted either.
        var dated = new FakeStore(Row(Receivable, "120.SENTETIK", AccountingSubledgerKindsV1.Party));
        var datedPort = new FakePort(new()
        {
            [AccountingSubledgerKindsV1.Party] = AccountingSubledgerReadAnswerV1.Found([new(Lira, 5m)], StockReadAt),
        });
        var datedLine = Assert.Single((await Reconciliation(dated, new FakeLedger(), datedPort).ReadAsync(AsOf)).Resource!.Lines);
        Assert.Equal((AccountingSubledgerReconciliationStatusesV1.Unavailable, AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable),
            (datedLine.Status, datedLine.UnavailableReason));
    }

    [Fact]
    public async Task A_stock_value_in_a_currency_the_ledger_does_not_carry_is_its_own_difference_never_converted()
    {
        var store = new FakeStore(Row(Stock, "150.SENTETIK", AccountingSubledgerKindsV1.Stock));
        var ledger = new FakeLedger(new TrialBalanceReadRowV1(Stock, Lira, 100m, 0m));
        var port = new FakePort(new()
        {
            [AccountingSubledgerKindsV1.Stock] =
                AccountingSubledgerReadAnswerV1.Found([new(Lira, 100m), new(Dollar, 3m)], StockReadAt),
        });

        var lines = (await Reconciliation(store, ledger, port).ReadAsync(AsOf)).Resource!.Lines;

        Assert.Equal(("100", "100", AccountingSubledgerReconciliationStatusesV1.Equal),
            (lines.Single(line => line.CurrencyId == Lira).TrialBalance, lines.Single(line => line.CurrencyId == Lira).Subledger,
                lines.Single(line => line.CurrencyId == Lira).Status));
        Assert.Equal(("0", "3", "-3", AccountingSubledgerReconciliationStatusesV1.Difference),
            (lines.Single(line => line.CurrencyId == Dollar).TrialBalance, lines.Single(line => line.CurrencyId == Dollar).Subledger,
                lines.Single(line => line.CurrencyId == Dollar).Difference, lines.Single(line => line.CurrencyId == Dollar).Status));
    }

    [Fact]
    public async Task The_owner_port_reads_stock_only_through_the_connected_stock_port_for_the_resolved_company()
    {
        var company = new CompanyContext();
        company.Set(Company);
        var user = new User(company);
        var stock = new FakeStockPort(AccountingSubledgerReadAnswerV1.Found([new(Lira, 42.125m)], StockReadAt));
        var port = new FinanceAccountingSubledgerBalanceReadPortV1(company, user, Correlation("SENTETIK-stock"), stock: stock);

        var found = await port.ReadAsync(Company, AccountingSubledgerKindsV1.Stock, null, AsOf);

        Assert.Equal((AccountingSubledgerReadOutcomeV1.Found, (DateTimeOffset?)StockReadAt), (found.Outcome, found.ReadAtUtc));
        Assert.Equal(new AccountingSubledgerBalanceV1(Lira, 42.125m), Assert.Single(found.Balances));
        Assert.Equal([Company], stock.Calls);

        // A scoped stock row names no owner scope: unavailable, the stock port is not asked.
        Assert.Equal(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable,
            (await port.ReadAsync(Company, AccountingSubledgerKindsV1.Stock, Guid.NewGuid(), AsOf)).Reason);
        // Another company than the resolved one is refused before any owner is asked.
        Assert.Equal(AccountingSubledgerReadOutcomeV1.Denied,
            (await port.ReadAsync(OtherCompany, AccountingSubledgerKindsV1.Stock, null, AsOf)).Outcome);
        Assert.Equal([Company], stock.Calls);

        var denied = new FinanceAccountingSubledgerBalanceReadPortV1(company, user, Correlation("SENTETIK-stock-denied"),
            stock: new FakeStockPort(AccountingSubledgerReadAnswerV1.Denied()));
        Assert.Equal(AccountingSubledgerReadOutcomeV1.Denied,
            (await denied.ReadAsync(Company, AccountingSubledgerKindsV1.Stock, null, AsOf)).Outcome);
    }

    [Fact]
    public async Task The_stock_line_carries_the_owner_parts_and_the_parallel_valuation_and_only_the_rounded_tl_figure_is_compared()
    {
        var store = new FakeStore(Row(Stock, "150.SENTETIK", AccountingSubledgerKindsV1.Stock));
        var ledger = new FakeLedger(new TrialBalanceReadRowV1(Stock, Lira, 1000m, 0m));
        var detail = new AccountingStockValueDetailV1(
            new AccountingStockValuationV1(Lira, "Value", "1000.004", null, null, null,
            [
                new(AccountingStockValuePartsV1.OnHand, "Value", "900.004", null, null, null),
                new(AccountingStockValuePartsV1.HeldElsewhere, "Value", "60", null, null, null),
                new(AccountingStockValuePartsV1.InTransit, "Value", "40", null, null, null),
            ]),
            "1000", 2,
            [new AccountingStockValuationV1(Dollar, "Value", "66.6667", null, null, null, [])]);
        var port = new FakePort(new()
        {
            [AccountingSubledgerKindsV1.Stock] = AccountingSubledgerReadAnswerV1.Found([new(Lira, 1000m)], StockReadAt, detail),
        });

        var report = (await Reconciliation(store, ledger, port).ReadAsync(AsOf)).Resource!;

        var line = Assert.Single(report.Lines);
        Assert.Equal(("1000", "1000", "0", AccountingSubledgerReconciliationStatusesV1.Equal), (line.TrialBalance, line.Subledger,
            line.Difference, line.Status));
        Assert.Same(detail, line.StockDetail);

        // The same parts shown on an unreadable stock row; a dated owner may not carry stock parts at all.
        var unavailable = new FakePort(new()
        {
            [AccountingSubledgerKindsV1.Stock] = AccountingSubledgerReadAnswerV1.UnavailableStock(
                AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable, StockReadAt, detail),
        });
        var hidden = Assert.Single((await Reconciliation(store, ledger, unavailable).ReadAsync(AsOf)).Resource!.Lines);
        Assert.Equal((AccountingSubledgerReconciliationStatusesV1.Unavailable, (string?)null, (DateTimeOffset?)StockReadAt),
            (hidden.Status, hidden.Subledger, hidden.SubledgerReadAtUtc));
        Assert.Same(detail, hidden.StockDetail);

        var dated = new FakeStore(Row(Receivable, "120.SENTETIK", AccountingSubledgerKindsV1.Party));
        var wrong = new FakePort(new()
        {
            [AccountingSubledgerKindsV1.Party] = new(AccountingSubledgerReadOutcomeV1.Found, [new(Lira, 1m)], null, null, detail),
        });
        var refused = Assert.Single((await Reconciliation(dated, new FakeLedger(), wrong).ReadAsync(AsOf)).Resource!.Lines);
        Assert.Equal((AccountingSubledgerReconciliationStatusesV1.Unavailable, (AccountingStockValueDetailV1?)null),
            (refused.Status, refused.StockDetail));
    }

    private sealed class FakeStockPort(AccountingSubledgerReadAnswerV1 answer) : IAccountingStockValueReadPortV1
    {
        public List<Guid> Calls { get; } = [];

        public Task<AccountingSubledgerReadAnswerV1> ReadCurrentAsync(Guid companyId, CancellationToken cancellationToken = default)
        {
            Calls.Add(companyId);
            return Task.FromResult(answer);
        }
    }
}
