using System.Data.Common;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>An order received in two deliveries, on real SQL with both owners. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Goods_receipt_of_6000_and_4000_leaves_nothing_open_of_10000_and_a_repeated_receipt_moves_no_stock_again()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var seed = await SeedGoodsReceiptPurchaseOrderAsync(run, 10_000m);
        await ReceiveAsync(seed, Guid.NewGuid(), "6000", "two-receipts-first");
        Assert.Equal((4_000m, 6_000m, 1), await StateAsync());

        var next = seed with { Version = await run.ScalarAsync<long>("SELECT Version FROM purchasing.PurchaseOrders WHERE Id = @id", ("@id", seed.OrderId)) };
        var second = Guid.NewGuid();
        var receipt = await ReceiveAsync(next, second, "4000", "two-receipts-second");
        Assert.Equal((0m, 10_000m, 2), await StateAsync());

        // The same request again answers the first result and moves nothing.
        Assert.True(await ReplaysAsync(next, second, receipt, "two-receipts-second"));
        Assert.Equal((0m, 10_000m, 2), await StateAsync());

        async Task<(decimal Open, decimal Moved, int Movements)> StateAsync() => (
            await run.ScalarAsync<decimal>("SELECT Ordered - Accepted - Cancelled - Closed FROM purchasing.PurchaseOrderLines WHERE LineId = @id", ("@id", seed.LineId)),
            await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.MovementLines WHERE CompanyId = @id", ("@id", CompanyA)),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE CompanyId = @id", ("@id", CompanyA)));

        Task<InventoryGoodsReceiptRequestV1> ReceiveAsync(GoodsReceiptAcceptanceSeed order, Guid acceptance, string quantity, string key) =>
            StageGoodsReceiptAndCommitAsync(run, order, Receipt(order, acceptance, quantity, location), quantity, key, key);

        async Task<bool> ReplaysAsync(GoodsReceiptAcceptanceSeed order, Guid acceptance, InventoryGoodsReceiptRequestV1 request, string key)
        {
            await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var transaction = (DbTransaction)await connection.BeginTransactionAsync();
            await using var purchasing = await PurchaseAcceptanceParticipant.EnlistAsync(connection, transaction, CompanyA);
            await using var inventory = await InventoryGoodsReceiptParticipant.EnlistAsync(connection, transaction, CompanyA, GoodsReceiptSettings(run));
            var accepted = await purchasing.StageAsync(GoodsReceiptPurchaseRequest(order, acceptance, "4000"), GoodsReceiptPurchaseEnvelope(run, key, key + "-again"));
            var moved = await inventory.StageAsync(request, ReceiptMetadata(run, key, key + "-again"));
            await transaction.CommitAsync();
            return accepted.IsReplay && moved.IsReplay;
        }
    }
}
