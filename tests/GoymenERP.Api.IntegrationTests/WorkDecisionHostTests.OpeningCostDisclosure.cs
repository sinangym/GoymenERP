using System.Text.Json;
using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class WorkDecisionHostTests
{
    private static Run OpeningCostPreviewRun()
    {
        var run = new Run(WorkDecisionHostV1.OpeningCost);
        run.Source.Rules = [new("inventory.opening-cost-approval-required", null, null, null, null),
            new("inventory.opening-cost-unit-cost", null, "987.654321", null, null)];
        return run;
    }

    [Fact]
    public async Task Opening_cost_revoked_during_the_later_approval_read_is_not_released_from_the_old_cost_measurement()
    {
        var run = OpeningCostPreviewRun();
        run.Raw.BeforeFinalApproval = () => run.Raw.Costs = false;
        var preview = await run.Host.PreviewAsync(run.Source.Kind, ItemId, default);
        Assert.DoesNotContain(preview.Rules, rule => rule.RuleCode == "inventory.opening-cost-unit-cost");
        Assert.DoesNotContain("987.654321", JsonSerializer.Serialize(preview));
        Assert.Contains(preview.Rules, rule => rule.RuleCode == "inventory.opening-cost-approval-required");
        Assert.Equal(new[] { ErpPermissions.InventoryOpeningCostApprove, ErpPermissions.InventoryAverageCostRead }, run.Raw.BatchPermissions);
        Assert.False(run.Owner.Written);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Opening_cost_final_current_image_masks_cost_loss_but_denies_approval_loss(bool loseApproval)
    {
        var run = OpeningCostPreviewRun();
        run.Raw.BeforeBatch = () => { if (loseApproval) run.Raw.Allowed = false; else run.Raw.Costs = false; };
        if (loseApproval)
            Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => run.Host.PreviewAsync(run.Source.Kind, ItemId, default))).Status);
        else
            Assert.DoesNotContain((await run.Host.PreviewAsync(run.Source.Kind, ItemId, default)).Rules,
                rule => rule.RuleCode == "inventory.opening-cost-unit-cost");
        Assert.False(run.Owner.Written);
    }

    [Theory]
    [InlineData("unsupported")] [InlineData("company")] [InlineData("actor")]
    public async Task Opening_cost_never_releases_a_cost_without_the_bound_native_current_image(string fault)
    {
        var run = OpeningCostPreviewRun(); run.Raw.BatchFault = fault;
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() => run.Host.PreviewAsync(run.Source.Kind, ItemId, default))).Status);
        Assert.False(run.Owner.Written);
    }

    [Fact]
    public async Task Opening_cost_preserves_authorized_cost_and_masks_an_initially_missing_cost_permission()
    {
        var run = OpeningCostPreviewRun();
        Assert.Equal("987.654321", (await run.Host.PreviewAsync(run.Source.Kind, ItemId, default)).Rules
            .Single(rule => rule.RuleCode == "inventory.opening-cost-unit-cost").Actual);
        run.Raw.Costs = false;
        Assert.DoesNotContain((await run.Host.PreviewAsync(run.Source.Kind, ItemId, default)).Rules,
            rule => rule.RuleCode == "inventory.opening-cost-unit-cost");
    }
}
