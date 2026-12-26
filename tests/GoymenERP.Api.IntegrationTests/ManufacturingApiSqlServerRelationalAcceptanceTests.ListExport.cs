using System.Net;
using System.Net.Http.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Organization.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-039 (KLN-D152): the production lists, the scrap prices and the work centres as files on real SQL Server. SENTETIK / NOT_ENV.</summary>
public sealed partial class ManufacturingApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_production_scrap_price_and_work_centre_lists_leave_with_their_filter_company_and_read_right()
    {
        await using var run = await Run.StartAsync();
        const string centres = "/api/v1/organization/work-centers";
        var user = await run.GrantAsync(TestUsers.CompanyA, CompanyA, [.. AllWrites, ErpPermissions.ManufacturingOrdersClose, ErpPermissions.ManufacturingPlansRead,
            ErpPermissions.ManufacturingScrapPricesRead, ErpPermissions.ManufacturingScrapPricesWrite, ErpPermissions.OrganizationWorkCentersRead]);
        var (first, _) = await run.OpenOrderAsync(user);
        var (second, _) = await run.OpenOrderAsync(user);

        using (var client = run.ClientFor(user, CompanyA))
        {
            var orders = await ListExportEvidence.CsvAsync(client, $"{Base}/orders/export?format=csv&status=Open");
            Assert.Equal("Emir (teknik referans),Oluşturma,Durum,Kapanış,Süreç,Ana rulo,Planlanan girdi (kg),Hedef türü,Hedef (kg)", orders[0]);
            Assert.Equal([second.ToString("D"), first.ToString("D")], orders.Skip(1).Select(line => line.Split(',')[0]));
            Assert.EndsWith(",Açık,,Soğuk haddeleme,1,1000,,", orders[1], StringComparison.Ordinal);
            Assert.Single(await ListExportEvidence.CsvAsync(client, $"{Base}/orders/export?format=csv&status=Closed"));

            var plans = await ListExportEvidence.CsvAsync(client, $"{Base}/plans/export?format=csv");
            Assert.Equal(3, plans.Length);
            Assert.Contains(",Onaylı,", plans[1], StringComparison.Ordinal);

            using (var message = new HttpRequestMessage(HttpMethod.Post, $"{Base}/scrap-prices") { Content = JsonContent.Create(new RecordMonthlyScrapPriceRequestV1(2026, 1, "12.3456")) })
            {
                message.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
                using var recorded = await client.SendAsync(message);
                Assert.True(recorded.StatusCode == HttpStatusCode.Created, await recorded.Content.ReadAsStringAsync());
            }

            var prices = await ListExportEvidence.CsvAsync(client, $"{Base}/scrap-prices/export?format=csv&year=2026");
            Assert.Equal((2, "Yıl,Ay,Hurda fiyatı (TL/kg),Sürüm,Düzeltme gerekçesi,Giriş zamanı,Giren (teknik kimlik)"), (prices.Length, prices[0]));
            Assert.StartsWith("2026,1,12.3456,1,,", prices[1], StringComparison.Ordinal);

            var screen = (await client.GetFromJsonAsync<WorkCenterSummary[]>(centres))!;
            var file = await ListExportEvidence.CsvAsync(client, $"{centres}/export?format=csv");
            Assert.Equal(screen.Select(item => item.Code), file.Skip(1).Select(line => line.Split(',')[0]));
            var location = screen[0].LocationId;
            var narrowed = await ListExportEvidence.CsvAsync(client, $"{centres}/export?format=csv&locationId={location:D}");
            Assert.Equal(screen.Where(item => item.LocationId == location).Select(item => item.Code), narrowed.Skip(1).Select(line => line.Split(',')[0]));

            foreach (var path in new[]
            {
                $"{Base}/orders/export?format=csv&status=open", $"{Base}/orders/export?format=csv&pageSize=5", $"{Base}/scrap-prices/export?format=csv",
                $"{centres}/export?format=csv&locationId=x", $"{centres}/export",
            })
            {
                await ListExportEvidence.RefusedAsync(client, path, HttpStatusCode.BadRequest);
            }
        }

        // Another company's reader gets its own, empty list; who reads orders only gets no scrap price in any form.
        var other = await run.GrantAsync(TestUsers.CompanyB, CompanyB, ErpPermissions.ManufacturingOrdersRead);
        using (var client = run.ClientFor(other, CompanyB))
        {
            Assert.Single(await ListExportEvidence.CsvAsync(client, $"{Base}/orders/export?format=csv"));
            await ListExportEvidence.RefusedAsync(client, $"{Base}/plans/export?format=csv", HttpStatusCode.Forbidden);
            await ListExportEvidence.RefusedAsync(client, $"{Base}/scrap-prices/export?format=csv&year=2026", HttpStatusCode.Forbidden);
        }

        Assert.Equal(
        [
            ("list.uretim-emirleri", 2, """{"status":"Open"}"""), ("list.uretim-emirleri", 0, """{"status":"Closed"}"""), ("list.uretim-planlari", 2, "{}"),
            ("list.hurda-fiyatlari", 1, """{"year":"2026"}"""),
        ], (await ListExportEvidence.RecordsAsync(run.Factory.DatabaseConnectionString)).Where(record => record.List != "list.is-merkezleri").Take(4)
            .Select(record => (record.List, record.Rows, record.Filters)));
    }
}
