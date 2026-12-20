using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class SalesDraftHttpAcceptanceTests
{
    [Fact]
    public async Task Shipment_status_is_a_private_read_of_the_service_answer_with_explicit_nulls_and_its_404_and_503_stay_code_less()
    {
        // H-8 / YOL-D143: synthetic HTTP boundary evidence; the real owners and the permission/company fence are the relational fact's.
        // S17 (Sinan, 20 Dec 2026, KARARLAR.md on claude/pano-kararlar-20261219 @ 3fa2db1f): "hazır" is a list per unit (kg and adet
        // side by side, never summed), empty for a line without allocation and null when unknown.
        var draftId = Guid.NewGuid();
        var (allocated, unreadable, none) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var (unit, piece) = (Guid.NewGuid(), Guid.NewGuid());
        var service = new StubDraftService
        {
            ShipmentStatus = _ => Task.FromResult(new SalesOrderDraftShipmentStatusResponse("7",
            [
                new(allocated, 1, unit, "KG", SalesDraftShipmentRemainingStatesV1.Measured, "1.25", null,
                    SalesOrderReadyAllocationV1.Allocated, [new(unit, "kg", "3.5", 2), new(piece, "adet", "12", 1)]),
                new(unreadable, 2, unit, "KG", SalesDraftShipmentRemainingStatesV1.Unmeasured, null, "TolerancePolicyUnavailable",
                    SalesOrderReadyAllocationV1.Unreadable, null),
                new(none, 3, unit, "KG", SalesDraftShipmentRemainingStatesV1.Measured, "0", null, SalesOrderReadyAllocationV1.None, []),
            ])),
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);
        client.DefaultRequestHeaders.Remove("Idempotency-Key");
        var path = $"{SalesEndpoints.DraftsPath}/{draftId:D}/shipment-status";

        using (var response = await client.GetAsync(path))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("no-store", response.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(["draftVersion", "lines"], body.EnumerateObject().Select(member => member.Name));
            Assert.Equal("7", body.GetProperty("draftVersion").GetString());
            var lines = body.GetProperty("lines").EnumerateArray().ToArray();
            Assert.Equal(3, lines.Length);
            // Every member is written, a null one explicitly (the screen's decoder reads the exact key set).
            Assert.All(lines, line => Assert.Equal(
                ["lineId", "lineNo", "orderUnitId", "unitCode", "remainingState", "remaining", "unmeasuredReason", "readyState", "ready"],
                line.EnumerateObject().Select(member => member.Name)));
            Assert.Equal((allocated.ToString("D"), 1, "Measured", "1.25", "Allocated"),
                (lines[0].GetProperty("lineId").GetString(), lines[0].GetProperty("lineNo").GetInt32(),
                    lines[0].GetProperty("remainingState").GetString(), lines[0].GetProperty("remaining").GetString(),
                    lines[0].GetProperty("readyState").GetString()));
            var ready = lines[0].GetProperty("ready").EnumerateArray().ToArray();
            Assert.All(ready, entry => Assert.Equal(["unitId", "unitCode", "quantity", "count"], entry.EnumerateObject().Select(member => member.Name)));
            Assert.Equal([(unit.ToString("D"), "kg", "3.5", 2), (piece.ToString("D"), "adet", "12", 1)], ready.Select(entry =>
                (entry.GetProperty("unitId").GetString(), entry.GetProperty("unitCode").GetString(), entry.GetProperty("quantity").GetString(),
                    entry.GetProperty("count").GetInt32())));
            Assert.Equal(JsonValueKind.Null, lines[0].GetProperty("unmeasuredReason").ValueKind);
            Assert.Equal(("Unmeasured", "TolerancePolicyUnavailable", "Unreadable"), (lines[1].GetProperty("remainingState").GetString(),
                lines[1].GetProperty("unmeasuredReason").GetString(), lines[1].GetProperty("readyState").GetString()));
            Assert.Equal([JsonValueKind.Null, JsonValueKind.Null], new[] { "remaining", "ready" }
                .Select(name => lines[1].GetProperty(name).ValueKind));
            Assert.Equal(("None", JsonValueKind.Array, 0), (lines[2].GetProperty("readyState").GetString(),
                lines[2].GetProperty("ready").ValueKind, lines[2].GetProperty("ready").GetArrayLength()));
        }

        Assert.Equal([draftId], service.ShipmentStatusReads);

        foreach (var (status, code) in new[] { (404, "not_found"), (503, SalesDraftProblemCodesV1.DeliveryProviderUnavailable) })
        {
            service.ShipmentStatus = _ => throw new SalesDraftServiceException(status, code);
            using var refused = await client.GetAsync(path);
            Assert.Equal((HttpStatusCode)status, refused.StatusCode);
            Assert.DoesNotContain(code, await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        // A refused draft read is the draft endpoints' own 403 (the real permission and company fence: the relational fact).
        service.ShipmentStatus = _ => throw new SalesDraftServiceException(403, "forbidden");
        using (var forbidden = await client.GetAsync(path))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }
    }
}
