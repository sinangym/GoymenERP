using GoymenERP.Modules.Logistics.Infrastructure.Persistence;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Logistics.UnitTests;

public sealed partial class LogisticsPersistenceModelTests
{
    [Fact]
    public void S29_the_request_link_is_a_nullable_request_id_and_a_flag_under_one_check_and_the_migration_down_refuses_with_52638_first()
    {
        using var context = Context();
        var lines = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(LoadingInstructionLineRow))!;
        Assert.True(lines.FindProperty(nameof(LoadingInstructionLineRow.SalesShipmentRequestId))!.IsNullable);
        Assert.False(lines.FindProperty(nameof(LoadingInstructionLineRow.IsIndependentShipment))!.IsNullable);
        Assert.Contains(lines.GetCheckConstraints(), check => check.Name == "CK_LoadingInstructionLines_RequestLink"
            && check.Sql == LogisticsDbContext.RequestLinkCheck);
        Assert.Contains(context.Database.GetMigrations(), migration => migration.EndsWith("_AddLoadingInstructionLineRequestLink", StringComparison.Ordinal));
        Assert.False(context.Database.HasPendingModelChanges());

        var migration = new AddLoadingInstructionLineRequestLink();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var up = migration.UpOperations.OfType<AddColumnOperation>().ToDictionary(column => column.Name);
        Assert.Equal(false, up[nameof(LoadingInstructionLineRow.IsIndependentShipment)].DefaultValue);
        Assert.True(up[nameof(LoadingInstructionLineRow.SalesShipmentRequestId)].IsNullable);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52638,", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[SalesShipmentRequestId] IS NOT NULL OR [IsIndependentShipment] = 1", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }
}
