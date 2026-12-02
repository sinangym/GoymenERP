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
    [InlineData("inventory", "inventory.stock-scrap-request", "inventory.stock-scrap.v1", true)]
    [InlineData("inventory", "inventory.stock-scrap-request", "inventory.stock-count.v1", false)]
    [InlineData("inventory", "inventory.stock-scrap-request", null, false)]
    [InlineData("inventory", "inventory.stock-count-difference", "inventory.stock-scrap.v1", false)]
    [InlineData("sales", "sales.stock-scrap-request", "inventory.stock-scrap.v1", false)]
    [InlineData("sales", "inventory.stock-scrap-request", "inventory.stock-scrap.v1", false)]
    public void Canonical_unit_identity_is_admitted_only_for_the_native_inventory_scrap_request_rule(string module,
        string code, string? kind, bool expected)
    {
        var rule = new WorkApprovalRuleResultV1(code, null, "0.125", null, "a1000000-0000-4000-8000-000000000001");
        Assert.Equal(expected, WorkInboxRulesV1.IsValidRule(module, rule, kind));
        Assert.False(WorkInboxRulesV1.IsValidRule(module, rule)); // Existing generic/symbolic-only callers stay strict.
        Assert.False(WorkInboxRulesV1.IsValidRule(module, rule with { Actual = null }, kind));
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("A1000000-0000-4000-8000-000000000001")]
    [InlineData("a1000000000040008000000000000001")]
    [InlineData("{a1000000-0000-4000-8000-000000000001}")]
    [InlineData(" a1000000-0000-4000-8000-000000000001")]
    [InlineData("a1000000-0000-4000-8000-000000000001 ")]
    [InlineData("a1000000-0000-4000-8000-not-a-valid-guid")]
    [InlineData("kg per arbitrary unit")]
    public void Malformed_or_noncanonical_unit_identity_is_refused_even_for_native_base_scrap(string unit)
    {
        Assert.False(WorkInboxRulesV1.IsValidRule("inventory", new("inventory.stock-scrap-request", null, "0.125", null, unit),
            "inventory.stock-scrap.v1"));
    }

    [Theory]
    [InlineData(null, true)] [InlineData("%", true)] [InlineData("kg", true)] [InlineData("TRY", true)]
    [InlineData("abcdefghijklmnop", true)] [InlineData("abcdefghijklmnopq", false)]
    [InlineData("kg2", false)] [InlineData("kg per unit", false)] [InlineData("", false)]
    public void Existing_symbolic_rule_units_keep_their_original_shape_limits(string? unit, bool expected)
    {
        var rule = new WorkApprovalRuleResultV1("inventory.stock-count-difference", null, "1", null, unit);
        Assert.Equal(expected, WorkInboxRulesV1.IsValidRule("inventory", rule));
        Assert.Equal(expected, WorkInboxRulesV1.IsValidRule("inventory", rule, "inventory.stock-count.v1"));
    }

    [Fact]
    public async Task A_valid_unit_guid_in_the_rule_still_must_match_the_frozen_typed_scrap_proof()
    {
        var r = new Rig(true); var snapshot = r.Source.Snapshot;
        r.Source.Snapshot = snapshot with { Item = snapshot.Item with
            { Rules = [new("inventory.stock-scrap-request", null, "0.125", null, Guid.NewGuid().ToString("D"))] } };
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() => r.Host.PreviewAsync(
            WorkDecisionHostV1.InventoryStockScrap, Id, default))).Status);
        Assert.Null(r.Body);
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
