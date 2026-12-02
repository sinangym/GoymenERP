using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    private const string BaseUnitPhysicalMigration = "20261128183429_AddInventoryBaseUnitPhysicalQuantities";

    [SqlServerFact]
    public async Task Base_unit_label_even_without_stock_blocks_Down_without_losing_any_history()
    {
        await using var run = await Run.StartAsync();
        var label = NewLabel(CompanyA, "SYN-BASE-DOWN-LABEL");
        await using (var owner = run.Store(CompanyA)) await owner.Labels.SaveLabelAsync(label, Metadata(run));
        // Isolated synthetic rollback fixture only. No runtime Product approval is claimed by this schema guard probe.
        await run.ExecuteAsync("UPDATE inventory.Labels SET StockQuantityKind = 2, StockUnitId = @unit, StockUnitProfileId = @profile, StockUnitProfileVersion = 1, StockQuantityScale = 0 WHERE Id = @id",
            ("@unit", Guid.NewGuid()), ("@profile", Guid.NewGuid()), ("@id", label.Id));
        await using (var context = run.Context(CompanyA))
        {
            var reader = new SqlInventoryLabelDetailReader(context);
            var refused = await Assert.ThrowsAsync<InventoryLabelDetailException>(() => reader.ReadAsync(CompanyA, label.Id, default));
            Assert.Equal((503, InventoryLabelDetailCodesV1.Unavailable), (refused.StatusCode, refused.Code));
            var physical = await reader.ReadPhysicalAsync(CompanyA, label.Id, default);
            Assert.NotNull(physical);
            Assert.NotNull(physical.Label.BaseUnitBinding);
            Assert.Empty(physical.Balances);
        }
        await AssertBaseUnitRollbackRefusedAsync(run);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT StockQuantityKind FROM inventory.Labels WHERE Id = @id", ("@id", label.Id)));
        Assert.Equal(1L, await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id = @id", ("@id", label.Id)));
    }

    [SqlServerFact]
    public async Task Base_unit_cost_pool_without_physical_rows_blocks_Down_and_preserves_its_unit_provenance()
    {
        await using var run = await Run.StartAsync(); var location = await run.LocationOfAsync(CompanyA);
        var unit = Guid.NewGuid(); var profile = Guid.NewGuid(); var currency = Guid.NewGuid();
        // Standalone synthetic unavailable cost history proves Down does not depend on a label/balance being present.
        await run.ExecuteAsync("""
            INSERT INTO inventory.ExactCostPools (CompanyId, LocationId, ProductId, CurrencyId, Status, UnreadableReason,
                Version, UpdatedAtUtc, QuantityKind, UnitId, UnitProfileId, UnitProfileVersion, QuantityScale)
            VALUES (@company,@location,@product,@currency,2,8,1,SYSUTCDATETIME(),2,@unit,@profile,1,0)
            """, ("@company", CompanyA), ("@location", location), ("@product", Product), ("@currency", currency),
            ("@unit", unit), ("@profile", profile));
        await AssertBaseUnitRollbackRefusedAsync(run);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.ExactCostPools WHERE CurrencyId = @currency AND UnitId = @unit AND UnitProfileId = @profile AND QuantityKind = 2 AND AverageCostPerKg IS NULL",
            ("@currency", currency), ("@unit", unit), ("@profile", profile)));
    }

    [SqlServerFact]
    public async Task Legacy_kg_rows_survive_the_new_migration_Down_and_Up_without_quantity_or_hash_changes()
    {
        await using var run = await Run.StartAsync(); var location = await run.LocationOfAsync(CompanyA);
        var label = NewLabel(CompanyA, "SYN-BASE-DOWN-LEGACY");
        var receipt = Movement(CompanyA, StockMovementKind.Receipt, In(Position(CompanyA, location, label, BlockState.Free), 12.345m));
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Labels.SaveLabelAsync(label, Metadata(run));
            await owner.Movements.RecordMovementAsync(receipt, Metadata(run));
        }
        var hash = await run.ScalarAsync<string>("SELECT PayloadHash FROM inventory.Movements WHERE Id = @id", ("@id", receipt.Id));
        await using (var context = run.Context(CompanyA))
        {
            var all = context.Database.GetMigrations().ToArray(); var current = Array.IndexOf(all, BaseUnitPhysicalMigration);
            Assert.True(current > 0);
            await context.GetService<IMigrator>().MigrateAsync(all[current - 1]);
        }
        Assert.Equal(12.345m, await run.ScalarAsync<decimal>("SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @id", ("@id", label.Id)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('inventory.Balances') AND name = 'BaseQuantity'"));
        await using (var context = run.Context(CompanyA)) await context.GetService<IMigrator>().MigrateAsync(BaseUnitPhysicalMigration);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT QuantityKind FROM inventory.Balances WHERE LabelId = @id", ("@id", label.Id)));
        Assert.Equal(12.345m, await run.ScalarAsync<decimal>("SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @id AND BaseQuantity IS NULL", ("@id", label.Id)));
        Assert.Equal(hash, await run.ScalarAsync<string>("SELECT PayloadHash FROM inventory.Movements WHERE Id = @id", ("@id", receipt.Id)));
    }

    private static async Task AssertBaseUnitRollbackRefusedAsync(Run run)
    {
        await using var context = run.Context(CompanyA);
        var all = context.Database.GetMigrations().ToArray(); var current = Array.IndexOf(all, BaseUnitPhysicalMigration);
        Assert.True(current > 0);
        var refused = await Assert.ThrowsAsync<SqlException>(() => context.GetService<IMigrator>().MigrateAsync(all[current - 1]));
        Assert.Equal(52365, refused.Number);
        Assert.Contains(BaseUnitPhysicalMigration, await context.Database.GetAppliedMigrationsAsync());
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('inventory.Balances') AND name = 'BaseQuantity'"));
    }
}
