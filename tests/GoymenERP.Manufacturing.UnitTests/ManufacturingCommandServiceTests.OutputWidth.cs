using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Domain.Common;

namespace GoymenERP.Manufacturing.UnitTests;

/// <summary>URT-D124: the measured width of a slit roll on the output declaration.</summary>
public sealed partial class ManufacturingCommandServiceTests
{
    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("12,5")]
    [InlineData("1240.0005")]
    [InlineData("")]
    public async Task A_width_that_is_no_length_is_refused_before_the_inventory_port(string width)
    {
        var fixture = new Fixture();
        var order = await IssuedOrderAsync(fixture);

        var result = await fixture.Service.DeclareInventoryOutputAsync(order.Id, PieceOutputRequest(order, null) with { WidthMm = width },
            "width-bad", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Invalid, "widthMm"), (result.Status, result.Field));
        Assert.Empty(fixture.ReturnOutputs.Outputs);
    }

    [Fact]
    public async Task The_measured_width_reaches_the_port_and_belongs_to_the_key()
    {
        var fixture = new Fixture();
        var order = await IssuedOrderAsync(fixture);
        var request = PieceOutputRequest(order, null);

        Task<ManufacturingApiResult<OrderViewV1>> SendAsync(DeclareInventoryOutputRequestV1 sent, string key) =>
            fixture.Service.DeclareInventoryOutputAsync(order.Id, sent, key, Permission, CancellationToken.None);
        var scrap = await SendAsync(request with { OutputClass = "Scrap", WidthMm = "5" }, "width-scrap");
        var made = await SendAsync(request with { WidthMm = "1238.50" }, "width-1");
        // Trailing zeros are not another width; another width under the same key is another declaration.
        var again = await SendAsync(request with { WidthMm = "1238.5" }, "width-1");
        var other = await SendAsync(request with { WidthMm = "1239" }, "width-1");

        Assert.Equal((ManufacturingApiStatus.Unprocessable, ManufacturingRuleCodes.OutputWidthNotApplicable), (scrap.Status, scrap.Code));
        Assert.Equal((ManufacturingApiStatus.Ok, true), (again.Status, again.IsReplay));
        Assert.Equal(ManufacturingApiStatus.Conflict, other.Status);
        Assert.Equal(1238.5m, Assert.Single(order.Outputs).WidthMm);
        var width = Assert.Single(made.Resource!.OutputWidths!);
        Assert.Equal((request.OutputId, "1238.5", (string?)null, (string?)null), (width.OutputId, width.MeasuredWidthMm, width.PlannedWidthMm, width.DifferenceMm));
        // The order was not planned as one roll out of one roll.
        Assert.Null(made.Resource.Operation);
    }
}
