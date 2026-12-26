using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLateDifferenceEntries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LateDifferenceEntries",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceEventId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    Place = table.Column<int>(type: "int", nullable: false),
                    FromReceipt = table.Column<bool>(type: "bit", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LabelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CostClass = table.Column<int>(type: "int", nullable: false),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ManufacturingOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    GenerationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CauseMovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    QuantityKgRatioJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AmountRatioJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PoolVersion = table.Column<long>(type: "bigint", nullable: true),
                    PoolEffectRatioJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LateDifferenceEntries", x => new { x.CompanyId, x.SourceEventId, x.Number });
                    table.CheckConstraint("CK_LateDifferenceEntries_Values", "[Number] >= 1 AND [Place] BETWEEN 1 AND 7 AND ISJSON([QuantityKgRatioJson], OBJECT) = 1 AND ISJSON([AmountRatioJson], OBJECT) = 1 AND ([PoolVersion] IS NULL OR ([PoolVersion] >= 1 AND [Place] = 1)) AND ([PoolEffectRatioJson] IS NULL OR ([PoolVersion] IS NOT NULL AND ISJSON([PoolEffectRatioJson], OBJECT) = 1)) AND ([Place] <> 3 OR ([ManufacturingOrderId] IS NOT NULL AND [MovementId] IS NOT NULL)) AND ([GenerationId] IS NULL OR [Place] = 3) AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0");
                    table.ForeignKey(
                        name: "FK_LateDifferenceEntries_Labels_CompanyId_LabelId",
                        columns: x => new { x.CompanyId, x.LabelId },
                        principalSchema: "inventory",
                        principalTable: "Labels",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LateDifferenceEntries_PurchaseInvoiceCostApplications_CompanyId_SourceEventId",
                        columns: x => new { x.CompanyId, x.SourceEventId },
                        principalSchema: "inventory",
                        principalTable: "PurchaseInvoiceCostApplications",
                        principalColumns: new[] { "CompanyId", "SourceEventId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LateDifferenceEntries_CompanyId_CauseMovementId",
                schema: "inventory",
                table: "LateDifferenceEntries",
                columns: new[] { "CompanyId", "CauseMovementId" });

            migrationBuilder.CreateIndex(
                name: "IX_LateDifferenceEntries_CompanyId_LabelId",
                schema: "inventory",
                table: "LateDifferenceEntries",
                columns: new[] { "CompanyId", "LabelId" });

            migrationBuilder.CreateIndex(
                name: "IX_LateDifferenceEntries_CompanyId_ManufacturingOrderId",
                schema: "inventory",
                table: "LateDifferenceEntries",
                columns: new[] { "CompanyId", "ManufacturingOrderId" });

            migrationBuilder.CreateIndex(
                name: "IX_LateDifferenceEntries_CompanyId_MovementId",
                schema: "inventory",
                table: "LateDifferenceEntries",
                columns: new[] { "CompanyId", "MovementId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [inventory].[LateDifferenceEntries])
                BEGIN
                    THROW 52809, 'Later purchase prices are placed with their goods; AddLateDifferenceEntries is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "LateDifferenceEntries",
                schema: "inventory");
        }
    }
}
