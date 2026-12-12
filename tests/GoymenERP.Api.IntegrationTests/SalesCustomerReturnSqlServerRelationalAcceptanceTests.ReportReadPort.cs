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
    /// and id, page by page, each row the very summary the company-wide return list answers. Company B's returns of the same period
    /// (one under the same customer document) are never in A's pages and A's never in B's; two returns of different customers with
    /// the same customer document date AND number straddle a page boundary and the id tie-break keeps every row exactly once.
    /// </summary>
    [SqlServerFact]
    public async Task The_report_read_port_pages_the_companys_returns_of_the_customer_document_period_as_the_list_summarises_them_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (invoice, shipment) = await run.FinalizedInvoiceAsync("rp");
        var (invoiceB, shipmentB) = await run.FinalizedInvoiceAsync("rp-b", CompanyB);
        var line = invoice.Lines.Single(item => item.LineNo == 1);
        var lineB = invoiceB.Lines.Single(item => item.LineNo == 1);
        IReadOnlyList<SalesCustomerReturnSummaryView> listed;
        Guid tied;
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

            // Another customer's return under the very same customer document number and date (the unique key is per party).
            var original = (await preparer.ListCustomerReturnsAsync(null)).Items.Single(item => item.CustomerDocumentNo == "IADE-SENTETIK-RP-B");
            tied = Guid.NewGuid();
            Assert.Equal(1, await run.ScalarAsync<int>(CopyForAnotherCustomer, ("@id", original.Id), ("@copy", tied), ("@party", Guid.NewGuid())));
            listed = (await preparer.ListCustomerReturnsAsync(null)).Items;
        }

        await using (var scope = run.SalesStore(CompanyB))
        {
            var preparerB = run.Service(scope.Store, CompanyB, Preparer, null);
            foreach (var documentNo in new[] { "IADE-SENTETIK-RP-B", "IADE-SENTETIK-RP-BONLY" })
            {
                await preparerB.CreateCustomerReturnAsync(new CreateSalesCustomerReturnRequest(invoiceB.Id, documentNo, Day,
                    [new CreateSalesCustomerReturnLineRequest(lineB.Id, "1")], shipmentB), Metadata("k-report-b-" + documentNo));
            }
        }

        var from = new DateOnly(2026, 11, 1);
        var to = new DateOnly(2026, 11, 30);
        SalesCustomerReturnReportPageV1 first, second, third, beyond, whole, foreign;
        await using (var scope = run.SalesStore(CompanyA))
        {
            var port = new SalesCustomerReturnReportReadPort(scope.Store, run.Company(CompanyA));
            first = await port.ListByCustomerDocumentDateAsync(from, to, 1, 2);
            second = await port.ListByCustomerDocumentDateAsync(from, to, 2, 2);
            third = await port.ListByCustomerDocumentDateAsync(from, to, 1, 2);
            beyond = await port.ListByCustomerDocumentDateAsync(from, to, 3, 2);
            whole = await port.ListByCustomerDocumentDateAsync(from, to, 1, 50);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => port.ListByCustomerDocumentDateAsync(to, from, 1, 2));
        }

        await using (var other = run.SalesStore(CompanyB))
        {
            foreign = await new SalesCustomerReturnReportReadPort(other.Store, run.Company(CompanyB)).ListByCustomerDocumentDateAsync(from, to, 1, 50);
        }

        Assert.Equal((CompanyA, true, CompanyA, false), (first.CompanyId, first.HasMore, second.CompanyId, second.HasMore));
        var paged = first.Items.Concat(second.Items).ToArray();
        Assert.Equal(new[] { "IADE-SENTETIK-RP-A", "IADE-SENTETIK-RP-B", "IADE-SENTETIK-RP-B", "IADE-SENTETIK-RP-C" },
            paged.Select(item => item.CustomerDocumentNo).ToArray());
        // The tied pair straddles the page boundary (one on each page); the id tie-break keeps each exactly once, in the order of
        // the one-page read, and a repeated read of the first page answers the same rows.
        Assert.Equal(("IADE-SENTETIK-RP-B", "IADE-SENTETIK-RP-B"), (first.Items[1].CustomerDocumentNo, second.Items[0].CustomerDocumentNo));
        Assert.NotEqual(first.Items[1].PartyId, second.Items[0].PartyId);
        Assert.Contains(tied, paged.Select(item => item.Id));
        Assert.Equal(4, paged.Select(item => item.Id).Distinct().Count());
        Assert.Equal(whole.Items.Select(item => item.Id), paged.Select(item => item.Id));
        Assert.Equal(first.Items.Select(item => item.Id), third.Items.Select(item => item.Id));
        Assert.False(whole.HasMore);
        // Each row is the list's own summary (state, exact line total text, flags, counts): nothing is recomputed.
        Assert.All(paged, item => Assert.Equal(listed.Single(summary => summary.Id == item.Id), item));
        Assert.All(paged, item => Assert.Equal("Draft", item.State));
        Assert.Equal((0, false), (beyond.Items.Count, beyond.HasMore));
        // Company isolation both ways: B reads only its own two returns of the period (one under A's customer document number), and
        // none of them is in A's pages.
        Assert.Equal((CompanyB, false), (foreign.CompanyId, foreign.HasMore));
        Assert.Equal(new[] { "IADE-SENTETIK-RP-B", "IADE-SENTETIK-RP-BONLY" }, foreign.Items.Select(item => item.CustomerDocumentNo).ToArray());
        Assert.All(foreign.Items, item => Assert.Equal(invoiceB.Id, item.OriginalInvoiceId));
        Assert.Empty(foreign.Items.Select(item => item.Id).Intersect(whole.Items.Select(item => item.Id)));
        Assert.Equal(7, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[CustomerReturns]"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[CustomerReturns] WHERE [CompanyId] = @company",
            ("@company", CompanyB)));

        // The real host composes the report centre's source over this Sales port (not the "not connected" default).
        using var host = run.Factory.Services.CreateScope();
        Assert.IsType<ReportingSalesCustomerReturnSourceV1>(host.ServiceProvider.GetRequiredService<IReportingCustomerReturnSourceV1>());
        Assert.IsType<SalesCustomerReturnReportReadPort>(host.ServiceProvider.GetRequiredService<ISalesCustomerReturnReportReadPortV1>());
    }

    /// <summary>A raw copy of a stored draft return as @copy for another customer (@party), same customer document number and date.</summary>
    private const string CopyForAnotherCustomer =
        "INSERT INTO [sales].[CustomerReturns] ([Id],[CompanyId],[OriginalInvoiceId],[OriginalDocumentNo],[PartyId],[CompanyAccountId],"
        + "[CurrencyId],[AmountScale],[ExchangeRate],[FunctionalCurrencyId],[FunctionalScale],[ShipmentId],[CustomerDocumentNo],"
        + "[CustomerDocumentDate],[State],[CreatedBy],[CreatedAtUtc],[NetAmount],[VatAmount],[WithholdingAmount],[LineTotalAmount],"
        + "[FunctionalNetAmount],[FunctionalVatAmount],[FunctionalWithholdingAmount],[FunctionalLineTotalAmount],[NeedsReview],[LineCount],"
        + "[LinesJson],[Version],[UpdatedAtUtc],[CorrelationId]) SELECT @copy,[CompanyId],[OriginalInvoiceId],[OriginalDocumentNo],"
        + "@party,[CompanyAccountId],[CurrencyId],[AmountScale],[ExchangeRate],[FunctionalCurrencyId],[FunctionalScale],[ShipmentId],"
        + "[CustomerDocumentNo],[CustomerDocumentDate],[State],[CreatedBy],[CreatedAtUtc],[NetAmount],[VatAmount],[WithholdingAmount],"
        + "[LineTotalAmount],[FunctionalNetAmount],[FunctionalVatAmount],[FunctionalWithholdingAmount],[FunctionalLineTotalAmount],"
        + "[NeedsReview],[LineCount],[LinesJson],[Version],[UpdatedAtUtc],[CorrelationId] FROM [sales].[CustomerReturns] WHERE [Id] = @id; "
        + "SELECT 1";
}
