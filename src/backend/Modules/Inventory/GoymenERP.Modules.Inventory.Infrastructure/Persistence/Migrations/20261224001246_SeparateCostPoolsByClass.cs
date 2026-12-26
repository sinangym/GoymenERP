using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SeparateCostPoolsByClass : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ShipmentCostCorrections_State",
                schema: "inventory",
                table: "ShipmentCostCorrections");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ExactCostPools",
                schema: "inventory",
                table: "ExactCostPools");

            migrationBuilder.DropIndex(
                name: "IX_CurrencyAverageCostLedger_CompanyId_LocationId_ProductId_CurrencyId",
                schema: "inventory",
                table: "CurrencyAverageCostLedger");

            migrationBuilder.DropIndex(
                name: "UX_AverageCostLedger_Position",
                schema: "inventory",
                table: "AverageCostLedger");

            migrationBuilder.AddColumn<Guid>(
                name: "CostClassChangeId",
                schema: "inventory",
                table: "ShipmentCostCorrections",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CostClass",
                schema: "inventory",
                table: "OpeningCosts",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "CostClass",
                schema: "inventory",
                table: "OpeningBatchLines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "CostClass",
                schema: "inventory",
                table: "MovementCostStamps",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "CostClass",
                schema: "inventory",
                table: "Labels",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "CostClass",
                schema: "inventory",
                table: "ExactCostPools",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "CostClass",
                schema: "inventory",
                table: "CurrencyAverageCostLedger",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "CostClass",
                schema: "inventory",
                table: "AverageCostLedger",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddPrimaryKey(
                name: "PK_ExactCostPools",
                schema: "inventory",
                table: "ExactCostPools",
                columns: new[] { "CompanyId", "LocationId", "ProductId", "CurrencyId", "CostClass" });

            migrationBuilder.CreateTable(
                name: "StockCostClassChanges",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FromClass = table.Column<int>(type: "int", nullable: false),
                    ToClass = table.Column<int>(type: "int", nullable: false),
                    QuantityKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    MovesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockCostClassChanges", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_StockCostClassChanges_State", "[Kind] IN (1, 2, 3) AND [FromClass] BETWEEN 0 AND 4 AND [ToClass] BETWEEN 1 AND 4 AND [FromClass] <> [ToClass] AND (([Kind] = 2 AND [FromClass] <> 0) OR ([Kind] = 3 AND [FromClass] = 0) OR ([Kind] = 1 AND [FromClass] IN (1, 2) AND [ToClass] IN (1, 2) AND [QuantityKg] > 0)) AND [QuantityKg] >= 0 AND ISJSON([MovesJson], ARRAY) = 1 AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0 AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0");
                });

            migrationBuilder.CreateTable(
                name: "StockCostClassChangeLabels",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChangeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LabelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockCostClassChangeLabels", x => new { x.CompanyId, x.ChangeId, x.LabelId });
                    table.ForeignKey(
                        name: "FK_StockCostClassChangeLabels_Labels_CompanyId_LabelId",
                        columns: x => new { x.CompanyId, x.LabelId },
                        principalSchema: "inventory",
                        principalTable: "Labels",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockCostClassChangeLabels_StockCostClassChanges_CompanyId_ChangeId",
                        columns: x => new { x.CompanyId, x.ChangeId },
                        principalSchema: "inventory",
                        principalTable: "StockCostClassChanges",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ShipmentCostCorrections_CompanyId_CostClassChangeId",
                schema: "inventory",
                table: "ShipmentCostCorrections",
                columns: new[] { "CompanyId", "CostClassChangeId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_ShipmentCostCorrections_State",
                schema: "inventory",
                table: "ShipmentCostCorrections",
                sql: "[Sequence] >= 1 AND ISJSON([CostOfSalesAdjustmentJson], OBJECT) = 1 AND LEN([RecordedBy]) > 0 AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0 AND (([Kind] = 1 AND [CostClassChangeId] IS NULL AND [CancelledInvoiceEventId] IS NOT NULL AND [PreviousUnitCostPerKg] >= 0 AND [ResultJson] IS NULL AND (([UnitCostPerKg] >= 0 AND [BasisJson] IS NULL) OR ([UnitCostPerKg] IS NULL AND [BasisJson] IS NOT NULL AND ISJSON([BasisJson], OBJECT) = 1))) OR ([Kind] = 2 AND [CostClassChangeId] IS NULL AND [CancelledInvoiceEventId] IS NULL AND [PreviousUnitCostPerKg] IS NULL AND [UnitCostPerKg] >= 0 AND [BasisJson] IS NULL AND [ResultJson] IS NOT NULL AND ISJSON([ResultJson], OBJECT) = 1) OR ([Kind] = 3 AND [CostClassChangeId] IS NOT NULL AND [CancelledInvoiceEventId] IS NULL AND [PreviousUnitCostPerKg] >= 0 AND [UnitCostPerKg] >= 0 AND [BasisJson] IS NULL AND [ResultJson] IS NULL))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpeningCosts_CostClass",
                schema: "inventory",
                table: "OpeningCosts",
                sql: "[CostClass] BETWEEN 0 AND 4");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpeningBatchLines_CostClass",
                schema: "inventory",
                table: "OpeningBatchLines",
                sql: "[CostClass] BETWEEN 0 AND 4 AND ([CostClass] = 0 OR [OwnerPartyId] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MovementCostStamps_CostClass",
                schema: "inventory",
                table: "MovementCostStamps",
                sql: "[CostClass] BETWEEN 0 AND 4");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Labels_CostClass",
                schema: "inventory",
                table: "Labels",
                sql: "[CostClass] BETWEEN 0 AND 4 AND ([CostClass] = 0 OR [StockQuantityKind] = 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExactCostPools_CostClass",
                schema: "inventory",
                table: "ExactCostPools",
                sql: "[CostClass] BETWEEN 0 AND 4");

            migrationBuilder.CreateIndex(
                name: "IX_CurrencyAverageCostLedger_CompanyId_LocationId_ProductId_CurrencyId_CostClass",
                schema: "inventory",
                table: "CurrencyAverageCostLedger",
                columns: new[] { "CompanyId", "LocationId", "ProductId", "CurrencyId", "CostClass" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_CurrencyAverageCostLedger_CostClass",
                schema: "inventory",
                table: "CurrencyAverageCostLedger",
                sql: "[CostClass] BETWEEN 0 AND 4");

            migrationBuilder.CreateIndex(
                name: "UX_AverageCostLedger_Position",
                schema: "inventory",
                table: "AverageCostLedger",
                columns: new[] { "CompanyId", "LocationId", "ProductId", "CostClass" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_AverageCostLedger_CostClass",
                schema: "inventory",
                table: "AverageCostLedger",
                sql: "[CostClass] BETWEEN 0 AND 4");

            migrationBuilder.CreateIndex(
                name: "IX_StockCostClassChangeLabels_CompanyId_LabelId",
                schema: "inventory",
                table: "StockCostClassChangeLabels",
                columns: new[] { "CompanyId", "LabelId" });

            migrationBuilder.AddForeignKey(
                name: "FK_ShipmentCostCorrections_StockCostClassChanges_CompanyId_CostClassChangeId",
                schema: "inventory",
                table: "ShipmentCostCorrections",
                columns: new[] { "CompanyId", "CostClassChangeId" },
                principalSchema: "inventory",
                principalTable: "StockCostClassChanges",
                principalColumns: new[] { "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [inventory].[Labels] WHERE [CostClass] <> 0)
                    OR EXISTS (SELECT 1 FROM [inventory].[ExactCostPools] WHERE [CostClass] <> 0)
                    OR EXISTS (SELECT 1 FROM [inventory].[AverageCostLedger] WHERE [CostClass] <> 0)
                    OR EXISTS (SELECT 1 FROM [inventory].[CurrencyAverageCostLedger] WHERE [CostClass] <> 0)
                    OR EXISTS (SELECT 1 FROM [inventory].[MovementCostStamps] WHERE [CostClass] <> 0)
                    OR EXISTS (SELECT 1 FROM [inventory].[OpeningCosts] WHERE [CostClass] <> 0)
                    OR EXISTS (SELECT 1 FROM [inventory].[OpeningBatchLines] WHERE [CostClass] <> 0)
                    OR EXISTS (SELECT 1 FROM [inventory].[StockCostClassChanges])
                BEGIN
                    THROW 52765, 'Goods are averaged per accounting class; SeparateCostPoolsByClass is not rolled back (forward fix).', 1;
                END;
                """);


            migrationBuilder.DropForeignKey(
                name: "FK_ShipmentCostCorrections_StockCostClassChanges_CompanyId_CostClassChangeId",
                schema: "inventory",
                table: "ShipmentCostCorrections");

            migrationBuilder.DropTable(
                name: "StockCostClassChangeLabels",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "StockCostClassChanges",
                schema: "inventory");

            migrationBuilder.DropIndex(
                name: "IX_ShipmentCostCorrections_CompanyId_CostClassChangeId",
                schema: "inventory",
                table: "ShipmentCostCorrections");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ShipmentCostCorrections_State",
                schema: "inventory",
                table: "ShipmentCostCorrections");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpeningCosts_CostClass",
                schema: "inventory",
                table: "OpeningCosts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpeningBatchLines_CostClass",
                schema: "inventory",
                table: "OpeningBatchLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MovementCostStamps_CostClass",
                schema: "inventory",
                table: "MovementCostStamps");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Labels_CostClass",
                schema: "inventory",
                table: "Labels");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ExactCostPools",
                schema: "inventory",
                table: "ExactCostPools");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExactCostPools_CostClass",
                schema: "inventory",
                table: "ExactCostPools");

            migrationBuilder.DropIndex(
                name: "IX_CurrencyAverageCostLedger_CompanyId_LocationId_ProductId_CurrencyId_CostClass",
                schema: "inventory",
                table: "CurrencyAverageCostLedger");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CurrencyAverageCostLedger_CostClass",
                schema: "inventory",
                table: "CurrencyAverageCostLedger");

            migrationBuilder.DropIndex(
                name: "UX_AverageCostLedger_Position",
                schema: "inventory",
                table: "AverageCostLedger");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AverageCostLedger_CostClass",
                schema: "inventory",
                table: "AverageCostLedger");

            migrationBuilder.DropColumn(
                name: "CostClassChangeId",
                schema: "inventory",
                table: "ShipmentCostCorrections");

            migrationBuilder.DropColumn(
                name: "CostClass",
                schema: "inventory",
                table: "OpeningCosts");

            migrationBuilder.DropColumn(
                name: "CostClass",
                schema: "inventory",
                table: "OpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "CostClass",
                schema: "inventory",
                table: "MovementCostStamps");

            migrationBuilder.DropColumn(
                name: "CostClass",
                schema: "inventory",
                table: "Labels");

            migrationBuilder.DropColumn(
                name: "CostClass",
                schema: "inventory",
                table: "ExactCostPools");

            migrationBuilder.DropColumn(
                name: "CostClass",
                schema: "inventory",
                table: "CurrencyAverageCostLedger");

            migrationBuilder.DropColumn(
                name: "CostClass",
                schema: "inventory",
                table: "AverageCostLedger");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ExactCostPools",
                schema: "inventory",
                table: "ExactCostPools",
                columns: new[] { "CompanyId", "LocationId", "ProductId", "CurrencyId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_ShipmentCostCorrections_State",
                schema: "inventory",
                table: "ShipmentCostCorrections",
                sql: "[Sequence] >= 1 AND ISJSON([CostOfSalesAdjustmentJson], OBJECT) = 1 AND LEN([RecordedBy]) > 0 AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0 AND (([Kind] = 1 AND [CancelledInvoiceEventId] IS NOT NULL AND [PreviousUnitCostPerKg] >= 0 AND [ResultJson] IS NULL AND (([UnitCostPerKg] >= 0 AND [BasisJson] IS NULL) OR ([UnitCostPerKg] IS NULL AND [BasisJson] IS NOT NULL AND ISJSON([BasisJson], OBJECT) = 1))) OR ([Kind] = 2 AND [CancelledInvoiceEventId] IS NULL AND [PreviousUnitCostPerKg] IS NULL AND [UnitCostPerKg] >= 0 AND [BasisJson] IS NULL AND [ResultJson] IS NOT NULL AND ISJSON([ResultJson], OBJECT) = 1))");

            migrationBuilder.CreateIndex(
                name: "IX_CurrencyAverageCostLedger_CompanyId_LocationId_ProductId_CurrencyId",
                schema: "inventory",
                table: "CurrencyAverageCostLedger",
                columns: new[] { "CompanyId", "LocationId", "ProductId", "CurrencyId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_AverageCostLedger_Position",
                schema: "inventory",
                table: "AverageCostLedger",
                columns: new[] { "CompanyId", "LocationId", "ProductId" },
                unique: true);
        }
    }
}
