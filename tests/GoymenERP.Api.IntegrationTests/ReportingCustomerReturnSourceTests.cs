using GoymenERP.Api.ReportingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.CustomerReturns;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SENTETIK. KLN-D126: the host adapter of the read-only customer return report over Sales' own return read port.</summary>
public sealed class ReportingCustomerReturnSourceTests
{
    private static readonly Guid Company = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Return = Guid.Parse("7e000000-0000-4000-8000-000000000001");
    private static readonly Guid Invoice = Guid.Parse("7f000000-0000-4000-8000-000000000001");
    private static readonly Guid Party = Guid.Parse("53000000-0000-4000-8000-000000000001");
    private static readonly Guid Currency = Guid.Parse("54000000-0000-4000-8000-000000000001");
    private static readonly DateOnly From = new(2026, 11, 1);
    private static readonly DateOnly To = new(2026, 11, 30);

    [Fact]
    public async Task The_sales_summary_is_passed_through_unchanged_for_the_asked_period_and_page()
    {
        var owner = new FakeReturns(Summary());
        var page = await Source(owner).ReadAsync(Company, From, To, 3, 25);
        Assert.Equal((ReportingSourceOutcomeV1.Found, Company, true), (page.Outcome, page.CompanyId, page.HasMore));
        Assert.Equal((From, To, 3, 25), Assert.Single(owner.Asked));
        var row = Assert.Single(page.Rows);
        Assert.Equal((Return, "SENTETIK-MIF-1", new DateOnly(2026, 11, 7), "SENTETIK-FTR-1", Party, "PendingApproval", Currency, "240.00"),
            (row.CustomerReturnId, row.CustomerDocumentNo, row.CustomerDocumentDate, row.OriginalDocumentNo, row.PartyId, row.State, row.CurrencyId,
                row.LineTotalAmount));
        Assert.Equal((true, false, 2, new DateTimeOffset(2026, 11, 7, 8, 0, 0, TimeSpan.Zero)),
            (row.IsShipmentLinked, row.NeedsReview, row.LineCount, row.CreatedAtUtc));
    }

    [Fact]
    public async Task Another_company_an_oversized_page_a_missing_port_or_a_bad_request_shows_no_rows()
    {
        var denied = await Source(new FakeReturns(Summary())).ReadAsync(Guid.NewGuid(), From, To, 1, 50);
        Assert.Equal((ReportingSourceOutcomeV1.Denied, 0), (denied.Outcome, denied.Rows.Count));
        var foreign = await Source(new FakeReturns(Summary()) { AnswerAs = Guid.NewGuid() }).ReadAsync(Company, From, To, 1, 50);
        Assert.Equal((ReportingSourceOutcomeV1.Unavailable, 0), (foreign.Outcome, foreign.Rows.Count));
        var oversized = await Source(new FakeReturns(Summary(), Summary() with { Id = Guid.NewGuid() })).ReadAsync(Company, From, To, 1, 1);
        Assert.Equal((ReportingSourceOutcomeV1.Unavailable, 0), (oversized.Outcome, oversized.Rows.Count));
        var refused = await Source(new FakeReturns { Refuse = true }).ReadAsync(Company, From, To, 1, 50);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, refused.Outcome);
        var owner = new FakeReturns(Summary());
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, (await Source(owner).ReadAsync(Company, To, From, 1, 50)).Outcome);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, (await Source(owner).ReadAsync(Company, From, To, 1,
            ISalesCustomerReturnReportReadPortV1.MaximumPageSize + 1)).Outcome);
        Assert.Empty(owner.Asked);
        var unwired = new ReportingSalesCustomerReturnSourceV1(new ServiceCollection().BuildServiceProvider(), Context());
        Assert.Equal(ReportingSourceOutcomeV1.NotConnected, (await unwired.ReadAsync(Company, From, To, 1, 50)).Outcome);
    }

    [Fact]
    public void Every_sales_return_state_has_an_export_text_equal_to_the_return_screens_text()
    {
        // The exported file writes the state as the screen shows it; a new Sales state without a text here would leave in the file as
        // its wire name while the screen shows Turkish.
        var labels = ReportingTextsTrV1.CellValueLabels[ReportingCatalogV1.CustomerReturns]["state"];
        var states = Enum.GetNames<SalesCustomerReturnState>();
        Assert.Equal(states.Order(StringComparer.Ordinal), labels.Keys.Order(StringComparer.Ordinal));
        var screen = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "frontend", "goymen-erp-web", "src", "sales", "customerReturnText.ts"));
        var start = screen.IndexOf("CUSTOMER_RETURN_STATE_TEXT", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var block = screen[start..screen.IndexOf('}', start)];
        foreach (var state in states)
        {
            Assert.False(string.IsNullOrWhiteSpace(labels[state]));
            Assert.Contains($"  {state}: '{labels[state]}',", block, StringComparison.Ordinal);
        }
    }

    private static string RepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "AGENTS.md"))) current = current.Parent;
        return current?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static SalesCustomerReturnSummaryView Summary() => new(Return, "PendingApproval", "2", Invoice, "SENTETIK-FTR-1", "SENTETIK-MIF-1",
        new DateOnly(2026, 11, 7), Party, Currency, "240.00", true, false, 2, new DateTimeOffset(2026, 11, 7, 8, 0, 0, TimeSpan.Zero));

    private static CompanyContext Context()
    {
        var context = new CompanyContext();
        context.Set(Company);
        return context;
    }

    private static ReportingSalesCustomerReturnSourceV1 Source(ISalesCustomerReturnReportReadPortV1 owner) =>
        new(new ServiceCollection().AddSingleton(owner).BuildServiceProvider(), Context());

    private sealed class FakeReturns(params SalesCustomerReturnSummaryView[] items) : ISalesCustomerReturnReportReadPortV1
    {
        public Guid? AnswerAs { get; init; }
        public bool Refuse { get; init; }
        public List<(DateOnly From, DateOnly To, int Page, int PageSize)> Asked { get; } = [];

        public Task<SalesCustomerReturnReportPageV1> ListByCustomerDocumentDateAsync(DateOnly from, DateOnly to, int page, int pageSize,
            CancellationToken cancellationToken = default)
        {
            Asked.Add((from, to, page, pageSize));
            if (Refuse) throw new InvalidOperationException("SENTETIK refusal");
            return Task.FromResult(new SalesCustomerReturnReportPageV1(AnswerAs ?? Company, items, true));
        }
    }
}
