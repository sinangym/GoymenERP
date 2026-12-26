using System.Net;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Manufacturing.Application;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>The outputs of one order entered together, through the real host and both owners' real tables: all of them or none.</summary>
public sealed partial class ManufacturingApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Outputs_entered_together_are_recorded_all_or_none_and_once()
    {
        await using var run = await Run.StartAsync(useSqlSettings: true, clockAt: CatalogDay);
        var user = await run.GrantAsync(TestUsers.CompanyA, CompanyA, [.. AllWrites]);
        using var client = run.ClientFor(user, CompanyA);
        var (orderId, roll) = await run.OpenOrderAsync(user);
        var issued = await run.OkAsync(client, $"{Base}/orders/{orderId}/input-issues", Run.Issue(1, roll, "1000", CatalogDay.AddMinutes(-30)));
        DeclareInventoryOutputRequestV1[] declared =
        [
            await run.OutputAsync(client, issued.Version, roll, "GoodProduct", "600", CatalogDay.AddMinutes(-20)),
            await run.OutputAsync(client, issued.Version, roll, "GoodProduct", "380.5", CatalogDay.AddMinutes(-20)),
            await run.OutputAsync(client, issued.Version, roll, "Scrap", "19.5", CatalogDay.AddMinutes(-20)),
        ];
        var url = $"{Base}/orders/{orderId}/outputs/batch";
        var batch = new DeclareInventoryOutputsRequestV1(issued.Version, [.. declared.Select(Row)]);

        // The last row is refused after the first two were written: nothing stays, and the answer names the row.
        var stale = batch with { Outputs = [batch.Outputs![0], batch.Outputs[1], batch.Outputs[2] with { ExpectedParentLabelVersion = "999" }] };
        using (var refused = await client.PostWithKeyAsync(url, stale))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal(InventoryManufacturingRealizationCodesV1.LabelVersionConflict, (await Problem(refused)).Code);
            Assert.Contains("outputs[2]", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        // Who may only read records nothing, neither may a caller who is not signed in or who names a company of others.
        var viewer = await run.GrantAsync(TestUsers.CompanyAViewer, CompanyA, ErpPermissions.ManufacturingOrdersRead);
        using (var reader = run.ClientFor(viewer, CompanyA))
        using (var foreign = run.ClientFor(user, CompanyB))
        using (var anonymous = run.Factory.CreateClient())
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostWithKeyAsync(url, batch, "batch-1")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await foreign.PostWithKeyAsync(url, batch, "batch-1")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostWithKeyAsync(url, batch, "batch-1")).StatusCode);
        }

        Assert.Equal((0, 0, 0, issued.Version), await EffectAsync());

        var recorded = await run.OkAsync(client, url, batch, "batch-1");
        var replayed = await run.OkAsync(client, url, batch, "batch-1");
        var again = await run.OkAsync(client, url, batch, "batch-2");
        Assert.Equal(issued.Version + 3, recorded.Version);
        Assert.Equal((recorded.Version, recorded.Version), (replayed.Version, again.Version));
        Assert.Equal((3, 3, 3, recorded.Version), await EffectAsync());
        // The scrap row stays scrap: its kilograms are neither good product nor a loss.
        var roles = Assert.Single(recorded.Rolls).OutputsKg;
        Assert.Equal(("980.5", "19.5"), (roles["GoodProduct"], roles["Scrap"]));
        Assert.Equal(1000m, await run.ScalarAsync<decimal>(
            "SELECT SUM(MassKg) FROM manufacturing.Facts WHERE OrderId = @o AND Kind = 3", ("@o", orderId)));
        Assert.Equal(3, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId = @o AND EventType = N'manufacturing.output.declared.v1'",
            ("@o", orderId.ToString("D"))));

        // The next batch counts from the order the last one left.
        var late = await run.OutputAsync(client, issued.Version, roll, "Scrap", "1", CatalogDay.AddMinutes(-10));
        using (var old = await client.PostWithKeyAsync(url, new DeclareInventoryOutputsRequestV1(issued.Version, [Row(late)])))
            Assert.Equal(HttpStatusCode.Conflict, old.StatusCode);
        Assert.Equal((3, 3, 3, recorded.Version), await EffectAsync());

        static DeclareInventoryOutputRowV1 Row(DeclareInventoryOutputRequestV1 output) => new(output.OutputId, output.ParentRollId,
            output.ExpectedParentLabelVersion, output.OutputClass, output.ProductId, output.ExpectedProductVersion, output.LotId, output.LabelId,
            output.LabelCode, output.HeatNumber, output.CoilNumber, output.RequiredDocuments, output.OwnerKind, output.OwnerId,
            output.CustodianKind, output.CustodianId, output.LocationId, output.InitialBlock, output.MovementId, output.Kg,
            output.OccurredAtUtc, output.RemnantClassification, output.OutputLine, output.PieceCount, output.AccountClass);

        async Task<(int Facts, int Labels, int Lineages, long Version)> EffectAsync() => (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM manufacturing.Facts WHERE OrderId = @o AND Kind = 3", ("@o", orderId)),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Labels WHERE Id IN (@a, @b, @c)", ("@a", declared[0].LabelId),
                ("@b", declared[1].LabelId), ("@c", declared[2].LabelId)),
            await run.ScalarAsync<int>("SELECT COUNT(DISTINCT OutputId) FROM manufacturing.OutputLineageEdges WHERE OrderId = @o", ("@o", orderId)),
            await run.ScalarAsync<long>("SELECT Version FROM manufacturing.Orders WHERE Id = @o", ("@o", orderId)));
    }
}
