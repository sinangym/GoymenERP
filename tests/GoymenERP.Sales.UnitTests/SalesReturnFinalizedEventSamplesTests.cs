using System.Text.Json.Nodes;
using GoymenERP.Modules.Sales.Domain.CustomerReturns;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.TestSamples;
using static GoymenERP.Sales.UnitTests.SalesCustomerReturnFixtures;

namespace GoymenERP.Sales.UnitTests;

/// <summary>AG-067: the shared samples say what the producer says.</summary>
public sealed class SalesReturnFinalizedEventSamplesTests
{
    [Fact]
    public void The_two_line_sample_is_the_producers_payload_apart_from_the_finalisation_facts()
    {
        var invoice = TlInvoice(
            new StoredLine(1m, 100.00m, 20.00m, 0m, NetUnitPrice: 100m, ItemType: "Scrap", ExemptionCode: "SENTETIK-301"),
            new StoredLine(1m, 50.00m, 10.00m, 0m, NetUnitPrice: 50m, ShipmentId: ShipmentOf(1)));
        var item = SalesCustomerReturn.Create(SalesReturnFinalizedEventSamples.ReturnId, Company, invoice, ShipmentOf(1),
            "IADE-SENTETIK-1", Day, [new(LineId(1), 1m), new(LineId(2), 1m)],
            new Dictionary<Guid, IReadOnlyList<SalesCustomerReturnPrior>>(), Preparer, Now);

        var produced = Comparable(SalesStore.CustomerReturnFinalizedPayload(item, invoice));
        var sample = Comparable(SalesReturnFinalizedEventSamples.ScrapAndNormal());

        Assert.Equal(produced.Select(pair => pair.Key), sample.Select(pair => pair.Key));
        Assert.True(JsonNode.DeepEquals(produced, sample), $"{produced.ToJsonString()} <> {sample.ToJsonString()}");
    }

    // Version, finaliser and time exist only after finalisation; the sample carries synthetic ones.
    private static JsonObject Comparable(string payload)
    {
        var root = (JsonObject)JsonNode.Parse(payload)!;
        (root["version"], root["finalizedBy"], root["finalizedAtUtc"]) = (null, null, null);
        return root;
    }
}
