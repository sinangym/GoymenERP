using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;

namespace GoymenERP.Inventory.UnitTests;

public sealed class InventoryMovementCostModelTests
{
    [Fact]
    public void First_entry_FX_migration_retains_nullable_immutable_owner_snapshots_and_exact_rates_without_backfill()
    {
        var migration = new AddInventoryFirstEntryExchangeRateProof();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Contains("THROW 51972", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        using var context = Context();
        var stamp = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(MovementCostStampRow))!;
        foreach (var name in new[] { nameof(MovementCostStampRow.FirstEntryRateJson), nameof(MovementCostStampRow.EntryExchangeRateRatioJson) })
        {
            Assert.True(stamp.FindProperty(name)!.IsNullable);
            Assert.Equal("nvarchar(max)", stamp.FindProperty(name)!.GetColumnType());
        }
        Assert.Contains(stamp.GetCheckConstraints(), check => check.Name == "CK_MovementCostStamps_ExactProof"
            && check.Sql.Contains("ISJSON([FirstEntryRateJson], OBJECT)", StringComparison.Ordinal));
        Assert.Contains(stamp.GetCheckConstraints(), check => check.Name == "CK_MovementCostStamps_Currency"
            && check.Sql.Contains("OR [EntryExchangeRateRatioJson] IS NOT NULL", StringComparison.Ordinal));
    }

    [Fact]
    public void Outbox_cursor_and_exact_cost_forward_migration_guard_both_provenances_before_any_drop()
    {
        var migration = new AddInventoryOutboxCursorAndExactCostRatios();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Contains("THROW 51958", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Contains("THROW 51964", Assert.IsType<SqlOperation>(migration.DownOperations[1]).Sql, StringComparison.Ordinal);
        Assert.IsType<DropIndexOperation>(migration.DownOperations[2]);
        using var context = Context();
        var stamp = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(MovementCostStampRow))!;
        Assert.Equal("nvarchar(max)", stamp.FindProperty(nameof(MovementCostStampRow.UnitCostRatioJson))!.GetColumnType());
        Assert.True(stamp.FindProperty(nameof(MovementCostStampRow.UnitCostRatioJson))!.IsNullable);
        Assert.Contains(stamp.GetCheckConstraints(), check => check.Name == "CK_MovementCostStamps_ExactProof");
        Assert.True(context.Model.FindEntityType(typeof(InventoryOutboxRow))!.FindProperty(nameof(InventoryOutboxRow.Position))!.IsConcurrencyToken);
    }

    [Fact]
    public void Movement_cost_migration_refuses_data_loss_before_every_down_drop_and_never_backfills_old_prices()
    {
        var migration = new AddInventoryMovementCostProvenance();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 51959", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[MovementCostStamps]", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[ManufacturingCostGenerationHistory]", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }
    [Fact]
    public void Cost_stamps_are_append_only_same_company_movement_lines_with_independent_currency_keys()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var stamp = model.FindEntityType(typeof(MovementCostStampRow))!;
        Assert.Equal(["CompanyId", "MovementId", "LineNumber", "CurrencyId"], stamp.FindPrimaryKey()!.Properties.Select(p => p.Name));
        var line = Assert.Single(stamp.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(MovementLineStorageRow));
        Assert.Equal(typeof(MovementLineStorageRow), model.FindEntityType(typeof(MovementLineRow))!.GetRootType().ClrType);
        Assert.Equal(["CompanyId", "MovementId", "LineNumber"], line.Properties.Select(p => p.Name));
        Assert.Equal(["CompanyId", "MovementId", "LineNumber"], line.PrincipalKey.Properties.Select(p => p.Name));
        Assert.Equal(DeleteBehavior.Restrict, line.DeleteBehavior);
        Assert.Equal("varchar(64)", stamp.FindProperty(nameof(MovementCostStampRow.Amount))!.GetColumnType());
        Assert.Contains(stamp.GetCheckConstraints(), c => c.Name == "CK_MovementCostStamps_Currency" && c.Sql.Contains("[EntryExchangeRate] > 0", StringComparison.Ordinal));
        foreach (var type in new[] { typeof(MovementCostStampRow), typeof(CurrencyAverageCostLedgerRow), typeof(PendingMovementCostRow),
                     typeof(MovementCostRecognitionRow), typeof(ManufacturingCostGenerationRow), typeof(ManufacturingCostGenerationHistoryRow) })
            Assert.Single(context.Model.FindEntityType(type)!.GetDeclaredQueryFilters());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("0.1234567890123456789012345678")]
    [InlineData("123456789.1234567890123456789")]
    public void Decimal_stamp_text_preserves_all_decimal_digits_without_a_database_rounding_scale(string text)
    {
        var value = InventoryDbContext.CostDecimalValue(text);
        Assert.Equal(text, InventoryDbContext.CostDecimalText(value));
    }

    [Theory]
    [InlineData("01")]
    [InlineData("1.0")]
    [InlineData("+1")]
    [InlineData("1e-3")]
    [InlineData("1,23")]
    [InlineData("1 ")]
    public void Noncanonical_cost_text_is_refused(string text) =>
        Assert.Throws<InvalidOperationException>(() => InventoryDbContext.CostDecimalValue(text));

    [Fact]
    public async Task Editing_an_original_stamp_or_recognition_is_rejected_before_sql()
    {
        await using var context = Context();
        var row = new MovementCostStampRow { CompanyId = Company, MovementId = Guid.NewGuid(), LineNumber = 1,
            CurrencyId = Guid.NewGuid(), StampVersion = 1, Status = 2, Reason = "source_missing" };
        context.Attach(row); row.Amount = 12m;
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public void Return_source_is_absent_from_legacy_json_and_explicit_source_is_immutable_payload()
    {
        var request = new InventoryManufacturingInputReturnRequestV1(Company, Guid.NewGuid(), Guid.NewGuid(), "2",
            Guid.NewGuid(), "2", Guid.NewGuid(), "1", DateTimeOffset.UtcNow);
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.DoesNotContain("sourceIssueMovementId", JsonSerializer.Serialize(request, json), StringComparison.Ordinal);
        var explicitSource = request with { SourceIssueMovementId = Guid.NewGuid() };
        Assert.Contains(explicitSource.SourceIssueMovementId!.Value.ToString("D"), JsonSerializer.Serialize(explicitSource, json), StringComparison.Ordinal);
    }

    [Fact]
    public void Recorded_label_amount_is_independent_of_the_rounded_unit_in_generation_contract()
    {
        var output = new InventoryManufacturingCostGenerationOutputV1(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3m,
            0.3367m, null, 1.01m);
        Assert.NotEqual(output.TlAmount, output.TlUnitCostPerKg * output.NetQuantityKg);
        Assert.Equal(1.01m, JsonSerializer.Deserialize<InventoryManufacturingCostGenerationOutputV1>(JsonSerializer.Serialize(output))!.TlAmount);
    }

    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static InventoryDbContext Context()
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(new DbContextOptionsBuilder<InventoryDbContext>().UseSqlServer("Server=unused.invalid;Database=unused;").Options, company);
    }
}
