using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddInventoryBaseUnitAllocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AllocationChanges_Allocations_CompanyId_SourceAllocationId",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropForeignKey(
                name: "FK_AllocationChanges_Allocations_CompanyId_TargetAllocationId",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropForeignKey(
                name: "FK_AllocationChanges_Labels_CompanyId_SourceLabelId",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropForeignKey(
                name: "FK_AllocationChanges_Labels_CompanyId_TargetLabelId",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropForeignKey(
                name: "FK_Allocations_Labels_CompanyId_LabelId",
                schema: "inventory",
                table: "Allocations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Allocations_Quantity",
                schema: "inventory",
                table: "Allocations");

            migrationBuilder.DropIndex(
                name: "IX_AllocationChanges_CompanyId_SourceLabelId",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropIndex(
                name: "IX_AllocationChanges_CompanyId_TargetLabelId",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropIndex(
                name: "IX_AllocationChanges_Target",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AllocationChanges_Kind",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AllocationChanges_State",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.AlterColumn<decimal>(
                name: "RemainingKg",
                schema: "inventory",
                table: "Allocations",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<decimal>(
                name: "AllocatedKg",
                schema: "inventory",
                table: "Allocations",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AddColumn<decimal>(
                name: "AllocatedBaseQuantity",
                schema: "inventory",
                table: "Allocations",
                type: "decimal(38,18)",
                precision: 38,
                scale: 18,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuantityKind",
                schema: "inventory",
                table: "Allocations",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "QuantityScale",
                schema: "inventory",
                table: "Allocations",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "RemainingBaseQuantity",
                schema: "inventory",
                table: "Allocations",
                type: "decimal(38,18)",
                precision: 38,
                scale: 18,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitId",
                schema: "inventory",
                table: "Allocations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitProfileId",
                schema: "inventory",
                table: "Allocations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "Allocations",
                type: "bigint",
                nullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "TargetRemainingKg",
                schema: "inventory",
                table: "AllocationChanges",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<decimal>(
                name: "SourceRemainingKg",
                schema: "inventory",
                table: "AllocationChanges",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AddColumn<int>(
                name: "QuantityKind",
                schema: "inventory",
                table: "AllocationChanges",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "QuantityScale",
                schema: "inventory",
                table: "AllocationChanges",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SourceRemainingBaseQuantity",
                schema: "inventory",
                table: "AllocationChanges",
                type: "decimal(38,18)",
                precision: 38,
                scale: 18,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TargetRemainingBaseQuantity",
                schema: "inventory",
                table: "AllocationChanges",
                type: "decimal(38,18)",
                precision: 38,
                scale: 18,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitId",
                schema: "inventory",
                table: "AllocationChanges",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitProfileId",
                schema: "inventory",
                table: "AllocationChanges",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "AllocationChanges",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Allocations_CompanyId_Id_QuantityKind",
                schema: "inventory",
                table: "Allocations",
                columns: new[] { "CompanyId", "Id", "QuantityKind" });

            migrationBuilder.CreateIndex(
                name: "IX_Allocations_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "Allocations",
                columns: new[] { "CompanyId", "LabelId", "QuantityKind" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Allocations_Quantity",
                schema: "inventory",
                table: "Allocations",
                sql: "([QuantityKind] = 1 AND [AllocatedKg] IS NOT NULL AND [RemainingKg] IS NOT NULL AND [AllocatedKg] > 0 AND [RemainingKg] >= 0 AND [RemainingKg] <= [AllocatedKg] AND (([Status] = 1 AND [RemainingKg] > 0) OR ([Status] IN (2, 3) AND [RemainingKg] = 0)) AND [AllocatedBaseQuantity] IS NULL AND [RemainingBaseQuantity] IS NULL AND [UnitId] IS NULL AND [UnitProfileId] IS NULL AND [UnitProfileVersion] IS NULL AND [QuantityScale] IS NULL) OR ([QuantityKind] = 2 AND [AllocatedKg] IS NULL AND [RemainingKg] IS NULL AND [ReleasedKg] IS NULL AND [AllocatedPieces] IS NULL AND [RemainingPieces] IS NULL AND [AllocatedBaseQuantity] IS NOT NULL AND [RemainingBaseQuantity] IS NOT NULL AND [AllocatedBaseQuantity] > 0 AND [RemainingBaseQuantity] >= 0 AND [RemainingBaseQuantity] <= [AllocatedBaseQuantity] AND (([Status] = 1 AND [RemainingBaseQuantity] > 0) OR ([Status] IN (2, 3) AND [RemainingBaseQuantity] = 0)) AND [IsSubstitute] = 0 AND [DemandKind] IS NOT NULL AND [DemandKind] = 'sales.order-line' AND [UnitId] IS NOT NULL AND [UnitId] <> '00000000-0000-0000-0000-000000000000' AND [UnitProfileId] IS NOT NULL AND [UnitProfileId] <> '00000000-0000-0000-0000-000000000000' AND [UnitProfileVersion] IS NOT NULL AND [UnitProfileVersion] > 0 AND [QuantityScale] IS NOT NULL AND [QuantityScale] BETWEEN 0 AND 28 AND ROUND([AllocatedBaseQuantity], [QuantityScale]) = [AllocatedBaseQuantity] AND ROUND([RemainingBaseQuantity], [QuantityScale]) = [RemainingBaseQuantity])");

            migrationBuilder.CreateIndex(
                name: "IX_AllocationChanges_CompanyId_SourceAllocationId_QuantityKind",
                schema: "inventory",
                table: "AllocationChanges",
                columns: new[] { "CompanyId", "SourceAllocationId", "QuantityKind" });

            migrationBuilder.CreateIndex(
                name: "IX_AllocationChanges_CompanyId_SourceLabelId_QuantityKind",
                schema: "inventory",
                table: "AllocationChanges",
                columns: new[] { "CompanyId", "SourceLabelId", "QuantityKind" });

            migrationBuilder.CreateIndex(
                name: "IX_AllocationChanges_CompanyId_TargetLabelId_QuantityKind",
                schema: "inventory",
                table: "AllocationChanges",
                columns: new[] { "CompanyId", "TargetLabelId", "QuantityKind" });

            migrationBuilder.CreateIndex(
                name: "IX_AllocationChanges_Target",
                schema: "inventory",
                table: "AllocationChanges",
                columns: new[] { "CompanyId", "TargetAllocationId", "QuantityKind" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_AllocationChanges_Kind",
                schema: "inventory",
                table: "AllocationChanges",
                sql: "([Kind] = 1 AND [SourceAllocationId] = [TargetAllocationId] AND [SourceLabelId] = [TargetLabelId] AND (([QuantityKind] = 1 AND [TargetRemainingKg] <> [SourceRemainingKg]) OR ([QuantityKind] = 2 AND [TargetRemainingBaseQuantity] <> [SourceRemainingBaseQuantity]))) OR ([Kind] = 2 AND [SourceAllocationId] <> [TargetAllocationId] AND [SourceLabelId] <> [TargetLabelId])");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AllocationChanges_State",
                schema: "inventory",
                table: "AllocationChanges",
                sql: "[SourceVersion] >= 1 AND (([QuantityKind] = 1 AND [SourceRemainingKg] IS NOT NULL AND [TargetRemainingKg] IS NOT NULL AND [SourceRemainingKg] > 0 AND [TargetRemainingKg] > 0 AND [SourceRemainingBaseQuantity] IS NULL AND [TargetRemainingBaseQuantity] IS NULL AND [UnitId] IS NULL AND [UnitProfileId] IS NULL AND [UnitProfileVersion] IS NULL AND [QuantityScale] IS NULL) OR ([QuantityKind] = 2 AND [SourceRemainingKg] IS NULL AND [TargetRemainingKg] IS NULL AND [SourceRemainingBaseQuantity] IS NOT NULL AND [TargetRemainingBaseQuantity] IS NOT NULL AND [SourceRemainingBaseQuantity] > 0 AND [TargetRemainingBaseQuantity] > 0 AND [UnitId] IS NOT NULL AND [UnitId] <> '00000000-0000-0000-0000-000000000000' AND [UnitProfileId] IS NOT NULL AND [UnitProfileId] <> '00000000-0000-0000-0000-000000000000' AND [UnitProfileVersion] IS NOT NULL AND [UnitProfileVersion] > 0 AND [QuantityScale] IS NOT NULL AND [QuantityScale] BETWEEN 0 AND 28 AND ROUND([SourceRemainingBaseQuantity], [QuantityScale]) = [SourceRemainingBaseQuantity] AND ROUND([TargetRemainingBaseQuantity], [QuantityScale]) = [TargetRemainingBaseQuantity]))");

            migrationBuilder.AddForeignKey(
                name: "FK_AllocationChanges_Allocations_CompanyId_SourceAllocationId_QuantityKind",
                schema: "inventory",
                table: "AllocationChanges",
                columns: new[] { "CompanyId", "SourceAllocationId", "QuantityKind" },
                principalSchema: "inventory",
                principalTable: "Allocations",
                principalColumns: new[] { "CompanyId", "Id", "QuantityKind" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AllocationChanges_Allocations_CompanyId_TargetAllocationId_QuantityKind",
                schema: "inventory",
                table: "AllocationChanges",
                columns: new[] { "CompanyId", "TargetAllocationId", "QuantityKind" },
                principalSchema: "inventory",
                principalTable: "Allocations",
                principalColumns: new[] { "CompanyId", "Id", "QuantityKind" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AllocationChanges_Labels_CompanyId_SourceLabelId_QuantityKind",
                schema: "inventory",
                table: "AllocationChanges",
                columns: new[] { "CompanyId", "SourceLabelId", "QuantityKind" },
                principalSchema: "inventory",
                principalTable: "Labels",
                principalColumns: new[] { "CompanyId", "Id", "StockQuantityKind" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AllocationChanges_Labels_CompanyId_TargetLabelId_QuantityKind",
                schema: "inventory",
                table: "AllocationChanges",
                columns: new[] { "CompanyId", "TargetLabelId", "QuantityKind" },
                principalSchema: "inventory",
                principalTable: "Labels",
                principalColumns: new[] { "CompanyId", "Id", "StockQuantityKind" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Allocations_Labels_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "Allocations",
                columns: new[] { "CompanyId", "LabelId", "QuantityKind" },
                principalSchema: "inventory",
                principalTable: "Labels",
                principalColumns: new[] { "CompanyId", "Id", "StockQuantityKind" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [inventory].[Allocations] WITH (UPDLOCK, HOLDLOCK) WHERE [QuantityKind] <> 1 OR [AllocatedKg] IS NULL OR [RemainingKg] IS NULL OR [AllocatedBaseQuantity] IS NOT NULL OR [RemainingBaseQuantity] IS NOT NULL OR [UnitId] IS NOT NULL OR [UnitProfileId] IS NOT NULL OR [UnitProfileVersion] IS NOT NULL OR [QuantityScale] IS NOT NULL)
                OR EXISTS (SELECT 1 FROM [inventory].[AllocationChanges] WITH (UPDLOCK, HOLDLOCK) WHERE [QuantityKind] <> 1 OR [SourceRemainingKg] IS NULL OR [TargetRemainingKg] IS NULL OR [SourceRemainingBaseQuantity] IS NOT NULL OR [TargetRemainingBaseQuantity] IS NOT NULL OR [UnitId] IS NOT NULL OR [UnitProfileId] IS NOT NULL OR [UnitProfileVersion] IS NOT NULL OR [QuantityScale] IS NOT NULL)
                BEGIN
                    THROW 52378, 'AddInventoryBaseUnitAllocations is not rolled back while protected history exists (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_AllocationChanges_Allocations_CompanyId_SourceAllocationId_QuantityKind",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropForeignKey(
                name: "FK_AllocationChanges_Allocations_CompanyId_TargetAllocationId_QuantityKind",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropForeignKey(
                name: "FK_AllocationChanges_Labels_CompanyId_SourceLabelId_QuantityKind",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropForeignKey(
                name: "FK_AllocationChanges_Labels_CompanyId_TargetLabelId_QuantityKind",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropForeignKey(
                name: "FK_Allocations_Labels_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "Allocations");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Allocations_CompanyId_Id_QuantityKind",
                schema: "inventory",
                table: "Allocations");

            migrationBuilder.DropIndex(
                name: "IX_Allocations_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "Allocations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Allocations_Quantity",
                schema: "inventory",
                table: "Allocations");

            migrationBuilder.DropIndex(
                name: "IX_AllocationChanges_CompanyId_SourceAllocationId_QuantityKind",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropIndex(
                name: "IX_AllocationChanges_CompanyId_SourceLabelId_QuantityKind",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropIndex(
                name: "IX_AllocationChanges_CompanyId_TargetLabelId_QuantityKind",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropIndex(
                name: "IX_AllocationChanges_Target",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AllocationChanges_Kind",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AllocationChanges_State",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropColumn(
                name: "AllocatedBaseQuantity",
                schema: "inventory",
                table: "Allocations");

            migrationBuilder.DropColumn(
                name: "QuantityKind",
                schema: "inventory",
                table: "Allocations");

            migrationBuilder.DropColumn(
                name: "QuantityScale",
                schema: "inventory",
                table: "Allocations");

            migrationBuilder.DropColumn(
                name: "RemainingBaseQuantity",
                schema: "inventory",
                table: "Allocations");

            migrationBuilder.DropColumn(
                name: "UnitId",
                schema: "inventory",
                table: "Allocations");

            migrationBuilder.DropColumn(
                name: "UnitProfileId",
                schema: "inventory",
                table: "Allocations");

            migrationBuilder.DropColumn(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "Allocations");

            migrationBuilder.DropColumn(
                name: "QuantityKind",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropColumn(
                name: "QuantityScale",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropColumn(
                name: "SourceRemainingBaseQuantity",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropColumn(
                name: "TargetRemainingBaseQuantity",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropColumn(
                name: "UnitId",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropColumn(
                name: "UnitProfileId",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.DropColumn(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "AllocationChanges");

            migrationBuilder.AlterColumn<decimal>(
                name: "RemainingKg",
                schema: "inventory",
                table: "Allocations",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "AllocatedKg",
                schema: "inventory",
                table: "Allocations",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "TargetRemainingKg",
                schema: "inventory",
                table: "AllocationChanges",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "SourceRemainingKg",
                schema: "inventory",
                table: "AllocationChanges",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Allocations_Quantity",
                schema: "inventory",
                table: "Allocations",
                sql: "[AllocatedKg] > 0 AND [RemainingKg] >= 0 AND [RemainingKg] <= [AllocatedKg] AND (([Status] = 1 AND [RemainingKg] > 0) OR ([Status] IN (2, 3) AND [RemainingKg] = 0))");

            migrationBuilder.CreateIndex(
                name: "IX_AllocationChanges_CompanyId_SourceLabelId",
                schema: "inventory",
                table: "AllocationChanges",
                columns: new[] { "CompanyId", "SourceLabelId" });

            migrationBuilder.CreateIndex(
                name: "IX_AllocationChanges_CompanyId_TargetLabelId",
                schema: "inventory",
                table: "AllocationChanges",
                columns: new[] { "CompanyId", "TargetLabelId" });

            migrationBuilder.CreateIndex(
                name: "IX_AllocationChanges_Target",
                schema: "inventory",
                table: "AllocationChanges",
                columns: new[] { "CompanyId", "TargetAllocationId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_AllocationChanges_Kind",
                schema: "inventory",
                table: "AllocationChanges",
                sql: "([Kind] = 1 AND [SourceAllocationId] = [TargetAllocationId] AND [SourceLabelId] = [TargetLabelId] AND [TargetRemainingKg] <> [SourceRemainingKg]) OR ([Kind] = 2 AND [SourceAllocationId] <> [TargetAllocationId] AND [SourceLabelId] <> [TargetLabelId])");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AllocationChanges_State",
                schema: "inventory",
                table: "AllocationChanges",
                sql: "[SourceVersion] >= 1 AND [SourceRemainingKg] > 0 AND [TargetRemainingKg] > 0");

            migrationBuilder.AddForeignKey(
                name: "FK_AllocationChanges_Allocations_CompanyId_SourceAllocationId",
                schema: "inventory",
                table: "AllocationChanges",
                columns: new[] { "CompanyId", "SourceAllocationId" },
                principalSchema: "inventory",
                principalTable: "Allocations",
                principalColumns: new[] { "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AllocationChanges_Allocations_CompanyId_TargetAllocationId",
                schema: "inventory",
                table: "AllocationChanges",
                columns: new[] { "CompanyId", "TargetAllocationId" },
                principalSchema: "inventory",
                principalTable: "Allocations",
                principalColumns: new[] { "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AllocationChanges_Labels_CompanyId_SourceLabelId",
                schema: "inventory",
                table: "AllocationChanges",
                columns: new[] { "CompanyId", "SourceLabelId" },
                principalSchema: "inventory",
                principalTable: "Labels",
                principalColumns: new[] { "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AllocationChanges_Labels_CompanyId_TargetLabelId",
                schema: "inventory",
                table: "AllocationChanges",
                columns: new[] { "CompanyId", "TargetLabelId" },
                principalSchema: "inventory",
                principalTable: "Labels",
                principalColumns: new[] { "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Allocations_Labels_CompanyId_LabelId",
                schema: "inventory",
                table: "Allocations",
                columns: new[] { "CompanyId", "LabelId" },
                principalSchema: "inventory",
                principalTable: "Labels",
                principalColumns: new[] { "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }
    }
}
