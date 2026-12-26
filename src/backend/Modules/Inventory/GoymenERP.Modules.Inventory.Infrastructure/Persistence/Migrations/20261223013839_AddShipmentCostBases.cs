using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The stock a shipment without a cost left behind and took from. It is written once with the shipment and cannot be rebuilt,
    /// so dropping it would leave the shipment without any way to a cost.
    /// </summary>
    public partial class AddShipmentCostBases : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ShipmentCostBases",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WeighingEntryMovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    WeighingEntryKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    BasisJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ManualReason = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShipmentCostBases", x => new { x.CompanyId, x.MovementId });
                    table.CheckConstraint("CK_ShipmentCostBases_State", "(([BasisJson] IS NOT NULL AND ISJSON([BasisJson], OBJECT) = 1 AND [ManualReason] IS NULL) OR ([BasisJson] IS NULL AND [ManualReason] IS NOT NULL AND LEN([ManualReason]) > 0)) AND (([WeighingEntryMovementId] IS NULL AND [WeighingEntryKg] = 0) OR ([WeighingEntryMovementId] IS NOT NULL AND [WeighingEntryKg] > 0)) AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0");
                    table.ForeignKey(
                        name: "FK_ShipmentCostBases_Movements_CompanyId_MovementId",
                        columns: x => new { x.CompanyId, x.MovementId },
                        principalSchema: "inventory",
                        principalTable: "Movements",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ShipmentCostBases_Movements_CompanyId_WeighingEntryMovementId",
                        columns: x => new { x.CompanyId, x.WeighingEntryMovementId },
                        principalSchema: "inventory",
                        principalTable: "Movements",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ShipmentCostBases_CompanyId_WeighingEntryMovementId",
                schema: "inventory",
                table: "ShipmentCostBases",
                columns: new[] { "CompanyId", "WeighingEntryMovementId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [inventory].[ShipmentCostBases])
                BEGIN
                    THROW 52664, 'Shipments without a cost keep the stock they left; AddShipmentCostBases is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "ShipmentCostBases",
                schema: "inventory");
        }
    }
}
