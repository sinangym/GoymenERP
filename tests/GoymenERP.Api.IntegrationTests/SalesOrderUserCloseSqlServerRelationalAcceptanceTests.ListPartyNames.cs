using System.Net;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// D list finding on real SQL through the real host: the invoice list carries the Cari owner's real presentation of its
/// customers beside the page (the real Cari record created over HTTP), and the rows themselves are unchanged.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task List_party_names_the_invoice_list_carries_the_real_Cari_name_of_its_customer_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "1", "100", "names");
        await CashInvoice(run, order, order.Lines[0].Id, Guid.NewGuid(), "names-invoice");
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, SalesPermissionManifestV1.InvoicesRead);
        using var client = run.Client(subject, CompanyA);

        var page = await run.JsonAsync(client, $"{SalesEndpoints.InvoicesPath}?pageSize=50");
        var row = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(party, row.GetProperty("partyId").GetGuid());
        var name = Assert.Single(page.GetProperty("parties").EnumerateArray());
        Assert.Equal(party, name.GetProperty("partyId").GetGuid());
        Assert.Equal("SENTETIK physical closure customer", name.GetProperty("legalName").GetString());
        Assert.False(string.IsNullOrWhiteSpace(name.GetProperty("code").GetString()));
    }
}
