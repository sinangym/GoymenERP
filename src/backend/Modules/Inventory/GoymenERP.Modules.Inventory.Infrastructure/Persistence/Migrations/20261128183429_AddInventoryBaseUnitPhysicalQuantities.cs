using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddInventoryBaseUnitPhysicalQuantities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Balances_Labels_CompanyId_LabelId",
                schema: "inventory",
                table: "Balances");

            migrationBuilder.DropForeignKey(
                name: "FK_MovementLines_Labels_CompanyId_LabelId",
                schema: "inventory",
                table: "MovementLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MovementLines_Quantity",
                schema: "inventory",
                table: "MovementLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExactCostPools_State",
                schema: "inventory",
                table: "ExactCostPools");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Balances_Quantity",
                schema: "inventory",
                table: "Balances");

            migrationBuilder.AlterColumn<decimal>(
                name: "QuantityKg",
                schema: "inventory",
                table: "MovementLines",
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
                table: "MovementLines",
                type: "decimal(38,18)",
                precision: 38,
                scale: 18,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuantityKind",
                schema: "inventory",
                table: "MovementLines",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "QuantityScale",
                schema: "inventory",
                table: "MovementLines",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitId",
                schema: "inventory",
                table: "MovementLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitProfileId",
                schema: "inventory",
                table: "MovementLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "MovementLines",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "BaseAmount",
                schema: "inventory",
                table: "MovementCostStamps",
                type: "decimal(38,18)",
                precision: 38,
                scale: 18,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "BaseLedgerVersion",
                schema: "inventory",
                table: "MovementCostStamps",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "BaseUnitCost",
                schema: "inventory",
                table: "MovementCostStamps",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuantityKind",
                schema: "inventory",
                table: "MovementCostStamps",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "StockQuantityKind",
                schema: "inventory",
                table: "Labels",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "StockQuantityScale",
                schema: "inventory",
                table: "Labels",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "StockUnitId",
                schema: "inventory",
                table: "Labels",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "StockUnitProfileId",
                schema: "inventory",
                table: "Labels",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "StockUnitProfileVersion",
                schema: "inventory",
                table: "Labels",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AverageCostPerBaseUnit",
                schema: "inventory",
                table: "ExactCostPools",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuantityKind",
                schema: "inventory",
                table: "ExactCostPools",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "QuantityScale",
                schema: "inventory",
                table: "ExactCostPools",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitId",
                schema: "inventory",
                table: "ExactCostPools",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitProfileId",
                schema: "inventory",
                table: "ExactCostPools",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "ExactCostPools",
                type: "bigint",
                nullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "QuantityKg",
                schema: "inventory",
                table: "Balances",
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
                table: "Balances",
                type: "decimal(38,18)",
                precision: 38,
                scale: 18,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuantityKind",
                schema: "inventory",
                table: "Balances",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "QuantityScale",
                schema: "inventory",
                table: "Balances",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitId",
                schema: "inventory",
                table: "Balances",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitProfileId",
                schema: "inventory",
                table: "Balances",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "Balances",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Labels_CompanyId_Id_StockQuantityKind",
                schema: "inventory",
                table: "Labels",
                columns: new[] { "CompanyId", "Id", "StockQuantityKind" });

            migrationBuilder.CreateIndex(
                name: "IX_MovementLines_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "MovementLines",
                columns: new[] { "CompanyId", "LabelId", "QuantityKind" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_MovementLines_Quantity",
                schema: "inventory",
                table: "MovementLines",
                sql: "([QuantityKind] = 1 AND [QuantityKg] IS NOT NULL AND [QuantityKg] > 0 AND [BaseQuantity] IS NULL AND [UnitId] IS NULL AND [UnitProfileId] IS NULL AND [UnitProfileVersion] IS NULL AND [QuantityScale] IS NULL) OR ([QuantityKind] = 2 AND [QuantityKg] IS NULL AND [PieceCount] IS NULL AND [BaseQuantity] IS NOT NULL AND [BaseQuantity] > 0 AND [UnitId] IS NOT NULL AND [UnitId] <> '00000000-0000-0000-0000-000000000000' AND [UnitProfileId] IS NOT NULL AND [UnitProfileId] <> '00000000-0000-0000-0000-000000000000' AND [UnitProfileVersion] IS NOT NULL AND [UnitProfileVersion] > 0 AND [QuantityScale] IS NOT NULL AND [QuantityScale] BETWEEN 0 AND 28 AND ROUND([BaseQuantity], [QuantityScale]) = [BaseQuantity])");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MovementCostStamps_BaseUnit",
                schema: "inventory",
                table: "MovementCostStamps",
                sql: "([QuantityKind] = 1 AND [BaseUnitCost] IS NULL AND [BaseAmount] IS NULL AND [BaseLedgerVersion] IS NULL) OR ([QuantityKind] = 2 AND [Status] = 2 AND [UnitCostPerKg] IS NULL AND [Amount] IS NULL AND [UnitCostRatioJson] IS NULL AND (([BaseUnitCost] IS NULL AND [BaseAmount] IS NULL AND [BaseLedgerVersion] IS NULL) OR ([BaseUnitCost] >= 0 AND [BaseUnitCost] IS NOT NULL AND [BaseAmount] >= 0 AND [BaseAmount] IS NOT NULL AND [BaseLedgerVersion] >= 1 AND [BaseLedgerVersion] IS NOT NULL)))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Labels_StockUnit",
                schema: "inventory",
                table: "Labels",
                sql: "([StockQuantityKind] = 1 AND [StockUnitId] IS NULL AND [StockUnitProfileId] IS NULL AND [StockUnitProfileVersion] IS NULL AND [StockQuantityScale] IS NULL) OR ([StockQuantityKind] = 2 AND [ProductVersion] IS NOT NULL AND LEN([ProductVersion]) > 0 AND [StockUnitId] IS NOT NULL AND [StockUnitId] <> '00000000-0000-0000-0000-000000000000' AND [StockUnitProfileId] IS NOT NULL AND [StockUnitProfileId] <> '00000000-0000-0000-0000-000000000000' AND [StockUnitProfileVersion] IS NOT NULL AND [StockUnitProfileVersion] > 0 AND [StockQuantityScale] IS NOT NULL AND [StockQuantityScale] BETWEEN 0 AND 28)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExactCostPools_BaseUnit",
                schema: "inventory",
                table: "ExactCostPools",
                sql: "([QuantityKind] = 1 AND [UnitId] IS NULL AND [UnitProfileId] IS NULL AND [UnitProfileVersion] IS NULL AND [QuantityScale] IS NULL AND [AverageCostPerBaseUnit] IS NULL) OR ([QuantityKind] = 2 AND [AverageCostPerKg] IS NULL AND [UnitId] IS NOT NULL AND [UnitId] <> '00000000-0000-0000-0000-000000000000' AND [UnitProfileId] IS NOT NULL AND [UnitProfileId] <> '00000000-0000-0000-0000-000000000000' AND [UnitProfileVersion] > 0 AND [UnitProfileVersion] IS NOT NULL AND [QuantityScale] BETWEEN 0 AND 28 AND [QuantityScale] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExactCostPools_State",
                schema: "inventory",
                table: "ExactCostPools",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [LocationId] <> '00000000-0000-0000-0000-000000000000' AND [ProductId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [Version] >= 1 AND DATEPART(TZOFFSET,[UpdatedAtUtc]) = 0 AND (([Status] = 1 AND [QuantityRatioJson] IS NOT NULL AND ISJSON([QuantityRatioJson], OBJECT) = 1 AND (([QuantityKind] = 1 AND [AverageCostPerKg] >= 0 AND [AverageCostPerKg] IS NOT NULL) OR ([QuantityKind] = 2 AND [AverageCostPerBaseUnit] >= 0 AND [AverageCostPerBaseUnit] IS NOT NULL)) AND [UnreadableReason] IS NULL) OR ([Status] = 2 AND [QuantityRatioJson] IS NULL AND [AverageCostPerKg] IS NULL AND [AverageCostPerBaseUnit] IS NULL AND [UnreadableReason] BETWEEN 1 AND 9 AND [UnreadableReason] IS NOT NULL))");

            migrationBuilder.CreateIndex(
                name: "IX_Balances_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "Balances",
                columns: new[] { "CompanyId", "LabelId", "QuantityKind" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Balances_Quantity",
                schema: "inventory",
                table: "Balances",
                sql: "([QuantityKind] = 1 AND [QuantityKg] IS NOT NULL AND [QuantityKg] >= 0 AND [BaseQuantity] IS NULL AND [UnitId] IS NULL AND [UnitProfileId] IS NULL AND [UnitProfileVersion] IS NULL AND [QuantityScale] IS NULL) OR ([QuantityKind] = 2 AND [QuantityKg] IS NULL AND [PieceCount] IS NULL AND [BaseQuantity] IS NOT NULL AND [BaseQuantity] >= 0 AND [UnitId] IS NOT NULL AND [UnitId] <> '00000000-0000-0000-0000-000000000000' AND [UnitProfileId] IS NOT NULL AND [UnitProfileId] <> '00000000-0000-0000-0000-000000000000' AND [UnitProfileVersion] IS NOT NULL AND [UnitProfileVersion] > 0 AND [QuantityScale] IS NOT NULL AND [QuantityScale] BETWEEN 0 AND 28 AND ROUND([BaseQuantity], [QuantityScale]) = [BaseQuantity])");

            migrationBuilder.AddForeignKey(
                name: "FK_Balances_Labels_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "Balances",
                columns: new[] { "CompanyId", "LabelId", "QuantityKind" },
                principalSchema: "inventory",
                principalTable: "Labels",
                principalColumns: new[] { "CompanyId", "Id", "StockQuantityKind" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MovementLines_Labels_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "MovementLines",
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
                IF EXISTS (SELECT 1 FROM [inventory].[Labels] WITH (UPDLOCK, HOLDLOCK) WHERE [StockQuantityKind] <> 1)
                   OR EXISTS (SELECT 1 FROM [inventory].[MovementLines] WITH (UPDLOCK, HOLDLOCK) WHERE [QuantityKind] <> 1 OR [QuantityKg] IS NULL)
                   OR EXISTS (SELECT 1 FROM [inventory].[Balances] WITH (UPDLOCK, HOLDLOCK) WHERE [QuantityKind] <> 1 OR [QuantityKg] IS NULL)
                   OR EXISTS (SELECT 1 FROM [inventory].[ExactCostPools] WITH (UPDLOCK, HOLDLOCK) WHERE [QuantityKind] <> 1)
                   OR EXISTS (SELECT 1 FROM [inventory].[MovementCostStamps] WITH (UPDLOCK, HOLDLOCK) WHERE [QuantityKind] <> 1)
                BEGIN
                    THROW 52365, 'Base-unit physical or cost history exists; AddInventoryBaseUnitPhysicalQuantities is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_Balances_Labels_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "Balances");

            migrationBuilder.DropForeignKey(
                name: "FK_MovementLines_Labels_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "MovementLines");

            migrationBuilder.DropIndex(
                name: "IX_MovementLines_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "MovementLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MovementLines_Quantity",
                schema: "inventory",
                table: "MovementLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MovementCostStamps_BaseUnit",
                schema: "inventory",
                table: "MovementCostStamps");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Labels_CompanyId_Id_StockQuantityKind",
                schema: "inventory",
                table: "Labels");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Labels_StockUnit",
                schema: "inventory",
                table: "Labels");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExactCostPools_BaseUnit",
                schema: "inventory",
                table: "ExactCostPools");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExactCostPools_State",
                schema: "inventory",
                table: "ExactCostPools");

            migrationBuilder.DropIndex(
                name: "IX_Balances_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "Balances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Balances_Quantity",
                schema: "inventory",
                table: "Balances");

            migrationBuilder.DropColumn(
                name: "BaseQuantity",
                schema: "inventory",
                table: "MovementLines");

            migrationBuilder.DropColumn(
                name: "QuantityKind",
                schema: "inventory",
                table: "MovementLines");

            migrationBuilder.DropColumn(
                name: "QuantityScale",
                schema: "inventory",
                table: "MovementLines");

            migrationBuilder.DropColumn(
                name: "UnitId",
                schema: "inventory",
                table: "MovementLines");

            migrationBuilder.DropColumn(
                name: "UnitProfileId",
                schema: "inventory",
                table: "MovementLines");

            migrationBuilder.DropColumn(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "MovementLines");

            migrationBuilder.DropColumn(
                name: "BaseAmount",
                schema: "inventory",
                table: "MovementCostStamps");

            migrationBuilder.DropColumn(
                name: "BaseLedgerVersion",
                schema: "inventory",
                table: "MovementCostStamps");

            migrationBuilder.DropColumn(
                name: "BaseUnitCost",
                schema: "inventory",
                table: "MovementCostStamps");

            migrationBuilder.DropColumn(
                name: "QuantityKind",
                schema: "inventory",
                table: "MovementCostStamps");

            migrationBuilder.DropColumn(
                name: "StockQuantityKind",
                schema: "inventory",
                table: "Labels");

            migrationBuilder.DropColumn(
                name: "StockQuantityScale",
                schema: "inventory",
                table: "Labels");

            migrationBuilder.DropColumn(
                name: "StockUnitId",
                schema: "inventory",
                table: "Labels");

            migrationBuilder.DropColumn(
                name: "StockUnitProfileId",
                schema: "inventory",
                table: "Labels");

            migrationBuilder.DropColumn(
                name: "StockUnitProfileVersion",
                schema: "inventory",
                table: "Labels");

            migrationBuilder.DropColumn(
                name: "AverageCostPerBaseUnit",
                schema: "inventory",
                table: "ExactCostPools");

            migrationBuilder.DropColumn(
                name: "QuantityKind",
                schema: "inventory",
                table: "ExactCostPools");

            migrationBuilder.DropColumn(
                name: "QuantityScale",
                schema: "inventory",
                table: "ExactCostPools");

            migrationBuilder.DropColumn(
                name: "UnitId",
                schema: "inventory",
                table: "ExactCostPools");

            migrationBuilder.DropColumn(
                name: "UnitProfileId",
                schema: "inventory",
                table: "ExactCostPools");

            migrationBuilder.DropColumn(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "ExactCostPools");

            migrationBuilder.DropColumn(
                name: "BaseQuantity",
                schema: "inventory",
                table: "Balances");

            migrationBuilder.DropColumn(
                name: "QuantityKind",
                schema: "inventory",
                table: "Balances");

            migrationBuilder.DropColumn(
                name: "QuantityScale",
                schema: "inventory",
                table: "Balances");

            migrationBuilder.DropColumn(
                name: "UnitId",
                schema: "inventory",
                table: "Balances");

            migrationBuilder.DropColumn(
                name: "UnitProfileId",
                schema: "inventory",
                table: "Balances");

            migrationBuilder.DropColumn(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "Balances");

            migrationBuilder.AlterColumn<decimal>(
                name: "QuantityKg",
                schema: "inventory",
                table: "MovementLines",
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
                table: "Balances",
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
                name: "CK_MovementLines_Quantity",
                schema: "inventory",
                table: "MovementLines",
                sql: "[QuantityKg] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExactCostPools_State",
                schema: "inventory",
                table: "ExactCostPools",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [LocationId] <> '00000000-0000-0000-0000-000000000000' AND [ProductId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [Version] >= 1 AND DATEPART(TZOFFSET,[UpdatedAtUtc]) = 0 AND (([Status] = 1 AND [QuantityRatioJson] IS NOT NULL AND ISJSON([QuantityRatioJson], OBJECT) = 1 AND [AverageCostPerKg] >= 0 AND [AverageCostPerKg] IS NOT NULL AND [UnreadableReason] IS NULL) OR ([Status] = 2 AND [QuantityRatioJson] IS NULL AND [AverageCostPerKg] IS NULL AND [UnreadableReason] BETWEEN 1 AND 9 AND [UnreadableReason] IS NOT NULL))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Balances_Quantity",
                schema: "inventory",
                table: "Balances",
                sql: "[QuantityKg] >= 0");

            migrationBuilder.AddForeignKey(
                name: "FK_Balances_Labels_CompanyId_LabelId",
                schema: "inventory",
                table: "Balances",
                columns: new[] { "CompanyId", "LabelId" },
                principalSchema: "inventory",
                principalTable: "Labels",
                principalColumns: new[] { "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MovementLines_Labels_CompanyId_LabelId",
                schema: "inventory",
                table: "MovementLines",
                columns: new[] { "CompanyId", "LabelId" },
                principalSchema: "inventory",
                principalTable: "Labels",
                principalColumns: new[] { "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }
    }
}
