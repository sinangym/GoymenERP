using GoymenERP.Api.ReportingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Reporting.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SENTETIK. YOL-D143 (#1189 7871425141): the host adapter of the party balance list — Counterparty's account directory joined with
/// Finance's per-account summaries, neither owner reading the other's tables.
/// </summary>
public sealed class ReportingPartyBalanceSourceTests
{
    private static readonly Guid Company = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid PartyA = Guid.Parse("53000000-0000-4000-8000-000000000101");
    private static readonly Guid PartyB = Guid.Parse("53000000-0000-4000-8000-000000000102");
    private static readonly Guid PartyC = Guid.Parse("53000000-0000-4000-8000-000000000103");
    private static readonly Guid AccountA = Guid.Parse("55000000-0000-4000-8000-000000000101");
    private static readonly Guid AccountB = Guid.Parse("55000000-0000-4000-8000-000000000102");
    private static readonly Guid AccountC = Guid.Parse("55000000-0000-4000-8000-000000000103");
    private static readonly Guid Try = Guid.Parse("9e60dcf0-f4bd-5bca-b464-f9a2db98e31a");
    private static readonly Guid Usd = Guid.Parse("54000000-0000-4000-8000-000000000102");
    private static readonly DateOnly Day = new(2026, 12, 19);

    [Fact]
    public async Task Every_directory_account_is_answered_with_finance_figures_per_currency_a_zero_row_and_a_marked_row()
    {
        var directory = new FakeDirectory(Entry(PartyA, AccountA, "CAR-000001"), Entry(PartyB, AccountB, "CAR-000002"),
            Entry(PartyC, AccountC, "CAR-000003"));
        var finance = new FakeBalances(
            new FinancePartyBalanceListAccountV1(PartyA, AccountA, FinancePartyBalanceListAccountStateV1.Calculated,
            [
                new(Try, "250.50", "1000", PartyLedgerBalanceSide.Credit, "749.50",
                    PartyTryEquivalentCalculatorV1.Calculated(-749.50m, Day, Try)),
                new(Usd, "100", "40", PartyLedgerBalanceSide.Debit, "60", PartyTryEquivalentV1.Unavailable(Day)),
            ]),
            new FinancePartyBalanceListAccountV1(PartyB, AccountB, FinancePartyBalanceListAccountStateV1.Calculated, []),
            new FinancePartyBalanceListAccountV1(PartyC, AccountC, FinancePartyBalanceListAccountStateV1.TooManyFacts, []));
        var answer = await Source(directory, finance).ReadAsync(Company);

        Assert.Equal((ReportingSourceOutcomeV1.Found, Company, false), (answer.Outcome, answer.CompanyId, answer.WindowFull));
        Assert.Equal(new[] { 2000 }, directory.Limits.ToArray());
        Assert.Equal(new[] { AccountA, AccountB, AccountC }, Assert.Single(finance.Asked).Select(key => key.CompanyAccountId).ToArray());
        Assert.Equal(4, answer.Rows.Count);
        Assert.Equal(new ReportingPartyBalanceSourceRowV1(PartyA, AccountA, "CAR-000001", "SENTETIK Unvan CAR-000001", true, Try, "250.50",
            "1000", "749.50", "Credit", "749.50", "Credit", "Calculated", Day), answer.Rows[0]);
        Assert.Equal(new ReportingPartyBalanceSourceRowV1(PartyA, AccountA, "CAR-000001", "SENTETIK Unvan CAR-000001", true, Usd, "100",
            "40", "60", "Debit", null, null, "Unavailable", Day), answer.Rows[1]);
        // The account without any recorded fact: one zero row, no currency, the zero TL figure of the same day.
        Assert.Equal(new ReportingPartyBalanceSourceRowV1(PartyB, AccountB, "CAR-000002", "SENTETIK Unvan CAR-000002", true, null, "0", "0",
            "0", "Zero", "0.00", "Zero", "Calculated", Day), answer.Rows[2]);
        // The account Finance could not sum: listed, marked, no figure.
        Assert.Equal(new ReportingPartyBalanceSourceRowV1(PartyC, AccountC, "CAR-000003", "SENTETIK Unvan CAR-000003", false, null, null,
            null, null, null, null, null, null, null), answer.Rows[3]);
    }

    [Fact]
    public async Task More_accounts_than_one_run_may_read_is_a_full_window_and_finance_is_not_asked()
    {
        var directory = new FakeDirectory(Entry(PartyA, AccountA, "CAR-000001")) { HasMore = true };
        var finance = new FakeBalances();
        var answer = await Source(directory, finance).ReadAsync(Company);
        Assert.Equal((ReportingSourceOutcomeV1.Found, true, 0), (answer.Outcome, answer.WindowFull, answer.Rows.Count));
        Assert.Empty(finance.Asked);
        var refused = await Source(new FakeDirectory(Entry(PartyA, AccountA, "CAR-000001")), new FakeBalances
        {
            Outcome = FinancePartyBalanceListOutcomeV1.TooManyAccounts,
        }).ReadAsync(Company);
        Assert.Equal((ReportingSourceOutcomeV1.Found, true, 0), (refused.Outcome, refused.WindowFull, refused.Rows.Count));
    }

    [Fact]
    public async Task Another_company_a_mismatched_or_failed_owner_answer_or_a_missing_port_shows_no_rows()
    {
        var one = new[] { Entry(PartyA, AccountA, "CAR-000001") };
        var calculated = new FinancePartyBalanceListAccountV1(PartyA, AccountA, FinancePartyBalanceListAccountStateV1.Calculated, []);

        var denied = await Source(new FakeDirectory(one), new FakeBalances(calculated)).ReadAsync(Guid.NewGuid());
        Assert.Equal((ReportingSourceOutcomeV1.Denied, 0), (denied.Outcome, denied.Rows.Count));
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable,
            (await Source(new FakeDirectory(one) { AnswerAs = Guid.NewGuid() }, new FakeBalances(calculated)).ReadAsync(Company)).Outcome);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable,
            (await Source(new FakeDirectory(one) { Refuse = true }, new FakeBalances(calculated)).ReadAsync(Company)).Outcome);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable,
            (await Source(new FakeDirectory(one), new FakeBalances(calculated) { AnswerAs = Guid.NewGuid() }).ReadAsync(Company)).Outcome);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable,
            (await Source(new FakeDirectory(one), new FakeBalances(calculated) { Outcome = FinancePartyBalanceListOutcomeV1.Unavailable })
                .ReadAsync(Company)).Outcome);
        // Finance answering another account, another party, a missing account or a marked account with figures is not this list.
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, (await Source(new FakeDirectory(one),
            new FakeBalances(calculated with { CompanyAccountId = AccountB })).ReadAsync(Company)).Outcome);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, (await Source(new FakeDirectory(one),
            new FakeBalances(calculated with { PartyId = PartyB })).ReadAsync(Company)).Outcome);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, (await Source(new FakeDirectory(one), new FakeBalances()).ReadAsync(Company)).Outcome);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, (await Source(new FakeDirectory(one), new FakeBalances(calculated with
        {
            State = FinancePartyBalanceListAccountStateV1.TooManyFacts,
            Currencies = [new(Try, "1", "0", PartyLedgerBalanceSide.Debit, "1", PartyTryEquivalentV1.Unavailable(Day))],
        })).ReadAsync(Company)).Outcome);
        // The directory naming one account twice or an account without a party code.
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, (await Source(new FakeDirectory(one[0], one[0]), new FakeBalances(calculated, calculated))
            .ReadAsync(Company)).Outcome);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, (await Source(new FakeDirectory(one[0] with { PartyCode = " " }),
            new FakeBalances(calculated)).ReadAsync(Company)).Outcome);

        var unwired = new ReportingCounterpartyFinancePartyBalanceSourceV1(new ServiceCollection().BuildServiceProvider(), Context());
        Assert.Equal(ReportingSourceOutcomeV1.NotConnected, (await unwired.ReadAsync(Company)).Outcome);
        var financeOnly = new ReportingCounterpartyFinancePartyBalanceSourceV1(new ServiceCollection()
            .AddSingleton<IFinancePartyBalanceListReadPortV1>(new FakeBalances(calculated)).BuildServiceProvider(), Context());
        Assert.Equal(ReportingSourceOutcomeV1.NotConnected, (await financeOnly.ReadAsync(Company)).Outcome);
    }

    [Fact]
    public void The_party_balance_list_wire_values_have_export_texts_equal_to_the_report_screens_texts()
    {
        var labels = ReportingTextsTrV1.CellValueLabels[ReportingCatalogV1.PartyBalances];
        Assert.Equal(Enum.GetNames<PartyLedgerBalanceSide>().Order(StringComparer.Ordinal),
            labels["balanceSide"].Keys.Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "Calculated", "Unavailable" }, labels["tryEquivalentState"].Keys.Order(StringComparer.Ordinal));
        Assert.Equal(new[] { nameof(FinancePartyBalanceListAccountStateV1.Calculated), nameof(FinancePartyBalanceListAccountStateV1.TooManyFacts) },
            labels["calculation"].Keys.ToArray());
        var screen = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "frontend", "goymen-erp-web", "src", "reporting", "reportingText.ts"));
        foreach (var values in labels.Values)
            foreach (var (value, text) in values)
                Assert.Contains($"{value}: '{text}'", screen, StringComparison.Ordinal);
    }

    private static string RepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "AGENTS.md"))) current = current.Parent;
        return current?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static CounterpartyCompanyAccountDirectoryEntryV1 Entry(Guid party, Guid account, string code) =>
        new(party, account, code, $"SENTETIK Unvan {code}", null);

    private static CompanyContext Context()
    {
        var context = new CompanyContext();
        context.Set(Company);
        return context;
    }

    private static ReportingCounterpartyFinancePartyBalanceSourceV1 Source(ICounterpartyCompanyAccountDirectoryReadPortV1 directory,
        IFinancePartyBalanceListReadPortV1 balances) =>
        new(new ServiceCollection().AddSingleton(directory).AddSingleton(balances).BuildServiceProvider(), Context());

    private sealed class FakeDirectory(params CounterpartyCompanyAccountDirectoryEntryV1[] items) : ICounterpartyCompanyAccountDirectoryReadPortV1
    {
        public Guid? AnswerAs { get; init; }
        public bool HasMore { get; init; }
        public bool Refuse { get; init; }
        public List<int> Limits { get; } = [];

        public Task<CounterpartyCompanyAccountDirectoryV1> ListAsync(int limit, CancellationToken cancellationToken = default)
        {
            Limits.Add(limit);
            if (Refuse) throw new InvalidOperationException("SENTETIK refusal");
            return Task.FromResult(new CounterpartyCompanyAccountDirectoryV1(AnswerAs ?? Company, items, HasMore));
        }
    }

    private sealed class FakeBalances(params FinancePartyBalanceListAccountV1[] accounts) : IFinancePartyBalanceListReadPortV1
    {
        public Guid? AnswerAs { get; init; }
        public FinancePartyBalanceListOutcomeV1 Outcome { get; init; } = FinancePartyBalanceListOutcomeV1.Found;
        public List<IReadOnlyList<FinancePartyAccountKeyV1>> Asked { get; } = [];

        public Task<FinancePartyBalanceListAnswerV1> SummarizeAsync(IReadOnlyList<FinancePartyAccountKeyV1> keys,
            CancellationToken cancellationToken = default)
        {
            Asked.Add(keys);
            return Task.FromResult(new FinancePartyBalanceListAnswerV1(Outcome, AnswerAs ?? Company, Day,
                PartyTryEquivalentCalculatorV1.Calculated(0m, Day, Try), accounts));
        }
    }
}
