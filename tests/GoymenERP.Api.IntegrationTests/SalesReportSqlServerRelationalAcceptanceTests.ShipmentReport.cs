using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class SalesReportSqlServerRelationalAcceptanceTests
{
    // YOL-D143 / S-22 (H-8, E-31): the report centre's shipment report read on REAL SQL Server and the REAL host composition. The
    // Sales port answers exactly the API-41 open-order report's lines for the same data, reads only the server-resolved company
    // (another company's open order never appears; a foreign company asked is Denied before any read), and the report centre's
    // "shipments" run joins it with the real allocation owner (no allocation: "0", never empty) and the real Cari names.
    [SqlServerFact]
    public async Task The_shipment_report_read_answers_the_open_order_reports_lines_of_its_own_company_only_on_real_sql()
    {
        await using var run = await Run.StartAsync(BindPerson);
        var customer = await run.CustomerAsync(CompanyA, "SENTETIK Sevkiyat Müşterisi A.Ş.");
        var customerOfB = await run.CustomerAsync(CompanyB, "SENTETIK B Sevkiyat A.Ş.");
        // 6 + 3 kg accepted, 4 kg of the first line shipped (2 open); 2 kg of another order open in full; B's 5 kg order of its own.
        var big = await run.AcceptedDraftAsync(CompanyA, customer, "h1", "6", "3");
        var small = await run.AcceptedDraftAsync(CompanyA, customer, "h2", "2");
        var orderOfB = await run.AcceptedDraftAsync(CompanyB, customerOfB, "h3", "5");
        await run.ShipAsync(CompanyA, big, big.Lines.Single(line => line.LineNo == 1), "hs1", 4m);

        var reader = await run.GrantAsync(TestUsers.CompanyA, CompanyA, SalesPermissionManifestV1.ReportsRead, ErpPermissions.CounterpartyPartiesRead);
        JsonElement openOrders;
        using (var client = run.Client(reader, CompanyA))
        {
            openOrders = await run.ReadAsync(client, $"{SalesEndpoints.ReportOpenOrdersPath}?pageSize=100");
        }

        var before = await run.EffectsAsync();
        SalesShipmentReportAnswerV1 answer;
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var port = scope.ServiceProvider.GetRequiredService<ISalesShipmentReportReadPortV1>();
            // Another company than the server-resolved one is refused before any read.
            var foreign = await port.ReadAsync(CompanyB);
            Assert.Equal((SalesShipmentReportOutcomeV1.Denied, 0), (foreign.Outcome, foreign.Groups.Count));
            // AG-006: the report centre's read shows people data, so a scope without an asking user is Denied too.
            var bare = await port.ReadAsync(CompanyA);
            Assert.Equal((SalesShipmentReportOutcomeV1.Denied, 0), (bare.Outcome, bare.Groups.Count));
        }

        // The asking user is a SENTETIK manager who sees every record of the company.
        await using (var scope = Person(run, CompanyA, Manager))
        {
            answer = await Bound(scope.ServiceProvider.GetRequiredService<ISalesShipmentReportReadPortV1>()).ReadAsync(CompanyA);
        }

        Assert.Equal((SalesShipmentReportOutcomeV1.Found, CompanyA), (answer.Outcome, answer.CompanyId));
        var group = Assert.Single(answer.Groups);
        Assert.Equal((customer.AccountId, customer.PartyId, Product, KgUnit, "kg"), (group.CompanyAccountId, group.PartyId, group.ProductId,
            group.UnitId, group.UnitCode));
        // AG-006: the read runs for a signed-in asker, so the SAT-D5 tolerance is readable and every line is measured,
        // exactly as the HTTP open-order report for the same data.
        Assert.Equal([(big.Id, 1, "6", "4", "2"), (big.Id, 2, "3", "0", "3"), (small.Id, 1, "2", "0", "2")],
            group.Lines.Select(line => (line.OrderId, line.LineNo, line.ApprovedQuantity, line.ShippedQuantity, line.RemainingQuantity))
                .OrderBy(line => line.OrderId == big.Id ? 0 : 1).ThenBy(line => line.LineNo));
        Assert.Empty(group.Unmeasured);
        Assert.DoesNotContain(answer.Groups.SelectMany(item => item.Lines), line => line.OrderId == orderOfB.Id);

        // Company B's server context sees only B's order.
        await using (var scope = Person(run, CompanyB, Manager))
        {
            var ofB = await Bound(scope.ServiceProvider.GetRequiredService<ISalesShipmentReportReadPortV1>()).ReadAsync(CompanyB);
            Assert.Equal(SalesShipmentReportOutcomeV1.Found, ofB.Outcome);
            Assert.Equal([orderOfB.Id], ofB.Groups.SelectMany(item => item.Lines).Select(line => line.OrderId));
        }

        // The port reads wrote nothing (no audit event, attempt or version in Sales or Logistics).
        Assert.Equal(before, await run.EffectsAsync());

        // The report centre's run through the real composition: Sales x the allocation owner x Cari, one row per open line.
        using (var client = run.Client(reader, CompanyA))
        {
            var table = await run.ReadAsync(client, "/api/v1/reporting/reports/shipments");
            var columns = table.GetProperty("columns").EnumerateArray().Select(column => column.GetString()!).ToList();
            var rows = table.GetProperty("rows").EnumerateArray().Select(row => row.EnumerateArray()
                .Select(cell => cell.ValueKind == JsonValueKind.Null ? null : cell.GetString()).ToArray()).ToArray();
            string? Cell(string?[] row, string column) => row[columns.IndexOf(column)];
            Assert.Equal(3, rows.Length);
            Assert.All(rows, row => Assert.Equal((customer.Code, customer.LegalName, "None", "0", "Measured"),
                (Cell(row, "partyCode"), Cell(row, "partyName"), Cell(row, "readyState"), Cell(row, "readyQuantities"), Cell(row, "measureState"))));
            // Under the signed-in reader the tolerance is readable: the same lines and figures as the HTTP open-order report for the
            // same data (one computation), in the order unit.
            var viaHttp = Assert.Single(openOrders.GetProperty("groups").EnumerateArray()).GetProperty("lines").EnumerateArray()
                .Select(line => (line.GetProperty("lineId").GetString(), line.GetProperty("approvedQuantity").GetString(),
                    line.GetProperty("shippedQuantity").GetString(), line.GetProperty("remainingQuantity").GetString()))
                .OrderBy(line => line.Item1, StringComparer.Ordinal).ToArray();
            Assert.Equal(3, viaHttp.Length);
            Assert.Equal(viaHttp, rows.Select(row => (Cell(row, "salesOrderLineId"), Cell(row, "orderedQuantity"), Cell(row, "shippedQuantity"),
                Cell(row, "remainingQuantity"))).OrderBy(line => line.Item1, StringComparer.Ordinal).ToArray());
            Assert.Equal(new[] { (big.DocumentNo, "1", "2"), (big.DocumentNo, "2", "3"), (small.DocumentNo, "1", "2") }
                    .OrderBy(row => row.Item1, StringComparer.Ordinal).ThenBy(row => row.Item2, StringComparer.Ordinal),
                rows.Select(row => (Cell(row, "orderNumber")!, Cell(row, "lineNumber")!, Cell(row, "remainingQuantity")!)));
        }
    }
}
