using System.Text.Json;
using GoymenERP.Modules.Inventory.Infrastructure.WorkInbox;
using F = GoymenERP.Inventory.UnitTests.InventoryWorkInboxTestFixture;

namespace GoymenERP.Inventory.UnitTests;

public sealed partial class InventoryStockScrapWorkInboxSourceTests
{
    [Fact]
    public async Task Base_unit_scrap_keeps_same_queue_kind_and_immutable_unit_proof_without_kg_or_cost()
    {
        var f = new F(); var row = Add(f, 1);
        row.QuantityKind = 2; row.BookKg = null; row.ScrapKg = null;
        row.BookBaseQuantity = 10; row.ScrapBaseQuantity = 0.125m;
        row.UnitId = F.Id(110); row.UnitProfileId = F.Id(111); row.UnitProfileVersion = 3; row.QuantityScale = 3;
        var source = new InventoryStockScrapWorkInboxSourceV1(f.Rows, f.Fence);
        var snapshot = (await source.ReadDecisionAsync(f.Context(), row.Id, default))!;
        Assert.Null(snapshot.InventoryStockScrapProof);
        var p = snapshot.InventoryBaseUnitStockScrapProof!.Scrap;
        Assert.Equal(("10", "0.125", "9.875", "3"), (p.BookQuantity, p.ScrapQuantity, p.RemainingQuantity, p.UnitProfileVersion));
        var pending = Assert.Single((await source.ListPendingAsync(f.Context(), 10, default)).Items!);
        Assert.Equal("inventory.stock-scrap.v1", pending.Kind);
        Assert.Equal(row.UnitId.Value.ToString("D"), Assert.Single(pending.Rules).Unit);
        Assert.DoesNotContain(row.Reason, JsonSerializer.Serialize(pending));
        Decide(f, row);
        Assert.Single(f.Rows.LabelRows).Version = 999;
        var retained = (await source.ReadDecisionAsync(f.Context(), row.Id, default))!;
        Assert.Equal(p, retained.InventoryBaseUnitStockScrapProof!.Scrap);
        Assert.Equal("2", retained.SourceVersion);
    }
}
