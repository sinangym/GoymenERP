using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-039 (KLN-D152): the Sales invoices and customer returns as files on real SQL Server with real grants: without the price read the
/// invoice file has no amount and no currency column at all, and the customer returns are refused like their screen. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesCustomerReturnSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Sales_invoices_and_customer_returns_leave_with_their_amounts_only_under_the_price_right()
    {
        await using var run = await Run.StartAsync();
        const string invoices = "/api/v1/sales/invoices/list-export?format=csv";
        const string returns = "/api/v1/sales/customer-returns/export?format=csv";
        string[] plain = [ErpPermissions.SalesInvoicesRead, ErpPermissions.SalesReturnsRead];
        await ListExportEvidence.GrantAsync(run.Factory, TestUsers.CompanyA, CompanyA, [.. plain, ErpPermissions.SalesOrdersPriceRead]);
        await ListExportEvidence.GrantAsync(run.Factory, TestUsers.CompanyAViewer, CompanyA, plain);
        await ListExportEvidence.GrantAsync(run.Factory, TestUsers.CompanyB, CompanyB, [.. plain, ErpPermissions.SalesOrdersPriceRead]);
        var (invoice, shipment) = await run.FinalizedInvoiceAsync("x");
        SalesCustomerReturnView stored;
        await using (var scope = run.SalesStore(CompanyA))
        {
            stored = (await run.Service(scope.Store, CompanyA, Preparer, null).CreateCustomerReturnAsync(new CreateSalesCustomerReturnRequest(
                invoice.Id, "IADE-SENTETIK-X", Day, [new CreateSalesCustomerReturnLineRequest(invoice.Lines[0].Id, "1")], shipment),
                Metadata("x-create"))).CustomerReturn;
        }

        string payable, functional, returned;
        using (var client = run.Factory.CreateClientFor(TestUsers.CompanyA, CompanyA))
        {
            // The amounts in the file are the screen's own texts.
            var shown = (await client.GetFromJsonAsync<JsonElement>("/api/v1/sales/invoices")).GetProperty("items")[0];
            (payable, functional) = (shown.GetProperty("payableAmount").GetString()!, shown.GetProperty("functionalPayableAmount").GetString()!);
            returned = (await client.GetFromJsonAsync<JsonElement>("/api/v1/sales/customer-returns")).GetProperty("items")[0].GetProperty("lineTotalAmount").GetString()!;
            var file = await ListExportEvidence.CsvAsync(client, invoices);
            Assert.Equal("Fatura no,Durum,Fatura tarihi,Müşteri kimliği,Ödenecek tutar (belge para birimi),Belge para birimi kimliği,"
                + "Ödenecek tutar (şirket para birimi),Satır,Oluşturma", file[0]);
            Assert.StartsWith($"{invoice.DocumentNo},Kesinleşti,2026-11-07,{invoice.Header.PartyId:D},{payable},{Usd:D},{functional},2,",
                Assert.Single(file[1..]), StringComparison.Ordinal);
            await ListExportEvidence.RefusedAsync(client, invoices + "&state=Draft", HttpStatusCode.BadRequest);

            file = await ListExportEvidence.CsvAsync(client, returns + $"&invoiceId={invoice.Id:D}");
            Assert.Equal("Müşteri belge no,Müşteri belge tarihi,Asıl satış faturası,Cari kimliği,Durum,İade toplamı,Para birimi kimliği,"
                + "Sevkiyat bağı,Kur farkı incelemesi gerekli,Satır,Oluşturulma", file[0]);
            Assert.StartsWith($"IADE-SENTETIK-X,2026-11-07,{invoice.DocumentNo},{invoice.Header.PartyId:D},Taslak,{returned},{Usd:D},Sevkiyata bağlı,",
                Assert.Single(file[1..]), StringComparison.Ordinal);
            Assert.Single(await ListExportEvidence.CsvAsync(client, returns + $"&invoiceId={Guid.NewGuid():D}"));
            await ListExportEvidence.RefusedAsync(client, returns + "&invoiceId=x", HttpStatusCode.BadRequest);
        }

        using (var client = run.Factory.CreateClientFor(TestUsers.CompanyAViewer, CompanyA))
        {
            var file = await ListExportEvidence.CsvAsync(client, invoices);
            Assert.Equal("Fatura no,Durum,Fatura tarihi,Müşteri kimliği,Satır,Oluşturma", file[0]);
            Assert.StartsWith($"{invoice.DocumentNo},Kesinleşti,2026-11-07,{invoice.Header.PartyId:D},2,", Assert.Single(file[1..]), StringComparison.Ordinal);
            Assert.All([payable, functional, "tutar", "para birimi", Usd.ToString("D")],
                hidden => Assert.DoesNotContain(hidden, string.Join('\n', file), StringComparison.OrdinalIgnoreCase));
            await ListExportEvidence.RefusedAsync(client, returns, HttpStatusCode.Forbidden);
        }

        using (var client = run.Factory.CreateClientFor(TestUsers.CompanyB, CompanyB))
        {
            Assert.Single(await ListExportEvidence.CsvAsync(client, invoices));
            Assert.Single(await ListExportEvidence.CsvAsync(client, returns));
        }

        // The records name the columns that left; the refused export left none.
        var records = await ListExportEvidence.RecordsAsync(run.Factory.DatabaseConnectionString);
        Assert.Equal([true, false, true], records.Where(record => record.List == "list.satis-faturalari")
            .Select(record => record.Columns.Contains("payableAmount", StringComparison.Ordinal) && record.Columns.Contains("currencyId", StringComparison.Ordinal)));
        Assert.Equal([1, 0, 0], records.Where(record => record.List == "list.musteri-iadeleri").Select(record => record.Rows));

        // The file is one owner page: once a next page exists (one return more than a page), the export is refused, never sent
        // as if it were complete (D list finding: exactly a full page is complete and leaves).
        await run.ScalarAsync<int>($"DECLARE @i int = 1; WHILE @i <= {SalesCustomerReturnApiV1.MaximumListed} BEGIN "
            + CopyOf("CONCAT('KOPYA-', @i)").Replace("SELECT 1", "SET @i += 1", StringComparison.Ordinal) + "; END; SELECT 1", ("@id", stored.Id));
        using (var client = run.Factory.CreateClientFor(TestUsers.CompanyA, CompanyA))
        {
            await ListExportEvidence.RefusedAsync(client, returns, HttpStatusCode.UnprocessableEntity);
        }
    }
}
