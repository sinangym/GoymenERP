using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Orders;

namespace GoymenERP.Manufacturing.UnitTests;

/// <summary>The outputs of one order entered together: one key, one answer, all of them or none, and a refusal that names its row.</summary>
public sealed partial class ManufacturingCommandServiceTests
{
    [Fact]
    public async Task Outputs_entered_together_meet_consecutive_order_versions_and_have_one_answer()
    {
        var fixture = new Fixture();
        var order = await OrderWithInputAsync(fixture);
        var version = order.Version;
        var request = new DeclareInventoryOutputsRequestV1(version,
            [OutputRow("GoodProduct", "4"), OutputRow("GoodProduct", "3"), OutputRow("Scrap", "0.5")]);

        var result = await fixture.Service.DeclareInventoryOutputsAsync(order.Id, request, "batch", Permission, CancellationToken.None);
        var replay = await fixture.Service.DeclareInventoryOutputsAsync(order.Id, request, "batch", Permission, CancellationToken.None);
        var changed = await fixture.Service.DeclareInventoryOutputsAsync(order.Id,
            request with { Outputs = [.. request.Outputs!.Take(2)] }, "batch", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Ok, version + 3), (result.Status, result.Resource!.Version));
        Assert.Equal([version, version + 1, version + 2], fixture.ReturnOutputs.Outputs.Select(output => output.ExpectedOrderVersion));
        Assert.Equal([4m, 3m, 0.5m], fixture.ReturnOutputs.Outputs.Select(output => output.Quantity.Value));
        Assert.True(replay.IsReplay);
        Assert.Equal(version + 3, replay.Resource!.Version);
        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingApiCodes.IdempotencyConflict), (changed.Status, changed.Code));
        Assert.Equal(ManufacturingCommandNames.DeclareOutputs, Assert.Single(fixture.Store.Commands).Value.CommandName);
    }

    [Theory]
    [InlineData("kg", "outputs[1].kg")]
    [InlineData("labelCode", "outputs[1].labelCode")]
    [InlineData("missing", "outputs[1].output")]
    [InlineData("outputId", "outputs[1].outputId")]
    [InlineData("lotId", "outputs[1].lotId")]
    [InlineData("labelId", "outputs[1].labelId")]
    [InlineData("movementId", "outputs[1].movementId")]
    public async Task A_wrong_row_is_named_and_nothing_is_recorded(string wrong, string field)
    {
        var fixture = new Fixture();
        var order = await OrderWithInputAsync(fixture);
        var first = OutputRow("GoodProduct", "4");
        var second = OutputRow("GoodProduct", "3");
        second = wrong switch
        {
            "kg" => second with { Kg = "1,5" },
            "labelCode" => second with { LabelCode = " " },
            "outputId" => second with { OutputId = first.OutputId },
            "lotId" => second with { LotId = first.LotId },
            "labelId" => second with { LabelId = first.LabelId },
            "movementId" => second with { MovementId = first.MovementId },
            _ => null!,
        };

        var result = await fixture.Service.DeclareInventoryOutputsAsync(order.Id, new(order.Version, [first, second]), "wrong-row",
            Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Invalid, field), (result.Status, result.Field));
        Assert.Empty(fixture.ReturnOutputs.Outputs);
        Assert.Empty(fixture.Store.Commands);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(DeclareInventoryOutputsRequestV1.MaximumRows + 1)]
    public async Task No_row_or_too_many_rows_are_refused(int count)
    {
        var fixture = new Fixture();
        var order = await OrderWithInputAsync(fixture);

        var result = await fixture.Service.DeclareInventoryOutputsAsync(order.Id,
            new(order.Version, [.. Enumerable.Range(0, count).Select(_ => OutputRow("GoodProduct", "0.1"))]), "count", Permission,
            CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Invalid, "outputs"), (result.Status, result.Field));
        Assert.Empty(fixture.ReturnOutputs.Outputs);
    }

    [Fact]
    public async Task A_refusal_of_the_owner_names_the_row_and_its_field()
    {
        var fixture = new Fixture();
        var order = await OrderWithInputAsync(fixture);
        var request = new DeclareInventoryOutputsRequestV1(order.Version, [OutputRow("GoodProduct", "4"), OutputRow("GoodProduct", "3")]);
        fixture.ReturnOutputs.RefusedRow = (1, new ManufacturingInventoryRealizationPortException(ManufacturingApiStatus.Conflict,
            InventoryManufacturingRealizationCodesV1.LabelVersionConflict, "expectedParentLabelVersion", 8, 9));

        var refused = await fixture.Service.DeclareInventoryOutputsAsync(order.Id, request, "owner", Permission, CancellationToken.None);
        var replayed = await fixture.Service.DeclareInventoryOutputsAsync(order.Id, request, "owner", Permission, CancellationToken.None);
        fixture.ReturnOutputs.RefusedRow = (0, new ManufacturingRuleException(ManufacturingRuleCodes.OrderClosed, "closed"));
        var rule = await fixture.Service.DeclareInventoryOutputsAsync(order.Id, request, "rule", Permission, CancellationToken.None);
        fixture.ReturnOutputs.RefusedRow = (0, new ManufacturingVersionConflictException(3, 4));
        var stale = await fixture.Service.DeclareInventoryOutputsAsync(order.Id, request, "stale", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Conflict, "outputs[1].expectedParentLabelVersion", 8L, 9L),
            (refused.Status, refused.Field, refused.ExpectedVersion, refused.CurrentVersion));
        Assert.Equal((true, refused.Field), (replayed.IsReplay, replayed.Field));
        Assert.Equal((ManufacturingApiStatus.Unprocessable, ManufacturingRuleCodes.OrderClosed, "outputs[0]"),
            (rule.Status, rule.Code, rule.Field));
        Assert.Equal((ManufacturingRuleCodes.VersionConflict, null), (stale.Code, stale.Field));
        Assert.Empty(fixture.ReturnOutputs.Outputs);
    }

    private static async Task<ProductionOrder> OrderWithInputAsync(Fixture fixture)
    {
        var order = await fixture.ApprovedOrderAsync();
        order.IssueInput(order.Version, Guid.NewGuid(), Roll, new Kilograms(20m), At);
        return order;
    }

    private static DeclareInventoryOutputRowV1 OutputRow(string outputClass, string kg) =>
        new(Guid.NewGuid(), Roll, "8", outputClass, Product, "12", Guid.NewGuid(), Guid.NewGuid(), null, null, null, [], "Company", Company,
            "Company", Company, Location, "Free", Guid.NewGuid(), kg, At.AddMinutes(1));
}
