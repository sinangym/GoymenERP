using System.Data;
using System.Data.Common;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Unordered_native_receipt_commits_once_and_replays_without_any_purchase_order_identity()
    {
        await using var run = await Run.StartAsync();
        var request = await UnorderedPhysicalRequestAsync(run);
        var key = "unordered-native-key"; var correlation = "unordered-native-correlation";
        InventoryUnorderedGoodsReceiptResultV2 recorded;
        await using (var connection = new SqlConnection(run.Factory.DatabaseConnectionString))
        {
            await connection.OpenAsync();
            await using var transaction = (DbTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable);
            await using var inventory = await InventoryGoodsReceiptParticipant.EnlistAsync(connection, transaction, CompanyA, GoodsReceiptSettings(run));
            Assert.Null(await inventory.ReadUnorderedReplayAsync(request.ReceiptId, ReceiptMetadata(run, key, correlation)));
            recorded = await inventory.StageAsync(request, ReceiptMetadata(run, key, correlation));
            await transaction.CommitAsync();
        }
        Assert.False(recorded.IsReplay);
        Assert.Equal(request.Source, recorded.Source);
        Assert.Equal(12.345m, await run.ScalarAsync<decimal>("SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @id", ("@id", request.LabelId)));
        Assert.Equal(request.ReceiptId, await run.ScalarAsync<Guid>("SELECT SourceId FROM inventory.Movements WHERE Id = @id", ("@id", request.MovementId)));
        Assert.Equal(InventoryUnorderedGoodsReceiptContractV2.SourceKind,
            await run.ScalarAsync<string>("SELECT SourceKind FROM inventory.Movements WHERE Id = @id", ("@id", request.MovementId)));
        var snapshot = await run.ScalarAsync<string>("SELECT ResultJson FROM inventory.Commands WHERE TargetId = @id", ("@id", request.ReceiptId));
        Assert.DoesNotContain("purchaseOrder", snapshot, StringComparison.OrdinalIgnoreCase);
        await using (var connection = new SqlConnection(run.Factory.DatabaseConnectionString))
        {
            await connection.OpenAsync();
            await using var transaction = (DbTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable);
            await using var inventory = await InventoryGoodsReceiptParticipant.EnlistAsync(connection, transaction, CompanyA, GoodsReceiptSettings(run));
            var source = await inventory.ReadUnorderedReplayAsync(request.ReceiptId, ReceiptMetadata(run, key, "unordered-retry"));
            Assert.NotNull(source);
            Assert.Equal(request.Source, source.OriginalRequest.Source);
            var replay = await inventory.StageAsync(request, ReceiptMetadata(run, key, "unordered-retry"));
            Assert.True(replay.IsReplay);
            Assert.Equal(correlation, replay.OriginalCorrelationId);
            await transaction.CommitAsync();
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", request.MovementId)));
        Assert.Equal(12.345m, await run.ScalarAsync<decimal>("SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @id", ("@id", request.LabelId)));
    }

    [SqlServerFact]
    public async Task Unordered_native_receipt_rollback_leaves_no_physical_or_command_effects()
    {
        await using var run = await Run.StartAsync();
        var request = await UnorderedPhysicalRequestAsync(run);
        await using (var connection = new SqlConnection(run.Factory.DatabaseConnectionString))
        {
            await connection.OpenAsync();
            await using var transaction = (DbTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable);
            await using var inventory = await InventoryGoodsReceiptParticipant.EnlistAsync(connection, transaction, CompanyA, GoodsReceiptSettings(run));
            await inventory.StageAsync(request, ReceiptMetadata(run, "unordered-rollback-key", "unordered-rollback"));
            await transaction.RollbackAsync();
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Labels WHERE Id = @id", ("@id", request.LabelId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Balances WHERE LabelId = @id", ("@id", request.LabelId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", request.MovementId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Commands WHERE TargetId = @id", ("@id", request.ReceiptId)));
    }

    [SqlServerFact]
    public async Task Unordered_native_receipt_enters_the_class_its_receiver_confirmed_and_replays_only_with_it()
    {
        await using var run = await Run.StartAsync();
        var request = await UnorderedPhysicalRequestAsync(run) with { CostClass = InventoryAccountClassV1.Production };
        var metadata = ReceiptMetadata(run, "unordered-class-key", "unordered-class");
        Assert.False((await InReceiptAsync(inventory => inventory.StageAsync(request, metadata))).IsReplay);
        Assert.Equal(InventoryCostClasses.Production, await run.ScalarAsync<int>("SELECT CostClass FROM inventory.Labels WHERE Id = @id", ("@id", request.LabelId)));
        Assert.Equal(InventoryCostClasses.Production, await run.ScalarAsync<int>("SELECT CostClass FROM inventory.MovementCostStamps WHERE MovementId = @id",
            ("@id", request.MovementId)));

        var saved = await InReceiptAsync(inventory => inventory.ReadUnorderedReplayAsync(request.ReceiptId, metadata));
        Assert.Equal(InventoryAccountClassV1.Production, saved!.OriginalRequest.CostClass);
        Assert.True((await InReceiptAsync(inventory => inventory.StageAsync(request, metadata))).IsReplay);
        foreach (var other in new[] { InventoryAccountClassV1.Trade, null })
        {
            var refused = await Assert.ThrowsAsync<InventoryGoodsReceiptException>(() =>
                InReceiptAsync(inventory => inventory.StageAsync(request with { CostClass = other }, metadata)));
            Assert.Equal((409, InventoryGoodsReceiptCodesV1.IdempotencyConflict), (refused.Status, refused.Code));
        }

        async Task<T> InReceiptAsync<T>(Func<InventoryGoodsReceiptParticipant, Task<T>> act)
        {
            await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var transaction = (DbTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable);
            await using var inventory = await InventoryGoodsReceiptParticipant.EnlistAsync(connection, transaction, CompanyA, GoodsReceiptSettings(run));
            var result = await act(inventory);
            await transaction.CommitAsync();
            return result;
        }
    }

    private static async Task<InventoryUnorderedGoodsReceiptRequestV2> UnorderedPhysicalRequestAsync(Run run)
    {
        var day = new DateOnly(2026, 9, 23);
        var profile = await GoodsReceiptSettings(run).GetUnitProfileAsync(SettingsUnitIdentitiesV1.Kilogram, day);
        return new InventoryUnorderedGoodsReceiptRequestV2(Guid.NewGuid(),
            new InventoryUnorderedAcceptanceReceiptSourceV2(CompanyA, Guid.NewGuid(), Guid.NewGuid(), "1", Product, "product-v1",
                profile.UnitId, profile.Profile.ProfileId, profile.Profile.Version, "12.345", GoodsReceiptTime, day),
            Guid.NewGuid(), Guid.NewGuid(), "SYN-UNORDERED-NATIVE", null, null, [], StockPartyKind.Company, CompanyA,
            StockPartyKind.Company, CompanyA, await run.LocationOfAsync(CompanyA), BlockState.Free, Guid.NewGuid(), "12.345");
    }
}
