using System.Net;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class SalesReportSqlServerRelationalAcceptanceTests
{
    // H-8 / YOL-D143 (Sinan, Issue #1189 7873662869): the Sipariş 360 shipment status on REAL SQL Server and the REAL host
    // composition answers, for each line of the order, the same "açık kalan" and "hazır" as Raporlar -> Sevkiyat raporu for the same
    // data (one computation: API-41's remainder; the real allocation owner's kilograms, "None"/"0" without an allocation). It is the
    // draft read's: without it 403, another company's reader 404 (its own order 200), and the read writes nothing.
    [SqlServerFact]
    public async Task The_order_shipment_status_answers_the_shipment_reports_figures_under_the_draft_read_of_its_own_company_only_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var customer = await run.CustomerAsync(CompanyA, "SENTETIK Gerçekleşme Müşterisi A.Ş.");
        var customerOfB = await run.CustomerAsync(CompanyB, "SENTETIK B Gerçekleşme A.Ş.");
        // 6 + 3 kg accepted, 4 kg of the first line shipped (2 open, judged under the signed-in reader's tolerance read); B's own order.
        var order = await run.AcceptedDraftAsync(CompanyA, customer, "g1", "6", "3");
        var orderOfB = await run.AcceptedDraftAsync(CompanyB, customerOfB, "g2", "5");
        await run.ShipAsync(CompanyA, order, order.Lines.Single(line => line.LineNo == 1), "gs1", 4m);

        var reader = await run.GrantAsync(TestUsers.CompanyA, CompanyA, SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.ReportsRead,
            ErpPermissions.CounterpartyPartiesRead);
        var path = $"{SalesEndpoints.DraftsPath}/{order.Id:D}/shipment-status";
        JsonElement status;
        JsonElement table;
        var before = await run.EffectsAsync();
        using (var client = run.Client(reader, CompanyA))
        {
            status = await run.ReadAsync(client, path);
            table = await run.ReadAsync(client, "/api/v1/reporting/reports/shipments");
        }

        // Read-only: no audit event, attempt or version anywhere.
        Assert.Equal(before, await run.EffectsAsync());
        Assert.Equal(order.Version.ToString(System.Globalization.CultureInfo.InvariantCulture), status.GetProperty("draftVersion").GetString());
        var lines = status.GetProperty("lines").EnumerateArray().ToArray();
        Assert.Equal([(1, "Measured", "2", "None", "0", 0), (2, "Measured", "3", "None", "0", 0)],
            lines.Select(line => (line.GetProperty("lineNo").GetInt32(), line.GetProperty("remainingState").GetString(),
                line.GetProperty("remaining").GetString(), line.GetProperty("readyState").GetString(), line.GetProperty("readyKg").GetString(),
                line.GetProperty("readyCount").GetInt32())));
        Assert.All(lines, line => Assert.Equal("kg", line.GetProperty("unitCode").GetString()));

        // The report centre's Sevkiyat raporu rows of the same order: the same remainder and the same ready state, kg and count.
        var columns = table.GetProperty("columns").EnumerateArray().Select(column => column.GetString()!).ToList();
        string? Cell(JsonElement row, string column) =>
            row[columns.IndexOf(column)] is { ValueKind: not JsonValueKind.Null } cell ? cell.GetString() : null;
        var reported = table.GetProperty("rows").EnumerateArray()
            .Where(row => Cell(row, "orderId") == order.Id.ToString("D"))
            .Select(row => (Cell(row, "salesOrderLineId"), Cell(row, "remainingQuantity"), Cell(row, "readyState"), Cell(row, "readyKg"),
                Cell(row, "readyAllocationCount")))
            .OrderBy(row => row.Item1, StringComparer.Ordinal).ToArray();
        Assert.Equal(2, reported.Length);
        Assert.Equal(reported, lines.Select(line => (line.GetProperty("lineId").GetString(), line.GetProperty("remaining").GetString(),
                line.GetProperty("readyState").GetString(), line.GetProperty("readyKg").GetString(),
                (string?)line.GetProperty("readyCount").GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture)))
            .OrderBy(row => row.Item1, StringComparer.Ordinal).ToArray());

        // Company A's read-only user holds no Sales permission: 403 before anything is read.
        using (var ungranted = run.Client(TestUsers.CompanyAViewer, CompanyA))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await ungranted.GetAsync(path)).StatusCode);
        }

        // Company B with its own draft read: A's order does not exist for it (404, never 403); its own order answers.
        var readerOfB = await run.GrantAsync(TestUsers.CompanyB, CompanyB, SalesPermissionManifestV1.DraftsRead);
        using (var clientOfB = run.Client(readerOfB, CompanyB))
        {
            Assert.Equal(HttpStatusCode.NotFound, (await clientOfB.GetAsync(path)).StatusCode);
            var own = await run.ReadAsync(clientOfB, $"{SalesEndpoints.DraftsPath}/{orderOfB.Id:D}/shipment-status");
            var line = Assert.Single(own.GetProperty("lines").EnumerateArray());
            Assert.Equal(("Measured", "5", "None"), (line.GetProperty("remainingState").GetString(), line.GetProperty("remaining").GetString(),
                line.GetProperty("readyState").GetString()));
        }
    }
}
