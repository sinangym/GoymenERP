using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddInventoryBaseUnitStockScraps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_StockScraps_State",
                schema: "inventory",
                table: "StockScraps");

            migrationBuilder.AlterColumn<decimal>(
                name: "ScrapKg",
                schema: "inventory",
                table: "StockScraps",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<decimal>(
                name: "BookKg",
                schema: "inventory",
                table: "StockScraps",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AddColumn<decimal>(
                name: "BookBaseQuantity",
                schema: "inventory",
                table: "StockScraps",
                type: "decimal(38,18)",
                precision: 38,
                scale: 18,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuantityKind",
                schema: "inventory",
                table: "StockScraps",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "QuantityScale",
                schema: "inventory",
                table: "StockScraps",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ScrapBaseQuantity",
                schema: "inventory",
                table: "StockScraps",
                type: "decimal(38,18)",
                precision: 38,
                scale: 18,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitId",
                schema: "inventory",
                table: "StockScraps",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitProfileId",
                schema: "inventory",
                table: "StockScraps",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "StockScraps",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockScraps_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "StockScraps",
                columns: new[] { "CompanyId", "LabelId", "QuantityKind" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_StockScraps_State",
                schema: "inventory",
                table: "StockScraps",
                sql: "[OwnerKind] IN (1, 2) AND [CustodianKind] IN (1, 2) AND [Block] IN (1, 2) AND [LabelVersion] >= 1 AND (([QuantityKind] = 1 AND [BookKg] IS NOT NULL AND [ScrapKg] IS NOT NULL AND [BookKg] > 0 AND [ScrapKg] > 0 AND [ScrapKg] <= [BookKg] AND [BookBaseQuantity] IS NULL AND [ScrapBaseQuantity] IS NULL AND [UnitId] IS NULL AND [UnitProfileId] IS NULL AND [UnitProfileVersion] IS NULL AND [QuantityScale] IS NULL) OR ([QuantityKind] = 2 AND [BookKg] IS NULL AND [ScrapKg] IS NULL AND [BookPieceCount] IS NULL AND [ScrapPieceCount] IS NULL AND [BookBaseQuantity] IS NOT NULL AND [ScrapBaseQuantity] IS NOT NULL AND [BookBaseQuantity] > 0 AND [ScrapBaseQuantity] > 0 AND [ScrapBaseQuantity] <= [BookBaseQuantity] AND [UnitId] IS NOT NULL AND [UnitId] <> '00000000-0000-0000-0000-000000000000' AND [UnitProfileId] IS NOT NULL AND [UnitProfileId] <> '00000000-0000-0000-0000-000000000000' AND [UnitProfileVersion] IS NOT NULL AND [UnitProfileVersion] > 0 AND [QuantityScale] IS NOT NULL AND [QuantityScale] BETWEEN 0 AND 28 AND ROUND([BookBaseQuantity], [QuantityScale]) = [BookBaseQuantity] AND ROUND([ScrapBaseQuantity], [QuantityScale]) = [ScrapBaseQuantity]))");

            migrationBuilder.AddForeignKey(
                name: "FK_StockScraps_Labels_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "StockScraps",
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
                IF EXISTS (SELECT 1 FROM [inventory].[StockScraps] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [QuantityKind] <> 1 OR [BookKg] IS NULL OR [ScrapKg] IS NULL
                        OR [BookBaseQuantity] IS NOT NULL OR [ScrapBaseQuantity] IS NOT NULL
                        OR [UnitId] IS NOT NULL OR [UnitProfileId] IS NOT NULL
                        OR [UnitProfileVersion] IS NOT NULL OR [QuantityScale] IS NOT NULL)
                BEGIN
                    THROW 52377, 'Retained base-unit stock scraps require AddInventoryBaseUnitStockScraps; use a forward fix.', 1;
                END;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_StockScraps_Labels_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "StockScraps");

            migrationBuilder.DropIndex(
                name: "IX_StockScraps_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "StockScraps");

            migrationBuilder.DropCheckConstraint(
                name: "CK_StockScraps_State",
                schema: "inventory",
                table: "StockScraps");

            migrationBuilder.DropColumn(
                name: "BookBaseQuantity",
                schema: "inventory",
                table: "StockScraps");

            migrationBuilder.DropColumn(
                name: "QuantityKind",
                schema: "inventory",
                table: "StockScraps");

            migrationBuilder.DropColumn(
                name: "QuantityScale",
                schema: "inventory",
                table: "StockScraps");

            migrationBuilder.DropColumn(
                name: "ScrapBaseQuantity",
                schema: "inventory",
                table: "StockScraps");

            migrationBuilder.DropColumn(
                name: "UnitId",
                schema: "inventory",
                table: "StockScraps");

            migrationBuilder.DropColumn(
                name: "UnitProfileId",
                schema: "inventory",
                table: "StockScraps");

            migrationBuilder.DropColumn(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "StockScraps");

            migrationBuilder.AlterColumn<decimal>(
                name: "ScrapKg",
                schema: "inventory",
                table: "StockScraps",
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
                name: "BookKg",
                schema: "inventory",
                table: "StockScraps",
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
                name: "CK_StockScraps_State",
                schema: "inventory",
                table: "StockScraps",
                sql: "[OwnerKind] IN (1, 2) AND [CustodianKind] IN (1, 2) AND [Block] IN (1, 2) AND [LabelVersion] >= 1 AND [BookKg] > 0 AND [ScrapKg] > 0 AND [ScrapKg] <= [BookKg]");
        }
    }
}
