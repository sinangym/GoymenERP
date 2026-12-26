using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOutsideInvoiceShares : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OutsideInvoiceShares",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceEventId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LabelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    QuantityKg = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: false),
                    AmountRatioJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutsideInvoiceShares", x => new { x.CompanyId, x.SourceEventId, x.LabelId });
                    table.CheckConstraint("CK_OutsideInvoiceShares_Values", "[QuantityKg] > 0 AND ISJSON([AmountRatioJson], OBJECT) = 1 AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0");
                    table.ForeignKey(
                        name: "FK_OutsideInvoiceShares_Labels_CompanyId_LabelId",
                        columns: x => new { x.CompanyId, x.LabelId },
                        principalSchema: "inventory",
                        principalTable: "Labels",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OutsideInvoiceShares_PurchaseInvoiceCostApplications_CompanyId_SourceEventId",
                        columns: x => new { x.CompanyId, x.SourceEventId },
                        principalSchema: "inventory",
                        principalTable: "PurchaseInvoiceCostApplications",
                        principalColumns: new[] { "CompanyId", "SourceEventId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OutsideInvoiceShareTakes",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceEventId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LabelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNumber = table.Column<int>(type: "int", nullable: false),
                    AmountRatioJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PoolVersion = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutsideInvoiceShareTakes", x => new { x.CompanyId, x.SourceEventId, x.LabelId, x.MovementId, x.LineNumber });
                    table.CheckConstraint("CK_OutsideInvoiceShareTakes_Values", "[LineNumber] >= 1 AND ISJSON([AmountRatioJson], OBJECT) = 1 AND ([PoolVersion] IS NULL OR [PoolVersion] >= 1)");
                    table.ForeignKey(
                        name: "FK_OutsideInvoiceShareTakes_MovementLines_CompanyId_MovementId_LineNumber",
                        columns: x => new { x.CompanyId, x.MovementId, x.LineNumber },
                        principalSchema: "inventory",
                        principalTable: "MovementLines",
                        principalColumns: new[] { "CompanyId", "MovementId", "LineNumber" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OutsideInvoiceShareTakes_OutsideInvoiceShares_CompanyId_SourceEventId_LabelId",
                        columns: x => new { x.CompanyId, x.SourceEventId, x.LabelId },
                        principalSchema: "inventory",
                        principalTable: "OutsideInvoiceShares",
                        principalColumns: new[] { "CompanyId", "SourceEventId", "LabelId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OutsideInvoiceShares_CompanyId_LabelId",
                schema: "inventory",
                table: "OutsideInvoiceShares",
                columns: new[] { "CompanyId", "LabelId" });

            migrationBuilder.CreateIndex(
                name: "IX_OutsideInvoiceShareTakes_CompanyId_MovementId_LineNumber",
                schema: "inventory",
                table: "OutsideInvoiceShareTakes",
                columns: new[] { "CompanyId", "MovementId", "LineNumber" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [inventory].[OutsideInvoiceShares])
                BEGIN
                    THROW 52754, 'Price differences wait with goods at a subcontractor; AddOutsideInvoiceShares is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "OutsideInvoiceShareTakes",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "OutsideInvoiceShares",
                schema: "inventory");
        }
    }
}
