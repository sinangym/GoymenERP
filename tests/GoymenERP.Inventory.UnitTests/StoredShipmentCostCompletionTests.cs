using System.Text.Json;
using System.Text.Json.Nodes;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>A completion stored before the stock's rounding was kept with it is refused with its own code, never read as zero. SENTETIK.</summary>
public sealed class StoredShipmentCostCompletionTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public void Only_the_current_format_with_its_rounding_is_read()
    {
        var one = InventoryExactCostRatioV1.From(ExactCostRatio.Of(1m));
        var stored = new StoredShipmentCostCompletion(StoredShipmentCostCompletion.CurrentFormat, one, one, one, one, one, one, one, one, one, 7, one);
        var json = JsonSerializer.Serialize(stored, Json);
        Assert.Equal(stored, StoredShipmentCostCompletion.Read(json, Json));

        Refused(node => node["formatVersion"] = 1);
        Refused(node => node["formatVersion"] = 3);
        Refused(node => node.Remove("roundingLeftInStock"));

        void Refused(Action<JsonObject> change)
        {
            var node = JsonNode.Parse(json)!.AsObject();
            change(node);
            Assert.Equal(StoredShipmentCostCompletion.UnsupportedFormat,
                Assert.Throws<InventoryStoreException>(() => StoredShipmentCostCompletion.Read(node.ToJsonString(), Json)).Code);
        }
    }
}
