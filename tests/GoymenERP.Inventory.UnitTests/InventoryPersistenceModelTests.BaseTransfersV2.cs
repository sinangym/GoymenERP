using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
namespace GoymenERP.Inventory.UnitTests;
public sealed partial class InventoryPersistenceModelTests
{
    [Fact]
    public void Base_transfer_forward_fix_keeps_legacy_kg_columns_and_refuses_destructive_Down_before_any_other_operation()
    {
        var migration = new GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations.InventoryBaseUnitTransfersV2();
        var first = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Equal(InventoryTransferPhysicalMigrationGuardV2.CommandText, first.Sql);
        Assert.Contains("THROW 52380", first.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Empty(migration.UpOperations.OfType<CreateTableOperation>());
        Assert.Empty(migration.UpOperations.OfType<DropTableOperation>());
        foreach (var column in new[] { ("TransferLines", "PlannedKg"), ("TransferDispatchLines", "ActualKg"),
            ("TransferDispatchLines", "DifferenceKg"), ("TransferBuckets", "QuantityKg") })
        {
            var operation = Assert.Single(migration.UpOperations.OfType<AlterColumnOperation>(), x => x.Table == column.Item1 && x.Name == column.Item2);
            Assert.True(operation.IsNullable); Assert.Equal(18, operation.Precision); Assert.Equal(3, operation.Scale);
        }
        var proof = Assert.Single(migration.UpOperations.OfType<AddColumnOperation>(), x => x.Table == "TransferAcceptances" && x.Name == "AcceptedBucketsJson");
        Assert.True(proof.IsNullable); Assert.Equal(4000, proof.MaxLength); Assert.Null(proof.DefaultValue);
        var key = Assert.Single(migration.UpOperations.OfType<AddPrimaryKeyOperation>(), x => x.Table == "TransferAcceptances");
        Assert.Equal(new[] { "CompanyId", "TransferId", "LineId", "Sequence" }, key.Columns);
        Assert.Contains("[Sequence]<>1", first.Sql, StringComparison.Ordinal);
        Assert.Contains("[AcceptedBucketsJson] IS NOT NULL", first.Sql, StringComparison.Ordinal);
        Assert.Contains("[inventory].[TransferReceiptDocumentVersions]", first.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Base_transfer_model_binds_kind_profile_and_occurrence_history_without_changing_legacy_kg_precision()
    {
        using var context = Context(); var model = context.GetService<IDesignTimeModel>().Model;
        foreach (var item in new[] { (typeof(InventoryTransferLineRow), "StoredPlannedKg", "PlannedKg", "PlannedBaseQuantity"),
            (typeof(InventoryTransferDispatchLineRow), "StoredActualKg", "ActualKg", "ActualBaseQuantity"),
            (typeof(InventoryTransferBucketRow), "StoredQuantityKg", "QuantityKg", "BaseQuantity") })
        {
            var entity = model.FindEntityType(item.Item1)!; var kg = entity.FindProperty(item.Item2)!;
            Assert.Equal(item.Item3, kg.GetColumnName()); Assert.True(kg.IsNullable);
            Assert.Equal(18, kg.GetPrecision()); Assert.Equal(3, kg.GetScale());
            var quantity = entity.FindProperty(item.Item4)!; Assert.True(quantity.IsNullable);
            Assert.Equal(38, quantity.GetPrecision()); Assert.Equal(18, quantity.GetScale());
            Assert.Equal(1, entity.FindProperty("QuantityKind")!.GetDefaultValue());
            Assert.Contains(entity.GetCheckConstraints(), check => check.Sql.Contains("[QuantityKind]=1", StringComparison.Ordinal)
                && check.Sql.Contains("[QuantityKind]=2", StringComparison.Ordinal) && check.Sql.Contains("[UnitProfileVersion]", StringComparison.Ordinal));
        }
        var line = model.FindEntityType(typeof(InventoryTransferLineRow))!;
        Assert.Contains(line.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(LabelRow)
            && fk.Properties.Select(x => x.Name).SequenceEqual(new[] { "CompanyId", "LabelId", "QuantityKind" })
            && fk.PrincipalKey.Properties.Select(x => x.Name).SequenceEqual(new[] { "CompanyId", "Id", "StockQuantityKind" })
            && fk.DeleteBehavior == DeleteBehavior.Restrict);
        var acceptance = model.FindEntityType(typeof(InventoryTransferAcceptanceRow))!;
        Assert.Equal(new[] { "CompanyId", "TransferId", "LineId", "Sequence" }, acceptance.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Equal(1, acceptance.FindProperty("Sequence")!.GetDefaultValue());
        Assert.True(acceptance.FindProperty("AcceptedBucketsJson")!.IsNullable);
        Assert.Equal(4000, acceptance.FindProperty("AcceptedBucketsJson")!.GetMaxLength());
        Assert.Contains(acceptance.GetCheckConstraints(), check => check.Name == "CK_TransferAcceptances_Buckets"
            && check.Sql.Contains("ISJSON([AcceptedBucketsJson])=1", StringComparison.Ordinal));
        foreach (var type in new[] { typeof(InventoryTransferReceiptRow), typeof(InventoryTransferReversalLineRow) })
        {
            var entity = model.FindEntityType(type)!;
            Assert.Equal(1, entity.FindProperty("AcceptanceSequence")!.GetDefaultValue());
            Assert.Contains(entity.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(InventoryTransferAcceptanceRow)
                && fk.Properties.Last().Name == "AcceptanceSequence" && fk.PrincipalKey.Properties.Last().Name == "Sequence"
                && fk.DeleteBehavior == DeleteBehavior.Restrict);
        }
    }
}
