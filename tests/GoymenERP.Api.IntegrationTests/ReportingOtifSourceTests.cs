using GoymenERP.Api.ReportingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SENTETIK. WP14 (YOL-D29): the host join of Sales promised lines with Logistics dated shipment shares.</summary>
public sealed class ReportingOtifSourceTests
{
    private static readonly Guid Company = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Order = Guid.Parse("50000000-0000-4000-8000-000000000001");
    private static readonly Guid Line = Guid.Parse("51000000-0000-4000-8000-000000000001");
    private static readonly Guid Unit = Guid.Parse("52000000-0000-4000-8000-000000000001");
    private static readonly Guid Party = Guid.Parse("53000000-0000-4000-8000-000000000001");
    private static readonly DateOnly Promised = new(2026, 11, 10);

    [Fact]
    public async Task Shares_are_dated_by_the_Istanbul_business_day_and_attached_to_their_line()
    {
        // 21:30 UTC on the 10th is the 11th in Istanbul: one day late.
        var shipments = new FakeShipments(Share(new DateTimeOffset(2026, 11, 9, 8, 0, 0, TimeSpan.Zero), 60, Unit),
            Share(new DateTimeOffset(2026, 11, 10, 21, 30, 0, TimeSpan.Zero), 40, Unit));
        var source = Source(new FakePromises(Promise()), shipments);
        var page = await source.ReadAsync(Company, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), 1, 50);
        Assert.Equal(ReportingSourceOutcomeV1.Found, page.Outcome);
        var line = Assert.Single(page.Lines);
        Assert.Equal((Order, "SIP-1", 1, Party, "KG", Promised, 100m), (line.OrderId, line.OrderNumber, line.LineNumber, line.CustomerId, line.UnitCode,
            line.PromisedDate, line.OrderedQuantity));
        Assert.Equal(new[] { new DateOnly(2026, 11, 9), new DateOnly(2026, 11, 11) }, line.Shipments.Select(share => share.ShippedOn).ToArray());
        Assert.Equal(new[] { Order }, Assert.Single(shipments.Queries).OrderIds!.ToArray());
        Assert.False(ReportingOtifCalculatorV1.Evaluate(line.PromisedDate, line.OrderedQuantity, line.Shipments).Otif);
        Assert.Equal(2, page.UnmeasuredLines);
    }

    [Fact]
    public async Task A_share_in_another_unit_a_cut_window_or_another_company_is_fail_closed()
    {
        var otherUnit = await Source(new FakePromises(Promise()), new FakeShipments(Share(DateTimeOffset.UtcNow, 1, Guid.NewGuid())))
            .ReadAsync(Company, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), 1, 50);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, otherUnit.Outcome);
        var cut = await Source(new FakePromises(Promise()), new FakeShipments { HasMore = true })
            .ReadAsync(Company, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), 1, 50);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, cut.Outcome);
        var foreign = await Source(new FakePromises(Promise() with { CompanyId = Guid.NewGuid() }), new FakeShipments())
            .ReadAsync(Company, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), 1, 50);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, foreign.Outcome);
        var denied = await Source(new FakePromises(Promise()), new FakeShipments())
            .ReadAsync(Guid.NewGuid(), new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), 1, 50);
        Assert.Equal(ReportingSourceOutcomeV1.Denied, denied.Outcome);
        var noLogistics = new ReportingSalesLogisticsOtifSourceV1(new FakePromises(Promise()), new ServiceCollection().BuildServiceProvider(), Context());
        Assert.Equal(ReportingSourceOutcomeV1.NotConnected,
            (await noLogistics.ReadAsync(Company, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), 1, 50)).Outcome);
    }

    [Fact]
    public async Task Promise_date_pages_cover_the_complete_newest_first_owner_window_without_duplicates_or_omissions()
    {
        var newer = Enumerable.Range(0, 100).Select(index => Promise(index, new(2026, 11, 30))).ToArray();
        var older = Enumerable.Range(100, 100).Select(index => Promise(index, new(2026, 11, 1))).ToArray();
        var promises = new PagedPromises(newer, older);
        var shipments = new FakeShipments();
        var source = Source(promises, shipments);
        var pages = new List<ReportingOtifSourcePageV1>();
        for (var pageNumber = 1; pageNumber <= 4; pageNumber++)
            pages.Add(await source.ReadAsync(Company, new(2026, 11, 1), new(2026, 11, 30), pageNumber, 50));

        Assert.All(pages, page => Assert.Equal(ReportingSourceOutcomeV1.Found, page.Outcome));
        Assert.All(pages, page => Assert.Equal(50, page.Lines.Count));
        Assert.Equal(new[] { true, true, true, false }, pages.Select(page => page.HasMore).ToArray());
        var expected = older.Concat(newer).Select(line => line.OrderId).ToArray();
        var actual = pages.SelectMany(page => page.Lines).Select(line => line.OrderId).ToArray();
        Assert.Equal(expected, actual);
        Assert.Equal(200, actual.Distinct().Count());
        Assert.Equal(new string?[] { null, "1", null, "1", null, "1", null, "1" }, promises.Cursors);
        Assert.Equal(expected, shipments.Queries.SelectMany(query => query.OrderIds!).ToArray());
    }

    [Fact]
    public async Task Equal_promise_document_and_line_sort_keys_use_stable_owner_identity_across_owner_pages()
    {
        var lines = Enumerable.Range(0, 4).Select(index => Promise(index, Promised) with { DocumentNo = "SIP-TIE", LineNo = 1 }).ToArray();
        var promises = new PagedPromises([lines[3], lines[1]], [lines[2], lines[0]]);
        var source = Source(promises, new FakeShipments());
        var first = await source.ReadAsync(Company, Promised, Promised, 1, 2);
        var second = await source.ReadAsync(Company, Promised, Promised, 2, 2);
        Assert.Equal(lines.Select(line => line.OrderId), first.Lines.Concat(second.Lines).Select(line => line.OrderId));
        Assert.True(first.HasMore);
        Assert.False(second.HasMore);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Repeated_owner_cursor_or_line_refuses_an_incomplete_window_instead_of_publishing_a_partial_page(bool repeatedCursor)
    {
        var line = Promise();
        var promises = new PagedPromises([line], [repeatedCursor ? Promise(1, Promised) : line])
        {
            RepeatedCursor = repeatedCursor,
        };
        var shipments = new FakeShipments();
        var result = await Source(promises, shipments).ReadAsync(Company, Promised, Promised, 1, 1);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, result.Outcome);
        Assert.Empty(result.Lines);
        Assert.Empty(shipments.Queries);
    }

    [Fact]
    public async Task Current_company_loss_during_owner_traversal_releases_no_partial_lines_or_shipment_query()
    {
        var company = new MutableCompany();
        var promises = new PagedPromises([Promise()], [Promise(1, Promised)])
        {
            AfterRead = call => {if (call == 2) company.CompanyId = Guid.NewGuid();},
        };
        var shipments = new FakeShipments();
        var source = new ReportingSalesLogisticsOtifSourceV1(promises,
            new ServiceCollection().AddSingleton<ISalesInvoiceableShipmentReadPortV1>(shipments).BuildServiceProvider(), company);
        var result = await source.ReadAsync(Company, Promised, Promised, 1, 1);
        Assert.Equal(ReportingSourceOutcomeV1.Denied, result.Outcome);
        Assert.Empty(result.Lines);
        Assert.Equal(2, promises.Cursors.Count);
        Assert.Empty(shipments.Queries);
    }

    [Fact]
    public async Task Existing_technical_window_exhaustion_never_releases_a_locally_sorted_prefix_as_a_complete_page()
    {
        var ownerPages = Enumerable.Range(0, ReportingSalesLogisticsOtifSourceV1.MaximumDraftPages + 1)
            .Select(index => new[] { Promise(index, Promised) }).ToArray();
        var promises = new PagedPromises(ownerPages);
        var shipments = new FakeShipments();
        var result = await Source(promises, shipments).ReadAsync(Company, Promised, Promised, 1, 1);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, result.Outcome);
        Assert.Empty(result.Lines);
        Assert.Equal(ReportingSalesLogisticsOtifSourceV1.MaximumDraftPages, promises.Cursors.Count);
        Assert.Empty(shipments.Queries);
    }

    private static SalesOrderPromisedLineV1 Promise(int index, DateOnly promised) => Promise() with
    {
        OrderId = Guid.Parse($"50000000-0000-4000-8000-{index + 1:000000000000}"),
        LineId = Guid.Parse($"51000000-0000-4000-8000-{index + 1:000000000000}"),
        DocumentNo = $"SIP-{index:000}", PromisedOn = promised,
    };

    private sealed class MutableCompany : ICompanyContext
    {
        public bool IsResolved => true;
        public Guid CompanyId { get; set; } = Company;
        public void Set(Guid companyId) => CompanyId = companyId;
    }

    private sealed class PagedPromises(params SalesOrderPromisedLineV1[][] pages) : ISalesOrderPromiseReadPortV1
    {
        public bool RepeatedCursor { get; init; }
        public Action<int>? AfterRead { get; init; }
        public List<string?> Cursors { get; } = [];
        public Task<SalesOrderPromisePageV1> ListPromisedLinesAsync(DateOnly from, DateOnly to, int pageSize, string? cursor,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Equal(ISalesOrderPromiseReadPortV1.MaximumPageSize, pageSize);
            var index = cursor is null ? 0 : int.Parse(cursor, System.Globalization.CultureInfo.InvariantCulture);
            Cursors.Add(cursor);
            AfterRead?.Invoke(Cursors.Count);
            return Task.FromResult(new SalesOrderPromisePageV1(Company, pages[index], 0,
                RepeatedCursor ? "1" : index + 1 < pages.Length ? (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : null));
        }
    }

    private static SalesOrderPromisedLineV1 Promise() => new(Company, Order, "SIP-1", Line, 1, Party, Guid.NewGuid(), Unit, "KG", Promised, "100");

    private static SalesInvoiceableShipmentV1 Share(DateTimeOffset shippedAt, decimal quantity, Guid unit) => new(Guid.NewGuid(), "IRS-1", null,
        shippedAt, Party, Guid.NewGuid(), 1, Guid.NewGuid(), shippedAt, Order, Line, Guid.NewGuid(), unit, quantity);

    private static CompanyContext Context()
    {
        var context = new CompanyContext();
        context.Set(Company);
        return context;
    }

    private static ReportingSalesLogisticsOtifSourceV1 Source(ISalesOrderPromiseReadPortV1 promises, ISalesInvoiceableShipmentReadPortV1 shipments) =>
        new(promises, new ServiceCollection().AddSingleton(shipments).BuildServiceProvider(), Context());

    private sealed class FakePromises(params SalesOrderPromisedLineV1[] lines) : ISalesOrderPromiseReadPortV1
    {
        public Task<SalesOrderPromisePageV1> ListPromisedLinesAsync(DateOnly from, DateOnly to, int pageSize, string? cursor,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new SalesOrderPromisePageV1(Company, lines, 2, null));
    }

    private sealed class FakeShipments(params SalesInvoiceableShipmentV1[] shares) : ISalesInvoiceableShipmentReadPortV1
    {
        public bool HasMore { get; init; }
        public List<SalesInvoiceableShipmentQueryV1> Queries { get; } = [];

        public Task<SalesInvoiceableShipmentAnswerV1> ReadInvoiceableShipmentsAsync(SalesInvoiceableShipmentQueryV1 query,
            CancellationToken cancellationToken = default)
        {
            Queries.Add(query);
            return Task.FromResult(new SalesInvoiceableShipmentAnswerV1(SalesDispatchReadOutcomeV1.Found, Company, shares, HasMore,
                SalesInvoicedStateSourceV1.NoSource));
        }
    }
}
