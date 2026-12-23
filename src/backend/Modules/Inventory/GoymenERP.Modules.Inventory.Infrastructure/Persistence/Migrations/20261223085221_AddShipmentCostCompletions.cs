using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The cost a waiting shipment got from a later invoice or production cost. It has moved today's average and was announced to
    /// Accounting, so dropping it would let the same cost be completed twice.
    /// </summary>
    public partial class AddShipmentCostCompletions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ShipmentCostCompletions",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitCostPerKg = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CompletedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShipmentCostCompletions", x => new { x.CompanyId, x.MovementId });
                    table.CheckConstraint("CK_ShipmentCostCompletions_Values", "[UnitCostPerKg] >= 0 AND ISJSON([ResultJson], OBJECT) = 1 AND LEN([CompletedBy]) > 0 AND DATEPART(TZOFFSET,[CompletedAtUtc]) = 0");
                    table.ForeignKey(
                        name: "FK_ShipmentCostCompletions_ShipmentCostBases_CompanyId_MovementId",
                        columns: x => new { x.CompanyId, x.MovementId },
                        principalSchema: "inventory",
                        principalTable: "ShipmentCostBases",
                        principalColumns: new[] { "CompanyId", "MovementId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ShipmentCostCompletions_CompanyId_Id",
                schema: "inventory",
                table: "ShipmentCostCompletions",
                columns: new[] { "CompanyId", "Id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [inventory].[ShipmentCostCompletions])
                BEGIN
                    THROW 52678, 'Completed shipment costs have moved the average and are announced; AddShipmentCostCompletions is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "ShipmentCostCompletions",
                schema: "inventory");
        }
    }
}
