using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence;
using GoymenERP.Modules.Logistics.Infrastructure.Shell;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Logistics.UnitTests;

/// <summary>
/// LOG-4a persistent model without a database: schema, tenant filters, the ADR-011 identities, the
/// share-chain check, the write guard (refuses before any connection) and the published shell declarations.
/// What SQL Server enforces is proven by the relational acceptance tests. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class LogisticsPersistenceModelTests
{
    private static readonly Guid CompanyA = Guid.Parse("11111111-1111-4111-8111-111111111111");

    [Fact]
    public void Every_logistics_table_is_in_its_schema_and_filtered_by_the_active_company()
    {
        using var context = Context();
        foreach (var type in new[] { typeof(LoadingInstructionRow), typeof(LoadingInstructionLineRow), typeof(LoadingShareRow), typeof(LoadingAttemptRow),
                     typeof(VehicleWeighingRow) })
        {
            var entity = context.Model.FindEntityType(type)!;
            Assert.Equal(LogisticsDbContext.Schema, entity.GetSchema());
            Assert.Single(entity.GetDeclaredQueryFilters());
            Assert.Contains(entity.GetForeignKeys(), key => key.Properties.Any(property => property.Name == "CompanyId"));
        }

        var audit = context.Model.FindEntityType(typeof(AuditEvent))!;
        Assert.Equal(("audit", "AuditEvents"), (audit.GetSchema(), audit.GetTableName()));
        Assert.Equal(("organization", "Companies"), (context.Model.FindEntityType(typeof(OrganizationCompanyReference))!.GetSchema(),
            context.Model.FindEntityType(typeof(OrganizationCompanyReference))!.GetTableName()));
    }

    [Fact]
    public void The_dispatch_transport_table_is_company_filtered_checked_and_its_down_refuses_with_52779_first()
    {
        using var context = Context();
        var entity = context.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model.GetEntityTypes()
            .Single(type => type.GetTableName() == "DispatchNoteTransports");
        Assert.NotEmpty(entity.GetDeclaredQueryFilters());
        Assert.Equal(["CompanyId", "InstructionId", "DispatchNoteId", "Version"], entity.FindPrimaryKey()!.Properties.Select(item => item.Name));
        Assert.Equal([LogisticsDbContext.DispatchTransportContentCheck, LogisticsDbContext.DispatchTransportIdentityCheck],
            entity.GetCheckConstraints().OrderBy(item => item.Name, StringComparer.Ordinal).Select(item => item.Sql));
        var migration = new GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations.AddDispatchNoteTransports();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Contains("THROW 52779", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }

    [Fact]
    public void The_entered_weighing_kilograms_column_has_a_down_guard_that_refuses_with_52685_first()
    {
        var migration = new GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations.AddWeighingDifferenceEnteredKg();

        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52685", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }

    [Fact]
    public void The_tolerated_weighing_excess_is_a_checked_column_whose_migration_down_refuses_with_52657_first()
    {
        using var context = Context();
        var migration = new GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations.AddToleratedWeighingExcess();

        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52657", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public void The_identities_are_the_attempt_key_the_line_and_share_ids_and_one_create_attempt_per_instruction()
    {
        using var context = Context();
        // Check constraints, collations and index filters are design-time configuration, not in the read-optimized runtime model.
        var designModel = context.GetService<IDesignTimeModel>().Model;
        var attempts = designModel.FindEntityType(typeof(LoadingAttemptRow))!;
        Assert.Equal(["CompanyId", "CommandName", "IdempotencyKeyHash"], attempts.FindPrimaryKey()!.Properties.Select(property => property.Name).ToArray());
        var design = designModel.FindEntityType(typeof(LoadingAttemptRow))!;
        Assert.Equal(LogisticsDbContext.IdentityCollation, design.FindProperty(nameof(LoadingAttemptRow.IdempotencyKeyHash))!.GetCollation());
        Assert.Equal(LogisticsDbContext.IdentityCollation, design.FindProperty(nameof(LoadingAttemptRow.CommandName))!.GetCollation());
        var creates = design.GetIndexes().Single(index => index.GetDatabaseName() == "UX_LoadingAttempts_InstructionId");
        Assert.True(creates.IsUnique);
        Assert.Equal("[InstructionId] IS NOT NULL AND [CommandName] = N'logistics.loading-instruction.create.v1'", creates.GetFilter());
        var lines = designModel.FindEntityType(typeof(LoadingInstructionLineRow))!;
        Assert.True(lines.GetIndexes().Single(index => index.GetDatabaseName() == "UX_LoadingInstructionLines_LineId").IsUnique);
        Assert.Contains(lines.GetCheckConstraints(), check => check.Name == "CK_LoadingInstructionLines_Shares"
            && check.Sql.Contains("[Loaded] <= [Instructed]+[ApprovedPlanExcess]+[ToleratedWeighingExcess] AND [Shipped] <= [Loaded] AND [Delivered] <= [Shipped]", StringComparison.Ordinal));
        var shares = designModel.FindEntityType(typeof(LoadingShareRow))!;
        Assert.True(shares.GetIndexes().Single(index => index.GetDatabaseName() == "UX_LoadingShares_ShareId").IsUnique);
        var companyShare = shares.GetIndexes().Single(index => index.GetDatabaseName() == "UX_LoadingShares_CompanyId_ShareId");
        Assert.True(companyShare.IsUnique);
        Assert.Equal(["CompanyId", "ShareId"], companyShare.Properties.Select(property => property.Name).ToArray());
        Assert.Null(companyShare.GetFilter()); // Cancelled instructions keep reserving the identity (LOJ-D21).
        Assert.Contains(shares.GetKeys(), key => key.Properties.Select(property => property.Name)
            .SequenceEqual(["CompanyId", "InstructionId", "ShareId"])); // PlanExcess composite FK remains valid.
        Assert.Equal(3, shares.FindProperty(nameof(LoadingShareRow.Quantity))!.GetScale());
        var instructions = designModel.FindEntityType(typeof(LoadingInstructionRow))!;
        Assert.True(instructions.FindProperty(nameof(LoadingInstructionRow.Version))!.IsConcurrencyToken);
        Assert.Equal(LogisticsCommands.CreateV1, "logistics.loading-instruction.create.v1");
    }

    [Fact]
    public void The_weighbridge_record_is_one_per_instruction_with_its_calculation_held_by_checks_and_the_snapshot_matches_the_model()
    {
        using var context = Context();
        var design = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(VehicleWeighingRow))!;
        Assert.Equal(("logistics", "VehicleWeighings"), (design.GetSchema(), design.GetTableName()));
        Assert.Equal(["CompanyId", "InstructionId"], design.FindPrimaryKey()!.Properties.Select(property => property.Name).ToArray());
        Assert.True(design.GetIndexes().Single(index => index.GetDatabaseName() == "UX_VehicleWeighings_WeighingId").IsUnique);
        Assert.All(new[] { "FirstWeighingKg", "SecondWeighingKg", "NetKg", "LoadedKgAtWeighing", "DifferenceKg" },
            name => Assert.Equal((18, 3), (design.FindProperty(name)!.GetPrecision(), design.FindProperty(name)!.GetScale())));
        Assert.Contains(design.GetCheckConstraints(), check => check.Name == "CK_VehicleWeighings_Net"
            && check.Sql.Contains("[Direction] = 1 AND [SecondWeighingKg] > [FirstWeighingKg] AND [NetKg] = [SecondWeighingKg] - [FirstWeighingKg]", StringComparison.Ordinal)
            && check.Sql.Contains("[Direction] = 2 AND [FirstWeighingKg] > [SecondWeighingKg] AND [NetKg] = [FirstWeighingKg] - [SecondWeighingKg]", StringComparison.Ordinal));
        Assert.Contains(design.GetCheckConstraints(), check => check.Name == "CK_VehicleWeighings_Difference"
            && check.Sql == "[DifferenceKg] = [NetKg] - [LoadedKgAtWeighing]");
        // No tolerance or verdict column exists (OPEN-004 is not decided).
        Assert.DoesNotContain(design.GetProperties(), property => property.Name.Contains("Tolerance", StringComparison.OrdinalIgnoreCase)
            || property.Name.Contains("Status", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(context.Database.GetMigrations(), migration => migration.EndsWith("_AddVehicleWeighings", StringComparison.Ordinal));
        Assert.EndsWith("_AddDispatchNoteTransports", context.Database.GetMigrations().Last(), StringComparison.Ordinal);
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public void The_weighing_migration_down_refuses_with_51056_before_it_drops_the_table()
    {
        var down = new GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations.AddVehicleWeighings().DownOperations;
        Assert.Equal(2, down.Count);
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(down[0]);
        Assert.Contains("IF EXISTS (SELECT 1 FROM [logistics].[VehicleWeighings])", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("THROW 51056,", guard.Sql, StringComparison.Ordinal);
        var drop = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.DropTableOperation>(down[1]);
        Assert.Equal(("logistics", "VehicleWeighings"), (drop.Schema, drop.Name));
    }

    [Fact]
    public async Task A_stored_weighbridge_record_is_never_rewritten_or_deleted()
    {
        await using (var context = Context())
        {
            var row = Weighing();
            context.Weighings.Attach(row);
            row.NetKg = 2m;
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("izinli alan", refusal.Message, StringComparison.Ordinal);
        }

        await using (var context = Context())
        {
            var row = Weighing();
            context.Weighings.Attach(row);
            context.Entry(row).State = EntityState.Deleted;
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("silinmez", refusal.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_loading_share_records_who_made_it_in_a_nullable_binary_collated_column_and_the_migration_down_refuses_with_51260()
    {
        using var context = Context();
        var shares = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(LoadingShareRow))!;
        var column = shares.FindProperty(nameof(LoadingShareRow.RecordedBy))!;
        // Old shares have no actor and are never back-filled (SAT-D222): the column stays nullable.
        Assert.True(column.IsNullable);
        Assert.Equal(128, column.GetMaxLength());
        Assert.Equal("Latin1_General_100_BIN2", column.GetCollation());
        Assert.Contains(shares.GetCheckConstraints(), check => check.Name == "CK_LoadingShares_RecordedBy"
            && check.Sql == LogisticsDbContext.ShareRecordedByCheck);
        Assert.Contains(context.Database.GetMigrations(), migration => migration.EndsWith("_AddLoadingShareRecordedBy", StringComparison.Ordinal));
        Assert.EndsWith("_AddDispatchNoteTransports", context.Database.GetMigrations().Last(), StringComparison.Ordinal);
        Assert.False(context.Database.HasPendingModelChanges());

        var migration = new GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations.AddLoadingShareRecordedBy();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation);
        var down = migration.DownOperations;
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(down[0]);
        Assert.Contains("[RecordedBy] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("THROW 51260,", guard.Sql, StringComparison.Ordinal);
        Assert.Single(down.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>());
        Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.DropCheckConstraintOperation>(down[1]);
        Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.DropColumnOperation>(down[2]);
    }

    [Fact]
    public void AK4_piece_line_physical_kilograms_are_nullable_checked_columns_and_the_migration_down_refuses_with_52052()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var shares = model.FindEntityType(typeof(LoadingShareRow))!;
        var lines = model.FindEntityType(typeof(DispatchNoteLineRow))!;
        foreach (var column in new[] { shares.FindProperty(nameof(LoadingShareRow.QuantityKg))!, lines.FindProperty(nameof(DispatchNoteLineRow.QuantityKg))! })
        {
            // Earlier shares and kg lines carry none and are never back-filled.
            Assert.Equal((18, 3, true), (column.GetPrecision(), column.GetScale(), column.IsNullable));
        }

        Assert.Contains(shares.GetCheckConstraints(), check => check.Name == "CK_LoadingShares_QuantityKg"
            && check.Sql == LogisticsDbContext.ShareQuantityKgCheck);
        Assert.Contains(lines.GetCheckConstraints(), check => check.Name == "CK_DispatchNoteLines_QuantityKg"
            && check.Sql == LogisticsDbContext.DispatchNoteLineQuantityKgCheck);
        Assert.Contains(context.Database.GetMigrations(), migration => migration.EndsWith("_AddLogisticsPieceLineKilograms", StringComparison.Ordinal));
        Assert.EndsWith("_AddDispatchNoteTransports", context.Database.GetMigrations().Last(), StringComparison.Ordinal);
        Assert.False(context.Database.HasPendingModelChanges());

        var migration = new GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations.AddLogisticsPieceLineKilograms();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation);
        var down = migration.DownOperations;
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(down[0]);
        Assert.Contains("[QuantityKg] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("THROW 52052,", guard.Sql, StringComparison.Ordinal);
        Assert.Single(down.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>());
    }

    [Fact]
    public void Company_share_identity_migration_preflights_existing_collisions_and_refuses_history_losing_rollback()
    {
        using var context = Context();
        Assert.EndsWith("_AddCompanyWideLoadingShareIdentity", context.Database.GetMigrations().SkipLast(10).Last(), StringComparison.Ordinal);
        Assert.EndsWith("_AddCustomerReturnWeighing", context.Database.GetMigrations().SkipLast(9).Last(), StringComparison.Ordinal);
        Assert.EndsWith("_AddKilogramLineShipmentPieceCount", context.Database.GetMigrations().SkipLast(8).Last(), StringComparison.Ordinal);
        Assert.EndsWith("_AddLoadingInstructionLineRequestLink", context.Database.GetMigrations().SkipLast(7).Last(), StringComparison.Ordinal);
        Assert.EndsWith("_AddShipmentCancellation", context.Database.GetMigrations().SkipLast(6).Last(), StringComparison.Ordinal);
        Assert.EndsWith("_AddToleratedWeighingExcess", context.Database.GetMigrations().SkipLast(5).Last(), StringComparison.Ordinal);
        Assert.EndsWith("_AddWeighingDifferenceEnteredKg", context.Database.GetMigrations().SkipLast(4).Last(), StringComparison.Ordinal);
        Assert.EndsWith("_AddLoadingInstructionRemainderClose", context.Database.GetMigrations().SkipLast(3).Last(), StringComparison.Ordinal);
        Assert.EndsWith("_AddCustomerReturnHeldFields", context.Database.GetMigrations().SkipLast(2).Last(), StringComparison.Ordinal);
        Assert.EndsWith("_AddCustomerReturnSendBacks", context.Database.GetMigrations().SkipLast(1).Last(), StringComparison.Ordinal);
        Assert.EndsWith("_AddDispatchNoteTransports", context.Database.GetMigrations().Last(), StringComparison.Ordinal);
        Assert.False(context.Database.HasPendingModelChanges());
        var migration = new GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations.AddCompanyWideLoadingShareIdentity();
        var up = migration.UpOperations;
        var preflight = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(up[0]);
        Assert.Contains("GROUP BY [CompanyId], [ShareId]", preflight.Sql, StringComparison.Ordinal);
        Assert.Contains("HAVING COUNT_BIG(*) > 1", preflight.Sql, StringComparison.Ordinal);
        Assert.Contains("THROW 52350,", preflight.Sql, StringComparison.Ordinal);
        Assert.Single(up.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>());
        var index = Assert.Single(up.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.CreateIndexOperation>());
        Assert.Equal("UX_LoadingShares_CompanyId_ShareId", index.Name);
        Assert.Equal(["CompanyId", "ShareId"], index.Columns);
        Assert.True(index.IsUnique);
        Assert.Null(index.Filter);
        var down = migration.DownOperations;
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(down[0]);
        Assert.Contains("THROW 52351,", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("FROM [logistics].[LoadingShares]", guard.Sql, StringComparison.Ordinal);
        Assert.Single(down.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>());
        Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.DropIndexOperation>(down[1]);
    }

    [Fact]
    public void A_cancelled_instruction_keeps_its_canceller_time_and_reason_in_nullable_columns_under_a_check_and_the_migration_down_refuses_with_51265()
    {
        using var context = Context();
        var instructions = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(LoadingInstructionRow))!;
        foreach (var name in new[] { nameof(LoadingInstructionRow.CancelledBy), nameof(LoadingInstructionRow.CancelledAtUtc), nameof(LoadingInstructionRow.CancelReason) })
        {
            // Old instructions carry no cancel marks and are never back-filled: every column stays nullable.
            Assert.True(instructions.FindProperty(name)!.IsNullable);
        }

        Assert.Equal(128, instructions.FindProperty(nameof(LoadingInstructionRow.CancelledBy))!.GetMaxLength());
        Assert.Equal(500, instructions.FindProperty(nameof(LoadingInstructionRow.CancelReason))!.GetMaxLength());
        Assert.Contains(instructions.GetCheckConstraints(), check => check.Name == "CK_LoadingInstructions_Status"
            && check.Sql == LogisticsDbContext.InstructionStatusCheck && check.Sql == "[Status] IN (1, 2, 3)");
        Assert.Contains(instructions.GetCheckConstraints(), check => check.Name == "CK_LoadingInstructions_Cancel"
            && check.Sql == LogisticsDbContext.InstructionCancelCheck);
        Assert.Contains(context.Database.GetMigrations(), migration => migration.EndsWith("_AddLoadingInstructionCancel", StringComparison.Ordinal));
        Assert.EndsWith("_AddDispatchNoteTransports", context.Database.GetMigrations().Last(), StringComparison.Ordinal);
        Assert.False(context.Database.HasPendingModelChanges());

        var migration = new GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations.AddLoadingInstructionCancel();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation);
        var down = migration.DownOperations;
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(down[0]);
        Assert.Contains("[Status] = 3", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("THROW 51265,", guard.Sql, StringComparison.Ordinal);
        Assert.Single(down.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>());
    }

    [Fact]
    public void The_unload_weighing_is_one_per_instruction_with_its_calculation_held_by_checks_and_the_migration_down_refuses_with_51266()
    {
        // LOJ-D17: an append-only tenant row of its instruction; the net and the signed difference are held by checks, no threshold,
        // tolerance or verdict column exists (the threshold is a Settings decision) and no stock column exists (no stock movement).
        using var context = Context();
        var design = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(UnloadWeighingRow))!;
        Assert.Equal(("logistics", "UnloadWeighings"), (design.GetSchema(), design.GetTableName()));
        Assert.Single(context.Model.FindEntityType(typeof(UnloadWeighingRow))!.GetDeclaredQueryFilters());
        Assert.Equal(["CompanyId", "InstructionId"], design.FindPrimaryKey()!.Properties.Select(property => property.Name).ToArray());
        Assert.True(design.GetIndexes().Single(index => index.GetDatabaseName() == "UX_UnloadWeighings_WeighingId").IsUnique);
        Assert.Contains(design.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(LoadingInstructionRow)
            && key.Properties.Select(property => property.Name).SequenceEqual(["CompanyId", "InstructionId"]));
        Assert.All(new[] { "FirstWeighingKg", "SecondWeighingKg", "NetKg", "LoadedKgAtCancel", "DifferenceKg" },
            name => Assert.Equal((18, 3), (design.FindProperty(name)!.GetPrecision(), design.FindProperty(name)!.GetScale())));
        Assert.Contains(design.GetCheckConstraints(), check => check.Name == "CK_UnloadWeighings_Net"
            && check.Sql.Contains("[Direction] = 1 AND [SecondWeighingKg] > [FirstWeighingKg] AND [NetKg] = [SecondWeighingKg] - [FirstWeighingKg]", StringComparison.Ordinal)
            && check.Sql.Contains("[Direction] = 2 AND [FirstWeighingKg] > [SecondWeighingKg] AND [NetKg] = [FirstWeighingKg] - [SecondWeighingKg]", StringComparison.Ordinal));
        Assert.Contains(design.GetCheckConstraints(), check => check.Name == "CK_UnloadWeighings_Difference"
            && check.Sql == "[DifferenceKg] = [NetKg] - [LoadedKgAtCancel]");
        Assert.DoesNotContain(design.GetProperties(), property => property.Name.Contains("Tolerance", StringComparison.OrdinalIgnoreCase)
            || property.Name.Contains("Threshold", StringComparison.OrdinalIgnoreCase) || property.Name.Contains("Stock", StringComparison.OrdinalIgnoreCase)
            || property.Name.Contains("Status", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(context.Database.GetMigrations(), name => name.EndsWith("_AddUnloadWeighings", StringComparison.Ordinal));
        Assert.EndsWith("_AddDispatchNoteTransports", context.Database.GetMigrations().Last(), StringComparison.Ordinal);
        Assert.False(context.Database.HasPendingModelChanges());

        var migration = new GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations.AddUnloadWeighings();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation);
        var down = migration.DownOperations;
        Assert.Equal(2, down.Count);
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(down[0]);
        Assert.Contains("IF EXISTS (SELECT 1 FROM [logistics].[UnloadWeighings])", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("THROW 51266,", guard.Sql, StringComparison.Ordinal);
        var drop = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.DropTableOperation>(down[1]);
        Assert.Equal(("logistics", "UnloadWeighings"), (drop.Schema, drop.Name));
    }

    [Fact]
    public void The_shipment_risk_gate_outbox_and_exception_use_are_tenant_rows_held_by_checks_and_the_migration_down_refuses_with_51787_first()
    {
        // STK-S27 (L-4, LOJ-D19): one consumed exception per (company, order, number) and per shipment; one outbox event per
        // (company, type, subject), ordered by its rowversion; no amount, limit or risk figure column exists (SAT-D162).
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var use = model.FindEntityType(typeof(ShipmentRiskExceptionUseRow))!;
        Assert.Equal(("logistics", "ShipmentRiskExceptionUses"), (use.GetSchema(), use.GetTableName()));
        Assert.Single(context.Model.FindEntityType(typeof(ShipmentRiskExceptionUseRow))!.GetDeclaredQueryFilters());
        Assert.Equal(["CompanyId", "SalesOrderId", "ExceptionNo"], use.FindPrimaryKey()!.Properties.Select(property => property.Name).ToArray());
        var useShipment = use.GetIndexes().Single(index => index.GetDatabaseName() == "UX_ShipmentRiskExceptionUses_ShipmentId");
        Assert.True(useShipment.IsUnique);
        Assert.Equal(["CompanyId", "ShipmentId"], useShipment.Properties.Select(property => property.Name).ToArray());
        Assert.Contains(use.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(LoadingInstructionRow)
            && key.Properties.Select(property => property.Name).SequenceEqual(["CompanyId", "InstructionId"]));
        Assert.Contains(use.GetCheckConstraints(), check => check.Name == "CK_ShipmentRiskExceptionUses_Identity"
            && check.Sql == LogisticsDbContext.ShipmentRiskExceptionUseCheck);

        var outbox = model.FindEntityType(typeof(LogisticsOutboxMessageRow))!;
        Assert.Equal(("logistics", "OutboxMessages"), (outbox.GetSchema(), outbox.GetTableName()));
        Assert.Single(context.Model.FindEntityType(typeof(LogisticsOutboxMessageRow))!.GetDeclaredQueryFilters());
        Assert.Equal(["EventId"], outbox.FindPrimaryKey()!.Properties.Select(property => property.Name).ToArray());
        var subject = outbox.GetIndexes().Single(index => index.GetDatabaseName() == "UX_OutboxMessages_Subject");
        Assert.True(subject.IsUnique);
        Assert.Equal(["CompanyId", "EventType", "SubjectId"], subject.Properties.Select(property => property.Name).ToArray());
        var position = outbox.GetIndexes().Single(index => index.GetDatabaseName() == "IX_OutboxMessages_CompanyId_Position");
        Assert.False(position.IsUnique);
        Assert.Equal(["CompanyId", "Position"], position.Properties.Select(property => property.Name).ToArray());
        Assert.True(outbox.FindProperty(nameof(LogisticsOutboxMessageRow.Position))!.IsConcurrencyToken);
        Assert.Contains(outbox.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(OrganizationCompanyReference));
        Assert.Contains(outbox.GetCheckConstraints(), check => check.Name == "CK_OutboxMessages_Envelope"
            && check.Sql == LogisticsDbContext.OutboxEnvelopeCheck);
        Assert.Contains(outbox.GetCheckConstraints(), check => check.Name == "CK_OutboxMessages_EventType"
            && check.Sql == "[EventType] IN ('logistics.definite-shipment.recorded.v1', 'logistics.definite-shipment.cancelled.v1')"
            && check.Sql == LogisticsDbContext.OutboxEventTypeCheck);
        Assert.DoesNotContain(use.GetProperties().Concat(outbox.GetProperties()), property =>
            property.Name.Contains("Amount", StringComparison.OrdinalIgnoreCase)
            || property.Name.Contains("Limit", StringComparison.OrdinalIgnoreCase)
            || property.Name.Contains("Risk", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(context.Database.GetMigrations(), name => name.EndsWith("_AddShipmentRiskGateOutbox", StringComparison.Ordinal));
        Assert.EndsWith("_AddDispatchNoteTransports", context.Database.GetMigrations().Last(), StringComparison.Ordinal);
        Assert.False(context.Database.HasPendingModelChanges());

        var migration = new GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations.AddShipmentRiskGateOutbox();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation);
        var down = migration.DownOperations;
        Assert.Equal(3, down.Count);
        Assert.Single(down, operation => operation is Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation);
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(down[0]);
        Assert.Contains("IF EXISTS (SELECT 1 FROM [logistics].[OutboxMessages])", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("OR EXISTS (SELECT 1 FROM [logistics].[ShipmentRiskExceptionUses])", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("THROW 51787,", guard.Sql, StringComparison.Ordinal);
        Assert.Equal(new[] { "OutboxMessages", "ShipmentRiskExceptionUses" },
            down.Skip(1).Select(operation => Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.DropTableOperation>(operation).Name)
                .ToArray());
    }

    [Fact]
    public async Task A_stored_outbox_event_or_consumed_exception_is_never_rewritten_or_deleted()
    {
        await using (var context = Context())
        {
            var row = Outbox();
            context.OutboxMessages.Attach(row);
            row.PayloadJson = "{}";
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("izinli alan", refusal.Message, StringComparison.Ordinal);
        }

        await using (var context = Context())
        {
            var row = new ShipmentRiskExceptionUseRow
            {
                CompanyId = CompanyA, SalesOrderId = Guid.NewGuid(), ExceptionNo = 1, ShipmentId = Guid.NewGuid(), InstructionId = Guid.NewGuid(),
                RecordedBy = "SENTETIK", RecordedAtUtc = DateTimeOffset.UtcNow,
            };
            context.ShipmentRiskExceptionUses.Attach(row);
            context.Entry(row).State = EntityState.Deleted;
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("silinmez", refusal.Message, StringComparison.Ordinal);
        }

        await using (var context = Context())
        {
            var row = Outbox();
            row.CompanyId = Guid.NewGuid();
            context.OutboxMessages.Add(row);
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("aktif şirket", refusal.Message, StringComparison.Ordinal);
        }
    }

    private static LogisticsOutboxMessageRow Outbox() => new()
    {
        EventId = Guid.NewGuid(), CompanyId = CompanyA, EventType = "logistics.definite-shipment.recorded.v1", SchemaVersion = 1,
        SubjectId = Guid.NewGuid(), PayloadJson = "{\"schemaVersion\":1}", OccurredAtUtc = DateTimeOffset.UtcNow, CorrelationId = "SENTETIK-correlation",
    };

    [Fact]
    public async Task A_stored_unload_weighing_is_never_rewritten_or_deleted()
    {
        await using (var context = Context())
        {
            var row = Unload();
            context.UnloadWeighings.Attach(row);
            row.NetKg = 2m;
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("izinli alan", refusal.Message, StringComparison.Ordinal);
        }

        await using (var context = Context())
        {
            var row = Unload();
            context.UnloadWeighings.Attach(row);
            context.Entry(row).State = EntityState.Deleted;
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("silinmez", refusal.Message, StringComparison.Ordinal);
        }

        await using (var context = Context())
        {
            var row = Unload();
            row.CompanyId = Guid.NewGuid();
            context.UnloadWeighings.Add(row);
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("aktif şirket", refusal.Message, StringComparison.Ordinal);
        }
    }

    private static UnloadWeighingRow Unload() => new()
    {
        CompanyId = CompanyA, InstructionId = Guid.NewGuid(), WeighingId = Guid.NewGuid(), Direction = 1, FirstWeighingKg = 1m, SecondWeighingKg = 2m,
        NetKg = 1m, LoadedKgAtCancel = 1m, DifferenceKg = 0m, RecordedBy = "SENTETIK", RecordedAtUtc = DateTimeOffset.UtcNow,
    };

    [Fact]
    public void The_weighing_difference_tables_are_tenant_rows_of_their_dispatch_note_with_checks_and_a_forward_fix_down()
    {
        // STK-S24 (SAT-D319..D325, SAT-D340..D344): one record per dispatch note, its products, the actors who entered it and the
        // ADR-011 attempts. No stock column exists: the record never moves stock (the kantar farkı stock entry is Inventory's).
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var record = model.FindEntityType(typeof(WeighingDifferenceRecordRow))!;
        var products = model.FindEntityType(typeof(WeighingDifferenceProductRow))!;
        var enteredBy = model.FindEntityType(typeof(WeighingDifferenceEnteredByRow))!;
        var attempts = model.FindEntityType(typeof(WeighingDifferenceAttemptRow))!;
        Assert.Equal(
            ["WeighingDifferences", "WeighingDifferenceProducts", "WeighingDifferenceEnteredBy", "WeighingDifferenceAttempts"],
            new[] { record, products, enteredBy, attempts }.Select(entity => entity.GetTableName()!).ToArray());
        foreach (var type in new[] { typeof(WeighingDifferenceRecordRow), typeof(WeighingDifferenceProductRow),
                     typeof(WeighingDifferenceEnteredByRow), typeof(WeighingDifferenceAttemptRow) })
        {
            Assert.Equal(LogisticsDbContext.Schema, model.FindEntityType(type)!.GetSchema());
            Assert.Single(context.Model.FindEntityType(type)!.GetDeclaredQueryFilters());
            Assert.All(model.FindEntityType(type)!.GetForeignKeys(), key => Assert.Equal("CompanyId", key.Properties[0].Name));
        }

        Assert.Equal(["CompanyId", "RecordId"], record.FindPrimaryKey()!.Properties.Select(property => property.Name).ToArray());
        Assert.Equal(["CompanyId", "RecordId", "Ordinal"], products.FindPrimaryKey()!.Properties.Select(property => property.Name).ToArray());
        Assert.Equal(["CompanyId", "RecordId", "ActorId"], enteredBy.FindPrimaryKey()!.Properties.Select(property => property.Name).ToArray());
        Assert.Equal(["CompanyId", "CommandName", "IdempotencyKeyHash"],
            attempts.FindPrimaryKey()!.Properties.Select(property => property.Name).ToArray());
        var perNote = record.GetIndexes().Single(index => index.GetDatabaseName() == "UX_WeighingDifferences_DispatchNoteId");
        Assert.True(perNote.IsUnique);
        Assert.Equal(["CompanyId", "DispatchNoteId"], perNote.Properties.Select(property => property.Name).ToArray());
        Assert.True(products.GetIndexes().Single(index => index.GetDatabaseName() == "UX_WeighingDifferenceProducts_ProductId").IsUnique);
        Assert.Contains(record.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(DispatchNoteRow)
            && key.Properties.Select(property => property.Name).SequenceEqual(["CompanyId", "InstructionId", "DispatchNoteId"]));
        Assert.Equal(LogisticsDbContext.IdentityCollation, enteredBy.FindProperty("ActorId")!.GetCollation());
        Assert.All(new[] { "TheoreticalKg", "ScaleKg", "DifferenceKg", "TotalExcessKg" },
            name => Assert.Equal((18, 3), (record.FindProperty(name)!.GetPrecision(), record.FindProperty(name)!.GetScale())));
        Assert.All(new[] { "WarningBandPercent", "ApprovalBandPercent", "BlockBandPercent", "ApprovalRatePercent" },
            name => Assert.Equal(LogisticsDbContext.WeighingDifferencePercentScale, record.FindProperty(name)!.GetScale()));
        Assert.True(record.FindProperty("Version")!.IsConcurrencyToken);
        Assert.Equal(
            ["CK_WeighingDifferences_Actors", "CK_WeighingDifferences_Bands", "CK_WeighingDifferences_Decision",
                "CK_WeighingDifferences_Identity", "CK_WeighingDifferences_KilogramAllocation", "CK_WeighingDifferences_Quantities", "CK_WeighingDifferences_Rate",
                "CK_WeighingDifferences_State"],
            record.GetCheckConstraints().Select(check => check.Name!).Order(StringComparer.Ordinal).ToArray());
        Assert.Contains(record.GetCheckConstraints(), check => check.Name == "CK_WeighingDifferences_Quantities"
            && check.Sql.Contains("[DifferenceKg] = [ScaleKg] - [TheoreticalKg]", StringComparison.Ordinal));
        Assert.True(record.FindProperty(nameof(WeighingDifferenceRecordRow.KilogramAllocationJson))!.IsNullable);
        Assert.Contains(record.GetCheckConstraints(), check => check.Name == "CK_WeighingDifferences_KilogramAllocation"
            && check.Sql == LogisticsDbContext.WeighingKilogramAllocationCheck);
        Assert.Contains(record.GetCheckConstraints(), check => check.Name == "CK_WeighingDifferences_Decision"
            && check.Sql.Contains("([Decision] = 1 AND [TotalExcessKg] = 0)", StringComparison.Ordinal));
        Assert.Contains(record.GetCheckConstraints(), check => check.Name == "CK_WeighingDifferences_State"
            && check.Sql.Contains("[Status] = 3 AND [Version] = 2 AND [Decision] = 3 AND [EnteredByComplete] = 1", StringComparison.Ordinal));
        Assert.Contains(products.GetCheckConstraints(), check => check.Name == "CK_WeighingDifferenceProducts_Quantities"
            && check.Sql.Contains("[PhysicallyCoveredKg] + [ExcessKg] = CASE WHEN [DifferenceKg] > 0 THEN [DifferenceKg] ELSE 0 END",
                StringComparison.Ordinal));
        Assert.Contains(products.GetCheckConstraints(), check => check.Name == "CK_WeighingDifferenceProducts_Target"
            && check.Sql == "([ExcessKg] = 0 AND [TargetLineNo] IS NULL) OR ([ExcessKg] > 0 AND [TargetLineNo] >= 1)");
        Assert.DoesNotContain(record.GetProperties().Concat(products.GetProperties()), property =>
            property.Name.Contains("Stock", StringComparison.OrdinalIgnoreCase)
            || property.Name.Contains("Movement", StringComparison.OrdinalIgnoreCase)
            || property.Name.Contains("Cost", StringComparison.OrdinalIgnoreCase));

        Assert.Contains(context.Database.GetMigrations(), name => name.EndsWith("_AddWeighingDifferences", StringComparison.Ordinal));
        Assert.EndsWith("_AddDispatchNoteTransports", context.Database.GetMigrations().Last(), StringComparison.Ordinal);
        Assert.False(context.Database.HasPendingModelChanges());

        var migration = new GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations.AddWeighingDifferences();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation);
        var down = migration.DownOperations;
        Assert.Equal(5, down.Count);
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(down[0]);
        Assert.Single(down.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>());
        foreach (var table in new[] { "WeighingDifferences", "WeighingDifferenceProducts", "WeighingDifferenceEnteredBy", "WeighingDifferenceAttempts" })
        {
            Assert.Contains($"EXISTS (SELECT 1 FROM [logistics].[{table}])", guard.Sql, StringComparison.Ordinal);
        }

        Assert.Contains("THROW 51761,", guard.Sql, StringComparison.Ordinal);
        Assert.All(down.Skip(1), operation => Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.DropTableOperation>(operation));
    }

    [Fact]
    public async Task A_stored_weighing_difference_keeps_its_evaluation_and_only_moves_from_pending_to_approved()
    {
        // The evaluation is written once.
        await using (var context = Context())
        {
            var row = Difference();
            context.WeighingDifferences.Attach(row);
            row.TotalExcessKg = 1m;
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("izinli alan", refusal.Message, StringComparison.Ordinal);
        }

        // Nothing is deleted.
        await using (var context = Context())
        {
            var row = Difference();
            context.WeighingDifferences.Attach(row);
            context.Entry(row).State = EntityState.Deleted;
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("silinmez", refusal.Message, StringComparison.Ordinal);
        }

        // A recorded (no-approval) row never turns approved, and an approval never drops its approver.
        await using (var context = Context())
        {
            var row = Difference(status: 1);
            context.WeighingDifferences.Attach(row);
            row.Status = 3;
            row.Version = 2;
            row.ApprovedBy = "SENTETIK-onaylayan";
            row.ApprovedAtUtc = DateTimeOffset.UtcNow;
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("yalnız onay bekliyor", refusal.Message, StringComparison.Ordinal);
        }

        await using (var context = Context())
        {
            var row = Difference();
            context.WeighingDifferences.Attach(row);
            row.Status = 3;
            row.Version = 2;
            row.ApprovedAtUtc = DateTimeOffset.UtcNow;
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("yalnız onay bekliyor", refusal.Message, StringComparison.Ordinal);
        }

        // Products are append only.
        await using (var context = Context())
        {
            var row = new WeighingDifferenceProductRow
            {
                CompanyId = CompanyA, RecordId = Guid.NewGuid(), Ordinal = 1, ProductId = Guid.NewGuid(), NoteKg = 1000m,
                ScaleKg = 1008m, DifferenceKg = 8m, RemainingPhysicalKg = 0m, PhysicallyCoveredKg = 0m, ExcessKg = 8m, TargetLineNo = 1,
            };
            context.WeighingDifferenceProducts.Attach(row);
            row.ExcessKg = 0m;
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("izinli alan", refusal.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Dispatch_kilogram_migration_keeps_legacy_proofs_nullable_and_guards_down_before_the_drop()
    {
        using var context = Context();
        Assert.Contains(context.Database.GetMigrations(), name => name.EndsWith("_AddDispatchKilogramAllocations", StringComparison.Ordinal));
        Assert.EndsWith("_AddDispatchNoteTransports", context.Database.GetMigrations().Last(), StringComparison.Ordinal);
        Assert.False(context.Database.HasPendingModelChanges());
        var migration = new GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations.AddDispatchKilogramAllocations();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation);
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 51973", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[KilogramAllocationJson] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>());
        var column = Assert.Single(migration.UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.AddColumnOperation>());
        Assert.Equal(("logistics", "WeighingDifferences", "KilogramAllocationJson", true), (column.Schema, column.Table, column.Name, column.IsNullable));
    }

    private static WeighingDifferenceRecordRow Difference(int status = 2) => new()
    {
        CompanyId = CompanyA, RecordId = Guid.NewGuid(), InstructionId = Guid.NewGuid(), DispatchNoteId = Guid.NewGuid(),
        TheoreticalKg = 1000m, ScaleKg = 1008m, DifferenceKg = 8m, BandLevel = 0, TotalExcessKg = status == 1 ? 0m : 8m,
        Decision = status == 1 ? 1 : 3, EnteredByComplete = true, Status = status, Version = 1, RowVersion = [1],
        RecordedBy = "SENTETIK", RecordedAtUtc = DateTimeOffset.UtcNow,
    };

    [Fact]
    public void A_shipment_is_on_at_most_one_dispatch_note_line_by_a_unique_key_and_the_drafts_are_tenant_rows_of_their_instruction()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var notes = model.FindEntityType(typeof(DispatchNoteRow))!;
        var lines = model.FindEntityType(typeof(DispatchNoteLineRow))!;
        foreach (var entity in new[] { notes, lines })
        {
            Assert.Equal(LogisticsDbContext.Schema, entity.GetSchema());
            Assert.Single(entity.GetDeclaredQueryFilters());
            Assert.All(entity.GetForeignKeys(), key => Assert.Equal("CompanyId", key.Properties[0].Name));
        }

        Assert.Equal(("DispatchNotes", "DispatchNoteLines"), (notes.GetTableName(), lines.GetTableName()));
        Assert.Equal(["CompanyId", "InstructionId", "DispatchNoteId"], notes.FindPrimaryKey()!.Properties.Select(property => property.Name).ToArray());
        Assert.Equal(["CompanyId", "InstructionId", "DispatchNoteId", "LineNo"], lines.FindPrimaryKey()!.Properties.Select(property => property.Name).ToArray());
        // AT-055: the single-link guard, over non-nullable columns, filtered to the lines NOT released — a shipment is on at most one
        // non-cancelled note, and a cancelled note's shipments can be put on a new one (user decision 2026-09-30).
        var single = lines.GetIndexes().Single(index => index.GetDatabaseName() == "UX_DispatchNoteLines_ShipmentId");
        Assert.True(single.IsUnique);
        Assert.Equal("[Released] = 0", single.GetFilter());
        Assert.Equal(["CompanyId", "InstructionId", "ShipmentId"], single.Properties.Select(property => property.Name).ToArray());
        Assert.All(single.Properties, property => Assert.False(property.IsNullable));
        Assert.False(lines.FindProperty(nameof(DispatchNoteLineRow.Released))!.IsNullable);
        Assert.True(notes.GetIndexes().Single(index => index.GetDatabaseName() == "UX_DispatchNotes_DispatchNoteId").IsUnique);
        Assert.Equal((18, 3), (lines.FindProperty(nameof(DispatchNoteLineRow.Quantity))!.GetPrecision(), lines.FindProperty(nameof(DispatchNoteLineRow.Quantity))!.GetScale()));
        Assert.Contains(notes.GetCheckConstraints(), check => check.Name == "CK_DispatchNotes_Status" && check.Sql == "[Status] IN (1, 2, 3)");
        // The system number (company, series, sequence) and the e-İrsaliye number (company, number) are unique when present.
        var number = notes.GetIndexes().Single(index => index.GetDatabaseName() == "UX_DispatchNotes_Number");
        Assert.Equal((true, "[SeriesCode] IS NOT NULL AND [SequenceNo] IS NOT NULL"), (number.IsUnique, number.GetFilter()));
        Assert.Equal(["CompanyId", "SeriesCode", "SequenceNo"], number.Properties.Select(property => property.Name).ToArray());
        var eDispatch = notes.GetIndexes().Single(index => index.GetDatabaseName() == "UX_DispatchNotes_EDispatchNumber");
        Assert.Equal((true, "[EDispatchNumber] IS NOT NULL"), (eDispatch.IsUnique, eDispatch.GetFilter()));
        Assert.Equal(["CompanyId", "EDispatchNumber"], eDispatch.Properties.Select(property => property.Name).ToArray());
        Assert.Equal(["CK_DispatchNotes_Approval", "CK_DispatchNotes_Cancellation", "CK_DispatchNotes_EDispatchNumber", "CK_DispatchNotes_Identity",
                "CK_DispatchNotes_Order", "CK_DispatchNotes_Status"],
            notes.GetCheckConstraints().Select(check => check.Name!).Order(StringComparer.Ordinal).ToArray());
        // The company series: a tenant row whose last number is the approval's optimistic concurrency token.
        var series = model.FindEntityType(typeof(DispatchNoteSeriesRow))!;
        Assert.Equal(("DispatchNoteSeries", LogisticsDbContext.Schema), (series.GetTableName(), series.GetSchema()));
        Assert.Single(series.GetDeclaredQueryFilters());
        Assert.Equal(["CompanyId", "SeriesCode"], series.FindPrimaryKey()!.Properties.Select(property => property.Name).ToArray());
        Assert.True(series.FindProperty(nameof(DispatchNoteSeriesRow.LastSequenceNo))!.IsConcurrencyToken);
        Assert.All(series.GetForeignKeys(), key => Assert.Equal("CompanyId", key.Properties[0].Name));
        // Price-free: no price or amount column on a note or a line.
        Assert.DoesNotContain(notes.GetProperties().Concat(lines.GetProperties()), property =>
            property.Name.Contains("Price", StringComparison.OrdinalIgnoreCase) || property.Name.Contains("Amount", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(context.Database.GetMigrations(), migration => migration.EndsWith("_AddDispatchNoteDrafts", StringComparison.Ordinal));
        Assert.Contains(context.Database.GetMigrations(), migration => migration.EndsWith("_AddDispatchNoteLifecycle", StringComparison.Ordinal));
        Assert.EndsWith("_AddDispatchNoteTransports", context.Database.GetMigrations().Last(), StringComparison.Ordinal);
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public void The_dispatch_note_migration_down_refuses_with_51056_before_it_drops_either_table()
    {
        var down = new GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations.AddDispatchNoteDrafts().DownOperations;
        Assert.Equal(3, down.Count);
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(down[0]);
        Assert.Contains("IF EXISTS (SELECT 1 FROM [logistics].[DispatchNotes]) OR EXISTS (SELECT 1 FROM [logistics].[DispatchNoteLines])", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("THROW 51056,", guard.Sql, StringComparison.Ordinal);
        Assert.Equal(["DispatchNoteLines", "DispatchNotes"],
            down.Skip(1).Select(operation => Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.DropTableOperation>(operation).Name).ToArray());
    }

    [Fact]
    public void The_lifecycle_migration_writes_the_explicit_filters_and_checks_of_the_model_and_its_down_refuses_with_51056_first()
    {
        var migration = new GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations.AddDispatchNoteLifecycle();
        var up = migration.UpOperations;
        // The hand-written filters and checks are the model's own text (DispatchNoteSchema), so the two cannot drift.
        var indexes = up.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.CreateIndexOperation>().ToDictionary(index => index.Name, index => index);
        Assert.Equal((true, DispatchNoteSchema.ActiveLineFilter), (indexes["UX_DispatchNoteLines_ShipmentId"].IsUnique, indexes["UX_DispatchNoteLines_ShipmentId"].Filter));
        Assert.Equal((true, DispatchNoteSchema.NumberFilter), (indexes["UX_DispatchNotes_Number"].IsUnique, indexes["UX_DispatchNotes_Number"].Filter));
        Assert.Equal((true, DispatchNoteSchema.EDispatchNumberFilter),
            (indexes["UX_DispatchNotes_EDispatchNumber"].IsUnique, indexes["UX_DispatchNotes_EDispatchNumber"].Filter));
        var checks = up.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.AddCheckConstraintOperation>().ToDictionary(check => check.Name, check => check.Sql);
        Assert.Equal(DispatchNoteSchema.StatusCheck, checks["CK_DispatchNotes_Status"]);
        Assert.Equal(DispatchNoteSchema.OrderCheck, checks["CK_DispatchNotes_Order"]);
        Assert.Equal(DispatchNoteSchema.ApprovalCheck, checks["CK_DispatchNotes_Approval"]);
        Assert.Equal(DispatchNoteSchema.CancellationCheck, checks["CK_DispatchNotes_Cancellation"]);
        Assert.Equal(DispatchNoteSchema.EDispatchNumberCheck, checks["CK_DispatchNotes_EDispatchNumber"]);
        var seriesTable = up.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.CreateTableOperation>().Single();
        Assert.Equal(DispatchNoteSchema.SeriesCheck, Assert.Single(seriesTable.CheckConstraints).Sql);
        // The old unfiltered key is dropped before the column it is filtered on is used; the backfill precedes the new Order check.
        var names = up.Select(operation => operation switch
        {
            Microsoft.EntityFrameworkCore.Migrations.Operations.DropIndexOperation drop => "drop:" + drop.Name,
            Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation => "sql",
            Microsoft.EntityFrameworkCore.Migrations.Operations.AddCheckConstraintOperation check => "check:" + check.Name,
            _ => operation.GetType().Name,
        }).ToList();
        Assert.True(names.IndexOf("drop:UX_DispatchNoteLines_ShipmentId") < names.IndexOf("sql"));
        Assert.True(names.IndexOf("sql") < names.IndexOf("check:CK_DispatchNotes_Order"));
        Assert.Contains("SET [CreatedStep] = [NoteNo]", Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(up.Single(operation =>
            operation is Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation)).Sql, StringComparison.Ordinal);

        var down = migration.DownOperations;
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(down[0]);
        Assert.Contains("EXISTS (SELECT 1 FROM [logistics].[DispatchNoteSeries])", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("EXISTS (SELECT 1 FROM [logistics].[DispatchNotes] WHERE [Status] <> 1)", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("EXISTS (SELECT 1 FROM [logistics].[DispatchNoteLines] WHERE [Released] = 1)", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("THROW 51056,", guard.Sql, StringComparison.Ordinal);
        Assert.Single(down.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>());
        // Rolled back, the previous unfiltered key returns.
        var restored = Assert.Single(down.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.CreateIndexOperation>());
        Assert.Equal(("UX_DispatchNoteLines_ShipmentId", true, null), (restored.Name, restored.IsUnique, restored.Filter));
    }

    [Fact]
    public async Task A_dispatch_note_only_moves_forward_and_the_series_only_by_one()
    {
        // A line is released once, never re-linked in place.
        await using (var context = Context())
        {
            var row = NoteLine();
            row.Released = true;
            context.DispatchNoteLines.Attach(row);
            row.Released = false;
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("bir kez serbest", refusal.Message, StringComparison.Ordinal);
        }

        // A set-once column is never rewritten or cleared.
        foreach (var change in new Action<DispatchNoteRow>[] { row => row.CancelReason = "başka", row => row.SequenceNo = null, row => row.EDispatchNumber = "XYZ2026000000009" })
        {
            await using var context = Context();
            var row = Note();
            row.Status = 3;
            row.SeriesCode = "IRS";
            row.SequenceNo = 1;
            row.CancelReason = "gerekçe";
            row.EDispatchNumber = "ABC2026000000001";
            context.DispatchNotes.Attach(row);
            change(row);
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("bir kez yazılır", refusal.Message, StringComparison.Ordinal);
        }

        // The status never goes back (a cancelled note is not revived).
        await using (var context = Context())
        {
            var row = Note();
            row.Status = 3;
            context.DispatchNotes.Attach(row);
            row.Status = 1;
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("yalnız ileri", refusal.Message, StringComparison.Ordinal);
        }

        // The series climbs by exactly one.
        await using (var context = Context())
        {
            var row = new DispatchNoteSeriesRow { CompanyId = CompanyA, SeriesCode = "IRS", LastSequenceNo = 4, CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow };
            context.DispatchNoteSeries.Attach(row);
            row.LastSequenceNo = 6;
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("birer birer", refusal.Message, StringComparison.Ordinal);
        }

        // A note's identity never moves, and nothing is deleted.
        await using (var context = Context())
        {
            var row = Note();
            context.DispatchNotes.Attach(row);
            row.CreatedBy = "başkası";
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("izinli alan", refusal.Message, StringComparison.Ordinal);
        }

        await using (var context = Context())
        {
            var row = Note();
            context.DispatchNotes.Attach(row);
            context.Entry(row).State = EntityState.Deleted;
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("silinmez", refusal.Message, StringComparison.Ordinal);
        }
    }

    private static DispatchNoteRow Note() => new()
    {
        CompanyId = CompanyA, InstructionId = Guid.NewGuid(), DispatchNoteId = Guid.NewGuid(), NoteNo = 1, Status = 1, SharesBefore = 1, CreatedBy = "actor",
        CreatedAtUtc = DateTimeOffset.UtcNow, CreatedStep = 1,
    };

    [Fact]
    public async Task A_stored_dispatch_note_line_is_never_rewritten_or_deleted()
    {
        await using (var context = Context())
        {
            var row = NoteLine();
            context.DispatchNoteLines.Attach(row);
            row.ShipmentId = Guid.NewGuid();
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("izinli alan", refusal.Message, StringComparison.Ordinal);
        }

        await using (var context = Context())
        {
            var row = NoteLine();
            context.DispatchNoteLines.Attach(row);
            context.Entry(row).State = EntityState.Deleted;
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("silinmez", refusal.Message, StringComparison.Ordinal);
        }

        await using (var context = Context())
        {
            var row = NoteLine();
            row.CompanyId = Guid.NewGuid();
            context.DispatchNoteLines.Add(row);
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("aktif şirket", refusal.Message, StringComparison.Ordinal);
        }
    }

    private static DispatchNoteLineRow NoteLine() => new()
    {
        CompanyId = CompanyA, InstructionId = Guid.NewGuid(), DispatchNoteId = Guid.NewGuid(), LineNo = 1, ShipmentId = Guid.NewGuid(),
        InstructionLineId = Guid.NewGuid(), SourceOrderId = Guid.NewGuid(), SourceOrderLineId = Guid.NewGuid(), ProductId = Guid.NewGuid(),
        UnitId = Guid.NewGuid(), Quantity = 1m,
    };

    private static VehicleWeighingRow Weighing() => new()
    {
        CompanyId = CompanyA, InstructionId = Guid.NewGuid(), WeighingId = Guid.NewGuid(), Direction = 1, FirstWeighingKg = 1m, SecondWeighingKg = 2m,
        NetKg = 1m, LoadedKgAtWeighing = 1m, DifferenceKg = 0m, SharesBefore = 1, RecordedBy = "SENTETIK", RecordedAtUtc = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task The_write_guard_refuses_another_company_a_delete_and_a_moved_line_identity_before_any_connection()
    {
        await using (var context = Context())
        {
            context.Instructions.Add(Instruction(Guid.NewGuid()));
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("aktif şirket", refusal.Message, StringComparison.Ordinal);
        }

        await using (var context = Context(resolved: false))
        {
            context.Instructions.Add(Instruction(CompanyA));
            await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        }

        await using (var context = Context())
        {
            var row = Instruction(CompanyA);
            context.Instructions.Attach(row);
            context.Entry(row).State = EntityState.Deleted;
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("silinmez", refusal.Message, StringComparison.Ordinal);
        }

        await using (var context = Context())
        {
            var line = new LoadingInstructionLineRow { CompanyId = CompanyA, InstructionId = Guid.NewGuid(), LineNo = 1, LineId = Guid.NewGuid(),
                SourceOrderId = Guid.NewGuid(), SourceOrderLineId = Guid.NewGuid(), ProductId = Guid.NewGuid(), UnitId = Guid.NewGuid(), Instructed = 1m };
            context.Lines.Attach(line);
            line.Loaded = 1m; // allowed
            line.ProductId = Guid.NewGuid(); // not allowed: identity never moves
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("izinli alan", refusal.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task An_instruction_cancel_mark_is_written_once_with_the_cancel_and_never_rewritten_or_cleared()
    {
        // F-020: the cancel writes the status, the stamp and the three marks from empty. The guard lets that row through and reaches the
        // next one: the refusal that comes back is the weighing delete, not the instruction (no connection is opened).
        await using (var context = Context())
        {
            var row = Instruction(CompanyA);
            context.Instructions.Attach(row);
            Cancel(row);
            var weighing = Weighing();
            context.Weighings.Attach(weighing);
            context.Entry(weighing).State = EntityState.Deleted;
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("silinmez", refusal.Message, StringComparison.Ordinal);
        }

        // Control for the case above: the instruction is checked before the weighing, so an instruction refusal wins.
        await using (var context = Context())
        {
            var row = Instruction(CompanyA);
            context.Instructions.Attach(row);
            Cancel(row);
            row.CreatedBy = "SENTETIK-other"; // not allowed: identity never moves
            var weighing = Weighing();
            context.Weighings.Attach(weighing);
            context.Entry(weighing).State = EntityState.Deleted;
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("izinli alan", refusal.Message, StringComparison.Ordinal);
        }

        // A mark that is already set is never rewritten or cleared.
        foreach (var change in new Action<LoadingInstructionRow>[]
                 {
                     row => row.CancelReason = "SENTETIK-other", row => row.CancelledBy = "SENTETIK-other",
                     row => row.CancelledAtUtc = row.CancelledAtUtc!.Value.AddMinutes(1), row => row.CancelReason = null,
                     row => row.CancelledBy = null, row => row.CancelledAtUtc = null,
                 })
        {
            await using var context = Context();
            var row = Instruction(CompanyA);
            Cancel(row);
            context.Instructions.Attach(row);
            change(row);
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            Assert.Contains("bir kez yazılır", refusal.Message, StringComparison.Ordinal);
        }

        static void Cancel(LoadingInstructionRow row)
        {
            row.Status = 3;
            row.UpdatedAtUtc = row.UpdatedAtUtc.AddMinutes(1);
            row.CancelledBy = "SENTETIK";
            row.CancelledAtUtc = row.UpdatedAtUtc;
            row.CancelReason = "SENTETIK";
        }
    }

    [Fact]
    public void The_shell_declarations_are_published_and_bound_to_the_manifest_names()
    {
        var provider = new LogisticsShellCapabilityProvider();
        var declarations = provider.GetDeclarations().Where(item =>
            !item.CapabilityId.StartsWith("logistics.subcontract-deliveries.", StringComparison.Ordinal)).ToList();
        Assert.Equal("1.17", provider.ContractVersion);
        Assert.Equal(19, declarations.Count);
        Assert.All(declarations, declaration => Assert.Equal(
            declaration.CapabilityId is not (LogisticsShellCapabilityProvider.PlanExcessPrepareCapabilityId
                or LogisticsShellCapabilityProvider.PlanExcessApproveCapabilityId), declaration.ImplementationAvailable));
        var excessPrepare = Assert.Single(declarations, item => item.CapabilityId == LogisticsShellCapabilityProvider.PlanExcessPrepareCapabilityId);
        Assert.Equal(LogisticsShellCapabilityProvider.DetailCapabilityId, excessPrepare.ParentCapabilityId);
        Assert.Equal([LogisticsPermissionManifestV1.InstructionsRead, LogisticsPermissionManifestV1.LoadsRecord], excessPrepare.RequiredPermissions);
        Assert.Equal(
            [
                ("logistics.customer-return.work-decision", "/onaylarim/logistics.customer-return.v1/:approvalId", LogisticsPermissionManifestV1.CustomerReturnsDecision),
                ("logistics.dispatch-note.work-decision", "/onaylarim/logistics.dispatch-note.v1/:approvalId", LogisticsPermissionManifestV1.DispatchNotesApprove),
                ("logistics.instructions.create", "/lojistik/yukleme-talimatlari/yeni", LogisticsPermissionManifestV1.InstructionsCreate),
                ("logistics.instructions.detail", "/lojistik/yukleme-talimatlari/:instructionId", LogisticsPermissionManifestV1.InstructionsRead),
                ("logistics.instructions.list", "/lojistik/yukleme-talimatlari", LogisticsPermissionManifestV1.InstructionsRead),
                // AT-025: the operations work list's two separate sections, each behind its own read name.
                ("logistics.operations-work.purchase", "/lojistik/operasyon-isleri/satinalma", LogisticsPermissionManifestV1.OperationsPurchaseWorkRead),
                ("logistics.operations-work.sales", "/lojistik/operasyon-isleri/satis", LogisticsPermissionManifestV1.OperationsSalesWorkRead),
                ("logistics.plan-excess.work-decision", "/onaylarim/logistics.plan-excess.v1/:approvalId", LogisticsPermissionManifestV1.ShipmentPlanExcessApprove),
                ("logistics.shipments.plan-excess.approve", "/lojistik/plan-ustu-sevk-onay", LogisticsPermissionManifestV1.ShipmentPlanExcessApprove),
                ("logistics.transfer-departures.record", "/lojistik/transfer-cikislari", LogisticsPermissionManifestV1.TransferDeparturesRecord),
                ("logistics.weighing-difference.work-decision", "/onaylarim/logistics.weighing-difference.v1/:approvalId", LogisticsPermissionManifestV1.WeighingDifferencesApprove),
            ],
            declarations.Where(declaration => declaration.ParentCapabilityId is null)
                .Select(declaration => (declaration.CapabilityId, declaration.RoutePath, declaration.RequiredPermissions.Single()))
                .OrderBy(item => item.CapabilityId, StringComparer.Ordinal).ToArray());
        Assert.Equal(24, LogisticsPermissionManifestV1.Names.Count);
        Assert.Equal("logistics.shipments.record", LogisticsPermissionManifestV1.ShipmentsRecord);
        Assert.Equal("logistics.deliveries.record", LogisticsPermissionManifestV1.DeliveriesRecord);
        Assert.Equal(24, LogisticsPermissionManifestV1.Names.Distinct(StringComparer.Ordinal).Count());
        // The native detail commands remain unchanged. Only approve has an additional, published purpose route.
        Assert.Equal("logistics.dispatch-notes.create", LogisticsPermissionManifestV1.DispatchNotesCreate);
        Assert.Equal("logistics.dispatch-notes.approve", LogisticsPermissionManifestV1.DispatchNotesApprove);
        Assert.Equal("logistics.dispatch-notes.cancel", LogisticsPermissionManifestV1.DispatchNotesCancel);
        foreach (var name in new[] { LogisticsPermissionManifestV1.DispatchNotesCreate, LogisticsPermissionManifestV1.DispatchNotesApprove,
                     LogisticsPermissionManifestV1.DispatchNotesCancel })
        {
            Assert.Contains(name, LogisticsPermissionManifestV1.Names);
            if (name == LogisticsPermissionManifestV1.DispatchNotesApprove)
            {
                var purpose = Assert.Single(declarations, declaration => declaration.RequiredPermissions.Contains(name));
                Assert.Equal(LogisticsShellCapabilityProvider.DispatchNoteWorkDecisionCapabilityId, purpose.CapabilityId);
                Assert.True(purpose.ImplementationAvailable); Assert.Null(purpose.ParentCapabilityId);
            }
            else Assert.DoesNotContain(declarations, declaration => declaration.RequiredPermissions.Contains(name));
        }
        // AT-053 remains a server command; LOJ-D22 adds a distinct paired customer-return detail control.
        Assert.Equal("logistics.weighings.record", LogisticsPermissionManifestV1.WeighingsRecord);
        Assert.Equal(LogisticsShellCapabilityProvider.CustomerReturnsWeighingRecordCapabilityId,
            Assert.Single(declarations, declaration => declaration.RequiredPermissions.Contains(LogisticsPermissionManifestV1.WeighingsRecord)).CapabilityId);
        // Master v3 §27.8: L-02 is the instruction list, L-03 the new/edit workspace; the detail is a view of one L-02 row.
        Assert.Equal(
            [
                ("logistics.customer-return.work-decision", "L-CUSTOMER-RETURN-WORK-DECISION"),
                ("logistics.customer-returns.approve", "L-02-DETAIL"),
                ("logistics.customer-returns.read", "L-02-DETAIL"),
                ("logistics.customer-returns.record-weighing", "L-02-DETAIL"),
                ("logistics.customer-returns.reject", "L-02-DETAIL"),
                ("logistics.customer-returns.request", "L-02-DETAIL"),
                ("logistics.deliveries.record", "L-02-DETAIL"),
                ("logistics.dispatch-note.work-decision", "L-DISPATCH-NOTE-WORK-DECISION"),
                ("logistics.instructions.create", "L-03"),
                ("logistics.instructions.detail", "L-02-DETAIL"),
                ("logistics.instructions.list", "L-02"),
                ("logistics.operations-work.purchase", "L-09"),
                ("logistics.operations-work.sales", "L-01"),
                ("logistics.plan-excess.work-decision", "L-PLAN-EXCESS-WORK-DECISION"),
                ("logistics.shipments.plan-excess.approve", "L-PLAN-EXCESS-APPROVE"),
                ("logistics.shipments.plan-excess.prepare", "L-02-DETAIL"),
                ("logistics.shipments.record", "L-02-DETAIL"),
                ("logistics.transfer-departures.record", "STK-S8-DEPARTURE"),
                ("logistics.weighing-difference.work-decision", "L-WEIGHING-DIFFERENCE-WORK-DECISION"),
            ],
            declarations.OrderBy(declaration => declaration.CapabilityId, StringComparer.Ordinal)
                .Select(declaration => (declaration.CapabilityId, declaration.ScreenId)).ToArray());
        var shipment = declarations.Single(item => item.CapabilityId == LogisticsShellCapabilityProvider.ShipmentCapabilityId);
        Assert.Equal(LogisticsShellCapabilityProvider.DetailCapabilityId, shipment.ParentCapabilityId);
        Assert.Equal([LogisticsPermissionManifestV1.InstructionsRead, LogisticsPermissionManifestV1.ShipmentsRecord,
            ErpPermissions.InventoryPhysicalAllocationWrite], shipment.RequiredPermissions);
        var delivery = declarations.Single(item => item.CapabilityId == LogisticsShellCapabilityProvider.DeliveryCapabilityId);
        Assert.Equal(LogisticsShellCapabilityProvider.DetailCapabilityId, delivery.ParentCapabilityId);
        Assert.Equal([LogisticsPermissionManifestV1.InstructionsRead, LogisticsPermissionManifestV1.DeliveriesRecord],
            delivery.RequiredPermissions);
        var customerReturnRead = declarations.Single(item =>
            item.CapabilityId == LogisticsShellCapabilityProvider.CustomerReturnsReadCapabilityId);
        Assert.Equal(LogisticsShellCapabilityProvider.DetailCapabilityId, customerReturnRead.ParentCapabilityId);
        Assert.Equal([LogisticsPermissionManifestV1.InstructionsRead, LogisticsPermissionManifestV1.CustomerReturnsRead],
            customerReturnRead.RequiredPermissions);
        var customerReturnRequest = declarations.Single(item =>
            item.CapabilityId == LogisticsShellCapabilityProvider.CustomerReturnsRequestCapabilityId);
        Assert.Equal(LogisticsShellCapabilityProvider.DetailCapabilityId, customerReturnRequest.ParentCapabilityId);
        Assert.Equal([LogisticsPermissionManifestV1.InstructionsRead, LogisticsPermissionManifestV1.CustomerReturnsRead,
            LogisticsPermissionManifestV1.CustomerReturnsRequest], customerReturnRequest.RequiredPermissions);
        var customerReturnApprove = declarations.Single(item =>
            item.CapabilityId == LogisticsShellCapabilityProvider.CustomerReturnsApproveCapabilityId);
        Assert.Equal(LogisticsShellCapabilityProvider.DetailCapabilityId, customerReturnApprove.ParentCapabilityId);
        Assert.Equal([LogisticsPermissionManifestV1.InstructionsRead, LogisticsPermissionManifestV1.CustomerReturnsRead,
            LogisticsPermissionManifestV1.CustomerReturnsDecision, ErpPermissions.InventoryPhysicalAllocationWrite],
            customerReturnApprove.RequiredPermissions);
        var customerReturnReject = declarations.Single(item =>
            item.CapabilityId == LogisticsShellCapabilityProvider.CustomerReturnsRejectCapabilityId);
        Assert.Equal(LogisticsShellCapabilityProvider.DetailCapabilityId, customerReturnReject.ParentCapabilityId);
        Assert.Equal([LogisticsPermissionManifestV1.InstructionsRead, LogisticsPermissionManifestV1.CustomerReturnsRead,
            LogisticsPermissionManifestV1.CustomerReturnsDecision], customerReturnReject.RequiredPermissions);
    }

    private static LoadingInstructionRow Instruction(Guid company) => new()
    {
        Id = Guid.NewGuid(), CompanyId = company, CustomerPartyId = Guid.NewGuid(), CompanyAccountId = Guid.NewGuid(), Status = 1, Version = 1,
        EffectiveOn = new DateOnly(2026, 9, 19), CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow, CreatedBy = "SENTETIK", CorrelationId = "SENTETIK",
    };

    private static LogisticsDbContext Context(bool resolved = true)
    {
        var company = new CompanyContext();
        if (resolved)
        {
            company.Set(CompanyA);
        }

        return new LogisticsDbContext(new DbContextOptionsBuilder<LogisticsDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company);
    }
}
