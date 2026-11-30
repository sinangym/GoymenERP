using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Native_base_allocations_use_real_base_balance_and_same_ledger_version_audit_and_replay()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(
            new GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations.AddInventoryBaseUnitAllocations().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var receipt = await NativeBaseReceiptAsync(run, "ALLOCATION");
        // A native full transfer leaves its source position at zero in the same ledger.
        // Suggestions and the allocation writer must agree on the remaining live destination.
        var transfer = await DispatchBaseFixtureAsync(run, receipt.Request, receipt.Result, "3");
        var incoming = await BaseIncomingDocumentAsync(run, transfer.TransferId, transfer.Lines[0].LineId, "3", BaseReceiptTime.AddHours(2));
        await using (var transferred = run.Store(CompanyA))
            await transferred.Store.AcceptBaseAsync(transfer.TransferId, transfer.Lines[0].LineId, incoming, Metadata(run), Authorized);
        Assert.Equal(0m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id AND LocationId=@location",
            ("@id", receipt.Request.LabelId), ("@location", receipt.Request.LocationId)));
        Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id AND LocationId=@location",
            ("@id", receipt.Request.LabelId), ("@location", transfer.DestinationLocationId)));
        var currentVersion = await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId));
        var order = Guid.NewGuid(); var line = Guid.NewGuid(); var metadata = Metadata(run) with { PermissionCode = InventoryPermissionManifestV1.PhysicalAllocationWrite };
        var request = new CreatePhysicalSalesAllocationV2(Guid.NewGuid(), order, line, receipt.Request.Source.ProductId, receipt.Request.Source.ExpectedProductVersion,
            receipt.Request.LabelId, currentVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), "2", "SENTETIK gerçek etiket tahsisi", null);
        await using (var scope = run.Store(CompanyA))
        {
            var writer = BaseAllocationWriter(scope.Store, scope.DbContext, request, receipt.Request.Source.UnitId, "3");
            // No similarity/AI/Settings accessor is available: candidates must use only actual owner-frozen Inventory rows.
            var candidates = new InventoryAllocationSuggestionReader(scope.DbContext, Company(CompanyA), null!, null!, null!);
            var query = new InventoryBaseAllocationSuggestionQueryV2(order, line, request.ProductId, request.ProductVersion, receipt.Request.Source.UnitId);
            Assert.Equal("3", Assert.Single((await candidates.ReadBaseAsync(query)).Items).UnreservedQuantity);
            var saved = await writer.CreateBaseAsync(request, metadata, _ => Task.CompletedTask);
            Assert.Equal("1", Assert.Single((await candidates.ReadBaseAsync(query)).Items).UnreservedQuantity);
            Assert.False(saved.IsReplay); Assert.Equal("2", saved.Allocation.RemainingQuantity);
            Assert.Equal(receipt.Request.Source.UnitId, saved.Allocation.UnitId);
            Assert.True((await writer.CreateBaseAsync(request, metadata, _ => Task.CompletedTask)).IsReplay);
            var legacy = new SqlInventoryPhysicalAllocationReader(scope.DbContext);
            var native = await legacy.ReadBaseLabelAsync(CompanyA, request.LabelId, 50, CancellationToken.None);
            Assert.Equal("2", Assert.Single(native!.Items).Allocation.RemainingQuantity);
            Assert.Equal(receipt.Request.Source.UnitId, native.Items[0].Allocation.UnitId);
            var nativeLine = await legacy.SearchBaseAsync(CompanyA, order, line, 100, CancellationToken.None);
            Assert.Equal(request.AllocationId, Assert.Single(nativeLine.Items).Allocation.AllocationId);
            Assert.Equal(503, (await Assert.ThrowsAsync<InventoryPhysicalAllocationReadException>(() => legacy.ReadLabelAsync(CompanyA, request.LabelId, 50, CancellationToken.None))).StatusCode);
            await Assert.ThrowsAsync<InvalidOperationException>(() => new InventorySalesOrderAllocationReadPort(scope.DbContext, Company(CompanyA)).ReadOrderAllocationsAsync(order));
            await Assert.ThrowsAsync<InvalidOperationException>(() => new InventorySalesOrderAllocationReadPortV2(scope.DbContext, Company(CompanyA)).ReadOrderAllocationsAsync(order));
        }
        Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT COALESCE(SUM(BaseQuantity),0) FROM inventory.Balances WHERE LabelId=@id", ("@id", request.LabelId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Allocations WHERE Id=@id AND QuantityKind=2 AND AllocatedKg IS NULL AND RemainingKg IS NULL", ("@id", request.AllocationId)));
        Assert.Equal(52378, (await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => run.ExecuteAsync(guard))).Number);
        var missingSource = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => run.ExecuteAsync(
            "UPDATE inventory.Allocations SET DemandKind=NULL,DemandId=NULL,DemandLineId=NULL,DemandProductId=NULL,DemandProductVersion=NULL,Reason=NULL,ReservedUntilUtc=NULL WHERE Id=@id",
            ("@id", request.AllocationId)));
        Assert.Equal(547, missingSource.Number); Assert.Contains("CK_Allocations_Quantity", missingSource.Message, StringComparison.Ordinal);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Allocations WHERE Id=@id AND QuantityKind=2 AND DemandKind='sales.order-line'", ("@id", request.AllocationId)));
        await using (var scope = run.Store(CompanyA))
        {
            var writer = BaseAllocationWriter(scope.Store, scope.DbContext, request, receipt.Request.Source.UnitId, "3");
            var labelVersion = await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", request.LabelId));
            var changed = await writer.ChangeBaseAsync(request.AllocationId, new("1", order, line, request.ProductId, request.ProductVersion, request.LabelId,
                labelVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), "3", "SENTETIK artış", null), Metadata(run), _ => Task.CompletedTask);
            Assert.Equal("3", changed.Change.Allocation.RemainingQuantity); Assert.Equal("2", changed.Change.Allocation.Version);
            var release = Metadata(run);
            var released = await writer.ReleaseBaseAsync(request.AllocationId, new("2", "SENTETIK açık serbest bırakma"), release, _ => Task.CompletedTask);
            Assert.Equal("Released", released.Allocation.Status); Assert.Equal("0", released.Allocation.RemainingQuantity);
            Assert.True((await writer.ReleaseBaseAsync(request.AllocationId, new("2", "SENTETIK açık serbest bırakma"), release, _ => Task.CompletedTask)).IsReplay);
            var native = await new SqlInventoryPhysicalAllocationReader(scope.DbContext).ReadBaseLabelAsync(CompanyA, request.LabelId, 50, CancellationToken.None);
            var history = Assert.Single(Assert.Single(native!.Items).Changes);
            Assert.Equal(("2", "3", "1"), (history.SourceRemainingQuantity, history.TargetRemainingQuantity, history.SourceVersion));
            Assert.Equal("Released", native.Items[0].Allocation.Status);
            Assert.Equal(52378, (await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => run.ExecuteAsync(guard))).Number);
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.AllocationChanges WHERE SourceAllocationId=@id AND QuantityKind=2", ("@id", request.AllocationId)));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.AllocationChanges WHERE SourceAllocationId=@id AND QuantityKind=2 AND SourceRemainingKg IS NULL AND TargetRemainingKg IS NULL", ("@id", request.AllocationId)));
        Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT COALESCE(SUM(BaseQuantity),0) FROM inventory.Balances WHERE LabelId=@id", ("@id", request.LabelId)));
        Assert.Equal(0m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id AND LocationId=@location",
            ("@id", request.LabelId), ("@location", receipt.Request.LocationId)));
        await using (var read = run.Store(CompanyA))
        {
            var candidates = new InventoryAllocationSuggestionReader(read.DbContext, Company(CompanyA), null!, null!, null!);
            var query = new InventoryBaseAllocationSuggestionQueryV2(order, line, request.ProductId, request.ProductVersion, receipt.Request.Source.UnitId);
            Assert.Equal("3", Assert.Single((await candidates.ReadBaseAsync(query)).Items).UnreservedQuantity);
            // Synthetic corrupt/multiple-live states are never made usable by filtering zeros.
            await run.ExecuteAsync("UPDATE inventory.Balances SET BaseQuantity=1 WHERE LabelId=@id AND LocationId=@location",
                ("@id", request.LabelId), ("@location", receipt.Request.LocationId));
            Assert.Empty((await candidates.ReadBaseAsync(query)).Items);
            await run.ExecuteAsync("UPDATE inventory.Balances SET BaseQuantity=0 WHERE LabelId=@id AND LocationId=@location",
                ("@id", request.LabelId), ("@location", receipt.Request.LocationId));
            await run.ExecuteAsync("UPDATE inventory.Balances SET UnitId=@unit WHERE LabelId=@id AND LocationId=@location",
                ("@unit", Guid.NewGuid()), ("@id", request.LabelId), ("@location", transfer.DestinationLocationId));
            await Assert.ThrowsAsync<InvalidOperationException>(() => candidates.ReadBaseAsync(query));
            await run.ExecuteAsync("UPDATE inventory.Balances SET UnitId=@unit WHERE LabelId=@id AND LocationId=@location",
                ("@unit", receipt.Request.Source.UnitId), ("@id", request.LabelId), ("@location", transfer.DestinationLocationId));
            Assert.Equal("3", Assert.Single((await candidates.ReadBaseAsync(query)).Items).UnreservedQuantity);
        }
    }

    [SqlServerFact]
    public async Task Native_base_allocation_refuses_unknown_units_and_late_authority_without_effect()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "ALLOCATION-REFUSAL");
        var request = new CreatePhysicalSalesAllocationV2(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), receipt.Request.Source.ProductId,
            receipt.Request.Source.ExpectedProductVersion, receipt.Request.LabelId, receipt.Result.LabelVersion, "1", "SENTETIK", null);
        await using (var scope = run.Store(CompanyA))
        {
            var writer = BaseAllocationWriter(scope.Store, scope.DbContext, request, Guid.NewGuid(), "3");
            var error = await Assert.ThrowsAsync<InventoryAllocationException>(() => writer.CreateBaseAsync(request, Metadata(run), _ => Task.CompletedTask));
            Assert.Equal(InventoryAllocationCodesV1.UnitConversionUnavailable, error.Code);
        }
        await using (var scope = run.Store(CompanyA))
        {
            var writer = BaseAllocationWriter(scope.Store, scope.DbContext, request, receipt.Request.Source.UnitId, "3");
            var passes = 0;
            await Assert.ThrowsAsync<InventoryAllocationException>(() => writer.CreateBaseAsync(request, Metadata(run), _ =>
            {
                if (++passes >= 3) throw new InventoryAllocationException(403, InventoryAllocationCodesV1.InvalidReference);
                return Task.CompletedTask;
            }));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Allocations WHERE Id=@id", ("@id", request.AllocationId)));
        Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id", ("@id", request.LabelId)));
    }

    // Explicit synthetic approved Sales demand only; locks, receipt/physical balance, allocation, audit and SQL are native.
    private static InventoryPhysicalAllocationDemandCapWriter BaseAllocationWriter(InventoryStore store, InventoryDbContext db,
        CreatePhysicalSalesAllocationV2 request, Guid unit, string open) => new(store, db,
            new BaseAllocationDemand(request, unit, open), new RefuseBaseAllocationConversion(), new SalesOrderLineSerializationLockHostBinder(Company(CompanyA)));
    private sealed class BaseAllocationDemand(CreatePhysicalSalesAllocationV2 request, Guid unit, string open) : IInventoryFutureDemandSourceV1
    {
        public Task<InventoryFutureDemandSourceAnswerV1> GetDemandLineAsync(Guid order, Guid line, CancellationToken token = default) =>
            Task.FromResult(new InventoryFutureDemandSourceAnswerV1(InventoryFutureDemandSourceOutcomeV1.Open,
                new(order, line, request.ProductId, request.ProductVersion, unit, open)));
    }
    private sealed class RefuseBaseAllocationConversion : IInventoryFutureUnitConverterV1
    {
        public Task<InventoryFutureUnitConversionV1> ConvertAsync(Guid product, string version, decimal quantity, Guid from, Guid to, CancellationToken token = default) =>
            throw new InvalidOperationException("A native base allocation must never call a converter.");
        public Task<InventoryFutureUnitConversionV1> ConvertToKilogramsAsync(Guid product, string version, decimal quantity, Guid from, CancellationToken token = default) =>
            throw new InvalidOperationException("A native base allocation must never fabricate kilograms.");
    }
}
