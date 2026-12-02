using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BaseUnitTransferPhysicalLabelSplits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_LabelTransformationOutputs_PieceCount",
                schema: "inventory",
                table: "LabelTransformationOutputs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LabelTransformationOutputs_State",
                schema: "inventory",
                table: "LabelTransformationOutputs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LabelTransformationInputs_PieceCount",
                schema: "inventory",
                table: "LabelTransformationInputs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LabelTransformationInputs_State",
                schema: "inventory",
                table: "LabelTransformationInputs");

            migrationBuilder.AddColumn<long>(
                name: "PhysicalExpectedLabelVersion",
                schema: "inventory",
                table: "TransferDispatchLines",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PhysicalLabelId",
                schema: "inventory",
                table: "TransferDispatchLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SplitTransformationId",
                schema: "inventory",
                table: "TransferDispatchLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "QuantityKg",
                schema: "inventory",
                table: "LabelTransformationOutputs",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AddColumn<decimal>(
                name: "BaseQuantity",
                schema: "inventory",
                table: "LabelTransformationOutputs",
                type: "decimal(38,18)",
                precision: 38,
                scale: 18,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuantityKind",
                schema: "inventory",
                table: "LabelTransformationOutputs",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "QuantityScale",
                schema: "inventory",
                table: "LabelTransformationOutputs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitId",
                schema: "inventory",
                table: "LabelTransformationOutputs",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitProfileId",
                schema: "inventory",
                table: "LabelTransformationOutputs",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "LabelTransformationOutputs",
                type: "bigint",
                nullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "QuantityKg",
                schema: "inventory",
                table: "LabelTransformationInputs",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AddColumn<decimal>(
                name: "BaseQuantity",
                schema: "inventory",
                table: "LabelTransformationInputs",
                type: "decimal(38,18)",
                precision: 38,
                scale: 18,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuantityKind",
                schema: "inventory",
                table: "LabelTransformationInputs",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "QuantityScale",
                schema: "inventory",
                table: "LabelTransformationInputs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitId",
                schema: "inventory",
                table: "LabelTransformationInputs",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitProfileId",
                schema: "inventory",
                table: "LabelTransformationInputs",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "LabelTransformationInputs",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TransferDispatchLines_CompanyId_PhysicalLabelId",
                schema: "inventory",
                table: "TransferDispatchLines",
                columns: new[] { "CompanyId", "PhysicalLabelId" });

            migrationBuilder.CreateIndex(
                name: "IX_TransferDispatchLines_CompanyId_SplitTransformationId",
                schema: "inventory",
                table: "TransferDispatchLines",
                columns: new[] { "CompanyId", "SplitTransformationId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_TransferDispatchLines_PhysicalSplit",
                schema: "inventory",
                table: "TransferDispatchLines",
                sql: "([PhysicalLabelId] IS NULL AND [PhysicalExpectedLabelVersion] IS NULL AND [SplitTransformationId] IS NULL) OR ([QuantityKind]=2 AND [PhysicalLabelId] IS NOT NULL AND [PhysicalLabelId]<>'00000000-0000-0000-0000-000000000000' AND [PhysicalExpectedLabelVersion] IS NOT NULL AND [PhysicalExpectedLabelVersion]>=1 AND [SplitTransformationId] IS NOT NULL AND [SplitTransformationId]<>'00000000-0000-0000-0000-000000000000')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LabelTransformationOutputs_PieceCount",
                schema: "inventory",
                table: "LabelTransformationOutputs",
                sql: "([QuantityKind]=1 AND ([PieceCount] IS NULL OR [PieceCount] > 0)) OR ([QuantityKind]=2 AND [PieceCount] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LabelTransformationOutputs_State",
                schema: "inventory",
                table: "LabelTransformationOutputs",
                sql: "[LabelVersion] >= 1 AND (([QuantityKind]=1 AND [QuantityKg] IS NOT NULL AND [QuantityKg]>0 AND [BaseQuantity] IS NULL AND [UnitId] IS NULL AND [UnitProfileId] IS NULL AND [UnitProfileVersion] IS NULL AND [QuantityScale] IS NULL) OR ([QuantityKind]=2 AND [QuantityKg] IS NULL AND [BaseQuantity] IS NOT NULL AND [BaseQuantity]>0 AND [BaseQuantity]<100000000000000000000 AND [UnitId] IS NOT NULL AND [UnitId]<>'00000000-0000-0000-0000-000000000000' AND [UnitProfileId] IS NOT NULL AND [UnitProfileId]<>'00000000-0000-0000-0000-000000000000' AND [UnitProfileVersion] IS NOT NULL AND [UnitProfileVersion]>0 AND [QuantityScale] IS NOT NULL AND [QuantityScale] BETWEEN 0 AND 28 AND ROUND([BaseQuantity],[QuantityScale])=[BaseQuantity]))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LabelTransformationInputs_PieceCount",
                schema: "inventory",
                table: "LabelTransformationInputs",
                sql: "([QuantityKind]=1 AND ([PieceCount] IS NULL OR [PieceCount] > 0)) OR ([QuantityKind]=2 AND [PieceCount] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LabelTransformationInputs_State",
                schema: "inventory",
                table: "LabelTransformationInputs",
                sql: "[LabelVersion] >= 1 AND (([QuantityKind]=1 AND [QuantityKg] IS NOT NULL AND [QuantityKg]>0 AND [BaseQuantity] IS NULL AND [UnitId] IS NULL AND [UnitProfileId] IS NULL AND [UnitProfileVersion] IS NULL AND [QuantityScale] IS NULL) OR ([QuantityKind]=2 AND [QuantityKg] IS NULL AND [BaseQuantity] IS NOT NULL AND [BaseQuantity]>0 AND [BaseQuantity]<100000000000000000000 AND [UnitId] IS NOT NULL AND [UnitId]<>'00000000-0000-0000-0000-000000000000' AND [UnitProfileId] IS NOT NULL AND [UnitProfileId]<>'00000000-0000-0000-0000-000000000000' AND [UnitProfileVersion] IS NOT NULL AND [UnitProfileVersion]>0 AND [QuantityScale] IS NOT NULL AND [QuantityScale] BETWEEN 0 AND 28 AND ROUND([BaseQuantity],[QuantityScale])=[BaseQuantity]))");

            migrationBuilder.AddForeignKey(
                name: "FK_TransferDispatchLines_LabelTransformations_CompanyId_SplitTransformationId",
                schema: "inventory",
                table: "TransferDispatchLines",
                columns: new[] { "CompanyId", "SplitTransformationId" },
                principalSchema: "inventory",
                principalTable: "LabelTransformations",
                principalColumns: new[] { "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TransferDispatchLines_Labels_CompanyId_PhysicalLabelId",
                schema: "inventory",
                table: "TransferDispatchLines",
                columns: new[] { "CompanyId", "PhysicalLabelId" },
                principalSchema: "inventory",
                principalTable: "Labels",
                principalColumns: new[] { "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Typed physical genealogy and the retained child-dispatch identity cannot be represented by the old kilogram-only schema.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [inventory].[LabelTransformationInputs] WITH (UPDLOCK, HOLDLOCK) WHERE [QuantityKind] <> 1 OR [QuantityKg] IS NULL)
                    OR EXISTS (SELECT 1 FROM [inventory].[LabelTransformationOutputs] WITH (UPDLOCK, HOLDLOCK) WHERE [QuantityKind] <> 1 OR [QuantityKg] IS NULL)
                    OR EXISTS (SELECT 1 FROM [inventory].[TransferDispatchLines] WITH (UPDLOCK, HOLDLOCK)
                        WHERE [PhysicalLabelId] IS NOT NULL OR [PhysicalExpectedLabelVersion] IS NOT NULL OR [SplitTransformationId] IS NOT NULL)
                BEGIN
                    THROW 52381, 'Typed physical label genealogy or child dispatch evidence exists; BaseUnitTransferPhysicalLabelSplits requires a forward fix.', 1;
                END;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_TransferDispatchLines_LabelTransformations_CompanyId_SplitTransformationId",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropForeignKey(
                name: "FK_TransferDispatchLines_Labels_CompanyId_PhysicalLabelId",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropIndex(
                name: "IX_TransferDispatchLines_CompanyId_PhysicalLabelId",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropIndex(
                name: "IX_TransferDispatchLines_CompanyId_SplitTransformationId",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TransferDispatchLines_PhysicalSplit",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LabelTransformationOutputs_PieceCount",
                schema: "inventory",
                table: "LabelTransformationOutputs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LabelTransformationOutputs_State",
                schema: "inventory",
                table: "LabelTransformationOutputs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LabelTransformationInputs_PieceCount",
                schema: "inventory",
                table: "LabelTransformationInputs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LabelTransformationInputs_State",
                schema: "inventory",
                table: "LabelTransformationInputs");

            migrationBuilder.DropColumn(
                name: "PhysicalExpectedLabelVersion",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropColumn(
                name: "PhysicalLabelId",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropColumn(
                name: "SplitTransformationId",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropColumn(
                name: "BaseQuantity",
                schema: "inventory",
                table: "LabelTransformationOutputs");

            migrationBuilder.DropColumn(
                name: "QuantityKind",
                schema: "inventory",
                table: "LabelTransformationOutputs");

            migrationBuilder.DropColumn(
                name: "QuantityScale",
                schema: "inventory",
                table: "LabelTransformationOutputs");

            migrationBuilder.DropColumn(
                name: "UnitId",
                schema: "inventory",
                table: "LabelTransformationOutputs");

            migrationBuilder.DropColumn(
                name: "UnitProfileId",
                schema: "inventory",
                table: "LabelTransformationOutputs");

            migrationBuilder.DropColumn(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "LabelTransformationOutputs");

            migrationBuilder.DropColumn(
                name: "BaseQuantity",
                schema: "inventory",
                table: "LabelTransformationInputs");

            migrationBuilder.DropColumn(
                name: "QuantityKind",
                schema: "inventory",
                table: "LabelTransformationInputs");

            migrationBuilder.DropColumn(
                name: "QuantityScale",
                schema: "inventory",
                table: "LabelTransformationInputs");

            migrationBuilder.DropColumn(
                name: "UnitId",
                schema: "inventory",
                table: "LabelTransformationInputs");

            migrationBuilder.DropColumn(
                name: "UnitProfileId",
                schema: "inventory",
                table: "LabelTransformationInputs");

            migrationBuilder.DropColumn(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "LabelTransformationInputs");

            migrationBuilder.AlterColumn<decimal>(
                name: "QuantityKg",
                schema: "inventory",
                table: "LabelTransformationOutputs",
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
                name: "QuantityKg",
                schema: "inventory",
                table: "LabelTransformationInputs",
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
                name: "CK_LabelTransformationOutputs_PieceCount",
                schema: "inventory",
                table: "LabelTransformationOutputs",
                sql: "[PieceCount] IS NULL OR [PieceCount] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LabelTransformationOutputs_State",
                schema: "inventory",
                table: "LabelTransformationOutputs",
                sql: "[LabelVersion] >= 1 AND [QuantityKg] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LabelTransformationInputs_PieceCount",
                schema: "inventory",
                table: "LabelTransformationInputs",
                sql: "[PieceCount] IS NULL OR [PieceCount] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LabelTransformationInputs_State",
                schema: "inventory",
                table: "LabelTransformationInputs",
                sql: "[LabelVersion] >= 1 AND [QuantityKg] > 0");
        }
    }
}
