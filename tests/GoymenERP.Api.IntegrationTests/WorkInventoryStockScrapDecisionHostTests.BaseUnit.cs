using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Work;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class WorkInventoryStockScrapDecisionHostTests
{
    private static WorkApprovalDecisionSnapshotV1 BaseSnapshot(WorkApprovalDecisionSnapshotV1 original)
    {
        var p = original.InventoryStockScrapProof!.Scrap;
        var unit = Guid.NewGuid();
        return original with { InventoryStockScrapProof = null,
            Item = original.Item with { Rules = [new("inventory.stock-scrap-request", null, "0.125", null, unit.ToString("D"))] },
            InventoryBaseUnitStockScrapProof = new(Company, Id,
                new(p.LabelId, p.LabelVersion, p.OwnerKind, p.OwnerId, p.CustodianKind, p.CustodianId, p.LocationId, p.ProductId,
                    p.Block, unit, Guid.NewGuid(), "3", 3, "10", "0.125", "9.875", p.ScrappedAtUtc, p.Reason, p.RecordedBy, p.RecordedAtUtc), "PendingApproval") };
    }

    [Theory]
    [InlineData(true, false)] [InlineData(false, false)] [InlineData(true, true)] [InlineData(false, true)]
    public async Task Base_scrap_uses_same_kind_authority_and_native_typed_command_without_kg(bool approve, bool replay)
    {
        var r = new Rig(true) { Replay = replay };
        var preview = await r.Host.PreviewAsync(WorkDecisionHostV1.InventoryStockScrap, Id, default);
        Assert.Null(preview.InventoryStockScrap);
        Assert.Equal("0.125", preview.InventoryBaseUnitStockScrap!.ScrapQuantity);
        var result = await r.Host.DecideAsync(WorkDecisionHostV1.InventoryStockScrap, Id, new("1", approve, "Kontrol edildi"), "base-key", default);
        Assert.Equal((approve ? "Approved" : "Rejected", replay), (result.State, result.Replayed));
        Assert.Equal("base-key", r.Metadata!.IdempotencyKey);
        Assert.Equal(Actor, r.Metadata.ActorId);
    }

    [Theory]
    [InlineData("company")] [InlineData("unit")] [InlineData("scale")] [InlineData("quantity")] [InlineData("legacy")] [InlineData("receipt")]
    public async Task Base_scrap_refuses_wrong_native_receipt_without_reporting_success(string fault)
    {
        var r = new Rig(true);
        r.TransformBase = result => fault switch
        {
            "company" => result with { Scrap = result.Scrap with { CompanyId = Guid.NewGuid() } },
            "unit" => result with { Scrap = result.Scrap with { UnitId = Guid.NewGuid() } },
            "scale" => result with { Scrap = result.Scrap with { QuantityScale = 2 } },
            "quantity" => result with { Scrap = result.Scrap with { ScrapQuantity = "0.126" } },
            "legacy" => result with { Scrap = result.Scrap with { UnitProfileVersion = "4" } },
            _ => result with { CommandReceiptProven = false }
        };
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() => r.Host.DecideAsync(
            WorkDecisionHostV1.InventoryStockScrap, Id, new("1", true, "Kontrol edildi"), "base-key", default))).Status);
    }
}
