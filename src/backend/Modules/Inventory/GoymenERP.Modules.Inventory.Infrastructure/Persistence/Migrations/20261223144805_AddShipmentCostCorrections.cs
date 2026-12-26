using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddShipmentCostCorrections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ShipmentCostCorrections",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    CancelledInvoiceEventId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PreviousUnitCostPerKg = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    UnitCostPerKg = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    CostOfSalesAdjustmentJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    BasisJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CausationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShipmentCostCorrections", x => new { x.CompanyId, x.MovementId, x.Sequence });
                    table.CheckConstraint("CK_ShipmentCostCorrections_State", "[Sequence] >= 1 AND ISJSON([CostOfSalesAdjustmentJson], OBJECT) = 1 AND LEN([RecordedBy]) > 0 AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0 AND (([Kind] = 1 AND [CancelledInvoiceEventId] IS NOT NULL AND [PreviousUnitCostPerKg] >= 0 AND [ResultJson] IS NULL AND (([UnitCostPerKg] >= 0 AND [BasisJson] IS NULL) OR ([UnitCostPerKg] IS NULL AND [BasisJson] IS NOT NULL AND ISJSON([BasisJson], OBJECT) = 1))) OR ([Kind] = 2 AND [CancelledInvoiceEventId] IS NULL AND [PreviousUnitCostPerKg] IS NULL AND [UnitCostPerKg] >= 0 AND [BasisJson] IS NULL AND [ResultJson] IS NOT NULL AND ISJSON([ResultJson], OBJECT) = 1))");
                    table.ForeignKey(
                        name: "FK_ShipmentCostCorrections_Movements_CompanyId_MovementId",
                        columns: x => new { x.CompanyId, x.MovementId },
                        principalSchema: "inventory",
                        principalTable: "Movements",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ShipmentCostCorrections_PurchaseInvoiceCostReversals_CompanyId_CancelledInvoiceEventId",
                        columns: x => new { x.CompanyId, x.CancelledInvoiceEventId },
                        principalSchema: "inventory",
                        principalTable: "PurchaseInvoiceCostReversals",
                        principalColumns: new[] { "CompanyId", "SourceEventId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ShipmentCostCorrections_CompanyId_CancelledInvoiceEventId_MovementId",
                schema: "inventory",
                table: "ShipmentCostCorrections",
                columns: new[] { "CompanyId", "CancelledInvoiceEventId", "MovementId" },
                unique: true,
                filter: "[CancelledInvoiceEventId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ShipmentCostCorrections_CompanyId_Id",
                schema: "inventory",
                table: "ShipmentCostCorrections",
                columns: new[] { "CompanyId", "Id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [inventory].[ShipmentCostCorrections])
                BEGIN
                    THROW 52721, 'Costs of sold goods have been corrected after cancelled invoices; AddShipmentCostCorrections is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "ShipmentCostCorrections",
                schema: "inventory");
        }
    }
}
