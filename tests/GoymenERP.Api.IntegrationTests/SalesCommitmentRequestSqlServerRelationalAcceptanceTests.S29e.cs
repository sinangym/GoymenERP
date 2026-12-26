using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S29 rule (e) against a REAL SQL Server: a shipment request stores the line's shipped total at its
/// first recording (ShippedBefore), every later revision carries it, the restored ledger measures the floor with it (8 t shipped,
/// then a 10 t request → 10 t open, floor 18 t), and CK_ShipmentRequestRevisions_Facts refuses a negative value (547). SENTETIK.
/// </summary>
public sealed partial class SalesCommitmentRequestSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task S29e_a_request_stores_the_shipped_total_before_it_and_the_restored_floor_counts_it_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var draft = await run.ApprovedDraftAsync("s29e", Guid.NewGuid(), Guid.NewGuid(), "30");
        var line = Assert.Single(draft.Lines);
        var open = SalesShipmentRequestLine.Of(draft, line.Id)!;
        var requestId = Guid.NewGuid();
        await using (var scope = run.Scope())
        {
            await scope.Store.ChangeShipmentRequestsAsync(run.Envelope("s29e-request", Seller, RequestPermission), Hash("s29e-request"),
                SalesShipmentRequestCommands.RequestV1, draft.Id, line.Id, KgUnit,
                (ledger, now) => ledger.Request(0, requestId, open, 10m, Day, null, 8m, Seller, now), Audit,
                new SalesOrderVersionFence(draft.Id, draft.Version), default, new SalesDeterminationFence(line.Id, null));
        }

        await using (var scope = run.Scope())
        {
            var restored = (await scope.Store.FindShipmentRequestsAsync(line.Id))!;
            Assert.Equal((8m, 10m, 18m), (Assert.Single(restored.Revisions).ShippedBefore, restored.OpenQuantity(8m), restored.Floor(8m)));
        }

        Assert.Equal(8m, await run.ScalarAsync<decimal>(
            "SELECT [ShippedBefore] FROM [sales].[ShipmentRequestRevisions] WHERE [RequestId] = @r", ("@r", requestId)));
        var negative = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE [sales].[ShipmentRequestRevisions] SET [ShippedBefore] = -1 WHERE [RequestId] = @r; SELECT 1", ("@r", requestId)));
        Assert.Equal(547, negative.Number);
    }
}
