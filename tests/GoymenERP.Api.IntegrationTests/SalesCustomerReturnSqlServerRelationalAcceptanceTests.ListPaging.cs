using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// D list finding on real SQL: the return list no longer ends at its page bound. The owner pages newest first by its own opaque
/// cursor; the last page has none; a cursor of another company or of another Sales list is refused, never read as a position.
/// </summary>
public sealed partial class SalesCustomerReturnSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_return_list_pages_newest_first_by_the_owner_cursor_and_refuses_a_foreign_or_other_list_cursor_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var created = new List<Guid>();
        // Three draft returns of one finalized invoice (a draft takes no right from the invoice; only finalized ones are priors).
        var (invoice, shipment) = await run.FinalizedInvoiceAsync("p");
        foreach (var key in new[] { "p1", "p2", "p3" })
        {
            await using var scope = run.SalesStore(CompanyA);
            created.Add((await run.Service(scope.Store, CompanyA, Preparer, null).CreateCustomerReturnAsync(new CreateSalesCustomerReturnRequest(
                invoice.Id, $"IADE-SENTETIK-{key}", Day, [new CreateSalesCustomerReturnLineRequest(invoice.Lines[0].Id, "1")], shipment),
                Metadata($"k-page-{key}"))).CustomerReturn.Id);
        }

        string cursor;
        await using (var scope = run.SalesStore(CompanyA))
        {
            var first = await scope.Store.ListCustomerReturnPageAsync(null, 2, null, GoymenERP.BuildingBlocks.Security.RecordVisibilityV1.All);
            Assert.Equal(2, first.Items.Count);
            cursor = Assert.IsType<string>(first.NextCursor);
            var second = await scope.Store.ListCustomerReturnPageAsync(null, 2, cursor, GoymenERP.BuildingBlocks.Security.RecordVisibilityV1.All);
            Assert.Single(second.Items);
            Assert.Null(second.NextCursor);
            // Every return exactly once, newest first (created time, then id, descending).
            var listed = first.Items.Concat(second.Items).ToList();
            Assert.Equal(created.OrderBy(id => id), listed.Select(item => item.Id).OrderBy(id => id));
            Assert.Equal(listed.OrderByDescending(item => item.CreatedAtUtc).ThenByDescending(item => item.Id).Select(item => item.Id),
                listed.Select(item => item.Id));

            // The service answers the same page and its cursor through the read permission.
            var service = run.Service(scope.Store, CompanyA, Preparer, null);
            Assert.Equal(3, (await service.ListCustomerReturnsAsync(null)).Items.Count);
            Assert.Null((await service.ListCustomerReturnsAsync(null)).NextCursor);
            // The same position under the invoice list's ordering label is another list's cursor.
            var invoiceCursor = Relabel(cursor, "customer-returns: ", "invoices: ");
            var other = await Assert.ThrowsAsync<SalesDraftServiceException>(() => service.ListCustomerReturnsAsync(null, invoiceCursor));
            Assert.Equal((400, SalesDraftProblemCodesV1.InvalidCursor), (other.Status, other.Code));
        }

        await using (var foreign = run.SalesStore(CompanyB))
        {
            var refused = await Assert.ThrowsAsync<SalesDraftStoreException>(() => foreign.Store.ListCustomerReturnPageAsync(null, 2, cursor, GoymenERP.BuildingBlocks.Security.RecordVisibilityV1.All));
            Assert.Equal(SalesDraftStoreCodes.InvalidCursor, refused.Code);
        }
    }

    private static string Relabel(string cursor, string from, string to)
    {
        var padded = cursor.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '=');
        var json = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(padded));
        Assert.Contains(from, json, StringComparison.Ordinal);
        return Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json.Replace(from, to, StringComparison.Ordinal)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
