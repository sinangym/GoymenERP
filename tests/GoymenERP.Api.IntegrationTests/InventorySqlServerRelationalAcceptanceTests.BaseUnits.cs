using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Legacy_receipt_remains_kilograms_and_SQL_refuses_a_second_physical_carrier()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var label = NewLabel(CompanyA, "SYN-BASE-LEGACY");
        var position = Position(CompanyA, location, label, BlockState.Free);
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Labels.SaveLabelAsync(label, Metadata(run));
            await owner.Movements.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Receipt, In(position, 3.125m)), Metadata(run));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT StockQuantityKind FROM inventory.Labels WHERE Id = @id", ("@id", label.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT QuantityKind FROM inventory.Balances WHERE LabelId = @id", ("@id", label.Id)));
        Assert.Equal(3.125m, await run.ScalarAsync<decimal>("SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @id", ("@id", label.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Balances WHERE LabelId = @id AND BaseQuantity IS NULL", ("@id", label.Id)));
        var refusal = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE inventory.Balances SET BaseQuantity = 3.125 WHERE LabelId = @id", ("@id", label.Id)));
        Assert.Equal(547, refusal.Number);
        Assert.Contains("CK_Balances_Quantity", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(3.125m, await run.ScalarAsync<decimal>("SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @id", ("@id", label.Id)));
    }

    [SqlServerFact]
    public async Task SQL_refuses_changing_a_stocked_legacy_label_to_base_kind_without_rewriting_its_history()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var label = NewLabel(CompanyA, "SYN-BASE-IMMUTABLE");
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Labels.SaveLabelAsync(label, Metadata(run));
            await owner.Movements.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Receipt,
                In(Position(CompanyA, location, label, BlockState.Free), 2m)), Metadata(run));
        }
        var refusal = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE inventory.Labels SET StockQuantityKind = 2, StockUnitId = @u, StockUnitProfileId = @p, StockUnitProfileVersion = 1, StockQuantityScale = 0 WHERE Id = @id",
            ("@u", Guid.NewGuid()), ("@p", Guid.NewGuid()), ("@id", label.Id)));
        Assert.Equal(547, refusal.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT StockQuantityKind FROM inventory.Labels WHERE Id = @id", ("@id", label.Id)));
        Assert.Equal(2m, await run.ScalarAsync<decimal>("SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @id", ("@id", label.Id)));
    }
}
