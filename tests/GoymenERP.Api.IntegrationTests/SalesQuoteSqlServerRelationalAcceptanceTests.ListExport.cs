using System.Net;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-039 (KLN-D152): the Sales requests and quotes as files on real SQL Server with real grants. Neither list has a price. SENTETIK / NOT_ENV.</summary>
public sealed partial class SalesQuoteSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Sales_requests_and_quotes_leave_with_their_filters_and_only_the_readers_own_records()
    {
        // The "all sales records" name is not catalogued yet, so the host is bound to a catalogued one here, which nobody is given.
        await using var run = await Run.StartAsync(services =>
            services.Replace(ServiceDescriptor.Singleton(new SalesDraftServiceBindings(RecordsAllReadPermission: ErpPermissions.SalesReturnsRead))));
        const string quotes = "/api/v1/sales/quotes/export?format=csv";
        const string requests = "/api/v1/sales/requests/export?format=csv";
        string[] rights = [ErpPermissions.SalesQuotesRead, ErpPermissions.SalesRequestsRead];
        var reader = await ListExportEvidence.GrantAsync(run.Factory, TestUsers.CompanyA, CompanyA, rights);
        await ListExportEvidence.GrantAsync(run.Factory, TestUsers.CompanyB, CompanyB, rights);
        var party = Guid.NewGuid();
        string quoteNo, requestNo;
        await using (var scope = run.Store(CompanyA))
        {
            quoteNo = (await run.Service(scope, reader).CreateQuoteAsync(CreateQuote(party, Guid.NewGuid(), [], "987.65"), run.Metadata("x-q"))).Detail.Quote.DocumentNo;
            requestNo = (await run.Service(scope, reader).CreateRequestAsync(new CreateSalesRequestRequest(party, Guid.NewGuid(), Day,
                [new SalesRequestLineRequest(Guid.NewGuid(), Product, "7", KgUnit, "1.25")]), run.Metadata("x-r"))).Detail.Request.DocumentNo;
            // Somebody else's quote and request: not on this person's screen, not in the file.
            await run.Service(scope, run.Actor).CreateQuoteAsync(CreateQuote(party, Guid.NewGuid(), [], "10"), run.Metadata("x-q-other"));
        }

        await run.RequestAsync(party, Guid.NewGuid());
        using (var client = run.Factory.CreateClientFor(TestUsers.CompanyA, CompanyA))
        {
            var file = await ListExportEvidence.CsvAsync(client, quotes + "&state=Open");
            Assert.Equal("Belge no,Revizyon,Durum,Cari kimliği,Tarih,Geçerlilik,Satır,Oluşturulma", file[0]);
            var row = Assert.Single(file[1..]);
            Assert.StartsWith(quoteNo + ",", row, StringComparison.Ordinal);
            Assert.Contains($",Açık,{party:D},", row, StringComparison.Ordinal);
            Assert.DoesNotContain("987", row, StringComparison.Ordinal);
            Assert.Single(await ListExportEvidence.CsvAsync(client, quotes + "&state=Lost"));
            await ListExportEvidence.RefusedAsync(client, quotes + "&state=x", HttpStatusCode.BadRequest);

            file = await ListExportEvidence.CsvAsync(client, requests);
            Assert.Equal("Belge no,Cari kimliği,Tarih,Durum,Satır,Oluşturulma", file[0]);
            Assert.StartsWith($"{requestNo},{party:D},", Assert.Single(file[1..]), StringComparison.Ordinal);
            Assert.Contains(",Onay bekliyor,1,", file[1], StringComparison.Ordinal);
            Assert.Single(await ListExportEvidence.CsvAsync(client, requests + "&state=Rejected"));
        }

        using (var client = run.Factory.CreateClientFor(TestUsers.CompanyB, CompanyB))
        {
            Assert.Single(await ListExportEvidence.CsvAsync(client, quotes));
            Assert.Single(await ListExportEvidence.CsvAsync(client, requests));
        }

        using (var client = run.Factory.CreateClientFor(TestUsers.CompanyAViewer, CompanyA))
        {
            await ListExportEvidence.RefusedAsync(client, quotes, HttpStatusCode.Forbidden);
            await ListExportEvidence.RefusedAsync(client, requests, HttpStatusCode.Forbidden);
        }
    }
}
