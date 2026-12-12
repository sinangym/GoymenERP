using GoymenERP.Api.ReportingRuntime;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class SalesCustomerReturnSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// KLN-D126 (#1189 7657376509 item 6): the Sales report read port (what the read-only "Müşteri iadeleri" report asks) over the
    /// REAL store answers the company's returns of the customer document period only, ordered by customer document date, number
    /// and id, page by page, each row the very summary the company-wide return list answers; another company reads none.
    /// </summary>
    [SqlServerFact]
    public async Task The_report_read_port_pages_the_companys_returns_of_the_customer_document_period_as_the_list_summarises_them_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (invoice, shipment) = await run.FinalizedInvoiceAsync("rp");
        var line = invoice.Lines.Single(item => item.LineNo == 1);
        IReadOnlyList<SalesCustomerReturnSummaryView> listed;
        await using (var scope = run.SalesStore(CompanyA))
        {
            var preparer = run.Service(scope.Store, CompanyA, Preparer, null);
            foreach (var (documentNo, date) in new[]
            {
                ("IADE-SENTETIK-RP-C", new DateOnly(2026, 11, 20)), ("IADE-SENTETIK-RP-B", Day), ("IADE-SENTETIK-RP-OUT", new DateOnly(2026, 10, 31)),
                ("IADE-SENTETIK-RP-A", Day),
            })
            {
                await preparer.CreateCustomerReturnAsync(new CreateSalesCustomerReturnRequest(invoice.Id, documentNo, date,
                    [new CreateSalesCustomerReturnLineRequest(line.Id, "1")], shipment), Metadata("k-report-" + documentNo));
            }

            listed = (await preparer.ListCustomerReturnsAsync(null)).Items;
        }

        var from = new DateOnly(2026, 11, 1);
        var to = new DateOnly(2026, 11, 30);
        SalesCustomerReturnReportPageV1 first, second, beyond, foreign;
        await using (var scope = run.SalesStore(CompanyA))
        {
            var port = new SalesCustomerReturnReportReadPort(scope.Store, run.Company(CompanyA));
            first = await port.ListByCustomerDocumentDateAsync(from, to, 1, 2);
            second = await port.ListByCustomerDocumentDateAsync(from, to, 2, 2);
            beyond = await port.ListByCustomerDocumentDateAsync(from, to, 3, 2);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => port.ListByCustomerDocumentDateAsync(to, from, 1, 2));
        }

        await using (var other = run.SalesStore(CompanyB))
        {
            foreign = await new SalesCustomerReturnReportReadPort(other.Store, run.Company(CompanyB)).ListByCustomerDocumentDateAsync(from, to, 1, 50);
        }

        Assert.Equal((CompanyA, true, CompanyA, false), (first.CompanyId, first.HasMore, second.CompanyId, second.HasMore));
        Assert.Equal(new[] { "IADE-SENTETIK-RP-A", "IADE-SENTETIK-RP-B", "IADE-SENTETIK-RP-C" },
            first.Items.Concat(second.Items).Select(item => item.CustomerDocumentNo).ToArray());
        // Each row is the list's own summary (state, exact line total text, flags, counts): nothing is recomputed.
        Assert.All(first.Items.Concat(second.Items), item => Assert.Equal(listed.Single(summary => summary.Id == item.Id), item));
        Assert.All(first.Items.Concat(second.Items), item => Assert.Equal("Draft", item.State));
        Assert.Equal((0, false), (beyond.Items.Count, beyond.HasMore));
        Assert.Equal((CompanyB, 0, false), (foreign.CompanyId, foreign.Items.Count, foreign.HasMore));
        Assert.Equal(4, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[CustomerReturns]"));

        // The real host composes the report centre's source over this Sales port (not the "not connected" default).
        using var host = run.Factory.Services.CreateScope();
        Assert.IsType<ReportingSalesCustomerReturnSourceV1>(host.ServiceProvider.GetRequiredService<IReportingCustomerReturnSourceV1>());
        Assert.IsType<SalesCustomerReturnReportReadPort>(host.ServiceProvider.GetRequiredService<ISalesCustomerReturnReportReadPortV1>());
    }
}
